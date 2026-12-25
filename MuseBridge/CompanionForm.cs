// CompanionForm.cs - The MuseUnleashed window that opens from the taskbar icon.
// Six pages: Overview, Command History, Check & Repair, Connect Muse, Logs, Guide & About.
// Closing it (X / Esc) only hides it; Jupyter and Tailscale keep running until a confirmed Stop & Exit.
// The look comes from UiTheme.cs, UiLayout.cs, and UiControls.cs, which Setup uses too.
// All identifiers, comments, and logs stay strictly English; translated text lives in TrayStrings.cs.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using MuseUi;

namespace MuseBridgeTray
{
    class CompanionCallbacks
    {
        public Action OnRestartJupyter;
        public Action OnRestartJupyterImmediate;
        public Action OnRestartTailscale;
        public Action OnOpenAdminConsole;
        public Action OnRequestExit;
        public Action<string> OnLanguageChanged;
        public Action OnHiddenToTray;
        public Func<Mutex> AcquireFixMutex;
    }

    static class CompanionTab
    {
        public const int Current = -1;
        public const int Overview = 0;
        public const int Commands = 1;
        public const int Check = 2;
        public const int Connect = 3;
        public const int Logs = 4;
        public const int Guide = 5;
        public const int Count = 6;
    }

    // How one recorded command is described on screen.
    static class CommandText
    {
        public static UiIcon Icon(CommandEntry e)
        {
            if (e.Status == "running") return UiIcon.Running;
            if (e.Status == "ok") return UiIcon.CheckCircle;
            return e.Failed ? UiIcon.ErrorCircle : UiIcon.Skipped;
        }

        public static string Status(CommandEntry e)
        {
            if (e.Status == "error" && e.Error.Length > 0) return TrayStrings.F("CmdStatus_errorFmt", e.Error);
            string key = "CmdStatus_" + e.Status;
            string text = TrayStrings.T(key);
            return text == key ? TrayStrings.T("CmdStatus_unknown") : text;
        }

        // One line for a list. Very long lines are cut early because only the start fits anyway.
        public static string Line(CommandEntry e)
        {
            string s = e.Summary;
            return UiTextMetrics.Visible(s.Length > 300 ? s.Substring(0, 300) : s).Replace('\t', ' ');
        }

        public static string When(DateTime t)
        {
            return t.Date == DateTime.Today ? TrayStrings.F("DayToday", t.ToString("HH:mm:ss")) : t.ToString("yyyy-MM-dd HH:mm");
        }

        public static string Duration(long ms)
        {
            if (ms < 60000) return TrayStrings.F("DurationSeconds", ms / 1000.0);
            return TrayStrings.F("DurationMinutes", ms / 60000, ms / 1000 % 60);
        }
    }

    // One line under "Latest commands": when, how it ended, and the first line that says something.
    class CommandRow : Button, IUiMeasure
    {
        CommandEntry entry;
        bool hover;

        public CommandRow()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Margin = Padding.Empty;
        }

        public CommandEntry Entry
        {
            get { return entry; }
            set
            {
                entry = value;
                AccessibleName = value == null ? "" : CommandText.When(value.Started) + " " + CommandText.Status(value) + " " + value.Summary;
                Invalidate();
            }
        }

        public int MeasureHeight(int width) { return UiScale.Px(32); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (SolidBrush b = new SolidBrush(UiDraw.BehindOf(this))) g.FillRectangle(b, ClientRectangle);
            if (entry == null) return;
            UiDraw.Prepare(g);
            UiDraw.Box(g, new RectangleF(0, 0, Width, Height), 7f * UiScale.Factor, hover ? UiColors.SurfaceHover : Color.Transparent,
                Focused && ShowFocusCues ? UiColors.Primary : Color.Transparent, UiScale.Line);
            Font small = UiFonts.Get(UiFont.Small), mono = UiFonts.Get(UiFont.Mono);
            int x = UiScale.Px(8);
            float s = UiScale.Px(15);
            UiIcons.Draw(g, CommandText.Icon(entry), new RectangleF(x, (Height - s) / 2f, s, s), UiColors.Primary);
            x += (int)s + UiScale.Px(10);
            int whenWidth = UiScale.Px(118);
            UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(CommandText.When(entry.Started), small, whenWidth), small, x, 0, Height, UiColors.InkMuted);
            x += whenWidth + UiScale.Px(8);
            UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(CommandText.Line(entry), mono, Width - x - UiScale.Px(8)), mono, x, 0, Height, UiColors.Ink);
        }
    }

    class CompanionForm : UiWindow
    {
        const string PersistentMuseInstructions =
            "My Windows PC runs MuseUnleashed (unofficial patch). Read install-state.json and jupyter/config.json in my workspace, and follow skills/muse-pc/SKILL.md for all local PC work.\r\n" +
            "If the local Jupyter bridge is unreachable and you fall back to the official Muse desktop app tools, tell me explicitly which path you are using.\r\n" +
            "Never route to unselected optional packs/channels in install-state.json.";
        const int RecentCount = 4;
        const int LogLineLimit = 400;

        class LogItem
        {
            public string File;
            public string Key;
            public string Info = "";
            public override string ToString() { return TrayStrings.T(Key); }
        }

        class Segment
        {
            public string RawName;
            public string TitleKey;
            public string State = "PENDING"; // PENDING | WAIT | PASS | FAIL | SKIP
            public string Detail = "";
            public UiRow Row;
            public UiIconBox Mark;
            public UiLabel Title;
            public UiLabel Text;
        }

        readonly CompanionCallbacks callbacks;
        readonly Icon appIcon;
        readonly ToolTip tips = new ToolTip();
        readonly System.Windows.Forms.Timer refreshTimer = new System.Windows.Forms.Timer();
        readonly List<Action> translations = new List<Action>();
        bool allowRealClose;
        bool hiddenToTray;
        int currentTab;

        string liveState = "starting";
        string shownIp = "";
        bool shownListening;
        bool addressBusy;
        bool addressFixedForTest;

        // Frame
        UiStack root;
        Panel host;
        UiIconBox chipIcon;
        UiLabel chipText;
        UiButton btnLang;
        ContextMenuStrip langPopup;
        readonly UiButton[] navButtons = new UiButton[CompanionTab.Count];
        readonly UiScrollPage[] pages = new UiScrollPage[CompanionTab.Count];

        // Overview
        UiBanner hero;
        UiButton btnHero;
        Action heroAction;
        UiLabel recentNote;
        readonly CommandRow[] recentRows = new CommandRow[RecentCount];
        UiField fieldIp, fieldPort, fieldPc, fieldMode, fieldPrivilege, fieldBoot, fieldFolder;
        UiButton btnCopyIp, btnRestartJupyter, btnRestartTailscale;

        // Command history
        UiBanner cmdBanner;
        UiButton btnCmdRestart, btnCmdCopy, btnCmdClear;
        UiRow cmdTools;
        UiInput cmdSearch;
        UiCheck cmdOnlyFailed;
        UiColumns cmdColumns;
        UiList cmdList;
        UiIconBox cmdViewIcon;
        UiLabel cmdViewStatus, cmdViewMeta, cmdViewCut, cmdCount;
        UiTextArea cmdViewCode;
        UiEmptyState cmdEmpty;
        List<CommandEntry> cmdAll = new List<CommandEntry>();
        RecorderState cmdRecorder = new RecorderState();
        bool cmdLoaded;
        bool cmdLoading;
        bool cmdFilling;
        bool cmdFixedForTest;
        string cmdSignature = "";
        string cmdShownId = "";

        // Check & Repair
        readonly List<Segment> segments = new List<Segment>();
        UiBanner fixBanner;
        UiProgressBar fixBar;
        UiCard fixCard;
        UiButton btnFixRepair, btnFixRun, btnFixClean, btnFixCopy, btnFixDetail;
        UiTextArea fixOutput;
        bool fixDetailShown;
        volatile bool fixBusy;
        bool fixRepairing;
        bool fixEverRan;
        bool fixElsewhere;
        bool fixUsedFallback;
        DateTime fixFinished;
        readonly StringBuilder fixRawOutput = new StringBuilder();

        // Connect Muse
        // idle | starting | waiting | incoming | approved | done | rejected | expired | error
        string pairState = "idle";
        PairingServer pairingServer;
        PairingServer closingPairing;
        volatile PairingServer startedPairing;
        static readonly object pairGate = new object();
        int pairRun;
        string pairCode = "";
        string pairPeer = "";
        string pairErrorKey = "";
        string pairErrorArg = "";
        DateTime pairExpires;
        UiPairing pairing;
        UiCard pairPersist;

        // Logs
        static readonly string[][] LogFiles = new string[][]
        {
            new string[] { "tray.log", "Log_tray" }, new string[] { "jupyter.log", "Log_jupyter" },
            new string[] { "watchdog.log", "Log_watchdog" }, new string[] { "headless.log", "Log_headless" },
            new string[] { "fix.log", "Log_fix" }, new string[] { "install.log", "Log_install" }
        };
        UiInput logSearch;
        UiList logList;
        UiTextArea logView;
        UiLabel logCount;
        string[] logLines = new string[0];
        string logProblem = "";

        // Lets the automated checks lay the window out for a smaller screen than the real one.
        internal static Size TestScreen = Size.Empty;

        public CompanionForm(CompanionCallbacks cb)
        {
            callbacks = cb ?? new CompanionCallbacks();
            AutoScaleMode = AutoScaleMode.None;
            Size area = !TestScreen.IsEmpty ? TestScreen
                : (Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea.Size : new Size(1920, 1040));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Size = new Size(Math.Min(UiScale.Px(920), area.Width), Math.Min(UiScale.Px(690), area.Height));
            MinimumSize = Size;
            MaximumSize = Size;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = UiColors.Canvas;
            ForeColor = UiColors.Ink;
            Text = TrayStrings.T("AppName");
            appIcon = UiLogo.CreateWindowIcon();
            Icon = appIcon;
            FormClosing += OnUserClosing;
            refreshTimer.Interval = 2000;
            refreshTimer.Tick += delegate { OnRefreshTick(); };

            using (UiLayout.Batch()) BuildFrame();
            ApplyLocalization();
            SelectTab(CompanionTab.Overview);
        }

        // ==================== WINDOW ====================
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            refreshTimer.Enabled = Visible;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                HideToTray();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Tab) || keyData == (Keys.Control | Keys.Shift | Keys.Tab))
            {
                int step = (keyData & Keys.Shift) != 0 ? CompanionTab.Count - 1 : 1;
                SelectTab((currentTab + step) % CompanionTab.Count);
                navButtons[currentTab].Focus();
                return true;
            }
            if (keyData == Keys.F5)
            {
                RefreshCurrentTab();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void OnUserClosing(object sender, FormClosingEventArgs e)
        {
            if (!allowRealClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            StopPairing(true);
        }

        public void HideToTray()
        {
            hiddenToTray = true;
            Hide();
            if (callbacks.OnHiddenToTray != null) callbacks.OnHiddenToTray();
        }

        public void ForceCloseForExit()
        {
            allowRealClose = true;
            StopPairing(true);
            try { Close(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopPairing(true);
                refreshTimer.Dispose();
                tips.Dispose();
                if (langPopup != null) langPopup.Dispose();
                if (appIcon != null) appIcon.Dispose();
            }
            base.Dispose(disposing);
        }

        void OnUi(Action action)
        {
            if (IsDisposed) return;
            try
            {
                if (!IsHandleCreated || !InvokeRequired) action();
                else BeginInvoke(new Action(delegate { if (!IsDisposed) action(); }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        public void UpdateLiveStatus(string state, string statusText)
        {
            OnUi(delegate
            {
                string next = string.IsNullOrEmpty(state) ? "starting" : state;
                bool changed = next != liveState;
                liveState = next;
                if (changed || Visible) RefreshOverview();
            });
        }

        public void ShowAndSelectTab(int tab)
        {
            hiddenToTray = false;
            bool opening = !Visible;
            SelectTab(tab == CompanionTab.Current ? currentTab : tab); // Loads the page itself when the window is open.
            if (opening) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            RefreshOverview();
            if (opening) RefreshCurrentTab();
            if (currentTab == CompanionTab.Check && !fixEverRan && !fixBusy) StartCheckAsync();
        }

        public void SelectTab(int tab)
        {
            if (tab < 0 || tab >= CompanionTab.Count) return;
            currentTab = tab;
            for (int i = 0; i < CompanionTab.Count; i++)
            {
                navButtons[i].Selected = i == tab;
                if (i != tab) pages[i].Visible = false;
            }
            pages[tab].Visible = true;
            if (Visible) RefreshCurrentTab();
        }

        void RefreshCurrentTab()
        {
            if (currentTab == CompanionTab.Overview) { RefreshAddress(); ReloadCommands(false); }
            else if (currentTab == CompanionTab.Commands) ReloadCommands(false);
            else if (currentTab == CompanionTab.Logs) RefreshLogs();
        }

        void OnRefreshTick()
        {
            if (WindowState == FormWindowState.Minimized) return;
            if (currentTab == CompanionTab.Overview || currentTab == CompanionTab.Commands) RefreshCurrentTab();
        }

        static void OpenPath(string path)
        {
            try { if (Directory.Exists(path) || File.Exists(path)) Process.Start(path); } catch { }
        }

        static void CopyText(string text, UiButton button)
        {
            button.Copy(text, TrayStrings.T("BtnCopied"), TrayStrings.T("BtnCopyFailed"));
        }

        DialogResult Ask(string titleKey, string body)
        {
            return MessageBox.Show(this, body, TrayStrings.T(titleKey), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        }

        void Tell(string titleKey, string body, MessageBoxIcon icon)
        {
            MessageBox.Show(this, body, TrayStrings.T(titleKey), MessageBoxButtons.OK, icon);
        }

        // ==================== FRAME AND LANGUAGE ====================
        // Remembers which text a control shows, so a language change updates every one of them.
        T Say<T>(T control, string key) where T : Control
        {
            translations.Add(delegate { control.Text = TrayStrings.T(key); });
            return control;
        }

        UiButton NewButton(string key, UiButtonKind kind, UiIcon icon, Action onClick)
        {
            UiButton b = Say(new UiButton("", kind, icon), key);
            b.Click += delegate { onClick(); };
            return b;
        }

        UiButton NewCopyButton(string key, UiButtonKind kind, Func<string> text)
        {
            UiButton b = Say(new UiButton("", kind, UiIcon.Copy), key);
            b.Click += delegate { CopyText(text(), b); };
            return b;
        }

        UiScrollPage NewPage(int tab)
        {
            UiScrollPage page = new UiScrollPage(12f);
            page.Padding = UiScale.Pad(20, 16, 20, 16);
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            pages[tab] = page;
            host.Controls.Add(page);
            return page;
        }

        void BuildFrame()
        {
            root = new UiStack(0f);
            root.Dock = DockStyle.Fill;
            root.BackColor = UiColors.Surface;

            UiRow header = root.Add(new UiRow(12f));
            header.Padding = UiScale.Pad(20, 12, 14, 6);
            header.Add(new UiMarkBox(UiMarkStyle.Solid, UiMark.Black, 50f));
            UiRow chip = header.Add(new UiRow(6f));
            chip.Padding = UiScale.Pad(6, 0, 0, 0);
            chipIcon = chip.Add(new UiIconBox(UiIcon.Running, 15f, UiColors.Primary));
            chipText = chip.Add(new UiLabel("", UiFont.Body, UiColors.InkSoft));
            header.Stretch = chip;
            btnLang = header.Add(new UiButton("", UiButtonKind.Quiet, UiIcon.Globe));
            btnLang.Click += delegate { ShowLanguageMenu(); };

            UiRow nav = root.Add(new UiRow(2f));
            nav.Padding = UiScale.Pad(10, 0, 10, 0);
            string[] keys = new string[] { "TabOverview", "TabCommands", "TabCheck", "TabConnect", "TabLogs", "TabAbout" };
            UiIcon[] icons = new UiIcon[] { UiIcon.Home, UiIcon.History, UiIcon.Repair, UiIcon.Link, UiIcon.Document, UiIcon.Help };
            for (int i = 0; i < CompanionTab.Count; i++)
            {
                int tab = i;
                navButtons[i] = nav.Add(NewButton(keys[i], UiButtonKind.Nav, icons[i], delegate { SelectTab(tab); }));
                navButtons[i].AccessibleRole = AccessibleRole.PageTab;
            }
            root.Add(new UiHairline());

            host = root.Add(new Panel());
            host.Margin = Padding.Empty;
            host.BackColor = UiColors.Canvas;
            root.Fill = host;
            BuildOverview(NewPage(CompanionTab.Overview).Body);
            BuildCommands(NewPage(CompanionTab.Commands).Body);
            BuildCheck(NewPage(CompanionTab.Check).Body);
            BuildConnect(NewPage(CompanionTab.Connect).Body);
            BuildLogs(NewPage(CompanionTab.Logs).Body);
            BuildGuide(NewPage(CompanionTab.Guide).Body);
            Controls.Add(root);
        }

        void ShowLanguageMenu()
        {
            if (langPopup != null) langPopup.Dispose();
            langPopup = new ContextMenuStrip();
            foreach (string code in TrayStrings.Languages)
            {
                string lang = code;
                langPopup.Items.Add(new ToolStripMenuItem(TrayStrings.NameOf(lang), null, delegate { ChooseLanguage(lang); }));
            }
            UiMenuRenderer.Style(langPopup);
            for (int i = 0; i < langPopup.Items.Count; i++)
            {
                bool now = TrayStrings.Languages[i] == TrayStrings.CurrentLang;
                langPopup.Items[i].Font = UiFonts.GetFor(now ? UiFont.BodyStrong : UiFont.Body, TrayStrings.Languages[i]);
            }
            langPopup.Show(btnLang, new Point(btnLang.Width, btnLang.Height + UiScale.Px(2)), ToolStripDropDownDirection.BelowLeft);
        }

        void ChooseLanguage(string lang)
        {
            if (callbacks.OnLanguageChanged != null) callbacks.OnLanguageChanged(lang);
            else
            {
                TrayStrings.SetLanguage(lang);
                ApplyLocalization();
            }
        }

        public void ApplyLocalization()
        {
            using (UiLayout.Batch())
            {
                foreach (Action a in translations) a();
                btnLang.Text = TrayStrings.NameOf(TrayStrings.CurrentLang);
                btnLang.FontLanguage = TrayStrings.CurrentLang;
                btnLang.AccessibleName = TrayStrings.T("MenuLanguage") + ": " + btnLang.Text;
                foreach (UiInput input in new UiInput[] { cmdSearch, logSearch }) input.RefreshFont();
                cmdSearch.Placeholder = TrayStrings.T("CmdSearch");
                logSearch.Placeholder = TrayStrings.T("LogsSearch");
                RefreshOverview();
                ShowCommands();
                RefreshFix();
                RefreshPairUiState();
                RefreshLogs();
                UiLayout.Reflow(root);
                foreach (UiScrollPage p in pages) UiLayout.Reflow(p.Body);
            }
            Invalidate(true);
        }

        // ==================== OVERVIEW ====================
        UiField AddField(UiStack parent, string key)
        {
            UiField f = parent.Add(new UiField(112f));
            Say(f.Label, key);
            return f;
        }

        void BuildOverview(UiStack body)
        {
            hero = body.Add(new UiBanner(true));
            btnHero = hero.Row.Add(new UiButton("", UiButtonKind.Primary));
            btnHero.Click += delegate { if (heroAction != null) heroAction(); };

            UiCard recent = body.Add(new UiCard(2f));
            recent.Padding = UiScale.Pad(12, 10, 12, 10);
            UiRow head = recent.Add(new UiRow());
            head.Padding = UiScale.Pad(8, 0, 0, 0);
            head.Stretch = head.Add(Say(new UiLabel("", UiFont.BodyStrong), "RecentTitle"));
            UiButton all = head.Add(NewButton("RecentAll", UiButtonKind.Quiet, UiIcon.None, delegate { SelectTab(CompanionTab.Commands); }));
            all.Small = true;
            UiRow note = recent.Add(new UiRow());
            note.Padding = UiScale.Pad(8, 2, 8, 6);
            recentNote = note.Add(new UiLabel("", UiFont.Small, UiColors.InkSoft));
            note.Stretch = recentNote;
            for (int i = 0; i < RecentCount; i++)
            {
                CommandRow row = recent.Add(new CommandRow());
                row.Click += delegate { if (row.Entry != null) OpenCommand(row.Entry.Id); };
                recentRows[i] = row;
            }

            UiCard details = body.Add(new UiCard(0f));
            details.Padding = UiScale.Pad(20, 8, 12, 8);
            UiColumns columns = details.Add(new UiColumns(28f, 1f, 1f));
            UiStack left = columns.Add(new UiStack(0f));
            UiStack right = columns.Add(new UiStack(0f));
            fieldIp = AddField(left, "FieldIp");
            btnCopyIp = fieldIp.Add(NewCopyButton("BtnCopy", UiButtonKind.Quiet, delegate { return shownIp; }));
            btnCopyIp.Small = true;
            fieldPort = AddField(left, "FieldPort");
            fieldPc = AddField(left, "FieldPc");
            fieldMode = AddField(right, "FieldMode");
            fieldPrivilege = AddField(right, "FieldPrivilege");
            fieldBoot = AddField(right, "FieldBoot");
            fieldFolder = AddField(details, "FieldFolder");
            UiButton open = fieldFolder.Add(NewButton("BtnOpenFolder", UiButtonKind.Quiet, UiIcon.Folder, delegate { OpenPath(Core.InstallRoot); }));
            open.Small = true;

            UiRow actions = body.Add(new UiRow());
            actions.Wrap = true;
            btnRestartJupyter = actions.Add(NewButton("BtnRestartJupyter", UiButtonKind.Secondary, UiIcon.Refresh, RequestRestartJupyter));
            btnRestartTailscale = actions.Add(NewButton("BtnRestartTailscale", UiButtonKind.Secondary, UiIcon.Refresh, RequestRestartTailscale));
            actions.Add(NewButton("BtnOpenAdmin", UiButtonKind.Secondary, UiIcon.External, delegate { if (callbacks.OnOpenAdminConsole != null) callbacks.OnOpenAdminConsole(); }));
        }

        void RequestRestartJupyter() { if (callbacks.OnRestartJupyter != null) callbacks.OnRestartJupyter(); }
        void RequestRestartTailscale() { if (callbacks.OnRestartTailscale != null) callbacks.OnRestartTailscale(); }

        void GoCheck()
        {
            SelectTab(CompanionTab.Check);
            StartCheckAsync();
        }

        string EffectiveState()
        {
            if (!Core.SettingsValid) return "settingserror";
            if (Core.IsSandboxElevationViolation()) return "sandboxelevated";
            return Core.IsUserStopped() ? "stopped" : liveState;
        }

        public void RefreshOverview()
        {
            if (IsDisposed || hero == null) return;
            string state = EffectiveState();
            string pill = "PillStarting", text = "OvStarting", title = null, body = null, actionKey = null;
            UiTone tone = UiTone.None;
            UiIcon icon = UiIcon.Running;
            Action action = null;
            switch (state)
            {
                case "running":
                    pill = "PillConnected"; text = "OvRunning"; icon = UiIcon.CheckCircle;
                    break;
                case "stopped":
                    pill = "PillStopped"; text = "OvStopped"; icon = UiIcon.Skipped;
                    break;
                case "tsdown":
                    pill = "PillTsOffline"; text = "OvTsDown"; tone = UiTone.Warn;
                    // Restarting the service needs administrator rights; the check page can reconnect without them.
                    if (Core.IsElevated) { actionKey = "BtnRestartTailscale"; action = RequestRestartTailscale; }
                    else { actionKey = "BtnGoCheck"; action = GoCheck; }
                    break;
                case "bindfailed":
                    pill = "PillTsOffline"; text = "OvBind"; tone = UiTone.Warn; actionKey = "BtnGoCheck"; action = GoCheck;
                    break;
                case "conflict":
                    pill = "PillAttention"; tone = UiTone.Danger;
                    text = "OvConflict"; title = TrayStrings.F("OvConflictTitle", Core.Port);
                    break;
                case "attention":
                case "crashed":
                    pill = "PillAttention"; tone = UiTone.Danger; actionKey = "BtnGoCheck"; action = GoCheck;
                    text = state == "attention" ? "OvAttention" : "OvCrashed";
                    break;
                case "settingserror":
                    pill = "PillAttention"; tone = UiTone.Danger; text = "OvSettings";
                    body = TrayStrings.F("OvSettingsBody", Core.MaskSecrets(Core.SettingsValid ? Core.BindFailureReason : Core.SettingsError)).TrimEnd();
                    break;
                case "sandboxelevated":
                    pill = "PillAttention"; tone = UiTone.Danger; text = "OvSandbox";
                    break;
            }
            if (tone != UiTone.None) icon = UiDraw.ToneIcon(tone);

            using (UiLayout.Batch())
            {
                chipIcon.Icon = icon;
                chipText.Text = TrayStrings.T(pill);
                hero.Set(tone, icon, title ?? TrayStrings.T(text + "Title"), body ?? TrayStrings.T(text + "Body"));
                heroAction = action;
                if (actionKey != null) btnHero.Text = TrayStrings.T(actionKey);
                UiLayout.SetShown(btnHero, action != null);

                bool canRestart = state != "stopped" && !Core.IsStartupBlocked();
                btnRestartJupyter.Enabled = canRestart;
                btnRestartTailscale.Enabled = canRestart;
                btnCmdRestart.Enabled = canRestart;
                ShowDetails();
            }
            RefreshFixButtons();
        }

        void ShowDetails()
        {
            fieldIp.Value.Text = shownIp.Length == 0 ? TrayStrings.T("ValueNotConnected") : shownIp;
            btnCopyIp.Enabled = shownIp.Length > 0;
            fieldPort.Value.Text = TrayStrings.F(shownListening ? "PortUp" : "PortDown", Core.Port);
            fieldPc.Value.Text = Environment.MachineName;
            fieldMode.Value.Text = TrayStrings.T(Core.Sandbox ? "ModeStandard" : "ModeFull");
            fieldPrivilege.Value.Text = TrayStrings.T(Core.IsElevated ? "PrivAdmin" : "PrivLimited");
            fieldBoot.Value.Text = TrayStrings.T(Core.HasBootTask ? "BootEnabled" : "BootLoginOnly");
            fieldFolder.Value.Text = Core.InstallRoot;
            tips.SetToolTip(fieldFolder.Value, Core.InstallRoot);
            tips.SetToolTip(fieldPc.Value, Environment.MachineName);
        }

        // Asking Tailscale starts a program, so it never runs on the window's own thread.
        void RefreshAddress()
        {
            if (addressBusy || addressFixedForTest || !IsHandleCreated) return;
            addressBusy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string ip = "";
                bool listening = false;
                try
                {
                    ip = Core.GetBindIp() ?? "";
                    listening = Core.PortListening();
                }
                catch { }
                OnUi(delegate
                {
                    addressBusy = false;
                    if (addressFixedForTest) return;
                    shownIp = ip;
                    shownListening = listening;
                    using (UiLayout.Batch()) ShowDetails();
                });
            });
        }

        // ==================== COMMAND HISTORY ====================
        void BuildCommands(UiStack body)
        {
            cmdBanner = body.Add(new UiBanner());
            btnCmdRestart = cmdBanner.Row.Add(NewButton("BtnRestartJupyter", UiButtonKind.Secondary, UiIcon.Refresh, RequestRestartJupyter));

            cmdTools = body.Add(new UiRow(14f));
            cmdSearch = cmdTools.Add(new UiInput());
            cmdSearch.LeadIcon = UiIcon.Search;
            cmdSearch.Box.TextChanged += delegate { ShowCommands(); };
            cmdTools.Stretch = cmdSearch;
            cmdOnlyFailed = cmdTools.Add(Say(new UiCheck("", ""), "CmdOnlyFailed"));
            cmdOnlyFailed.CheckedChanged += delegate { ShowCommands(); };
            btnCmdClear = cmdTools.Add(NewButton("CmdClear", UiButtonKind.Secondary, UiIcon.Delete, ClearCommands));

            cmdColumns = body.Add(new UiColumns(12f, 0.42f, 0.58f));
            UiCard listCard = cmdColumns.Add(new UiCard(0f));
            listCard.Padding = UiScale.Pad(6, 6, 6, 6);
            cmdList = listCard.Add(new UiList(54f, PaintCommand));
            cmdList.SelectedIndexChanged += delegate { if (!cmdFilling) ShowSelectedCommand(); };
            listCard.Fill = cmdList;

            UiCard view = cmdColumns.Add(new UiCard(8f));
            view.Padding = UiScale.Pad(16, 12, 16, 16);
            UiRow head = view.Add(new UiRow(10f));
            cmdViewIcon = head.Add(new UiIconBox(UiIcon.CheckCircle, 18f, UiColors.Primary));
            cmdViewStatus = head.Add(new UiLabel("", UiFont.BodyStrong));
            head.Stretch = cmdViewStatus;
            btnCmdCopy = head.Add(NewCopyButton("BtnCopy", UiButtonKind.Secondary, delegate { return cmdViewCode.Value; }));
            btnCmdCopy.Small = true;
            cmdViewMeta = view.Add(new UiLabel("", UiFont.Small, UiColors.InkSoft));
            cmdViewCut = view.Add(new UiLabel("", UiFont.Small, UiColors.Warn));
            cmdViewCode = view.Add(new UiTextArea(true, 160f));
            view.Fill = cmdViewCode;

            cmdEmpty = body.Add(new UiEmptyState());
            body.Fill = cmdColumns;
            body.FillMinHeight = UiScale.Px(220);

            UiRow foot = body.Add(new UiRow(16f));
            foot.AlignTop = true;
            cmdCount = foot.Add(new UiLabel("", UiFont.SmallStrong, UiColors.InkSoft));
            UiLabel privacy = foot.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkMuted), "CmdPrivacy"));
            foot.Stretch = privacy;
        }

        void PaintCommand(Graphics g, Rectangle r, object item, bool selected)
        {
            CommandEntry e = (CommandEntry)item;
            Font mono = UiFonts.Get(UiFont.Mono), small = UiFonts.Get(UiFont.Small);
            int x = r.X + UiScale.Px(10), w = r.Width - UiScale.Px(20);
            int first = UiTextMetrics.LineHeight(mono), second = UiTextMetrics.LineHeight(small);
            int y = r.Y + (r.Height - first - second - UiScale.Px(2)) / 2;
            UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(CommandText.Line(e), mono, w), mono, x, y, first, UiColors.Ink);
            y += first + UiScale.Px(2);
            float s = UiScale.Px(13);
            UiIcons.Draw(g, CommandText.Icon(e), new RectangleF(x, y + (second - s) / 2f, s, s), UiColors.Primary);
            string meta = CommandText.When(e.Started);
            if (e.Milliseconds >= 1000) meta += "  \u00B7  " + CommandText.Duration(e.Milliseconds);
            x += (int)s + UiScale.Px(7);
            UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(meta, small, r.Right - x - UiScale.Px(10)), small, x, y, second, UiColors.InkMuted);
        }

        bool JupyterShouldRecord { get { return liveState == "running" || liveState == "tsdown"; } }

        static void ReadCommands(bool jupyterRunning, out RecorderState recorder, out List<CommandEntry> entries)
        {
            entries = new List<CommandEntry>();
            recorder = CommandHistory.GetState(Core.CommandLogDir, jupyterRunning);
            if (recorder.Health == RecorderHealth.FolderMissing || recorder.Health == RecorderHealth.NoAccess) return;
            try { entries = CommandHistory.Load(Core.CommandLogDir, recorder); }
            catch (UnauthorizedAccessException) { recorder.Health = RecorderHealth.NoAccess; }
            catch (IOException ex)
            {
                recorder.Health = RecorderHealth.Error;
                recorder.Detail = ex.Message;
            }
        }

        // Reads the files on a worker thread, and only when something was written since the last time.
        void ReloadCommands(bool force)
        {
            if (cmdLoading || cmdFixedForTest || !IsHandleCreated) return;
            cmdLoading = true;
            bool running = JupyterShouldRecord;
            string known = force ? null : cmdSignature;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string signature = CommandHistory.Signature(Core.CommandLogDir) + running;
                RecorderState recorder = null;
                List<CommandEntry> entries = null;
                if (signature != known) ReadCommands(running, out recorder, out entries);
                OnUi(delegate
                {
                    cmdLoading = false;
                    if (entries == null || cmdFixedForTest) return;
                    cmdSignature = signature;
                    SetCommands(recorder, entries);
                });
            });
        }

        void SetCommands(RecorderState recorder, List<CommandEntry> entries)
        {
            cmdRecorder = recorder;
            cmdAll = entries;
            cmdLoaded = true;
            ShowCommands();
        }

        void ShowCommands()
        {
            if (cmdList == null) return;
            string query = (cmdSearch.Box.Text ?? "").Trim();
            List<CommandEntry> shown = new List<CommandEntry>();
            foreach (CommandEntry e in cmdAll)
            {
                if (cmdOnlyFailed.Checked && !e.Failed) continue;
                if (query.Length > 0 && e.Code.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    e.Error.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                shown.Add(e);
            }

            using (UiLayout.Batch())
            {
                ShowRecorderState();
                ShowRecent();
                bool any = shown.Count > 0;
                UiLayout.SetShown(cmdTools, cmdAll.Count > 0);
                UiLayout.SetShown(cmdColumns, any);
                UiLayout.SetShown(cmdEmpty, !any);
                pages[CompanionTab.Commands].Body.Fill = any ? (Control)cmdColumns : cmdEmpty;
                cmdEmpty.Title.Text = TrayStrings.T(cmdAll.Count > 0 ? "CmdNoMatch" : "CmdEmptyTitle");
                cmdEmpty.Body.Text = cmdAll.Count > 0 ? "" : TrayStrings.T("CmdEmptyBody");
                cmdCount.Text = TrayStrings.F("CmdCount", shown.Count);
                FillCommandList(shown);
                ShowSelectedCommand();
                UiLayout.Reflow(cmdColumns);
            }
        }

        // Keeps the selected command and the scroll position while new commands arrive at the top.
        void FillCommandList(List<CommandEntry> shown)
        {
            CommandEntry selected = cmdList.SelectedItem as CommandEntry;
            CommandEntry top = cmdList.TopIndex > 0 && cmdList.TopIndex < cmdList.Items.Count ? (CommandEntry)cmdList.Items[cmdList.TopIndex] : null;
            int select = -1, scroll = 0;
            for (int i = 0; i < shown.Count; i++)
            {
                if (selected != null && shown[i].Id == selected.Id) select = i;
                if (top != null && shown[i].Id == top.Id) scroll = i;
            }
            cmdFilling = true;
            cmdList.BeginUpdate();
            try
            {
                cmdList.Items.Clear();
                cmdList.Items.AddRange(shown.ToArray());
                if (shown.Count > 0)
                {
                    cmdList.SelectedIndex = Math.Max(0, select);
                    cmdList.TopIndex = scroll;
                }
            }
            finally
            {
                cmdList.EndUpdate();
                cmdFilling = false;
            }
        }

        void ShowSelectedCommand()
        {
            CommandEntry e = cmdList.SelectedItem as CommandEntry;
            if (e == null) { cmdShownId = ""; return; }
            string separator = "   \u00B7   ";
            StringBuilder meta = new StringBuilder(e.Started.ToString("yyyy-MM-dd HH:mm:ss"));
            if (e.Milliseconds >= 0) meta.Append(separator).Append(e.Milliseconds < 1000 ? TrayStrings.T("CmdTookShort") : TrayStrings.F("CmdTook", CommandText.Duration(e.Milliseconds)));
            if (e.Client.Length > 0) meta.Append(separator).Append(TrayStrings.T("CmdFrom")).Append(' ').Append(e.Client);
            using (UiLayout.Batch())
            {
                cmdViewIcon.Icon = CommandText.Icon(e);
                cmdViewStatus.Text = CommandText.Status(e);
                cmdViewMeta.Text = meta.ToString();
                cmdViewCut.Text = e.TruncatedFrom > 0 ? TrayStrings.F("CmdTruncated", e.Code.Length, e.TruncatedFrom) : "";
                UiLayout.SetShown(cmdViewCut, e.TruncatedFrom > 0);
                UiLayout.Reflow(cmdColumns);
            }
            if (cmdShownId == e.Id) return;
            cmdShownId = e.Id;
            string code = e.Code + (e.Expressions.Length > 0 ? "\n\nuser_expressions: " + e.Expressions : "");
            cmdViewCode.Value = code;
        }

        void ShowRecorderState()
        {
            bool off = cmdLoaded && cmdRecorder.Health != RecorderHealth.Recording && EffectiveState() != "stopped";
            if (off)
            {
                string body = TrayStrings.F("CmdOff_" + cmdRecorder.Health, Core.MaskSecrets(cmdRecorder.Detail));
                cmdBanner.Set(UiTone.Warn, TrayStrings.T("CmdOffTitle"), body.TrimEnd());
                UiLayout.SetShown(btnCmdRestart, cmdRecorder.Health == RecorderHealth.NotStarted || cmdRecorder.Health == RecorderHealth.Error);
            }
            UiLayout.SetShown(cmdBanner, off);
        }

        void ShowRecent()
        {
            bool off = cmdLoaded && cmdRecorder.Health != RecorderHealth.Recording && EffectiveState() != "stopped";
            for (int i = 0; i < RecentCount; i++)
            {
                CommandEntry e = i < cmdAll.Count ? cmdAll[i] : null;
                recentRows[i].Entry = e;
                UiLayout.SetShown(recentRows[i], e != null);
            }
            recentNote.Ink = off ? UiColors.Warn : UiColors.InkSoft;
            recentNote.Text = TrayStrings.T(off ? "RecentOff" : "RecentEmpty");
            UiLayout.SetShown(recentNote.Parent, off || cmdAll.Count == 0);
        }

        void OpenCommand(string id)
        {
            using (UiLayout.Batch())
            {
                cmdSearch.Box.Text = "";
                cmdOnlyFailed.Checked = false;
                SelectTab(CompanionTab.Commands);
            }
            for (int i = 0; i < cmdList.Items.Count; i++)
                if (((CommandEntry)cmdList.Items[i]).Id == id) { cmdList.SelectedIndex = i; break; }
            cmdList.Focus();
        }

        void ClearCommands()
        {
            if (Ask("CmdClearTitle", TrayStrings.T("CmdClearBody")) != DialogResult.Yes) return;
            btnCmdClear.Enabled = false;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string problem = null;
                try
                {
                    CommandHistory.Clear(Core.CommandLogDir);
                    Core.Log("tray.log", "User cleared the command history");
                }
                catch (Exception ex) { problem = ex.Message; }
                OnUi(delegate
                {
                    btnCmdClear.Enabled = true;
                    if (problem != null) Tell("CmdClearTitle", TrayStrings.F("CmdClearFailed", problem), MessageBoxIcon.Warning);
                    ReloadCommands(true);
                });
            });
        }

        // ==================== CHECK & REPAIR ====================
        void BuildCheck(UiStack body)
        {
            fixBanner = body.Add(new UiBanner(true));
            btnFixRun = fixBanner.Row.Add(NewButton("FixBtnRun", UiButtonKind.Primary, UiIcon.None, StartCheckAsync));
            btnFixRepair = fixBanner.Row.Add(NewButton("FixBtnRepair", UiButtonKind.Primary, UiIcon.Repair, RunRepairPass));
            fixBar = fixBanner.Add(new UiProgressBar(), 14f);
            UiLayout.SetShown(fixBar, false);

            fixCard = body.Add(new UiCard(0f));
            fixCard.Padding = UiScale.Pad(20, 6, 20, 6);
            string[][] names = new string[][]
            {
                new string[] { "Tailscale", "SegTailscale" }, new string[] { "Jupyter", "SegJupyter" },
                new string[] { "Tray", "SegTray" }, new string[] { "Kernels", "SegKernels" },
                new string[] { "agy CLI", "SegAgy" }, new string[] { "Hidden-window audit", "SegHidden" }
            };
            foreach (string[] n in names)
            {
                Segment s = new Segment { RawName = n[0], TitleKey = n[1] };
                s.Row = new UiRow(14f);
                s.Row.Padding = UiScale.Pad(0, 7, 0, 7);
                s.Mark = s.Row.Add(new UiIconBox(UiIcon.Pending, 20f, UiColors.Primary));
                UiColumns texts = s.Row.Add(new UiColumns(12f, 0.34f, 0.66f));
                texts.EqualHeight = false;
                s.Title = Say(texts.Add(new UiLabel("", UiFont.BodyStrong)), s.TitleKey);
                s.Text = texts.Add(new UiLabel("", UiFont.Body, UiColors.InkSoft));
                s.Row.Stretch = texts;
                s.Row.AlignTop = true;
                segments.Add(s);
            }

            UiRow actions = body.Add(new UiRow());
            actions.Wrap = true;
            btnFixClean = actions.Add(NewButton("FixBtnCleanKernels", UiButtonKind.Secondary, UiIcon.None, RunKernelCleanup));
            btnFixCopy = actions.Add(NewCopyButton("FixBtnCopyReport", UiButtonKind.Secondary, BuildDiagnosticReport));
            btnFixDetail = actions.Add(new UiButton("", UiButtonKind.Quiet));
            btnFixDetail.Click += delegate { ShowFixDetail(!fixDetailShown); };

            fixOutput = body.Add(new UiTextArea(false, 200f));
            ShowFixDetail(false);
        }

        void ShowFixDetail(bool show)
        {
            fixDetailShown = show;
            btnFixDetail.Text = TrayStrings.T(show ? "FixBtnHideDetail" : "FixBtnShowDetail");
            UiLayout.SetShown(fixOutput, show);
        }

        static bool Has(string text, params string[] parts)
        {
            foreach (string p in parts)
                if (text.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // True when "Repair" can do something about it: reconnect Tailscale or restart Jupyter.
        static bool Repairable(Segment s)
        {
            if (s.State != "FAIL") return false;
            return s.RawName == "Tailscale" || (s.RawName == "Jupyter" && !JupyterNeedsSetup(s.Detail));
        }

        static bool JupyterNeedsSetup(string detail)
        {
            bool silent = Has(detail, "no Jupyter listening", "cannot reach", "answered HTTP", "/login check failed", "not listening", "no listening TCP");
            return !silent || Has(detail, "isolated", "sandbox", "rejected the password", "unsafe", "IPv6", "non-Tailscale");
        }

        static bool NeedsSetup(Segment s)
        {
            return s.State == "FAIL" && (s.RawName == "Tray" || (s.RawName == "Jupyter" && JupyterNeedsSetup(s.Detail)));
        }

        // Turns the checker's technical English result into one plain sentence.
        static string Explain(Segment s)
        {
            string d = s.Detail ?? "";
            if (s.State == "WAIT") return TrayStrings.T("SegWait");
            if (s.State == "PENDING") return TrayStrings.T("SegPending");
            if (s.State == "SKIP") return TrayStrings.T(s.RawName == "agy CLI" && !Has(d, "fallback") ? "SegSkip_Agy" : "SegSkip_Other");
            Match number = Regex.Match(d, @"\d+");
            if (s.State == "PASS")
            {
                if (s.RawName == "Tailscale") return TrayStrings.T("SegOk_Tailscale");
                if (s.RawName == "Jupyter") return TrayStrings.T(Has(d, "removed by user") ? "SegOk_JupyterNoFile" : "SegOk_Jupyter");
                if (s.RawName == "Tray") return TrayStrings.T("SegOk_Tray");
                if (s.RawName == "Kernels") return TrayStrings.F("SegOk_Kernels", number.Success ? number.Value : "0");
                return TrayStrings.T(s.RawName == "agy CLI" ? "SegOk_Agy" : "SegOk_Hidden");
            }
            if (s.RawName == "Tailscale") return TrayStrings.T("SegBad_Tailscale");
            if (s.RawName == "Jupyter") return TrayStrings.T(JupyterNeedsSetup(d) ? "SegBad_JupyterConfig" : "SegBad_Jupyter");
            if (s.RawName == "Kernels")
                return Has(d, "kernels on server") && number.Success ? TrayStrings.F("SegBad_Kernels", number.Value) : TrayStrings.T("SegBad_KernelsUnknown");
            if (s.RawName == "agy CLI") return TrayStrings.T("SegBad_Agy");
            if (s.RawName != "Tray") return TrayStrings.T("SegBad_Hidden");

            List<string> reasons = new List<string>();
            if (Has(d, "venv", "kernelspec")) reasons.Add("python");
            if (Has(d, "scheduled task", "task settings", "Missing task")) reasons.Add("tasks");
            if (Has(d, "firewall")) reasons.Add("firewall");
            if (Has(d, " ACL", "password_file")) reasons.Add("acl");
            if (Has(d, "sandbox mode violation", "privilege level")) reasons.Add("privilege");
            if (Has(d, "settings.json", "settings SchemaVersion", "settings Mode", "settings Port", "SandboxDir does not exist")) reasons.Add("settings");
            if (Has(d, "heartbeat", "process not running", "MuseBridgeTray.exe missing")) reasons.Add("heartbeat");
            if (reasons.Count == 0) reasons.Add("other");
            for (int i = 0; i < reasons.Count; i++) reasons[i] = TrayStrings.T("SegBad_Tray_" + reasons[i]);
            return string.Join("\n", reasons.ToArray());
        }

        void RefreshFix()
        {
            if (fixCard == null) return;
            using (UiLayout.Batch())
            {
                int failed = 0;
                bool canRepair = false, needsSetup = false;
                foreach (Segment s in segments)
                {
                    if (s.State == "FAIL") failed++;
                    canRepair |= Repairable(s);
                    needsSetup |= NeedsSetup(s);
                    s.Mark.Icon = s.State == "PASS" ? UiIcon.CheckCircle : s.State == "FAIL" ? UiIcon.ErrorCircle
                        : s.State == "SKIP" ? UiIcon.Skipped : UiIcon.Pending;
                    s.Text.Text = Explain(s);
                    s.Text.Ink = s.State == "FAIL" ? UiColors.Danger : UiColors.InkSoft;
                }
                ArrangeSegments();

                bool stopped = Core.IsUserStopped();
                if (fixBusy)
                    fixBanner.Set(UiTone.None, UiIcon.Running, TrayStrings.T(fixRepairing ? "FixRepairingTitle" : "FixRunningTitle"), TrayStrings.T("FixRunningBody"));
                else if (fixElsewhere)
                    fixBanner.Set(UiTone.Warn, TrayStrings.T("FixAlreadyRunning"), "");
                else if (!fixEverRan)
                    fixBanner.Set(UiTone.None, UiIcon.InfoCircle, TrayStrings.T("FixNotRunTitle"), TrayStrings.T("FixNotRunBody"));
                else if (stopped)
                    fixBanner.Set(UiTone.Warn, TrayStrings.T("FixStoppedTitle"), TrayStrings.T("FixStoppedBody"));
                else if (failed == 0)
                    fixBanner.Set(UiTone.None, UiIcon.CheckCircle, TrayStrings.T("FixAllPassTitle"), TrayStrings.F("FixCheckedAt", fixFinished.ToString("HH:mm:ss")));
                else
                {
                    string body = canRepair ? TrayStrings.T("FixHasFailBody") : (needsSetup ? TrayStrings.T("FixNeedsSetupBody") : "");
                    if (fixUsedFallback) body = TrayStrings.T("FixNativeFallback") + (body.Length > 0 ? "\n" + body : "");
                    fixBanner.Set(UiTone.Danger, failed == 1 ? TrayStrings.T("FixHasFailOne") : TrayStrings.F("FixHasFailMany", failed), body);
                }
                UiLayout.SetShown(fixBar, fixBusy);
                bool offerRepair = canRepair && !fixBusy && !stopped && !Core.IsStartupBlocked();
                UiLayout.SetShown(btnFixRepair, offerRepair);
                btnFixRun.Kind = fixEverRan ? UiButtonKind.Secondary : UiButtonKind.Primary;
                btnFixRun.Text = TrayStrings.T(fixEverRan ? "FixBtnRerun" : "FixBtnRun");
                btnFixDetail.Text = TrayStrings.T(fixDetailShown ? "FixBtnHideDetail" : "FixBtnShowDetail");
                RefreshFixButtons();
                UiLayout.Reflow(fixCard);
            }
        }

        // Problems first, then everything else in the usual order.
        void ArrangeSegments()
        {
            List<Segment> order = new List<Segment>();
            foreach (Segment s in segments) if (s.State == "FAIL") order.Add(s);
            foreach (Segment s in segments) if (s.State != "FAIL") order.Add(s);
            IList<Control> now = fixCard.Ordered;
            bool same = now.Count == order.Count * 2 - 1;
            for (int i = 0; same && i < order.Count; i++) same = now[i * 2] == order[i].Row;
            if (same) return;
            List<Control> old = new List<Control>();
            foreach (Control c in fixCard.Controls) if (c is UiHairline) old.Add(c);
            fixCard.Controls.Clear();
            foreach (Control c in old) c.Dispose();
            for (int i = 0; i < order.Count; i++)
            {
                if (i > 0) fixCard.Add(new UiHairline());
                fixCard.Add(order[i].Row);
            }
        }

        void RefreshFixButtons()
        {
            if (btnFixRun == null) return;
            btnFixRun.Enabled = !fixBusy;
            btnFixClean.Enabled = !fixBusy && !Core.IsUserStopped() && !Core.IsStartupBlocked();
        }

        void AppendFixOutput(string line)
        {
            string masked = Core.MaskSecrets(line ?? "");
            lock (fixRawOutput) fixRawOutput.AppendLine(masked);
            OnUi(ShowFixOutput);
        }

        void ClearFixOutput()
        {
            lock (fixRawOutput) fixRawOutput.Length = 0;
            OnUi(ShowFixOutput);
        }

        void ShowFixOutput()
        {
            string all;
            lock (fixRawOutput) all = fixRawOutput.ToString();
            fixOutput.Value = all.TrimEnd();
        }

        void SetSegment(string rawName, string state, string detail)
        {
            foreach (Segment s in segments)
            {
                if (!string.Equals(s.RawName, rawName, StringComparison.OrdinalIgnoreCase)) continue;
                s.State = state;
                s.Detail = detail ?? "";
                return;
            }
        }

        // Runs one job in the background while holding the mutex that keeps Setup, checks, and repairs apart.
        // A Windows mutex belongs to the thread that took it, so the same thread takes and releases it.
        void RunFixJob(bool repairing, Action job, Action done)
        {
            if (fixBusy) return;
            fixBusy = true;
            fixBar.Track(0, repairing ? 2 : 6, 4);
            fixRepairing = repairing;
            fixElsewhere = false;
            RefreshFix();
            Thread t = new Thread((ThreadStart)delegate
            {
                Mutex mutex = null;
                try
                {
                    if (!Core.IsInstallerOrFixActive() && callbacks.AcquireFixMutex != null) mutex = callbacks.AcquireFixMutex();
                    if (mutex != null) job();
                }
                catch (Exception ex)
                {
                    AppendFixOutput("[FAIL] " + ex.Message);
                    Core.Log("fix.log", "Companion job failed: " + ex.Message);
                }
                bool ran = mutex != null;
                if (ran)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                    mutex.Dispose();
                }
                OnUi(delegate
                {
                    fixBusy = false;
                    fixBar.StopTracking();
                    fixElsewhere = !ran;
                    if (!ran) foreach (Segment s in segments) if (s.State == "WAIT") s.State = "PENDING";
                    RefreshFix();
                    if (ran && done != null) done();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        public void StartCheckAsync()
        {
            if (fixBusy) return;
            ClearFixOutput();
            foreach (Segment s in segments) { s.State = "WAIT"; s.Detail = ""; }
            RunFixJob(false, delegate
            {
                string py = Core.ResolveAnyPython();
                string script = Path.Combine(Core.InstallRoot, @"scripts\check-all.py");
                bool parsed = false;
                if (!string.IsNullOrEmpty(py) && File.Exists(script))
                {
                    Core.Log("fix.log", "Running check-all.py --json via " + py);
                    string output, errors;
                    int rc = Core.RunCaptureStreamsWithExitCode(py, "\"" + script + "\" --json --install-root \"" + Core.InstallRoot + "\"", 60000, out output, out errors, ShowFixProgress);
                    Core.Log("fix.log", "check-all.py --json exit=" + rc);
                    parsed = TryApplyCheckJson(output);
                    if (!parsed) AppendFixOutput("[WARN] check-all.py did not return valid JSON (exit " + rc + "): " + output + "\n" + errors);
                }
                if (!parsed) RunNativeFallbackCheck();
                fixUsedFallback = !parsed;
            }, delegate
            {
                fixEverRan = true;
                fixFinished = DateTime.Now;
                foreach (Segment s in segments) if (s.State == "WAIT") s.State = "SKIP";
                RefreshFix();
            });
        }

        bool TryApplyCheckJson(string raw)
        {
            int start = (raw ?? "").IndexOf('{');
            if (start < 0) return false;
            Dictionary<string, object> doc;
            try { doc = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw.Substring(start)); }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            object list;
            ArrayList rows = doc != null && doc.TryGetValue("segments", out list) ? list as ArrayList : null;
            if (rows == null || rows.Count == 0) return false;
            foreach (object item in rows)
            {
                Dictionary<string, object> row = item as Dictionary<string, object>;
                if (row == null) continue;
                string name = Convert.ToString(row.ContainsKey("name") ? row["name"] : "");
                string state = Convert.ToString(row.ContainsKey("state") ? row["state"] : "SKIP").ToUpperInvariant();
                string detail = Convert.ToString(row.ContainsKey("detail") ? row["detail"] : "");
                SetSegment(name, state, detail);
                AppendFixOutput("[" + state + "] " + name + ": " + detail);
            }
            object history;
            Dictionary<string, object> h = doc.TryGetValue("command_history", out history) ? history as Dictionary<string, object> : null;
            if (h != null && h.ContainsKey("state") && h.ContainsKey("detail")) AppendFixOutput(("[INFO] Command history: " + h["state"] + " " + h["detail"]).TrimEnd());
            return true;
        }

        // Used when Python itself is broken, so check-all.py cannot run.
        void RunNativeFallbackCheck()
        {
            AppendFixOutput("[WARN] Python environment unavailable; running the built-in basic check. Run MuseUnleashed-Setup.exe and choose Update or Repair.");
            bool online = File.Exists(Core.TailscaleExe) && Core.CheckTailscale();
            NoteFallback("Tailscale", online, online ? "online" : "Tailscale offline or missing");
            bool listening = Core.PortListening();
            NoteFallback("Jupyter", listening, "port " + Core.Port + (listening ? " listening" : " not listening"));

            List<string> problems = new List<string>();
            problems.Add("venv unavailable");
            if (!Core.SettingsValid) problems.Add(Core.SettingsError);
            foreach (string task in Core.RequiredScheduledTasks)
            {
                string ignored;
                if (task == "MuseBridge-Boot" && !Core.HasBootTask) continue;
                if (Core.RunCaptureWithExitCode(WinTools.InSystem("schtasks.exe"), "/query /tn \"" + task + "\"", 10000, out ignored) != 0) problems.Add("Missing task: " + task);
            }
            NoteFallback("Tray", false, string.Join("; ", problems.ToArray()));
            foreach (string name in new string[] { "Kernels", "agy CLI", "Hidden-window audit" })
            {
                SetSegment(name, "SKIP", "skipped during fallback check");
                AppendFixOutput("[SKIP] " + name + ": skipped during fallback check");
            }
            Core.Log("fix.log", "Completed native fallback check (Python/venv unavailable)");
        }

        void NoteFallback(string name, bool ok, string detail)
        {
            SetSegment(name, ok ? "PASS" : "FAIL", detail);
            AppendFixOutput((ok ? "[PASS] " : "[FAIL] ") + name + ": " + detail);
        }

        void ShowFixProgress(int finished, int total)
        {
            OnUi(delegate { if (fixBusy) fixBar.Track(finished, total, 4); });
        }

        void RunRepairPass()
        {
            if (fixBusy || Core.IsUserStopped() || Core.IsStartupBlocked()) return;
            RunFixJob(true, delegate
            {
                string pausePath = Path.Combine(Core.BaseDir, "watchdog_pause_until.txt");
                try
                {
                    AppendFixOutput("");
                    AppendFixOutput("--- Repair ---");
                    File.WriteAllText(pausePath, DateTime.UtcNow.AddMinutes(5).ToString("o"));
                    Core.Log("fix.log", "Starting Companion Repair pass (Mode=" + Core.Mode + ", Elevated=" + Core.IsElevated + ")");
                    ShowFixProgress(0, 2);
                    if (Core.IsElevated) TemporaryFirewallRule.Remove();
                    if (!Core.CheckTailscale())
                    {
                        AppendFixOutput("[INFO] Tailscale not online; reconnecting...");
                        bool ok = Core.EnsureTailscale("fix.log");
                        AppendFixOutput(ok ? "[PASS] Tailscale reconnected." : "[FAIL] Tailscale still offline (check that it is signed in).");
                    }
                    ShowFixProgress(1, 2);
                    if (!Core.JupyterHealthy())
                    {
                        AppendFixOutput("[INFO] Jupyter unhealthy or stopped; restarting...");
                        Core.ClearFailureBudget();
                        if (callbacks.OnRestartJupyterImmediate != null) callbacks.OnRestartJupyterImmediate();
                        for (int i = 0; i < 10; i++)
                        {
                            Thread.Sleep(2000);
                            if (Core.JupyterHealthy()) break;
                        }
                    }
                }
                finally { try { File.Delete(pausePath); } catch { } }
            }, StartCheckAsync);
        }

        void RunKernelCleanup()
        {
            if (fixBusy || Core.IsUserStopped() || Core.IsStartupBlocked()) return;
            string script = Path.Combine(Core.InstallRoot, @"jupyter\cleanup-kernels.py");
            string config = Path.Combine(Core.InstallRoot, @"jupyter\config.json");
            int total = 0, working = 0, idle = 0;
            string py = null;
            bool counted = false;
            RunFixJob(false, delegate
            {
                py = Core.ResolveAnyPython();
                if (string.IsNullOrEmpty(py) || !File.Exists(script) || !File.Exists(config)) return;
                string output, errors;
                int rc = Core.RunCaptureStreamsWithExitCode(py, "\"" + script + "\" --dry-run --json --keep 5 --config \"" + config + "\"", 20000, out output, out errors);
                if (rc != 0) throw new InvalidOperationException("Kernel preview failed: " + (string.IsNullOrWhiteSpace(errors) ? output : errors));
                Dictionary<string, object> info = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(output);
                total = Convert.ToInt32(info["total"]);
                working = Convert.ToInt32(info["protected_busy"]);
                idle = Convert.ToInt32(info["would_delete"]);
                counted = true;
            }, delegate
            {
                if (!counted) Tell("FixKernelTitle", TrayStrings.T("SegBad_KernelsUnknown") + "\n\n" + TrayStrings.T("FixSetupHint"), MessageBoxIcon.Warning);
                else if (idle <= 0) Tell("FixKernelTitle", TrayStrings.F("FixKernelNone", total, working), MessageBoxIcon.Information);
                else if (Ask("FixKernelTitle", TrayStrings.F("FixKernelConfirm", idle, working)) == DialogResult.Yes)
                {
                    RunFixJob(false, delegate
                    {
                        string output, errors;
                        int rc = Core.RunCaptureStreamsWithExitCode(py, "\"" + script + "\" --i-confirm-long-tasks-are-wmi --json --keep 5 --config \"" + config + "\"", 30000, out output, out errors);
                        Core.Log("fix.log", "Manual kernel cleanup rc=" + rc + " count=" + idle);
                        if (rc != 0) throw new InvalidOperationException("Kernel cleanup failed: " + (string.IsNullOrWhiteSpace(errors) ? output : errors));
                        AppendFixOutput("[PASS] Closed " + idle + " idle kernel(s).");
                    }, StartCheckAsync);
                }
            });
        }

        public string BuildDiagnosticReport()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("MuseUnleashed Companion Diagnostic Report (secret-free)");
            sb.AppendLine("Commit: " + Core.BuildCommit);
            sb.AppendLine("Mode: " + Core.Mode + " (Elevated=" + Core.IsElevated + ")");
            sb.AppendLine("Port: " + Core.Port + " (Listening=" + Core.PortListening() + ")");
            sb.AppendLine("State: " + EffectiveState());
            sb.AppendLine("Command history: " + (cmdLoaded ? cmdRecorder.Health.ToString() : "not loaded"));
            sb.AppendLine("Windows: " + Environment.OSVersion.Version + ", display " + Math.Round(UiScale.Factor * 100) + "%, language " + TrayStrings.CurrentLang);
            sb.AppendLine("InstallRoot: " + Core.InstallRoot);
            sb.AppendLine();
            sb.AppendLine("Health Segments:");
            foreach (Segment s in segments) sb.AppendLine("  [" + s.State + "] " + s.RawName + ": " + s.Detail);
            sb.AppendLine();
            sb.AppendLine("Diagnostic Output:");
            lock (fixRawOutput) sb.Append(fixRawOutput.ToString());
            return Core.MaskSecrets(sb.ToString());
        }

        // ==================== CONNECT MUSE ====================
        void BuildConnect(UiStack body)
        {
            pairing = body.Add(new UiPairing());
            for (int i = 0; i < 3; i++) Say(pairing.Steps.Lines[i], "PairStep" + (i + 1));
            Say(pairing.Approve, "PairBtnApprove").Click += delegate { ApprovePairing(); };
            Say(pairing.Reject, "PairBtnReject").Click += delegate { RejectPairing(); };
            Say(pairing.CopyMessage, "PairBtnCopyTrigger").Click += delegate { CopyText(pairing.Message.Label.Text, pairing.CopyMessage); };
            Say(pairing.NewCode, "PairBtnRefresh").Click += delegate { StartPairing(); };
            pairing.Start.Click += delegate { TogglePairing(); };

            UiCard fallback = body.Add(new UiCard(0f));
            fallback.Padding = UiScale.Pad(20, 12, 16, 12);
            UiRow row = fallback.Add(new UiRow(16f));
            UiStack about = row.Add(new UiStack(2f));
            about.Add(Say(new UiLabel("", UiFont.BodyStrong), "PairFallbackTitle"));
            about.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkSoft), "PairFallbackBody"));
            row.Stretch = about;
            row.Add(NewButton("PairBtnOpenPwFolder", UiButtonKind.Secondary, UiIcon.Folder, delegate { OpenPath(Core.BaseDir); }));

            pairPersist = body.Add(new UiCard(10f));
            pairPersist.Padding = UiScale.Pad(20, 12, 16, 16);
            row = pairPersist.Add(new UiRow(16f));
            about = row.Add(new UiStack(2f));
            about.Add(Say(new UiLabel("", UiFont.BodyStrong), "PairPersistTitle"));
            about.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkSoft), "PairPersistBody"));
            row.Stretch = about;
            row.Add(NewCopyButton("PairBtnCopyPersist", UiButtonKind.Secondary, delegate { return PersistentMuseInstructions; }));
            pairPersist.Add(new UiQuote()).Label.Text = PersistentMuseInstructions;
        }

        void TogglePairing()
        {
            if (UiPairing.IsOpen(pairState))
            {
                StopPairing(false);
                SetPairState("idle");
            }
            else StartPairing();
        }

        void SetPairState(string state)
        {
            pairState = state;
            RefreshPairUiState();
        }

        void FailPairing(string key, string arg)
        {
            pairErrorKey = key;
            pairErrorArg = arg;
            SetPairState("error");
        }

        // Starting and stopping change a temporary firewall rule, which takes a moment, so both run in the
        // background. The lock keeps an old session's cleanup from removing the new session's rule.
        void StartPairing()
        {
            PairingServer[] old = DetachServers();
            int run = pairRun;
            SetPairState("starting");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string password = "", problem = null, detail = "";
                PairingServer server = null;
                lock (pairGate)
                {
                    CloseServers(old);
                    if (run != Thread.VolatileRead(ref pairRun)) return;
                    try { password = File.ReadAllText(Path.Combine(Core.BaseDir, "jupyter-password.txt"), Encoding.UTF8).Trim('\uFEFF', ' ', '\r', '\n', '\t'); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    string ip = Core.GetBindIp();
                    if (password.Length == 0) problem = "PairNoPassword";
                    else if (string.IsNullOrEmpty(ip)) problem = "PairNoIp";
                    else
                    {
                        try
                        {
                            server = new PairingServer(OfferTo(ip, password), 8887, 600, Core.IsElevated);
                            ListenTo(server);
                            server.Start();
                            startedPairing = server;
                        }
                        catch (Exception ex)
                        {
                            CloseServers(server);
                            server = null;
                            problem = "PairStartError";
                            detail = Core.MaskSecrets(ex.Message);
                        }
                    }
                }
                OnUi(delegate
                {
                    if (run != pairRun) ThreadPool.QueueUserWorkItem(delegate { CloseServers(server); });
                    else if (problem != null) FailPairing(problem, detail);
                    else Adopt(server);
                });
            });
        }

        static PairingOffer OfferTo(string ip, string password)
        {
            return new PairingOffer
            {
                Host = ip, JupyterPort = Core.Port, Mode = Core.Mode, DeviceName = Environment.MachineName,
                BuildCommit = Core.BuildCommit, RepoUrl = Core.RepoUrl, Password = password
            };
        }

        void Adopt(PairingServer server)
        {
            pairingServer = server;
            pairExpires = server.ExpiresUtc.ToLocalTime();
            pairing.Message.Label.Text = server.TriggerSentence;
            SetPairState("waiting");
        }

        void ListenTo(PairingServer server)
        {
            server.IncomingRequest += delegate(string code, string peer)
            {
                OnUi(delegate
                {
                    if (pairingServer != server) return;
                    pairCode = code;
                    pairPeer = peer;
                    SetPairState("incoming");
                });
            };
            server.CompletedOnce += delegate { OnUi(delegate { EndPairing(server, "done"); }); };
            server.Expired += delegate { OnUi(delegate { EndPairing(server, "expired"); }); };
            server.Logged += delegate(string message) { Core.Log("tray.log", message); };
        }

        void EndPairing(PairingServer server, string state)
        {
            if (pairingServer != server) return;
            pairingServer = null;
            SetPairState(state);
        }

        void ApprovePairing()
        {
            if (pairingServer != null && pairingServer.Approve()) SetPairState("approved");
        }

        void RejectPairing()
        {
            // The server stays up a few more seconds so Muse hears the refusal, then closes itself.
            closingPairing = pairingServer;
            pairingServer = null;
            if (closingPairing != null) closingPairing.Reject();
            SetPairState("rejected");
        }

        static void CloseServers(params PairingServer[] servers)
        {
            lock (pairGate)
                foreach (PairingServer s in servers) if (s != null) s.Dispose();
        }

        PairingServer[] DetachServers()
        {
            Interlocked.Increment(ref pairRun);
            PairingServer[] old = new PairingServer[] { pairingServer, closingPairing };
            pairingServer = null;
            closingPairing = null;
            return old;
        }

        // wait is for closing the app: nothing may stay open, not even a session that was just starting.
        void StopPairing(bool wait)
        {
            PairingServer[] old = DetachServers();
            if (!wait) { ThreadPool.QueueUserWorkItem(delegate { CloseServers(old); }); return; }
            lock (pairGate)
            {
                CloseServers(old);
                CloseServers(startedPairing);
                startedPairing = null;
            }
        }

        void RefreshPairUiState()
        {
            if (pairing == null || IsDisposed) return;
            string s = pairState;
            bool open = UiPairing.IsOpen(s);
            string name = char.ToUpperInvariant(s[0]) + s.Substring(1);
            using (UiLayout.Batch())
            {
                pairing.Title.Text = TrayStrings.T(s == "starting" ? "StateStarting" : "Pair" + name + "Title");
                if (s == "starting") pairing.Body.Text = "";
                else if (s == "incoming") pairing.Body.Text = TrayStrings.T("PairStep3");
                else if (s == "error") pairing.Body.Text = TrayStrings.F(pairErrorKey, pairErrorArg);
                else pairing.Body.Text = TrayStrings.F("Pair" + name + "Body", pairExpires.ToString("HH:mm"));
                pairing.Code.Text = pairCode;
                pairing.Origin.Text = TrayStrings.F("PairIncomingMeta", pairPeer, Environment.MachineName, TrayStrings.T(Core.Sandbox ? "ModeStandard" : "ModeFull"));
                pairing.Hint.Text = Core.IsElevated ? "" : TrayStrings.T("PairFirewallHint");
                pairing.SetState(s);
                UiPairing.Offer(pairing.Start, s != "incoming");
                pairing.Start.Text = TrayStrings.T(open ? "PairBtnStop" : s == "done" ? "PairBtnAgain" : "PairBtnStart");
                pairing.Start.Kind = open ? UiButtonKind.Quiet : s == "done" ? UiButtonKind.Secondary : UiButtonKind.Primary;
                UiLayout.SetShown(pairPersist, !open); // Not in the middle of pairing: one thing at a time.
                UiLayout.Reflow(pairing);
            }
        }

        // ==================== LOGS ====================
        void BuildLogs(UiStack body)
        {
            UiRow tools = body.Add(new UiRow());
            logSearch = tools.Add(new UiInput());
            logSearch.LeadIcon = UiIcon.Search;
            logSearch.Box.TextChanged += delegate { ShowLog(); };
            tools.Stretch = logSearch;
            tools.Add(NewButton("LogsRefresh", UiButtonKind.Secondary, UiIcon.Refresh, RefreshLogs));
            tools.Add(NewCopyButton("LogsCopy", UiButtonKind.Secondary, delegate { return logView.Value; }));
            tools.Add(NewButton("BtnOpenFolder", UiButtonKind.Secondary, UiIcon.Folder, delegate { OpenPath(Core.BaseDir); }));

            UiColumns columns = body.Add(new UiColumns(12f, 0.27f, 0.73f));
            UiCard listCard = columns.Add(new UiCard(0f));
            listCard.Padding = UiScale.Pad(6, 6, 6, 6);
            logList = listCard.Add(new UiList(54f, PaintLogItem));
            listCard.Fill = logList;
            foreach (string[] f in LogFiles) logList.Items.Add(new LogItem { File = f[0], Key = f[1] });
            logList.SelectedIndex = 0;
            logList.SelectedIndexChanged += delegate { RefreshLogs(); };
            logView = columns.Add(new UiTextArea(false, 200f));
            body.Fill = columns;
            body.FillMinHeight = UiScale.Px(220);
            logCount = body.Add(new UiLabel("", UiFont.Small, UiColors.InkMuted));
        }

        void PaintLogItem(Graphics g, Rectangle r, object item, bool selected)
        {
            LogItem log = (LogItem)item;
            Font name = UiFonts.Get(selected ? UiFont.BodyStrong : UiFont.Body), small = UiFonts.Get(UiFont.Small);
            int x = r.X + UiScale.Px(12), w = r.Width - UiScale.Px(24);
            int first = UiTextMetrics.LineHeight(name), second = UiTextMetrics.LineHeight(small);
            int y = r.Y + (r.Height - first - second) / 2;
            UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(TrayStrings.T(log.Key), name, w), name, x, y, first, UiColors.Ink);
            UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(log.Info, small, w), small, x, y + first, second, UiColors.InkMuted);
        }

        static string LogPath(string file)
        {
            string path = Path.Combine(Core.BaseDir, file);
            if (File.Exists(path) || file != "install.log") return path;
            // Setup logs here when it ran before the install folder existed.
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"MuseUnleashed\install.log");
        }

        public void RefreshLogs()
        {
            if (logList == null || logView == null || IsDisposed) return;
            foreach (LogItem item in logList.Items)
            {
                FileInfo info = new FileInfo(LogPath(item.File));
                item.Info = item.File + (info.Exists ? "  \u00B7  " + info.LastWriteTime.ToString("MM-dd HH:mm") : "");
            }
            logList.Invalidate();

            LogItem selected = logList.SelectedItem as LogItem;
            string path = LogPath(selected != null ? selected.File : LogFiles[0][0]);
            logLines = new string[0];
            logProblem = "";
            try
            {
                // jupyter.log stays open for writing while Jupyter runs; ReadTail shares it.
                if (File.Exists(path)) SetLogText(CommandHistory.ReadTail(path, 512 * 1024));
                else logProblem = TrayStrings.T("LogsMissing");
            }
            catch (Exception ex) { logProblem = TrayStrings.F("LogsReadError", Core.MaskSecrets(ex.Message)); }
            ShowLog();
        }

        void SetLogText(string raw)
        {
            string[] all = raw.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            int skip = Math.Max(0, all.Length - LogLineLimit);
            // Masked as one text, because a private key spans several lines.
            string masked = Core.MaskSecrets(string.Join("\n", all, skip, all.Length - skip));
            logLines = masked.Length == 0 ? new string[0] : masked.Split('\n');
            if (logLines.Length == 0) logProblem = TrayStrings.T("LogsMissing");
        }

        void ShowLog()
        {
            if (logView == null) return;
            string query = (logSearch.Box.Text ?? "").Trim();
            List<string> shown = new List<string>();
            foreach (string line in logLines)
                if (query.Length == 0 || line.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) shown.Add(line);
            if (logProblem.Length > 0) logView.Value = logProblem;
            else logView.Value = shown.Count > 0 ? string.Join("\n", shown.ToArray()) : TrayStrings.F("LogsNoMatch", query);
            logCount.Text = TrayStrings.F("LogsCount", shown.Count, logLines.Length);
            logView.ScrollToEnd();
        }

        // ==================== GUIDE & ABOUT ====================
        void BuildGuide(UiStack body)
        {
            UiCard guide = body.Add(new UiCard(12f));
            string[] keys = new string[] { "GuideClose", "GuideReach", "GuideSetup" };
            UiIcon[] icons = new UiIcon[] { UiIcon.Pc, UiIcon.Globe, UiIcon.Repair };
            for (int i = 0; i < keys.Length; i++)
            {
                UiFeature f = guide.Add(new UiFeature(icons[i], "", ""));
                Say(f.Title, keys[i] + "Title");
                Say(f.Body, keys[i] + "Body");
            }
            guide.Add(new UiHairline());
            UiRow legend = guide.Add(new UiRow(8f));
            legend.Wrap = true;
            legend.Add(Say(new UiLabel("", UiFont.SmallStrong), "GuideDotsTitle"));
            string[][] dots = new string[][]
            {
                new string[] { "running", "GuideDotGreen" }, new string[] { "warning", "GuideDotYellow" },
                new string[] { "error", "GuideDotRed" }, new string[] { "stopped", "GuideDotGray" }
            };
            foreach (string[] d in dots)
            {
                UiDotLabel item = legend.Add(new UiDotLabel(UiLogo.TrayDotColor(d[0])));
                Say(item, d[1]);
            }

            UiRow links = body.Add(new UiRow());
            links.Wrap = true;
            links.Add(NewButton("GuideBtnTutorial", UiButtonKind.Primary, UiIcon.Document, OpenTutorial));
            links.Add(NewButton("GuideBtnWorkspace", UiButtonKind.Secondary, UiIcon.Folder, delegate { OpenPath(Directory.Exists(Core.SandboxDir) ? Core.SandboxDir : Core.InstallRoot); }));
            links.Add(NewButton("GuideBtnInstall", UiButtonKind.Secondary, UiIcon.Folder, delegate { OpenPath(Core.InstallRoot); }));
            links.Add(NewCopyButton("BtnCopyRepoUrl", UiButtonKind.Secondary, delegate { return Core.RepoUrl; }));

            UiCard exit = body.Add(new UiCard(0f));
            exit.Padding = UiScale.Pad(20, 12, 16, 12);
            UiRow row = exit.Add(new UiRow(16f));
            UiStack texts = row.Add(new UiStack(2f));
            texts.Add(Say(new UiLabel("", UiFont.BodyStrong), "ExitTitle"));
            texts.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkSoft), "ExitBody"));
            row.Stretch = texts;
            row.Add(NewButton("BtnStopAndExit", UiButtonKind.DangerOutline, UiIcon.Power, delegate { if (callbacks.OnRequestExit != null) callbacks.OnRequestExit(); }));

            UiRow aboutRow = body.Add(new UiRow(16f));
            aboutRow.Padding = UiScale.Pad(6, 6, 4, 0);
            aboutRow.Add(new UiMarkBox(UiMarkStyle.Outline, UiMark.Black, 46f));
            UiStack about = aboutRow.Add(new UiStack(2f));
            aboutRow.Stretch = about;
            UiLabel version = about.Add(new UiLabel("", UiFont.Small, UiColors.InkSoft));
            string build = Regex.IsMatch(Core.BuildCommit, "^[0-9a-f]{12,}$") ? Core.BuildCommit.Substring(0, 7) : Core.BuildCommit;
            translations.Add(delegate { version.Text = TrayStrings.F("AboutLine", build); });
            about.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkMuted), "AboutUnofficial"));
        }

        void OpenTutorial()
        {
            string page = Path.Combine(Core.InstallRoot, @"MuseBridge\MuseBridge-Tutorial.html");
            if (File.Exists(page)) OpenPath(page);
            else Tell("AppName", TrayStrings.T("GuideTutorialMissing"), MessageBoxIcon.Information);
        }

        // ==================== INTERNAL TEST HOOKS ====================
        internal bool TestIsHiddenToTray { get { return hiddenToTray && !Visible; } }
        internal bool TestPageScrolls { get { return pages[currentTab].Scrolls; } }
        internal void TestSelectTab(int index) { SelectTab(index); }

        internal void TestSimulateOverviewState(string state, string ip, bool listening)
        {
            liveState = state;
            addressFixedForTest = true;
            shownIp = ip ?? "";
            shownListening = listening;
            RefreshOverview();
        }

        internal void TestSimulateCheckSegments(string[][] rows, bool expandDetail, string rawDiag)
        {
            ClearFixOutput();
            foreach (string[] r in rows) SetSegment(r[0], r[1], r[2]);
            if (!string.IsNullOrEmpty(rawDiag)) AppendFixOutput(rawDiag);
            fixEverRan = true;
            fixFinished = DateTime.Now;
            ShowFixDetail(expandDetail);
            RefreshFix();
        }

        internal void TestShowCheckRunning(bool running, bool repairing)
        {
            fixBusy = running;
            fixRepairing = repairing;
            if (running) fixBar.Track(2, 6, 4); else fixBar.StopTracking();
            foreach (Segment s in segments) if (running) s.State = "WAIT";
            RefreshFix();
        }

        internal bool TestRepairOffered { get { return fixBanner.Row.Shows(btnFixRepair); } }
        internal string TestExplainSegment(string rawName)
        {
            foreach (Segment s in segments) if (s.RawName == rawName) return s.Text.Text;
            return "";
        }

        internal void TestSimulatePairState(string state, string message, string code, string peer)
        {
            pairCode = code ?? "";
            pairPeer = peer ?? "";
            pairing.Message.Label.Text = message ?? "";
            pairErrorKey = "PairNoIp";
            pairExpires = DateTime.Today.AddHours(14).AddMinutes(35);
            SetPairState(state);
        }

        internal void TestSimulatePairIncoming(string message, string code, string peer) { TestSimulatePairState("incoming", message, code, peer); }

        internal void TestShowCommands(List<CommandEntry> entries, RecorderHealth health)
        {
            cmdFixedForTest = true;
            SetCommands(new RecorderState { Health = health }, entries);
        }

        internal void TestReadCommandsFromDisk()
        {
            RecorderState recorder;
            List<CommandEntry> entries;
            cmdFixedForTest = true;
            ReadCommands(false, out recorder, out entries);
            SetCommands(recorder, entries);
        }

        internal void TestSelectCommand(string id) { OpenCommand(id); }
        internal string TestShownCommand { get { return cmdViewCode.Value; } }
        internal int TestShownCommandCount { get { return cmdList.Items.Count; } }
        internal bool TestRecorderWarningShown { get { return pages[CompanionTab.Commands].Body.Shows(cmdBanner); } }
        internal void TestFilterCommands(string query, bool onlyFailed)
        {
            cmdSearch.Box.Text = query;
            cmdOnlyFailed.Checked = onlyFailed;
        }

        internal void TestSetLogLinesAndFilter(string[] rawLines, string filterText)
        {
            logProblem = "";
            SetLogText(string.Join("\n", rawLines));
            logSearch.Box.Text = filterText ?? "";
            ShowLog();
        }

        internal string TestGetDisplayedLogText() { return logView.Value; }

        internal void TestRefreshLogsFromDisk(string logFileName, string filterText)
        {
            for (int i = 0; i < LogFiles.Length; i++)
                if (LogFiles[i][0] == logFileName) logList.SelectedIndex = i;
            logSearch.Box.Text = filterText ?? "";
            RefreshLogs();
        }

        internal void TestSimulateUserClose() { OnUserClosing(this, new FormClosingEventArgs(CloseReason.UserClosing, false)); }

        internal bool TestSimulateEscapeKey()
        {
            Message m = new Message();
            return ProcessCmdKey(ref m, Keys.Escape);
        }

        internal void TestStartLoopbackPairingServer(string password, out int port, out string sessionId)
        {
            StopPairing(true);
            PairingServer server = new PairingServer(OfferTo("100.64.9.10", password), 0, 60, false, true);
            ListenTo(server);
            server.Start();
            Adopt(server);
            port = server.ListenPort;
            sessionId = server.SessionId;
        }

        internal void TestClickPairApprove() { pairing.Approve.PerformClick(); }
        internal void TestClickPairReject() { pairing.Reject.PerformClick(); }
        internal bool TestPairHasActiveServer { get { return pairingServer != null; } }
        internal string TestPairState { get { return pairState; } }
        internal bool TestPairCopyEnabled { get { return pairing.CopyMessage.Enabled; } }
        internal bool TestPairApproveEnabled { get { return pairing.Approve.Enabled; } }
        internal string TestPairStartStopText { get { return pairing.Start.Text; } }
    }
}
