// CompanionForm.cs - Fixed-size 5-tab MuseUnleashed desktop Companion App for MuseBridgeTray.
// Matches the blue-and-white rounded Muse Setup Wizard style. Closing (X / Esc) hides to tray
// without stopping Tray, Jupyter, or Tailscale; only explicit confirmed Exit stops the bridge.
// All identifiers, comments, and logs stay strictly English; bilingual copy lives in TrayStrings.cs.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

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

    class CompanionForm : Form
    {
        const string PersistentMuseInstructions =
            "My Windows PC runs MuseUnleashed (unofficial patch). Read install-state.json and jupyter/config.json in my workspace, and follow skills/muse-pc/SKILL.md for all local PC work.\r\n" +
            "If the local Jupyter bridge is unreachable and you fall back to the official Muse desktop app tools, tell me explicitly which path you are using.\r\n" +
            "Never route to unselected optional packs/channels in install-state.json.";

        static readonly string[] LogFileNames = new string[]
        {
            "tray.log", "jupyter.log", "watchdog.log", "headless.log", "fix.log", "install.log"
        };

        static readonly string[] SegmentKeys = new string[]
        {
            "Tailscale", "Jupyter", "Tray", "Kernels", "agy CLI", "Hidden-window audit"
        };

        static readonly string[] SegmentTitleKeys = new string[]
        {
            "SegTailscale", "SegJupyter", "SegTray", "SegKernels", "SegAgy", "SegHidden"
        };

        readonly CompanionCallbacks callbacks;
        readonly float uiDpi;
        readonly Icon appIcon;
        readonly ToolTip uiTip;
        bool allowRealClose = false;
        bool hiddenToTray = false;
        int currentTabIndex = 0;

        string liveState = "starting";
        string liveStatusText = "";
        string liveOverrideIp = null;
        bool? liveOverrideListening = null;

        // Shared header & tabs
        Label lblBrandTitle, lblBrandSub;
        TrayPillBadge headerStatusPill;
        TrayButton btnLang;
        readonly TrayButton[] navButtons = new TrayButton[5];
        readonly Panel[] tabPanels = new Panel[5];
        Panel contentHost;

        // Tab 0: Overview
        TrayRoundedCard alertBanner;
        Label lblAlertTitle, lblAlertBody;
        TrayRoundedCard heroCard;
        Panel heroIconBox;
        TrayIconKind heroIconKind = TrayIconKind.RunningDot;
        Color heroIconTint = TrayPalette.Primary;
        Label lblHeroTitle, lblHeroSub;
        TrayButton btnOverviewRefresh;
        Label lblConnTitle, lblEnvTitle, lblActionsTitle, lblCloseTip;
        Label lblIpKey, lblIpVal, lblPortKey, lblPortVal, lblMachineKey, lblMachineVal;
        Label lblModeKey, lblPrivKey, lblBootKey, lblBootVal, lblRootKey, lblRootVal;
        TrayPillBadge badgeModeVal, badgePrivVal;
        TrayButton btnCopyIp, btnRestartJup, btnRestartTs, btnOpenAdmin, btnCopyRepoOverview;
        Label lblOverviewFeedback;

        // Tab 1: Check & Repair
        class SegmentCardUi
        {
            public string RawName;
            public string TitleKey;
            public string State = "PENDING"; // PENDING | WAIT | PASS | FAIL | SKIP
            public string Detail = "";
            public TrayRoundedCard Card;
            public Label TitleLabel;
            public TrayPillBadge StatusPill;
            public Label DetailLabel;
        }

        readonly List<SegmentCardUi> segmentCards = new List<SegmentCardUi>();
        TrayRoundedCard fixStatusCard;
        Label lblFixStatus;
        TrayButton btnFixRun, btnFixRepair, btnFixClean, btnFixCopyReport, btnFixToggleDetail;
        Label lblFixFeedback;
        TableLayoutPanel fixRootLayout;
        TrayRoundedCard fixDetailCard;
        Label lblFixDetailTitle;
        TextBox txtFixOutput;
        bool fixDetailExpanded = false;
        volatile bool fixBusy = false;
        bool fixEverRan = false;
        readonly StringBuilder fixRawOutput = new StringBuilder();

        // Tab 2: Connect / Pair with Muse
        TrayHandoffServer handoffServer;
        TrayHandoffServer closingHandoffServer;
        string pairState = "idle"; // idle | waiting | incoming | approved | done | rejected | error
        bool layoutClamped = false;
        string pairLastCode = "";
        string pairLastPeer = "";
        string pairErrorDetail = "";
        Label lblPairTitle, lblPairDesc, lblPairCodeCaption, lblPairCodeVal, lblPairStatus, lblPairFeedback;
        Label lblPairFallbackTitle, lblPairFallbackNote, lblPairPersistTitle, lblPairPersistDesc, lblPairPersistFeedback;
        TrayRoundedCard pairStatusCard;
        TextBox txtPairTrigger, txtPersistInstructions;
        TrayButton btnPairStartStop, btnPairCopyTrigger, btnPairRefresh, btnPairApprove, btnPairReject, btnPairOpenFolder, btnPairCopyPersist;

        // Tab 3: Logs
        Label lblLogSelect, lblLogFilter, lblLogCount, lblLogFeedback;
        ComboBox cboLogFile;
        TextBox txtLogFilter;
        TrayButton btnLogRefresh, btnLogCopy, btnLogOpenFolder;
        TextBox txtLogView;
        string[] currentLogAllLines = new string[0];
        bool currentLogMissing = false;
        string currentLogMissingPath = "";

        // Tab 4: Guide & About
        readonly Label[] guideTitles = new Label[4];
        readonly Label[] guideDescs = new Label[4];
        TrayButton btnOpenTutorial, btnOpenWorkspace, btnOpenInstall, btnCopyRepoGuide, btnStopExit;
        Label lblGuideFeedback, lblAboutTitle, lblAboutMeta, lblAboutUnofficial, lblExitBarDesc;

        public CompanionForm(CompanionCallbacks cb)
        {
            callbacks = cb ?? new CompanionCallbacks();

            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            uiDpi = TrayPalette.ControlDpiScale(this);
            Rectangle wa = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea : new Rectangle(0, 0, 1920, 1080);
            int designW = Dip(920);
            int designH = Dip(690);
            int targetW = Math.Min(Math.Max(820, wa.Width - 40), designW);
            int targetH = Math.Min(Math.Max(620, wa.Height - 40), designH);
            layoutClamped = (targetW < designW || targetH < designH);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            Size = new Size(targetW, targetH);
            MinimumSize = Size;
            MaximumSize = Size;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = TrayPalette.CanvasBg;
            ForeColor = TrayPalette.InkPrimary;
            Font = TrayFonts.Body;
            Text = TrayStrings.T("WindowTitle");

            appIcon = TrayPalette.CreateAppIcon();
            Icon = appIcon;
            uiTip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 300, ReshowDelay = 150 };

            FormClosing += OnCompanionFormClosing;

            BuildLayout();
            SelectTab(0);
            ApplyLocalization();
            RefreshOverview();
            RefreshLogs();
        }

        int Dip(int px) { return (int)Math.Round(px * uiDpi); }
        Padding DipPad(int l, int t, int r, int b) { return new Padding(Dip(l), Dip(t), Dip(r), Dip(b)); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            TrayPalette.ApplyWindows11Chrome(Handle);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                HideToTray();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void OnCompanionFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!allowRealClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            StopPairingServer();
        }

        public void HideToTray()
        {
            hiddenToTray = true;
            Hide();
            if (callbacks.OnHiddenToTray != null)
                callbacks.OnHiddenToTray();
        }

        public void ForceCloseForExit()
        {
            allowRealClose = true;
            StopPairingServer();
            try { Close(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopPairingServer();
                if (uiTip != null) uiTip.Dispose();
                if (appIcon != null) appIcon.Dispose();
            }
            base.Dispose(disposing);
        }

        void SafeInvokeUi(Action action)
        {
            if (action == null || IsDisposed) return;
            if (!IsHandleCreated) { action(); return; }
            try
            {
                if (InvokeRequired)
                {
                    BeginInvoke(new Action(delegate { if (!IsDisposed) action(); }));
                }
                else
                {
                    action();
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        public void UpdateLiveStatus(string state, string statusText)
        {
            SafeInvokeUi(delegate
            {
                liveState = state ?? "starting";
                liveStatusText = statusText ?? "";
                RefreshOverview();
            });
        }

        public void ShowAndSelectTab(int tabIndex)
        {
            hiddenToTray = false;
            if (tabIndex >= 0 && tabIndex < 5)
                SelectTab(tabIndex);
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            RefreshOverview();
            if (currentTabIndex == 1 && !fixEverRan && !fixBusy)
                StartCheckAsync();
            if (currentTabIndex == 3)
                RefreshLogs();
        }

        void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = TrayPalette.CanvasBg
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(60)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(46)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // 1. Top Header Bar
            TableLayoutPanel header = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.Surface,
                ColumnCount = 4,
                RowCount = 1,
                Padding = DipPad(20, 8, 20, 4),
                Margin = Padding.Empty
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(48)));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Panel logoBox = new Panel { Size = new Size(Dip(36), Dip(36)), Anchor = AnchorStyles.Left, BackColor = TrayPalette.Surface, Margin = DipPad(0, 4, 10, 4) };
            logoBox.Paint += delegate(object s, PaintEventArgs pe)
            {
                TrayPalette.DrawAppLogo(pe.Graphics, new Rectangle(0, 0, logoBox.Width, logoBox.Height));
            };

            TableLayoutPanel brandStack = new TableLayoutPanel
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                BackColor = TrayPalette.Surface,
                ColumnCount = 1,
                RowCount = 2,
                Margin = DipPad(0, 2, 14, 2)
            };
            brandStack.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            brandStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            brandStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            lblBrandTitle = new Label
            {
                Text = TrayStrings.T("AppName"),
                Font = TrayFonts.PageTitle,
                ForeColor = TrayPalette.InkPrimary,
                BackColor = TrayPalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = Padding.Empty
            };
            lblBrandSub = new Label
            {
                Text = TrayStrings.T("BrandSubtitle"),
                Font = TrayFonts.Small,
                ForeColor = TrayPalette.InkMuted,
                BackColor = TrayPalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = Padding.Empty
            };
            brandStack.Controls.Add(lblBrandTitle, 0, 0);
            brandStack.Controls.Add(lblBrandSub, 0, 1);

            FlowLayoutPanel statusHolder = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = DipPad(0, 10, 0, 0),
                Margin = Padding.Empty
            };
            headerStatusPill = new TrayPillBadge { Margin = Padding.Empty };
            statusHolder.Controls.Add(headerStatusPill);

            btnLang = new TrayButton
            {
                Variant = TrayButtonVariant.GhostPill,
                IconKind = TrayIconKind.Globe,
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = DipPad(8, 7, 0, 7)
            };
            btnLang.Click += delegate
            {
                string nextLang = TrayStrings.CurrentLang == "zh-TW" ? "en" : "zh-TW";
                TrayStrings.SetLanguage(nextLang);
                if (callbacks.OnLanguageChanged != null) callbacks.OnLanguageChanged(nextLang);
                else ApplyLocalization();
            };

            header.Controls.Add(logoBox, 0, 0);
            header.Controls.Add(brandStack, 1, 0);
            header.Controls.Add(statusHolder, 2, 0);
            header.Controls.Add(btnLang, 3, 0);

            // 2. Navigation Tabs Bar
            TableLayoutPanel navBar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.Surface,
                ColumnCount = 5,
                RowCount = 1,
                Padding = DipPad(18, 2, 18, 8),
                Margin = Padding.Empty
            };
            for (int i = 0; i < 5; i++)
                navBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            navBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            TrayIconKind[] navIcons = new TrayIconKind[] { TrayIconKind.Home, TrayIconKind.Wrench, TrayIconKind.Link, TrayIconKind.Terminal, TrayIconKind.Book };
            for (int i = 0; i < 5; i++)
            {
                int capturedIdx = i;
                TrayButton tb = new TrayButton
                {
                    Variant = TrayButtonVariant.NavTab,
                    IconKind = navIcons[i],
                    Dock = DockStyle.Fill,
                    Margin = DipPad(3, 0, 3, 0)
                };
                tb.Click += delegate { SelectTab(capturedIdx); };
                navButtons[i] = tb;
                navBar.Controls.Add(tb, i, 0);
            }

            Panel divider = new Panel { Dock = DockStyle.Fill, BackColor = TrayPalette.Hairline, Margin = Padding.Empty };

            contentHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.CanvasBg,
                Padding = DipPad(18, 12, 18, 12),
                Margin = Padding.Empty,
                AutoScroll = layoutClamped
            };
            if (layoutClamped)
                contentHost.AutoScrollMargin = new Size(0, Dip(12));

            tabPanels[0] = BuildOverviewTab();
            tabPanels[1] = BuildCheckRepairTab();
            tabPanels[2] = BuildConnectTab();
            tabPanels[3] = BuildLogsTab();
            tabPanels[4] = BuildGuideAboutTab();

            int minContentW = Dip(868);
            int minContentH = Dip(524);
            for (int i = 0; i < 5; i++)
            {
                if (layoutClamped)
                {
                    tabPanels[i].Dock = DockStyle.None;
                    tabPanels[i].Location = new Point(contentHost.Padding.Left, contentHost.Padding.Top);
                    tabPanels[i].Size = new Size(minContentW, minContentH);
                }
                else
                {
                    tabPanels[i].Dock = DockStyle.Fill;
                }
                tabPanels[i].Visible = false;
                contentHost.Controls.Add(tabPanels[i]);
            }

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(navBar, 0, 1);
            root.Controls.Add(divider, 0, 2);
            root.Controls.Add(contentHost, 0, 3);
            Controls.Add(root);
        }

        public void SelectTab(int index)
        {
            if (index < 0 || index >= 5) return;
            currentTabIndex = index;
            for (int i = 0; i < 5; i++)
            {
                tabPanels[i].Visible = (i == index);
                navButtons[i].Selected = (i == index);
            }
            if (index == 0) RefreshOverview();
            else if (index == 3) RefreshLogs();
        }

        // ==================== TAB 0: OVERVIEW ====================
        Panel BuildOverviewTab()
        {
            TableLayoutPanel root = new TableLayoutPanel
            {
                BackColor = TrayPalette.CanvasBg,
                ColumnCount = 1,
                RowCount = 5,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(84)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(198)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(104)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // Contextual alert banner (collapsed when healthy)
            alertBanner = new TrayRoundedCard
            {
                Dock = DockStyle.Top,
                CornerRadius = 11f,
                FillColor = TrayPalette.WarnBg,
                BorderColor = TrayPalette.WarnBorder,
                AccentBarColor = TrayPalette.WarnAccent,
                AccentBarWidth = 4f,
                DrawSoftShadow = false,
                Padding = DipPad(18, 8, 14, 8),
                Margin = new Padding(0, 0, 0, Dip(10)),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Visible = false
            };
            TableLayoutPanel alertInner = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = TrayPalette.WarnBg,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty
            };
            alertInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            lblAlertTitle = new Label { AutoSize = true, Font = TrayFonts.BodyMedium, ForeColor = TrayPalette.Warn, BackColor = TrayPalette.WarnBg, UseMnemonic = false, Margin = new Padding(0, 0, 0, 2) };
            lblAlertBody = new Label { AutoSize = true, MaximumSize = new Size(Dip(820), 0), Font = TrayFonts.Small, ForeColor = TrayPalette.InkPrimary, BackColor = TrayPalette.WarnBg, UseMnemonic = false, Margin = Padding.Empty };
            alertInner.Controls.Add(lblAlertTitle, 0, 0);
            alertInner.Controls.Add(lblAlertBody, 0, 1);
            alertBanner.Controls.Add(alertInner);

            // Live Hero Status Card
            heroCard = new TrayRoundedCard
            {
                Dock = DockStyle.Fill,
                CornerRadius = 14f,
                AccentBarColor = TrayPalette.Primary,
                AccentBarWidth = 4.5f,
                Padding = DipPad(20, 12, 18, 12),
                Margin = new Padding(0, 0, 0, Dip(10))
            };
            TableLayoutPanel heroGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.Surface,
                ColumnCount = 3,
                RowCount = 2,
                Margin = Padding.Empty
            };
            heroGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(44)));
            heroGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heroGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            heroGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
            heroGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 48));

            heroIconBox = new Panel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, Margin = DipPad(0, 6, 10, 6) };
            heroIconBox.Paint += delegate(object s, PaintEventArgs pe)
            {
                float d = Math.Min(heroIconBox.Width, heroIconBox.Height) - 2f;
                TrayPalette.DrawVectorIcon(pe.Graphics, heroIconKind, new RectangleF((heroIconBox.Width - d) / 2f, (heroIconBox.Height - d) / 2f, d, d), heroIconTint);
            };
            lblHeroTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.CardTitle, ForeColor = TrayPalette.InkPrimary, BackColor = TrayPalette.Surface, TextAlign = ContentAlignment.BottomLeft, AutoEllipsis = true, UseMnemonic = false };
            lblHeroSub = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Small, ForeColor = TrayPalette.InkSecondary, BackColor = TrayPalette.Surface, TextAlign = ContentAlignment.TopLeft, AutoEllipsis = true, UseMnemonic = false };
            btnOverviewRefresh = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Refresh, AutoSize = true, Anchor = AnchorStyles.Right, Margin = DipPad(10, 8, 0, 8) };
            btnOverviewRefresh.Click += delegate { Core.InvalidateBindIpCache(); RefreshOverview(); };

            heroGrid.Controls.Add(heroIconBox, 0, 0);
            heroGrid.SetRowSpan(heroIconBox, 2);
            heroGrid.Controls.Add(lblHeroTitle, 1, 0);
            heroGrid.Controls.Add(lblHeroSub, 1, 1);
            heroGrid.Controls.Add(btnOverviewRefresh, 2, 0);
            heroGrid.SetRowSpan(btnOverviewRefresh, 2);
            heroCard.Controls.Add(heroGrid);

            // 2-Column Info Cards (Connection Details + Environment & Access)
            TableLayoutPanel infoGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.CanvasBg,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, Dip(10))
            };
            infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            infoGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // Left: Connection Details Card
            TrayRoundedCard connCard = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 13f, Padding = DipPad(18, 12, 16, 12), Margin = DipPad(0, 0, 6, 0) };
            TableLayoutPanel connTbl = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, ColumnCount = 2, RowCount = 4, Margin = Padding.Empty };
            connTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(120)));
            connTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            connTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(26)));
            connTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(42)));
            connTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(36)));
            connTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            lblConnTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.Primary, BackColor = TrayPalette.Surface, UseMnemonic = false };
            connTbl.Controls.Add(lblConnTitle, 0, 0);
            connTbl.SetColumnSpan(lblConnTitle, 2);

            lblIpKey = MakeKeyLabel();
            TableLayoutPanel ipRow = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            ipRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ipRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ipRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lblIpVal = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Mono, ForeColor = TrayPalette.InkPrimary, BackColor = TrayPalette.Surface, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
            btnCopyIp = new TrayButton { Variant = TrayButtonVariant.GhostPill, IconKind = TrayIconKind.Copy, AutoSize = true, Anchor = AnchorStyles.Right, Margin = DipPad(6, 5, 0, 5) };
            btnCopyIp.Click += delegate
            {
                string ip = GetDisplayIp();
                if (!string.IsNullOrEmpty(ip))
                {
                    try { Clipboard.SetText(ip); ShowOverviewFeedback(TrayStrings.T("CopiedFeedback")); } catch { }
                }
            };
            ipRow.Controls.Add(lblIpVal, 0, 0);
            ipRow.Controls.Add(btnCopyIp, 1, 0);

            lblPortKey = MakeKeyLabel();
            lblPortVal = MakeValLabel(TrayFonts.BodyMedium);
            lblMachineKey = MakeKeyLabel();
            lblMachineVal = MakeValLabel(TrayFonts.Body);

            connTbl.Controls.Add(lblIpKey, 0, 1); connTbl.Controls.Add(ipRow, 1, 1);
            connTbl.Controls.Add(lblPortKey, 0, 2); connTbl.Controls.Add(lblPortVal, 1, 2);
            connTbl.Controls.Add(lblMachineKey, 0, 3); connTbl.Controls.Add(lblMachineVal, 1, 3);
            connCard.Controls.Add(connTbl);

            // Right: Environment & Access Card
            TrayRoundedCard envCard = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 13f, Padding = DipPad(18, 12, 16, 12), Margin = DipPad(6, 0, 0, 0) };
            TableLayoutPanel envTbl = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, ColumnCount = 2, RowCount = 5, Margin = Padding.Empty };
            envTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(132)));
            envTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            envTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(26)));
            envTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(34)));
            envTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(34)));
            envTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(30)));
            envTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            lblEnvTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.Primary, BackColor = TrayPalette.Surface, UseMnemonic = false };
            envTbl.Controls.Add(lblEnvTitle, 0, 0);
            envTbl.SetColumnSpan(lblEnvTitle, 2);

            lblModeKey = MakeKeyLabel();
            badgeModeVal = new TrayPillBadge { Anchor = AnchorStyles.Left, Margin = DipPad(0, 4, 0, 4) };
            lblPrivKey = MakeKeyLabel();
            badgePrivVal = new TrayPillBadge { Anchor = AnchorStyles.Left, Margin = DipPad(0, 4, 0, 4) };
            lblBootKey = MakeKeyLabel();
            lblBootVal = MakeValLabel(TrayFonts.Small);
            lblRootKey = MakeKeyLabel();
            lblRootVal = MakeValLabel(TrayFonts.MonoLog);

            envTbl.Controls.Add(lblModeKey, 0, 1); envTbl.Controls.Add(badgeModeVal, 1, 1);
            envTbl.Controls.Add(lblPrivKey, 0, 2); envTbl.Controls.Add(badgePrivVal, 1, 2);
            envTbl.Controls.Add(lblBootKey, 0, 3); envTbl.Controls.Add(lblBootVal, 1, 3);
            envTbl.Controls.Add(lblRootKey, 0, 4); envTbl.Controls.Add(lblRootVal, 1, 4);
            envCard.Controls.Add(envTbl);

            infoGrid.Controls.Add(connCard, 0, 0);
            infoGrid.Controls.Add(envCard, 1, 0);

            // Quick Actions Card
            TrayRoundedCard actionsCard = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 13f, Padding = DipPad(18, 11, 18, 11), Margin = new Padding(0, 0, 0, Dip(8)) };
            TableLayoutPanel actionsInner = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            actionsInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actionsInner.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(24)));
            actionsInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            lblActionsTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.Primary, BackColor = TrayPalette.Surface, UseMnemonic = false };
            FlowLayoutPanel actionsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = DipPad(0, 6, 0, 0),
                Margin = Padding.Empty
            };
            btnRestartJup = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Refresh, AutoSize = true, Margin = DipPad(0, 0, 8, 0) };
            btnRestartJup.Click += delegate { if (callbacks.OnRestartJupyter != null) callbacks.OnRestartJupyter(); };
            btnRestartTs = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Shield, AutoSize = true, Margin = DipPad(0, 0, 8, 0) };
            btnRestartTs.Click += delegate { if (callbacks.OnRestartTailscale != null) callbacks.OnRestartTailscale(); };
            btnOpenAdmin = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.External, AutoSize = true, Margin = DipPad(0, 0, 8, 0) };
            btnOpenAdmin.Click += delegate { if (callbacks.OnOpenAdminConsole != null) callbacks.OnOpenAdminConsole(); };
            btnCopyRepoOverview = new TrayButton { Variant = TrayButtonVariant.Primary, IconKind = TrayIconKind.Copy, AutoSize = true, Margin = DipPad(0, 0, 10, 0) };
            btnCopyRepoOverview.Click += delegate
            {
                try { Clipboard.SetText(Core.RepoUrl); ShowOverviewFeedback(TrayStrings.T("CopiedFeedback")); } catch { }
            };
            lblOverviewFeedback = new Label { AutoSize = true, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.SuccessHover, BackColor = TrayPalette.Surface, Padding = DipPad(2, 9, 0, 0), UseMnemonic = false, Text = "" };

            actionsFlow.Controls.Add(btnRestartJup);
            actionsFlow.Controls.Add(btnRestartTs);
            actionsFlow.Controls.Add(btnOpenAdmin);
            actionsFlow.Controls.Add(btnCopyRepoOverview);
            actionsFlow.Controls.Add(lblOverviewFeedback);
            actionsInner.Controls.Add(lblActionsTitle, 0, 0);
            actionsInner.Controls.Add(actionsFlow, 0, 1);
            actionsCard.Controls.Add(actionsInner);

            lblCloseTip = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = TrayFonts.Small,
                ForeColor = TrayPalette.InkMuted,
                BackColor = TrayPalette.CanvasBg,
                Padding = DipPad(4, 2, 0, 0),
                UseMnemonic = false
            };

            root.Controls.Add(alertBanner, 0, 0);
            root.Controls.Add(heroCard, 0, 1);
            root.Controls.Add(infoGrid, 0, 2);
            root.Controls.Add(actionsCard, 0, 3);
            root.Controls.Add(lblCloseTip, 0, 4);
            return root;
        }

        Label MakeKeyLabel()
        {
            return new Label
            {
                Dock = DockStyle.Fill,
                Font = TrayFonts.SmallBold,
                ForeColor = TrayPalette.InkSecondary,
                BackColor = TrayPalette.Surface,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
        }

        Label MakeValLabel(Font font)
        {
            return new Label
            {
                Dock = DockStyle.Fill,
                Font = font,
                ForeColor = TrayPalette.InkPrimary,
                BackColor = TrayPalette.Surface,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };
        }

        void ShowOverviewFeedback(string text)
        {
            if (lblOverviewFeedback != null && !lblOverviewFeedback.IsDisposed)
                lblOverviewFeedback.Text = text ?? "";
        }

        string GetDisplayIp()
        {
            if (liveOverrideIp != null) return liveOverrideIp;
            return Core.GetBindIp() ?? "";
        }

        public void RefreshOverview()
        {
            if (IsDisposed || heroCard == null) return;

            bool stopped = Core.IsUserStopped() || liveState == "stopped";
            bool isErr = liveState == "crashed" || liveState == "conflict" || liveState == "attention" ||
                liveState == "bindfailed" || liveState == "sandboxelevated" || liveState == "settingserror" || Core.IsStartupBlocked();
            bool isRun = !stopped && !isErr && liveState == "running";
            bool isTsDown = !stopped && !isErr && liveState == "tsdown";

            if (isRun)
            {
                headerStatusPill.SetStyle(TrayPalette.SuccessBg, TrayPalette.SuccessBorder, TrayPalette.SuccessHover, TrayIconKind.CheckCircle, TrayStrings.T("PillConnected"));
                heroCard.AccentBarColor = TrayPalette.Success;
                heroIconKind = TrayIconKind.CheckCircle; heroIconTint = TrayPalette.Success;
                lblHeroTitle.Text = TrayStrings.T("OverviewHeroRunning");
                lblHeroSub.Text = TrayStrings.T("OverviewHeroRunningSub");
                alertBanner.Visible = false;
            }
            else if (stopped)
            {
                headerStatusPill.SetStyle(Color.FromArgb(241, 245, 249), Color.FromArgb(203, 213, 225), TrayPalette.InkSecondary, TrayIconKind.SkipCircle, TrayStrings.T("PillStopped"));
                heroCard.AccentBarColor = TrayPalette.InkMuted;
                heroIconKind = TrayIconKind.SkipCircle; heroIconTint = TrayPalette.InkMuted;
                lblHeroTitle.Text = TrayStrings.T("OverviewHeroStopped");
                lblHeroSub.Text = TrayStrings.T("OverviewHeroStoppedSub");
                SetAlertBanner(TrayPalette.WarnBg, TrayPalette.WarnBorder, TrayPalette.WarnAccent, TrayPalette.Warn, TrayStrings.T("AlertStoppedTitle"), TrayStrings.T("AlertStoppedBody"));
            }
            else if (isTsDown)
            {
                headerStatusPill.SetStyle(TrayPalette.WarnBg, TrayPalette.WarnBorder, TrayPalette.Warn, TrayIconKind.WarnCircle, TrayStrings.T("PillTsOffline"));
                heroCard.AccentBarColor = TrayPalette.WarnAccent;
                heroIconKind = TrayIconKind.WarnCircle; heroIconTint = TrayPalette.WarnAccent;
                lblHeroTitle.Text = TrayStrings.T("OverviewHeroTsDown");
                lblHeroSub.Text = TrayStrings.T("OverviewHeroTsDownSub");
                SetAlertBanner(TrayPalette.WarnBg, TrayPalette.WarnBorder, TrayPalette.WarnAccent, TrayPalette.Warn, TrayStrings.T("AlertTsDownTitle"), TrayStrings.T("AlertTsDownBody"));
            }
            else if (isErr)
            {
                headerStatusPill.SetStyle(TrayPalette.DangerBg, TrayPalette.DangerBorder, TrayPalette.DangerHover, TrayIconKind.ErrorCircle, TrayStrings.T("PillAttention"));
                heroCard.AccentBarColor = TrayPalette.Danger;
                heroIconKind = TrayIconKind.ErrorCircle; heroIconTint = TrayPalette.Danger;
                lblHeroTitle.Text = TrayStrings.T("OverviewHeroError");
                lblHeroSub.Text = string.IsNullOrEmpty(liveStatusText) ? TrayStrings.T("OverviewHeroErrorSub") : liveStatusText;
                if (liveState == "settingserror" || !Core.SettingsValid)
                    SetAlertBanner(TrayPalette.DangerBg, TrayPalette.DangerBorder, TrayPalette.Danger, TrayPalette.DangerHover, TrayStrings.T("AlertSettingsErrTitle"), Core.MaskSecrets(Core.SettingsError));
                else if (liveState == "sandboxelevated" || Core.IsSandboxElevationViolation())
                    SetAlertBanner(TrayPalette.DangerBg, TrayPalette.DangerBorder, TrayPalette.Danger, TrayPalette.DangerHover, TrayStrings.T("AlertSandboxElevTitle"), TrayStrings.T("AlertSandboxElevBody"));
                else if (liveState == "conflict")
                    SetAlertBanner(TrayPalette.DangerBg, TrayPalette.DangerBorder, TrayPalette.Danger, TrayPalette.DangerHover, TrayStrings.T("AlertConflictTitle"), TrayStrings.F("AlertConflictBody", Core.Port));
                else
                    SetAlertBanner(TrayPalette.DangerBg, TrayPalette.DangerBorder, TrayPalette.Danger, TrayPalette.DangerHover, TrayStrings.T("AlertAttentionTitle"), TrayStrings.T("AlertAttentionBody"));
            }
            else
            {
                headerStatusPill.SetStyle(TrayPalette.PrimaryLight, TrayPalette.BorderStrong, TrayPalette.Primary, TrayIconKind.RunningDot, TrayStrings.T("PillConnecting"));
                heroCard.AccentBarColor = TrayPalette.Primary;
                heroIconKind = TrayIconKind.RunningDot; heroIconTint = TrayPalette.Primary;
                lblHeroTitle.Text = TrayStrings.T("OverviewHeroStarting");
                lblHeroSub.Text = string.IsNullOrEmpty(liveStatusText) ? TrayStrings.T("OverviewHeroStartingSub") : liveStatusText;
                alertBanner.Visible = false;
            }
            heroIconBox.Invalidate();

            string ip = GetDisplayIp();
            lblIpVal.Text = string.IsNullOrEmpty(ip) ? TrayStrings.T("StatusNotConnected") : ip;
            btnCopyIp.Enabled = !string.IsNullOrEmpty(ip);
            bool listening = liveOverrideListening.HasValue ? liveOverrideListening.Value : Core.PortListening();
            lblPortVal.Text = Core.Port + " (" + TrayStrings.T(listening ? "OverviewListening" : "OverviewNotListening") + ")";
            lblMachineVal.Text = Environment.MachineName;

            if (Core.Sandbox)
                badgeModeVal.SetStyle(TrayPalette.PrimaryLight, TrayPalette.BorderStrong, TrayPalette.PrimaryHover, TrayIconKind.None, TrayStrings.T("ModeSandboxLabel"));
            else
                badgeModeVal.SetStyle(TrayPalette.DangerBg, TrayPalette.DangerBorder, TrayPalette.DangerHover, TrayIconKind.None, TrayStrings.T("ModeFullLabel"));

            if (Core.IsElevated)
                badgePrivVal.SetStyle(TrayPalette.WarnBg, TrayPalette.WarnBorder, TrayPalette.Warn, TrayIconKind.None, TrayStrings.T("StatusElevated"));
            else
                badgePrivVal.SetStyle(TrayPalette.SuccessBg, TrayPalette.SuccessBorder, TrayPalette.SuccessHover, TrayIconKind.None, TrayStrings.T("StatusLimited"));

            lblBootVal.Text = TrayStrings.T(Core.HasBootTask ? "BootEnabled" : "BootLoginOnly");
            lblRootVal.Text = Core.InstallRoot;
            uiTip.SetToolTip(lblRootVal, Core.InstallRoot);

            bool canRestart = !stopped && !Core.IsStartupBlocked();
            btnRestartJup.Enabled = canRestart;
            btnRestartTs.Enabled = canRestart;
            RefreshFixButtonStates();
            RefreshPairUiState();
        }

        void SetAlertBanner(Color bg, Color border, Color accent, Color titleColor, string title, string body)
        {
            alertBanner.FillColor = bg;
            alertBanner.BorderColor = border;
            alertBanner.AccentBarColor = accent;
            if (alertBanner.Controls.Count > 0) alertBanner.Controls[0].BackColor = bg;
            lblAlertTitle.BackColor = bg; lblAlertTitle.ForeColor = titleColor; lblAlertTitle.Text = title;
            lblAlertBody.BackColor = bg; lblAlertBody.Text = body;
            alertBanner.Visible = true;
        }

        // ==================== TAB 1: CHECK & REPAIR ====================
        Panel BuildCheckRepairTab()
        {
            fixRootLayout = new TableLayoutPanel
            {
                BackColor = TrayPalette.CanvasBg,
                ColumnCount = 1,
                RowCount = 4,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            fixRootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fixRootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(52)));
            fixRootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(232)));
            fixRootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(46)));
            fixRootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // Status strip
            fixStatusCard = new TrayRoundedCard
            {
                Dock = DockStyle.Fill,
                CornerRadius = 11f,
                FillColor = TrayPalette.PrimaryLight,
                BorderColor = TrayPalette.SandboxCardBorder,
                AccentBarColor = TrayPalette.Primary,
                AccentBarWidth = 4f,
                DrawSoftShadow = false,
                Padding = DipPad(18, 6, 14, 6),
                Margin = new Padding(0, 0, 0, Dip(8))
            };
            lblFixStatus = new Label
            {
                Dock = DockStyle.Fill,
                Font = TrayFonts.BodyMedium,
                ForeColor = TrayPalette.InkPrimary,
                BackColor = TrayPalette.PrimaryLight,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };
            fixStatusCard.Controls.Add(lblFixStatus);

            // 6-segment visual check grid (2 cols x 3 rows)
            TableLayoutPanel segGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.CanvasBg,
                ColumnCount = 2,
                RowCount = 3,
                Margin = new Padding(0, 0, 0, Dip(8))
            };
            segGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            segGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            for (int r = 0; r < 3; r++) segGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));

            segmentCards.Clear();
            for (int i = 0; i < 6; i++)
            {
                int col = i % 2;
                int row = i / 2;
                TrayRoundedCard card = new TrayRoundedCard
                {
                    Dock = DockStyle.Fill,
                    CornerRadius = 11f,
                    DrawSoftShadow = false,
                    AccentBarColor = TrayPalette.BorderStrong,
                    AccentBarWidth = 3.5f,
                    Padding = DipPad(15, 7, 12, 7),
                    Margin = col == 0 ? DipPad(0, 0, 5, 6) : DipPad(5, 0, 0, 6)
                };
                TableLayoutPanel inner = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    BackColor = TrayPalette.Surface,
                    ColumnCount = 2,
                    RowCount = 2,
                    Margin = Padding.Empty
                };
                inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                inner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                inner.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(25)));
                inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                Label tLbl = new Label { Dock = DockStyle.Fill, Font = TrayFonts.BodyMedium, ForeColor = TrayPalette.InkPrimary, BackColor = TrayPalette.Surface, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
                TrayPillBadge pill = new TrayPillBadge { Anchor = AnchorStyles.Right, Margin = DipPad(6, 0, 0, 0) };
                Label dLbl = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Small, ForeColor = TrayPalette.InkSecondary, BackColor = TrayPalette.Surface, TextAlign = ContentAlignment.TopLeft, AutoEllipsis = true, UseMnemonic = false };

                inner.Controls.Add(tLbl, 0, 0);
                inner.Controls.Add(pill, 1, 0);
                inner.Controls.Add(dLbl, 0, 1);
                inner.SetColumnSpan(dLbl, 2);
                card.Controls.Add(inner);
                segGrid.Controls.Add(card, col, row);

                segmentCards.Add(new SegmentCardUi
                {
                    RawName = SegmentKeys[i],
                    TitleKey = SegmentTitleKeys[i],
                    State = "PENDING",
                    Detail = "",
                    Card = card,
                    TitleLabel = tLbl,
                    StatusPill = pill,
                    DetailLabel = dLbl
                });
            }

            // Action buttons bar
            FlowLayoutPanel actionBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = TrayPalette.CanvasBg,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = DipPad(0, 4, 0, 4),
                Margin = Padding.Empty
            };
            btnFixRun = new TrayButton { Variant = TrayButtonVariant.Primary, IconKind = TrayIconKind.Refresh, AutoSize = true, Margin = DipPad(0, 0, 6, 0) };
            btnFixRun.Click += delegate { StartCheckAsync(); };
            btnFixRepair = new TrayButton { Variant = TrayButtonVariant.Success, IconKind = TrayIconKind.Wrench, AutoSize = true, Margin = DipPad(0, 0, 6, 0) };
            btnFixRepair.Click += delegate { RunRepairPass(); };
            btnFixClean = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Shield, AutoSize = true, Margin = DipPad(0, 0, 6, 0) };
            btnFixClean.Click += delegate { RunKernelCleanup(); };
            btnFixCopyReport = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Copy, AutoSize = true, Margin = DipPad(0, 0, 6, 0) };
            btnFixCopyReport.Click += delegate
            {
                try
                {
                    Clipboard.SetText(BuildDiagnosticReport());
                    lblFixFeedback.Text = TrayStrings.T("FixReportCopied");
                }
                catch { }
            };
            btnFixToggleDetail = new TrayButton { Variant = TrayButtonVariant.GhostPill, IconKind = TrayIconKind.Terminal, AutoSize = true, Margin = DipPad(0, 2, 6, 0) };
            btnFixToggleDetail.Click += delegate { SetFixDetailExpanded(!fixDetailExpanded); };
            lblFixFeedback = new Label { AutoSize = true, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.SuccessHover, BackColor = TrayPalette.CanvasBg, Padding = DipPad(2, 9, 0, 0), UseMnemonic = false };

            actionBar.Controls.Add(btnFixRun);
            actionBar.Controls.Add(btnFixRepair);
            actionBar.Controls.Add(btnFixClean);
            actionBar.Controls.Add(btnFixCopyReport);
            actionBar.Controls.Add(btnFixToggleDetail);
            actionBar.Controls.Add(lblFixFeedback);

            // Expandable diagnostic detail output card
            fixDetailCard = new TrayRoundedCard
            {
                Dock = DockStyle.Fill,
                CornerRadius = 11f,
                FillColor = TrayPalette.SurfaceMuted,
                BorderColor = TrayPalette.Border,
                DrawSoftShadow = false,
                Padding = DipPad(12, 8, 12, 8),
                Margin = DipPad(0, 4, 0, 0),
                Visible = false
            };
            TableLayoutPanel detInner = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.SurfaceMuted, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            detInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            detInner.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(20)));
            detInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lblFixDetailTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.InkMuted, BackColor = TrayPalette.SurfaceMuted, UseMnemonic = false };
            txtFixOutput = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = TrayPalette.SurfaceMuted,
                ForeColor = TrayPalette.InkSecondary,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = TrayFonts.MonoLog
            };
            detInner.Controls.Add(lblFixDetailTitle, 0, 0);
            detInner.Controls.Add(txtFixOutput, 0, 1);
            fixDetailCard.Controls.Add(detInner);

            fixRootLayout.Controls.Add(fixStatusCard, 0, 0);
            fixRootLayout.Controls.Add(segGrid, 0, 1);
            fixRootLayout.Controls.Add(actionBar, 0, 2);
            fixRootLayout.Controls.Add(fixDetailCard, 0, 3);
            return fixRootLayout;
        }

        void SetFixDetailExpanded(bool expanded)
        {
            fixDetailExpanded = expanded;
            if (fixDetailCard != null) fixDetailCard.Visible = expanded;
            if (btnFixToggleDetail != null)
            {
                btnFixToggleDetail.Text = TrayStrings.T(expanded ? "FixBtnHideDetail" : "FixBtnShowDetail");
                btnFixToggleDetail.RefreshThemeFont();
            }
        }

        void RefreshSegmentCardsUi()
        {
            foreach (SegmentCardUi seg in segmentCards)
            {
                seg.TitleLabel.Text = TrayStrings.T(seg.TitleKey);
                seg.TitleLabel.Font = TrayFonts.BodyMedium;
                seg.DetailLabel.Font = TrayFonts.Small;
                string det = string.IsNullOrEmpty(seg.Detail) ? TrayStrings.T("SegPendingDetail") : Core.MaskSecrets(seg.Detail);
                seg.DetailLabel.Text = det;
                uiTip.SetToolTip(seg.DetailLabel, det);

                if (seg.State == "PASS")
                {
                    seg.Card.AccentBarColor = TrayPalette.Success;
                    seg.StatusPill.SetStyle(TrayPalette.SuccessBg, TrayPalette.SuccessBorder, TrayPalette.SuccessHover, TrayIconKind.CheckCircle, TrayStrings.T("SegStatusPass"));
                }
                else if (seg.State == "FAIL")
                {
                    seg.Card.AccentBarColor = TrayPalette.Danger;
                    seg.StatusPill.SetStyle(TrayPalette.DangerBg, TrayPalette.DangerBorder, TrayPalette.DangerHover, TrayIconKind.ErrorCircle, TrayStrings.T("SegStatusFail"));
                }
                else if (seg.State == "SKIP")
                {
                    seg.Card.AccentBarColor = TrayPalette.InkMuted;
                    seg.StatusPill.SetStyle(Color.FromArgb(241, 245, 249), Color.FromArgb(226, 232, 240), TrayPalette.InkMuted, TrayIconKind.SkipCircle, TrayStrings.T("SegStatusSkip"));
                }
                else if (seg.State == "WAIT")
                {
                    seg.Card.AccentBarColor = TrayPalette.Primary;
                    seg.StatusPill.SetStyle(TrayPalette.PrimaryLight, TrayPalette.BorderStrong, TrayPalette.Primary, TrayIconKind.RunningDot, TrayStrings.T("SegStatusWait"));
                }
                else
                {
                    seg.Card.AccentBarColor = TrayPalette.BorderStrong;
                    seg.StatusPill.SetStyle(TrayPalette.SurfaceMuted, TrayPalette.Border, TrayPalette.InkMuted, TrayIconKind.None, TrayStrings.T("SegStatusPending"));
                }
            }
        }

        void SetFixStatusBanner(string kind, string text)
        {
            Color bg, border, accent, ink;
            if (kind == "pass") { bg = TrayPalette.SuccessBg; border = TrayPalette.SuccessBorder; accent = TrayPalette.Success; ink = TrayPalette.SuccessHover; }
            else if (kind == "fail") { bg = TrayPalette.DangerBg; border = TrayPalette.DangerBorder; accent = TrayPalette.Danger; ink = TrayPalette.DangerHover; }
            else if (kind == "warn") { bg = TrayPalette.WarnBg; border = TrayPalette.WarnBorder; accent = TrayPalette.WarnAccent; ink = TrayPalette.Warn; }
            else { bg = TrayPalette.PrimaryLight; border = TrayPalette.SandboxCardBorder; accent = TrayPalette.Primary; ink = TrayPalette.InkPrimary; }
            fixStatusCard.FillColor = bg;
            fixStatusCard.BorderColor = border;
            fixStatusCard.AccentBarColor = accent;
            lblFixStatus.BackColor = bg;
            lblFixStatus.ForeColor = ink;
            lblFixStatus.Text = text;
            uiTip.SetToolTip(lblFixStatus, text);
        }

        void RefreshFixButtonStates()
        {
            if (btnFixRun == null) return;
            bool stopped = Core.IsUserStopped();
            bool blocked = Core.IsStartupBlocked();
            btnFixRun.Enabled = !fixBusy;
            btnFixRepair.Enabled = !fixBusy && !stopped && !blocked;
            btnFixClean.Enabled = !fixBusy && !stopped && !blocked;
        }

        void AppendFixOutput(string line)
        {
            string masked = Core.MaskSecrets(line ?? "");
            lock (fixRawOutput) { fixRawOutput.AppendLine(masked); }
            SafeInvokeUi(delegate
            {
                if (txtFixOutput != null && !txtFixOutput.IsDisposed)
                    txtFixOutput.AppendText(masked + "\r\n");
            });
        }

        void ClearFixOutput()
        {
            lock (fixRawOutput) { fixRawOutput.Length = 0; }
            SafeInvokeUi(delegate { if (txtFixOutput != null && !txtFixOutput.IsDisposed) txtFixOutput.Clear(); });
        }

        Mutex TryAcquireFixOperationMutex()
        {
            if (Core.IsInstallerOrFixActive())
                return null;
            if (callbacks.AcquireFixMutex != null)
                return callbacks.AcquireFixMutex();
            return null;
        }

        static void ReleaseFixOperationMutex(Mutex m)
        {
            if (m == null) return;
            try { m.ReleaseMutex(); } catch { }
            try { m.Dispose(); } catch { }
        }

        void UpdateSegment(string rawName, string state, string detail)
        {
            foreach (SegmentCardUi seg in segmentCards)
            {
                if (string.Equals(seg.RawName, rawName, StringComparison.OrdinalIgnoreCase))
                {
                    seg.State = state;
                    seg.Detail = detail ?? "";
                    return;
                }
            }
        }

        public void StartCheckAsync()
        {
            if (fixBusy) return;
            fixBusy = true;
            fixEverRan = true;
            lblFixFeedback.Text = "";
            ClearFixOutput();
            foreach (SegmentCardUi s in segmentCards) { s.State = "WAIT"; s.Detail = ""; }
            RefreshSegmentCardsUi();
            SetFixStatusBanner("info", TrayStrings.T("FixRunning"));
            RefreshFixButtonStates();

            Thread t = new Thread((ThreadStart)delegate
            {
                // Acquire and release MuseBridgeFixMutex on the SAME worker thread (Win32 thread affinity).
                Mutex opMutex = TryAcquireFixOperationMutex();
                if (opMutex == null)
                {
                    fixBusy = false;
                    SafeInvokeUi(delegate
                    {
                        foreach (SegmentCardUi s in segmentCards) { s.State = "PENDING"; s.Detail = ""; }
                        RefreshSegmentCardsUi();
                        SetFixStatusBanner("warn", TrayStrings.T("FixAlreadyRunning"));
                        RefreshFixButtonStates();
                        MessageBox.Show(TrayStrings.T("FixAlreadyRunning"), TrayStrings.T("AppName"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    });
                    return;
                }
                try
                {
                    if (Core.IsUserStopped())
                    {
                        AppendFixOutput("[INFO] " + TrayStrings.T("FixUserStoppedWarn"));
                        AppendFixOutput("");
                    }
                    string py = Core.ResolveAnyPython();
                    string checkScript = Path.Combine(Core.InstallRoot, @"scripts\check-all.py");
                    bool parsedJson = false;
                    bool allPassed = false;

                    if (!string.IsNullOrEmpty(py) && File.Exists(checkScript))
                    {
                        Core.Log("fix.log", "Running check-all.py --json via " + py);
                        string outJson;
                        string errText;
                        int rc = Core.RunCaptureStreamsWithExitCode(py,
                            "\"" + checkScript + "\" --json --install-root \"" + Core.InstallRoot + "\"",
                            60000, out outJson, out errText);
                        Core.Log("fix.log", "check-all.py --json exit=" + rc);
                        parsedJson = TryApplyCheckAllJson(outJson, out allPassed);
                        if (!parsedJson)
                        {
                            string combined = string.IsNullOrWhiteSpace(errText) ? outJson : (outJson + "\r\n" + errText);
                            AppendFixOutput("[WARN] check-all.py did not return valid JSON (exit " + rc + "): " + combined);
                            AppendFixOutput("");
                        }
                    }

                    if (!parsedJson)
                    {
                        RunNativeFallbackDiagnostic(out allPassed);
                    }

                    bool stoppedNow = Core.IsUserStopped();
                    SafeInvokeUi(delegate
                    {
                        RefreshSegmentCardsUi();
                        if (stoppedNow)
                            SetFixStatusBanner("warn", TrayStrings.T("FixUserStoppedWarn"));
                        else if (allPassed)
                            SetFixStatusBanner("pass", TrayStrings.T("FixAllPass"));
                        else
                        {
                            SetFixStatusBanner("fail", TrayStrings.T("FixHasFail"));
                            SetFixDetailExpanded(true);
                        }
                    });
                }
                catch (Exception ex)
                {
                    AppendFixOutput("[FAIL] Check error: " + ex.Message);
                    SafeInvokeUi(delegate
                    {
                        SetFixStatusBanner("fail", TrayStrings.T("FixHasFail"));
                        SetFixDetailExpanded(true);
                    });
                }
                finally
                {
                    ReleaseFixOperationMutex(opMutex);
                    fixBusy = false;
                    SafeInvokeUi(delegate { RefreshFixButtonStates(); });
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        bool TryApplyCheckAllJson(string rawJson, out bool allPassed)
        {
            allPassed = false;
            if (string.IsNullOrWhiteSpace(rawJson)) return false;
            try
            {
                int idx = rawJson.IndexOf('{');
                if (idx < 0) return false;
                string cleanJson = rawJson.Substring(idx);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> doc = ser.Deserialize<Dictionary<string, object>>(cleanJson);
                if (doc == null || !doc.ContainsKey("segments")) return false;
                ArrayList segs = doc["segments"] as ArrayList;
                if (segs == null || segs.Count == 0) return false;

                bool anyFail = false;
                foreach (object item in segs)
                {
                    Dictionary<string, object> s = item as Dictionary<string, object>;
                    if (s == null) continue;
                    string name = s.ContainsKey("name") && s["name"] != null ? s["name"].ToString() : "";
                    string st = s.ContainsKey("state") && s["state"] != null ? s["state"].ToString().ToUpperInvariant() : "SKIP";
                    string det = s.ContainsKey("detail") && s["detail"] != null ? s["detail"].ToString() : "";
                    if (st == "FAIL") anyFail = true;
                    UpdateSegment(name, st, det);
                    AppendFixOutput("[" + st + "] " + name + ": " + det);
                }
                string overall = doc.ContainsKey("overall") && doc["overall"] != null ? doc["overall"].ToString().ToUpperInvariant() : (anyFail ? "FAIL" : "PASS");
                allPassed = (overall == "PASS") && !anyFail;
                AppendFixOutput("");
                AppendFixOutput("Summary: " + overall);
                return true;
            }
            catch { return false; }
        }

        void RunNativeFallbackDiagnostic(out bool allPassed)
        {
            AppendFixOutput("[WARN] " + TrayStrings.T("FixNativeFallbackTitle"));
            AppendFixOutput("  " + TrayStrings.T("FixNativeFallbackHint"));
            AppendFixOutput("");

            bool tsOk = File.Exists(Core.TailscaleExe) && Core.CheckTailscale();
            string tsDet = tsOk ? ("Online (" + (Core.GetBindIp() ?? "IPv4") + ")") : "Tailscale offline or missing";
            UpdateSegment("Tailscale", tsOk ? "PASS" : "FAIL", tsDet);
            AppendFixOutput((tsOk ? "[PASS] " : "[FAIL] ") + "Tailscale: " + tsDet);

            bool jupOk = File.Exists(Core.JupyterExe) && Core.PortListening();
            string jupDet = !File.Exists(Core.JupyterExe) ? TrayStrings.T("FixNativeFallbackHint") : (Core.PortListening() ? ("Port " + Core.Port + " listening") : ("Port " + Core.Port + " not listening"));
            UpdateSegment("Jupyter", jupOk ? "PASS" : "FAIL", jupDet);
            AppendFixOutput((jupOk ? "[PASS] " : "[FAIL] ") + "Jupyter: " + jupDet);

            bool tasksOk = Core.SettingsValid;
            List<string> missingTasks = new List<string>();
            foreach (string task in Core.RequiredScheduledTasks)
            {
                string dummy;
                int rc = Core.RunCaptureWithExitCode("schtasks.exe", "/query /tn \"" + task + "\"", 10000, out dummy);
                if (rc != 0) missingTasks.Add(task);
            }
            if (missingTasks.Count > 0) tasksOk = false;
            string trayDet = !Core.SettingsValid ? Core.SettingsError : (missingTasks.Count == 0 ? ("Settings v" + Core.SettingsSchemaVersion + " (" + Core.Mode + "), tasks present") : ("Missing task(s): " + string.Join(", ", missingTasks.ToArray())));
            UpdateSegment("Tray", tasksOk ? "PASS" : "FAIL", trayDet);
            AppendFixOutput((tasksOk ? "[PASS] " : "[FAIL] ") + "Tray: " + trayDet);

            UpdateSegment("Kernels", "FAIL", TrayStrings.T("FixNativeFallbackHint"));
            UpdateSegment("agy CLI", "SKIP", "Skipped during native fallback check");
            UpdateSegment("Hidden-window audit", "SKIP", "Skipped during native fallback check");
            allPassed = false;
            Core.Log("fix.log", "Completed native fallback check (Python/venv unavailable)");
        }

        void RunRepairPass()
        {
            if (fixBusy || Core.IsUserStopped() || Core.IsStartupBlocked()) return;
            fixBusy = true;
            SetFixStatusBanner("info", TrayStrings.T("FixRunning"));
            RefreshFixButtonStates();

            Thread t = new Thread((ThreadStart)delegate
            {
                // Acquire and release MuseBridgeFixMutex on the SAME worker thread (Win32 thread affinity).
                Mutex opMutex = TryAcquireFixOperationMutex();
                if (opMutex == null)
                {
                    fixBusy = false;
                    SafeInvokeUi(delegate
                    {
                        SetFixStatusBanner("warn", TrayStrings.T("FixAlreadyRunning"));
                        RefreshFixButtonStates();
                        MessageBox.Show(TrayStrings.T("FixAlreadyRunning"), TrayStrings.T("AppName"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    });
                    return;
                }
                string pausePath = Path.Combine(Core.BaseDir, "watchdog_pause_until.txt");
                try
                {
                    AppendFixOutput("");
                    AppendFixOutput("--- Repair pass ---");
                    File.WriteAllText(pausePath, DateTime.UtcNow.AddMinutes(5).ToString("o"));
                    Core.Log("fix.log", "Starting Companion Repair pass (Mode=" + Core.Mode + ", Elevated=" + Core.IsElevated + ")");

                    if (Core.IsElevated)
                        TrayHandoffServer.RemoveTempFirewallRule();

                    if (!Core.CheckTailscale())
                    {
                        AppendFixOutput("[INFO] Tailscale not online; attempting EnsureTailscale...");
                        bool tsOk = Core.EnsureTailscale("fix.log");
                        AppendFixOutput(tsOk ? "[PASS] Tailscale reconnected." : "[FAIL] Tailscale still offline (check sign-in or run MuseUnleashed-Setup.exe Repair).");
                    }

                    if (!Core.JupyterHealthy())
                    {
                        AppendFixOutput("[INFO] Jupyter unhealthy or stopped; clearing failure budget and restarting...");
                        Core.ClearFailureBudget();
                        if (callbacks.OnRestartJupyterImmediate != null) callbacks.OnRestartJupyterImmediate();
                        for (int w = 0; w < 10; w++)
                        {
                            Thread.Sleep(2000);
                            if (Core.JupyterHealthy()) break;
                        }
                    }

                    if (!Core.IsElevated)
                        AppendFixOutput("[INFO] " + TrayStrings.T("FixSandboxAdminLimit"));
                    AppendFixOutput("[INFO] " + TrayStrings.T("FixRepairDone"));
                }
                catch (Exception ex)
                {
                    AppendFixOutput("[FAIL] Repair error: " + ex.Message);
                    Core.Log("fix.log", "Repair error: " + ex.Message);
                }
                finally
                {
                    try { if (File.Exists(pausePath)) File.Delete(pausePath); } catch { }
                    ReleaseFixOperationMutex(opMutex);
                    fixBusy = false;
                    SafeInvokeUi(delegate
                    {
                        RefreshFixButtonStates();
                        StartCheckAsync();
                    });
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        void RunKernelCleanup()
        {
            if (fixBusy || Core.IsUserStopped() || Core.IsStartupBlocked()) return;
            string py = Core.ResolveAnyPython();
            string script = Path.Combine(Core.InstallRoot, @"jupyter\cleanup-kernels.py");
            string cfg = Path.Combine(Core.InstallRoot, @"jupyter\config.json");
            if (string.IsNullOrEmpty(py) || !File.Exists(script) || !File.Exists(cfg))
            {
                MessageBox.Show(TrayStrings.T("FixNativeFallbackHint"), TrayStrings.T("AppName"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            fixBusy = true;
            SetFixStatusBanner("info", TrayStrings.T("FixRunning"));
            RefreshFixButtonStates();

            Thread t = new Thread((ThreadStart)delegate
            {
                // Stage 1 (dry-run): acquire and release opMutex on this exact worker thread (no cross-thread release or UI-dispose leak).
                Mutex opMutex = TryAcquireFixOperationMutex();
                if (opMutex == null)
                {
                    fixBusy = false;
                    SafeInvokeUi(delegate
                    {
                        SetFixStatusBanner("warn", TrayStrings.T("FixAlreadyRunning"));
                        RefreshFixButtonStates();
                        MessageBox.Show(TrayStrings.T("FixAlreadyRunning"), TrayStrings.T("AppName"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    });
                    return;
                }
                int total = 0;
                int busyCount = 0;
                int wouldDelete = 0;
                bool previewOk = false;
                try
                {
                    string dryJson;
                    string dryErr;
                    int rc = Core.RunCaptureStreamsWithExitCode(py, "\"" + script + "\" --dry-run --json --keep 5 --config \"" + cfg + "\"", 20000, out dryJson, out dryErr);
                    if (rc != 0)
                    {
                        AppendFixOutput("[FAIL] Kernel preview failed: " + (string.IsNullOrWhiteSpace(dryErr) ? dryJson : dryErr));
                        return;
                    }
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> info = ser.Deserialize<Dictionary<string, object>>(dryJson);
                    if (info == null || !info.ContainsKey("total") || !info.ContainsKey("protected_busy") || !info.ContainsKey("would_delete"))
                        throw new InvalidOperationException("Unexpected JSON from cleanup-kernels.py");

                    total = Convert.ToInt32(info["total"]);
                    busyCount = Convert.ToInt32(info["protected_busy"]);
                    wouldDelete = Convert.ToInt32(info["would_delete"]);
                    previewOk = true;
                }
                catch (Exception ex)
                {
                    AppendFixOutput("[FAIL] Kernel cleanup error: " + ex.Message);
                }
                finally
                {
                    ReleaseFixOperationMutex(opMutex);
                    if (!previewOk || IsDisposed)
                    {
                        fixBusy = false;
                        SafeInvokeUi(delegate { RefreshFixButtonStates(); });
                    }
                }

                if (!previewOk || IsDisposed) return;

                SafeInvokeUi(delegate
                {
                    if (wouldDelete <= 0)
                    {
                        fixBusy = false;
                        RefreshFixButtonStates();
                        MessageBox.Show(TrayStrings.F("FixKernelNone", total, busyCount), TrayStrings.T("FixKernelConfirmTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    DialogResult ans = MessageBox.Show(
                        TrayStrings.F("FixKernelConfirmBody", wouldDelete, busyCount),
                        TrayStrings.T("FixKernelConfirmTitle"),
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                    if (ans != DialogResult.Yes)
                    {
                        fixBusy = false;
                        RefreshFixButtonStates();
                        return;
                    }
                    Thread execThread = new Thread((ThreadStart)delegate
                    {
                        Mutex execMutex = TryAcquireFixOperationMutex();
                        if (execMutex == null)
                        {
                            fixBusy = false;
                            SafeInvokeUi(delegate
                            {
                                RefreshFixButtonStates();
                                MessageBox.Show(TrayStrings.T("FixAlreadyRunning"), TrayStrings.T("AppName"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                            });
                            return;
                        }
                        try
                        {
                            string execJson;
                            string execErr;
                            int execRc = Core.RunCaptureStreamsWithExitCode(py,
                                "\"" + script + "\" --i-confirm-long-tasks-are-wmi --json --keep 5 --config \"" + cfg + "\"",
                                30000, out execJson, out execErr);
                            AppendFixOutput(execRc == 0 ? "[PASS] " + TrayStrings.F("FixKernelDone", wouldDelete) : "[FAIL] Kernel cleanup error: " + (string.IsNullOrWhiteSpace(execErr) ? execJson : execErr));
                            Core.Log("fix.log", "Manual kernel cleanup rc=" + execRc + " count=" + wouldDelete);
                        }
                        catch (Exception ex) { AppendFixOutput("[FAIL] Kernel cleanup error: " + ex.Message); }
                        finally
                        {
                            ReleaseFixOperationMutex(execMutex);
                            fixBusy = false;
                            SafeInvokeUi(delegate { RefreshFixButtonStates(); StartCheckAsync(); });
                        }
                    });
                    execThread.IsBackground = true;
                    execThread.Start();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        public string BuildDiagnosticReport()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("MuseUnleashed Companion Diagnostic Report (secret-free)");
            sb.AppendLine("Commit: " + Core.BuildCommit);
            sb.AppendLine("Mode: " + Core.Mode + " (Elevated=" + Core.IsElevated + ")");
            sb.AppendLine("Port: " + Core.Port + " (Listening=" + Core.PortListening() + ")");
            sb.AppendLine("UserStopped: " + Core.IsUserStopped());
            sb.AppendLine("InstallRoot: " + Core.InstallRoot);
            sb.AppendLine();
            sb.AppendLine("Health Segments:");
            foreach (SegmentCardUi seg in segmentCards)
                sb.AppendLine("  [" + seg.State + "] " + seg.RawName + ": " + seg.Detail);
            sb.AppendLine();
            sb.AppendLine("Diagnostic Output:");
            lock (fixRawOutput) { sb.Append(fixRawOutput.ToString()); }
            return Core.MaskSecrets(sb.ToString());
        }

        // ==================== TAB 2: CONNECT / PAIR WITH MUSE ====================
        Panel BuildConnectTab()
        {
            TableLayoutPanel root = new TableLayoutPanel
            {
                BackColor = TrayPalette.CanvasBg,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(316)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // Card 1: One-Time Direct Pairing (keeps existing password)
            TrayRoundedCard pairCard = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 13f, Padding = DipPad(18, 12, 18, 12), Margin = new Padding(0, 0, 0, Dip(10)) };
            TableLayoutPanel pGrid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(22)));
            pGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(38)));
            pGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(42)));
            pGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(52)));
            pGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            lblPairTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.CardTitle, ForeColor = TrayPalette.Primary, BackColor = TrayPalette.Surface, UseMnemonic = false };
            lblPairDesc = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Small, ForeColor = TrayPalette.InkSecondary, BackColor = TrayPalette.Surface, UseMnemonic = false };

            FlowLayoutPanel pairBtnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = DipPad(0, 2, 0, 2), Margin = Padding.Empty };
            btnPairStartStop = new TrayButton { Variant = TrayButtonVariant.Primary, IconKind = TrayIconKind.Link, AutoSize = true, Margin = DipPad(0, 0, 8, 0) };
            btnPairStartStop.Click += delegate { TogglePairingSession(); };
            btnPairCopyTrigger = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Copy, AutoSize = true, Enabled = false, Margin = DipPad(0, 0, 8, 0) };
            btnPairCopyTrigger.Click += delegate
            {
                if (handoffServer != null && !string.IsNullOrEmpty(txtPairTrigger.Text))
                {
                    try { Clipboard.SetText(txtPairTrigger.Text); lblPairFeedback.Text = TrayStrings.T("PairCopied"); } catch { }
                }
            };
            btnPairRefresh = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Refresh, AutoSize = true, Enabled = false, Margin = DipPad(0, 0, 10, 0) };
            btnPairRefresh.Click += delegate
            {
                StartPairingSession();
                if (handoffServer != null) lblPairFeedback.Text = TrayStrings.T("PairRefreshed");
            };
            lblPairFeedback = new Label { AutoSize = true, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.SuccessHover, BackColor = TrayPalette.Surface, Padding = DipPad(2, 9, 0, 0), UseMnemonic = false };
            pairBtnRow.Controls.Add(btnPairStartStop);
            pairBtnRow.Controls.Add(btnPairCopyTrigger);
            pairBtnRow.Controls.Add(btnPairRefresh);
            pairBtnRow.Controls.Add(lblPairFeedback);

            TrayInputBox trigBox = new TrayInputBox { Dock = DockStyle.Fill, ReadOnlyFillColor = TrayPalette.SurfaceMuted, Padding = DipPad(10, 6, 10, 6), Margin = DipPad(0, 2, 0, 8) };
            trigBox.BorderColor = TrayPalette.SandboxCardBorder;
            txtPairTrigger = trigBox.InnerTextBox;
            txtPairTrigger.Multiline = true;
            txtPairTrigger.WordWrap = true;
            txtPairTrigger.ReadOnly = true;
            txtPairTrigger.Font = TrayFonts.MonoLog;

            pairStatusCard = new TrayRoundedCard
            {
                Dock = DockStyle.Fill,
                CornerRadius = 11f,
                FillColor = TrayPalette.SurfaceMuted,
                BorderColor = TrayPalette.Border,
                AccentBarColor = TrayPalette.BorderStrong,
                AccentBarWidth = 4f,
                DrawSoftShadow = false,
                Padding = DipPad(18, 8, 14, 8),
                Margin = Padding.Empty
            };
            TableLayoutPanel stGrid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.SurfaceMuted, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            stGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            stGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            stGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            FlowLayoutPanel codeRow = new FlowLayoutPanel { AutoSize = true, BackColor = TrayPalette.SurfaceMuted, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };
            lblPairCodeCaption = new Label { AutoSize = true, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.Primary, BackColor = TrayPalette.SurfaceMuted, Padding = DipPad(0, 7, 10, 0), Visible = false, UseMnemonic = false };
            lblPairCodeVal = new Label { AutoSize = true, Font = TrayFonts.PairCode, ForeColor = TrayPalette.Primary, BackColor = TrayPalette.SurfaceMuted, Visible = false, UseMnemonic = false };
            codeRow.Controls.Add(lblPairCodeCaption);
            codeRow.Controls.Add(lblPairCodeVal);

            lblPairStatus = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Small, ForeColor = TrayPalette.InkPrimary, BackColor = TrayPalette.SurfaceMuted, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };

            FlowLayoutPanel approveCol = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, BackColor = TrayPalette.SurfaceMuted, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = DipPad(8, 14, 0, 0) };
            btnPairApprove = new TrayButton { Variant = TrayButtonVariant.Success, AutoSize = true, Enabled = false, Visible = false, Margin = DipPad(0, 0, 8, 0) };
            btnPairApprove.Click += delegate
            {
                if (handoffServer != null && handoffServer.Approve())
                {
                    pairState = "approved";
                    RefreshPairUiState();
                }
            };
            btnPairReject = new TrayButton { Variant = TrayButtonVariant.Secondary, AutoSize = true, Enabled = false, Visible = false, Margin = Padding.Empty };
            btnPairReject.Click += delegate
            {
                TrayHandoffServer rejecting = handoffServer;
                handoffServer = null;
                if (closingHandoffServer != null && closingHandoffServer != rejecting)
                {
                    try { closingHandoffServer.Dispose(); } catch { }
                }
                closingHandoffServer = rejecting;
                if (rejecting != null) rejecting.Reject();
                pairState = "rejected";
                RefreshPairUiState();
            };
            approveCol.Controls.Add(btnPairApprove);
            approveCol.Controls.Add(btnPairReject);

            stGrid.Controls.Add(codeRow, 0, 0);
            stGrid.Controls.Add(lblPairStatus, 0, 1);
            stGrid.Controls.Add(approveCol, 1, 0);
            stGrid.SetRowSpan(approveCol, 2);
            pairStatusCard.Controls.Add(stGrid);

            pGrid.Controls.Add(lblPairTitle, 0, 0);
            pGrid.Controls.Add(lblPairDesc, 0, 1);
            pGrid.Controls.Add(pairBtnRow, 0, 2);
            pGrid.Controls.Add(trigBox, 0, 3);
            pGrid.Controls.Add(pairStatusCard, 0, 4);
            pairCard.Controls.Add(pGrid);

            // Card 2: Fallback Password Folder & 3-Line Persistent Muse Instructions
            TrayRoundedCard fbCard = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 13f, Padding = DipPad(18, 11, 18, 11), Margin = Padding.Empty };
            TableLayoutPanel fbGrid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, ColumnCount = 2, RowCount = 4, Margin = Padding.Empty };
            fbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fbGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(22)));
            fbGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(42)));
            fbGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(26)));
            fbGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            lblPairFallbackTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.Primary, BackColor = TrayPalette.Surface, UseMnemonic = false };
            lblPairFallbackNote = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Small, ForeColor = TrayPalette.InkSecondary, BackColor = TrayPalette.Surface, UseMnemonic = false };
            btnPairOpenFolder = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.FolderOpen, AutoSize = true, Anchor = AnchorStyles.Right, Margin = DipPad(10, 0, 0, 4) };
            btnPairOpenFolder.Click += delegate
            {
                try { if (Directory.Exists(Core.BaseDir)) Process.Start(Core.BaseDir); } catch { }
            };

            lblPairPersistTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.InkPrimary, BackColor = TrayPalette.Surface, Padding = DipPad(0, 4, 0, 0), UseMnemonic = false };
            lblPairPersistDesc = new Label { AutoSize = true, Visible = false };

            TrayInputBox persistBox = new TrayInputBox { Dock = DockStyle.Fill, ReadOnlyFillColor = TrayPalette.SurfaceMuted, Padding = DipPad(10, 6, 10, 6), Margin = DipPad(0, 2, 10, 0) };
            txtPersistInstructions = persistBox.InnerTextBox;
            txtPersistInstructions.Multiline = true;
            txtPersistInstructions.WordWrap = true;
            txtPersistInstructions.ReadOnly = true;
            txtPersistInstructions.Font = TrayFonts.MonoLog;
            txtPersistInstructions.Text = PersistentMuseInstructions;

            TableLayoutPanel persistRight = new TableLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, BackColor = TrayPalette.Surface, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            btnPairCopyPersist = new TrayButton { Variant = TrayButtonVariant.Primary, IconKind = TrayIconKind.Copy, AutoSize = true, Margin = DipPad(0, 4, 0, 4) };
            btnPairCopyPersist.Click += delegate
            {
                try { Clipboard.SetText(PersistentMuseInstructions); lblPairPersistFeedback.Text = TrayStrings.T("PairPersistCopied"); } catch { }
            };
            lblPairPersistFeedback = new Label { AutoSize = true, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.SuccessHover, BackColor = TrayPalette.Surface, UseMnemonic = false, Text = "" };
            persistRight.Controls.Add(btnPairCopyPersist, 0, 0);
            persistRight.Controls.Add(lblPairPersistFeedback, 0, 1);

            fbGrid.Controls.Add(lblPairFallbackTitle, 0, 0);
            fbGrid.SetColumnSpan(lblPairFallbackTitle, 2);
            fbGrid.Controls.Add(lblPairFallbackNote, 0, 1);
            fbGrid.Controls.Add(btnPairOpenFolder, 1, 1);
            fbGrid.Controls.Add(lblPairPersistTitle, 0, 2);
            fbGrid.SetColumnSpan(lblPairPersistTitle, 2);
            fbGrid.Controls.Add(persistBox, 0, 3);
            fbGrid.Controls.Add(persistRight, 1, 3);
            fbCard.Controls.Add(fbGrid);

            root.Controls.Add(pairCard, 0, 0);
            root.Controls.Add(fbCard, 0, 1);
            return root;
        }

        void TogglePairingSession()
        {
            if (handoffServer != null)
            {
                StopPairingServer();
                pairState = "idle";
                RefreshPairUiState();
                return;
            }
            StartPairingSession();
        }

        void StartPairingSession()
        {
            StopPairingServer();
            lblPairFeedback.Text = "";
            string pwFile = Path.Combine(Core.BaseDir, "jupyter-password.txt");
            if (!File.Exists(pwFile))
            {
                pairState = "error";
                pairErrorDetail = TrayStrings.T("PairMissingPwNote");
                RefreshPairUiState();
                return;
            }
            string pw = "";
            try { pw = File.ReadAllText(pwFile, Encoding.UTF8).TrimStart('\uFEFF').Trim(); } catch { }
            if (string.IsNullOrEmpty(pw))
            {
                pairState = "error";
                pairErrorDetail = TrayStrings.T("PairMissingPwNote");
                RefreshPairUiState();
                return;
            }
            string tsIp = Core.GetBindIp();
            if (string.IsNullOrEmpty(tsIp))
            {
                pairState = "error";
                pairErrorDetail = TrayStrings.T("PairNoIpNote");
                RefreshPairUiState();
                return;
            }
            try
            {
                TrayHandoffServer createdServer = new TrayHandoffServer(
                    tsIp, 8887, Core.Port, Core.Mode, Environment.MachineName, Core.BuildCommit, pw, 600, Core.IsElevated);
                handoffServer = createdServer;
                createdServer.IncomingRequest += delegate(string code, string peer)
                {
                    SafeInvokeUi(delegate
                    {
                        if (handoffServer != createdServer) return;
                        pairState = "incoming";
                        pairLastCode = code;
                        pairLastPeer = peer;
                        RefreshPairUiState();
                    });
                };
                createdServer.CompletedOnce += delegate
                {
                    SafeInvokeUi(delegate
                    {
                        if (handoffServer != createdServer) return;
                        handoffServer = null;
                        pairState = "done";
                        RefreshPairUiState();
                    });
                };
                createdServer.Expired += delegate
                {
                    SafeInvokeUi(delegate
                    {
                        if (handoffServer != createdServer) return;
                        handoffServer = null;
                        if (pairState == "waiting" || pairState == "incoming" || pairState == "approved")
                        {
                            pairState = "idle";
                            RefreshPairUiState();
                        }
                    });
                };
                createdServer.Start();
                pairState = "waiting";
                pairErrorDetail = "";
                txtPairTrigger.Text = createdServer.TriggerSentence;
                RefreshPairUiState();
            }
            catch (Exception ex)
            {
                StopPairingServer();
                pairState = "error";
                pairErrorDetail = TrayStrings.F("PairStartErrFmt", ex.Message);
                RefreshPairUiState();
            }
        }

        void StopPairingServer()
        {
            if (handoffServer != null)
            {
                try { handoffServer.Dispose(); } catch { }
                handoffServer = null;
            }
            if (closingHandoffServer != null)
            {
                try { closingHandoffServer.Dispose(); } catch { }
                closingHandoffServer = null;
            }
        }

        void RefreshPairUiState()
        {
            if (pairStatusCard == null || pairStatusCard.IsDisposed) return;

            bool active = handoffServer != null;
            btnPairStartStop.Text = TrayStrings.T(active ? "PairBtnStop" : "PairBtnStart");
            btnPairStartStop.Variant = active ? TrayButtonVariant.Secondary : TrayButtonVariant.Primary;
            btnPairStartStop.RefreshThemeFont();
            btnPairCopyTrigger.Enabled = active && pairState == "waiting";
            btnPairRefresh.Enabled = active || pairState == "rejected" || pairState == "done";

            Color bg, border, accent;
            bool showCode = false;
            bool showApprove = false;
            bool showReject = false;
            string statusMsg;

            if (pairState == "incoming")
            {
                bg = TrayPalette.PrimaryLight; border = TrayPalette.Primary; accent = TrayPalette.Primary;
                showCode = true; showApprove = true; showReject = true;
                lblPairCodeVal.Text = pairLastCode;
                string modeName = Core.Sandbox ? TrayStrings.T("ModeSandboxLabel") : TrayStrings.T("ModeFullLabel");
                statusMsg = TrayStrings.F("PairIncomingMeta", Environment.MachineName, modeName, pairLastPeer);
            }
            else if (pairState == "approved")
            {
                bg = TrayPalette.PrimaryLight; border = TrayPalette.Primary; accent = TrayPalette.Primary;
                showCode = true; showApprove = false; showReject = true;
                lblPairCodeVal.Text = pairLastCode;
                statusMsg = TrayStrings.T("PairApproved");
            }
            else if (pairState == "done")
            {
                bg = TrayPalette.SuccessBg; border = TrayPalette.SuccessBorder; accent = TrayPalette.Success;
                statusMsg = TrayStrings.T("PairDone");
                txtPairTrigger.Text = TrayStrings.T("PairTriggerIdle");
            }
            else if (pairState == "rejected")
            {
                bg = TrayPalette.DangerBg; border = TrayPalette.DangerBorder; accent = TrayPalette.Danger;
                statusMsg = TrayStrings.T("PairRejected");
                txtPairTrigger.Text = TrayStrings.T("PairTriggerIdle");
            }
            else if (pairState == "error")
            {
                bg = TrayPalette.WarnBg; border = TrayPalette.WarnBorder; accent = TrayPalette.WarnAccent;
                statusMsg = pairErrorDetail;
                txtPairTrigger.Text = TrayStrings.T("PairTriggerIdle");
            }
            else if (pairState == "waiting")
            {
                bg = TrayPalette.WarnBg; border = TrayPalette.WarnBorder; accent = TrayPalette.WarnAccent;
                statusMsg = Core.IsElevated ? TrayStrings.T("PairWaiting") : (TrayStrings.T("PairWaiting") + " " + TrayStrings.T("PairSandboxHint"));
            }
            else
            {
                bg = TrayPalette.SurfaceMuted; border = TrayPalette.Border; accent = TrayPalette.BorderStrong;
                statusMsg = Core.IsElevated ? TrayStrings.T("PairIdleStatus") : TrayStrings.T("PairSandboxHint");
                txtPairTrigger.Text = TrayStrings.T("PairTriggerIdle");
            }

            pairStatusCard.FillColor = bg;
            pairStatusCard.BorderColor = border;
            pairStatusCard.AccentBarColor = accent;
            if (pairStatusCard.Controls.Count > 0)
            {
                Control g = pairStatusCard.Controls[0];
                g.BackColor = bg;
                foreach (Control child in g.Controls) child.BackColor = bg;
            }
            lblPairCodeCaption.BackColor = bg; lblPairCodeCaption.Visible = showCode;
            lblPairCodeVal.BackColor = bg; lblPairCodeVal.Visible = showCode;
            lblPairStatus.BackColor = bg; lblPairStatus.Text = statusMsg;
            btnPairApprove.Visible = showApprove; btnPairApprove.Enabled = showApprove;
            btnPairReject.Visible = showReject; btnPairReject.Enabled = showReject;
        }

        // ==================== TAB 3: LOGS ====================
        Panel BuildLogsTab()
        {
            TableLayoutPanel root = new TableLayoutPanel
            {
                BackColor = TrayPalette.CanvasBg,
                ColumnCount = 1,
                RowCount = 3,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(56)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(24)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            TrayRoundedCard toolbar = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 11f, DrawSoftShadow = false, Padding = DipPad(12, 8, 12, 8), Margin = new Padding(0, 0, 0, Dip(6)) };
            TableLayoutPanel tbGrid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, ColumnCount = 7, RowCount = 1, Margin = Padding.Empty };
            tbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(130)));
            tbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            tbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tbGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tbGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            lblLogSelect = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.InkSecondary, BackColor = TrayPalette.Surface, Padding = DipPad(0, 0, 6, 0), UseMnemonic = false };
            cboLogFile = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Font = TrayFonts.Body, Margin = DipPad(0, 4, 10, 4) };
            cboLogFile.Items.AddRange(LogFileNames);
            cboLogFile.SelectedIndex = 0;
            cboLogFile.SelectedIndexChanged += delegate { RefreshLogs(); };

            lblLogFilter = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.InkSecondary, BackColor = TrayPalette.Surface, Padding = DipPad(0, 0, 6, 0), UseMnemonic = false };
            TrayInputBox filterBox = new TrayInputBox { Dock = DockStyle.Fill, Margin = DipPad(0, 1, 10, 1) };
            txtLogFilter = filterBox.InnerTextBox;
            txtLogFilter.TextChanged += delegate { ApplyLogFilter(); };

            btnLogRefresh = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Refresh, AutoSize = true, Anchor = AnchorStyles.Right, Margin = DipPad(0, 0, 6, 0) };
            btnLogRefresh.Click += delegate { RefreshLogs(); };
            btnLogCopy = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Copy, AutoSize = true, Anchor = AnchorStyles.Right, Margin = DipPad(0, 0, 6, 0) };
            btnLogCopy.Click += delegate
            {
                try { Clipboard.SetText(Core.MaskSecrets(txtLogView.Text ?? "")); lblLogFeedback.Text = TrayStrings.T("LogsCopied"); } catch { }
            };
            btnLogOpenFolder = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.FolderOpen, AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            btnLogOpenFolder.Click += delegate
            {
                try { if (Directory.Exists(Core.BaseDir)) Process.Start(Core.BaseDir); } catch { }
            };

            tbGrid.Controls.Add(lblLogSelect, 0, 0);
            tbGrid.Controls.Add(cboLogFile, 1, 0);
            tbGrid.Controls.Add(lblLogFilter, 2, 0);
            tbGrid.Controls.Add(filterBox, 3, 0);
            tbGrid.Controls.Add(btnLogRefresh, 4, 0);
            tbGrid.Controls.Add(btnLogCopy, 5, 0);
            tbGrid.Controls.Add(btnLogOpenFolder, 6, 0);
            toolbar.Controls.Add(tbGrid);

            TableLayoutPanel metaStrip = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.CanvasBg, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            metaStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            metaStrip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lblLogCount = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Small, ForeColor = TrayPalette.InkMuted, BackColor = TrayPalette.CanvasBg, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            lblLogFeedback = new Label { AutoSize = true, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.SuccessHover, BackColor = TrayPalette.CanvasBg, TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false, Text = "" };
            metaStrip.Controls.Add(lblLogCount, 0, 0);
            metaStrip.Controls.Add(lblLogFeedback, 1, 0);

            TrayRoundedCard logCard = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 12f, FillColor = TrayPalette.Surface, BorderColor = TrayPalette.Border, DrawSoftShadow = false, Padding = DipPad(12, 10, 12, 10), Margin = DipPad(0, 4, 0, 0) };
            txtLogView = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = TrayPalette.Surface,
                ForeColor = TrayPalette.InkPrimary,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = TrayFonts.MonoLog
            };
            logCard.Controls.Add(txtLogView);

            root.Controls.Add(toolbar, 0, 0);
            root.Controls.Add(metaStrip, 0, 1);
            root.Controls.Add(logCard, 0, 2);
            return root;
        }

        string ResolveLogPath(string fileName)
        {
            string primary = Path.Combine(Core.BaseDir, fileName);
            if (File.Exists(primary)) return primary;
            if (string.Equals(fileName, "install.log", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (!string.IsNullOrEmpty(localApp))
                    {
                        string alt = Path.Combine(localApp, @"MuseUnleashed\install.log");
                        if (File.Exists(alt)) return alt;
                    }
                }
                catch { }
            }
            return primary;
        }

        public void RefreshLogs()
        {
            if (cboLogFile == null || txtLogView == null || IsDisposed) return;
            lblLogFeedback.Text = "";
            string file = cboLogFile.SelectedItem != null ? cboLogFile.SelectedItem.ToString() : "tray.log";
            string full = ResolveLogPath(file);
            if (!File.Exists(full))
            {
                currentLogAllLines = new string[0];
                currentLogMissing = true;
                currentLogMissingPath = full;
                ApplyLogFilter();
                return;
            }
            try
            {
                // Use FileShare.ReadWrite | FileShare.Delete so live logs held open by writers
                // (especially jupyter.log redirected by cmd.exe >> jupyter.log) are always readable.
                Queue<string> tail = new Queue<string>(401);
                using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (tail.Count >= 400) tail.Dequeue();
                        tail.Enqueue(Core.MaskSecrets(line));
                    }
                }
                currentLogAllLines = tail.ToArray();
                currentLogMissing = false;
                currentLogMissingPath = "";
            }
            catch (Exception ex)
            {
                currentLogAllLines = new string[] { "Could not read log: " + Core.MaskSecrets(ex.Message) };
                currentLogMissing = false;
            }
            ApplyLogFilter();
        }

        void ApplyLogFilter()
        {
            if (txtLogView == null || lblLogCount == null || IsDisposed) return;
            if (currentLogMissing)
            {
                txtLogView.Text = TrayStrings.F("LogsMissingFile", currentLogMissingPath);
                lblLogCount.Text = TrayStrings.F("LogsLineCountFmt", 0, 0);
                return;
            }
            string q = txtLogFilter != null ? (txtLogFilter.Text ?? "").Trim() : "";
            StringBuilder sb = new StringBuilder();
            int matched = 0;
            for (int i = 0; i < currentLogAllLines.Length; i++)
            {
                string ln = currentLogAllLines[i];
                if (q.Length == 0 || ln.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sb.AppendLine(ln);
                    matched++;
                }
            }
            if (matched == 0 && q.Length > 0)
                txtLogView.Text = TrayStrings.F("LogsNoMatches", q);
            else
                txtLogView.Text = sb.ToString();
            lblLogCount.Text = TrayStrings.F("LogsLineCountFmt", matched, currentLogAllLines.Length);
            txtLogView.SelectionStart = txtLogView.TextLength;
            txtLogView.ScrollToCaret();
        }

        // ==================== TAB 4: GUIDE & ABOUT ====================
        Panel BuildGuideAboutTab()
        {
            TableLayoutPanel root = new TableLayoutPanel
            {
                BackColor = TrayPalette.CanvasBg,
                ColumnCount = 1,
                RowCount = 4,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(232)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(62)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(112)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // 2x2 Plain-language guide cards
            TableLayoutPanel guideGrid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.CanvasBg, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 0, 0, Dip(8)) };
            guideGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            guideGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            guideGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            guideGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

            for (int i = 0; i < 4; i++)
            {
                int col = i % 2; int row = i / 2;
                TrayRoundedCard c = new TrayRoundedCard
                {
                    Dock = DockStyle.Fill,
                    CornerRadius = 12f,
                    DrawSoftShadow = false,
                    AccentBarColor = TrayPalette.Primary,
                    AccentBarWidth = 3.5f,
                    Padding = DipPad(16, 10, 14, 10),
                    Margin = col == 0 ? DipPad(0, 0, 5, 6) : DipPad(5, 0, 0, 6)
                };
                TableLayoutPanel ci = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
                ci.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                ci.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(22)));
                ci.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                guideTitles[i] = new Label { Dock = DockStyle.Fill, Font = TrayFonts.BodyMedium, ForeColor = TrayPalette.InkPrimary, BackColor = TrayPalette.Surface, AutoEllipsis = true, UseMnemonic = false };
                guideDescs[i] = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Small, ForeColor = TrayPalette.InkSecondary, BackColor = TrayPalette.Surface, UseMnemonic = false };
                ci.Controls.Add(guideTitles[i], 0, 0);
                ci.Controls.Add(guideDescs[i], 0, 1);
                c.Controls.Add(ci);
                guideGrid.Controls.Add(c, col, row);
            }

            // Quick resource links card
            TrayRoundedCard resCard = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 11f, DrawSoftShadow = false, Padding = DipPad(14, 10, 14, 10), Margin = new Padding(0, 0, 0, Dip(8)) };
            FlowLayoutPanel resRow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.Surface, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };

            btnOpenTutorial = new TrayButton { Variant = TrayButtonVariant.Primary, IconKind = TrayIconKind.Book, AutoSize = true, Margin = DipPad(0, 0, 8, 0) };
            btnOpenTutorial.Click += delegate
            {
                string tut = Path.Combine(Core.InstallRoot, @"MuseBridge\MuseBridge-Tutorial.html");
                if (File.Exists(tut)) { try { Process.Start(tut); } catch { } }
                else MessageBox.Show(TrayStrings.T("GuideTutorialMissing"), TrayStrings.T("AppName"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            btnOpenWorkspace = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.FolderOpen, AutoSize = true, Margin = DipPad(0, 0, 8, 0) };
            btnOpenWorkspace.Click += delegate
            {
                string target = Directory.Exists(Core.SandboxDir) ? Core.SandboxDir : Core.InstallRoot;
                try { if (Directory.Exists(target)) Process.Start(target); } catch { }
            };
            btnOpenInstall = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.FolderOpen, AutoSize = true, Margin = DipPad(0, 0, 8, 0) };
            btnOpenInstall.Click += delegate
            {
                try { if (Directory.Exists(Core.InstallRoot)) Process.Start(Core.InstallRoot); } catch { }
            };
            btnCopyRepoGuide = new TrayButton { Variant = TrayButtonVariant.Secondary, IconKind = TrayIconKind.Copy, AutoSize = true, Margin = DipPad(0, 0, 10, 0) };
            btnCopyRepoGuide.Click += delegate
            {
                try { Clipboard.SetText(Core.RepoUrl); lblGuideFeedback.Text = TrayStrings.T("CopiedFeedback"); } catch { }
            };
            lblGuideFeedback = new Label { AutoSize = true, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.SuccessHover, BackColor = TrayPalette.Surface, Padding = DipPad(2, 8, 0, 0), UseMnemonic = false };

            resRow.Controls.Add(btnOpenTutorial);
            resRow.Controls.Add(btnOpenWorkspace);
            resRow.Controls.Add(btnOpenInstall);
            resRow.Controls.Add(btnCopyRepoGuide);
            resRow.Controls.Add(lblGuideFeedback);
            resCard.Controls.Add(resRow);

            // About & Unofficial notice card
            TrayRoundedCard aboutCard = new TrayRoundedCard { Dock = DockStyle.Fill, CornerRadius = 11f, FillColor = TrayPalette.PrimaryLight, BorderColor = TrayPalette.SandboxCardBorder, AccentBarColor = TrayPalette.Primary, AccentBarWidth = 4f, DrawSoftShadow = false, Padding = DipPad(18, 10, 16, 10), Margin = new Padding(0, 0, 0, Dip(10)) };
            TableLayoutPanel aboutInner = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.PrimaryLight, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            aboutInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            aboutInner.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(22)));
            aboutInner.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(22)));
            aboutInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            lblAboutTitle = new Label { Dock = DockStyle.Fill, Font = TrayFonts.BodyMedium, ForeColor = TrayPalette.PrimaryHover, BackColor = TrayPalette.PrimaryLight, UseMnemonic = false };
            lblAboutMeta = new Label { Dock = DockStyle.Fill, Font = TrayFonts.SmallBold, ForeColor = TrayPalette.InkPrimary, BackColor = TrayPalette.PrimaryLight, AutoEllipsis = true, UseMnemonic = false };
            lblAboutUnofficial = new Label { Dock = DockStyle.Fill, Font = TrayFonts.Small, ForeColor = TrayPalette.InkSecondary, BackColor = TrayPalette.PrimaryLight, UseMnemonic = false };
            aboutInner.Controls.Add(lblAboutTitle, 0, 0);
            aboutInner.Controls.Add(lblAboutMeta, 0, 1);
            aboutInner.Controls.Add(lblAboutUnofficial, 0, 2);
            aboutCard.Controls.Add(aboutInner);

            // Bottom Stop & Exit bar
            TrayRoundedCard exitCard = new TrayRoundedCard { Dock = DockStyle.Top, Height = Dip(60), CornerRadius = 11f, FillColor = TrayPalette.DangerBg, BorderColor = TrayPalette.DangerBorder, AccentBarColor = TrayPalette.Danger, AccentBarWidth = 4f, DrawSoftShadow = false, Padding = DipPad(18, 10, 16, 10), Margin = Padding.Empty };
            TableLayoutPanel exitGrid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = TrayPalette.DangerBg, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            exitGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            exitGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lblExitBarDesc = new Label { Dock = DockStyle.Fill, Font = TrayFonts.BodyMedium, ForeColor = TrayPalette.DangerHover, BackColor = TrayPalette.DangerBg, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
            btnStopExit = new TrayButton { Variant = TrayButtonVariant.Danger, IconKind = TrayIconKind.Power, AutoSize = true, Anchor = AnchorStyles.Right, Margin = DipPad(12, 2, 0, 2) };
            btnStopExit.Click += delegate { if (callbacks.OnRequestExit != null) callbacks.OnRequestExit(); };
            exitGrid.Controls.Add(lblExitBarDesc, 0, 0);
            exitGrid.Controls.Add(btnStopExit, 1, 0);
            exitCard.Controls.Add(exitGrid);

            root.Controls.Add(guideGrid, 0, 0);
            root.Controls.Add(resCard, 0, 1);
            root.Controls.Add(aboutCard, 0, 2);
            root.Controls.Add(exitCard, 0, 3);
            return root;
        }

        public void ApplyLocalization()
        {
            Text = TrayStrings.T("WindowTitle");
            Font = TrayFonts.Body;
            lblBrandTitle.Font = TrayFonts.PageTitle; lblBrandTitle.Text = TrayStrings.T("AppName");
            lblBrandSub.Font = TrayFonts.Small; lblBrandSub.Text = TrayStrings.T("BrandSubtitle");
            btnLang.Text = TrayStrings.T("LangToggle"); btnLang.RefreshThemeFont();

            string[] tabKeys = new string[] { "TabOverview", "TabCheckRepair", "TabConnect", "TabLogs", "TabGuideAbout" };
            for (int i = 0; i < 5; i++) { navButtons[i].Text = TrayStrings.T(tabKeys[i]); navButtons[i].RefreshThemeFont(); }

            // Tab 0
            lblConnTitle.Font = TrayFonts.SmallBold; lblConnTitle.Text = TrayStrings.T("OverviewConnTitle");
            lblEnvTitle.Font = TrayFonts.SmallBold; lblEnvTitle.Text = TrayStrings.T("OverviewEnvTitle");
            lblActionsTitle.Font = TrayFonts.SmallBold; lblActionsTitle.Text = TrayStrings.T("OverviewQuickActions");
            lblIpKey.Font = TrayFonts.SmallBold; lblIpKey.Text = TrayStrings.T("OverviewTailscaleIp");
            lblPortKey.Font = TrayFonts.SmallBold; lblPortKey.Text = TrayStrings.T("OverviewPort");
            lblMachineKey.Font = TrayFonts.SmallBold; lblMachineKey.Text = TrayStrings.T("OverviewMachine");
            lblModeKey.Font = TrayFonts.SmallBold; lblModeKey.Text = TrayStrings.T("OverviewMode");
            lblPrivKey.Font = TrayFonts.SmallBold; lblPrivKey.Text = TrayStrings.T("OverviewPrivilege");
            lblBootKey.Font = TrayFonts.SmallBold; lblBootKey.Text = TrayStrings.T("OverviewBootStart");
            lblRootKey.Font = TrayFonts.SmallBold; lblRootKey.Text = TrayStrings.T("OverviewInstallFolder");
            lblCloseTip.Font = TrayFonts.Small; lblCloseTip.Text = TrayStrings.T("OverviewCloseTip");
            btnOverviewRefresh.Text = TrayStrings.T("BtnRefresh"); btnOverviewRefresh.RefreshThemeFont();
            btnCopyIp.Text = TrayStrings.T("BtnCopyIp"); btnCopyIp.RefreshThemeFont();
            btnRestartJup.Text = TrayStrings.T("BtnRestartJupyter"); btnRestartJup.RefreshThemeFont();
            btnRestartTs.Text = TrayStrings.T("BtnRestartTailscale"); btnRestartTs.RefreshThemeFont();
            btnOpenAdmin.Text = TrayStrings.T("BtnOpenAdmin"); btnOpenAdmin.RefreshThemeFont();
            btnCopyRepoOverview.Text = TrayStrings.T("BtnCopyRepoUrl"); btnCopyRepoOverview.RefreshThemeFont();

            // Tab 1
            if (!fixEverRan && !fixBusy) SetFixStatusBanner("info", TrayStrings.T("FixNotRunYet"));
            lblFixStatus.Font = TrayFonts.BodyMedium;
            btnFixRun.Text = TrayStrings.T("FixBtnRunCheck"); btnFixRun.RefreshThemeFont();
            btnFixRepair.Text = TrayStrings.T("FixBtnRepair"); btnFixRepair.RefreshThemeFont();
            btnFixClean.Text = TrayStrings.T("FixBtnCleanKernels"); btnFixClean.RefreshThemeFont();
            btnFixCopyReport.Text = TrayStrings.T("FixBtnCopyReport"); btnFixCopyReport.RefreshThemeFont();
            btnFixToggleDetail.Text = TrayStrings.T(fixDetailExpanded ? "FixBtnHideDetail" : "FixBtnShowDetail"); btnFixToggleDetail.RefreshThemeFont();
            lblFixDetailTitle.Font = TrayFonts.SmallBold; lblFixDetailTitle.Text = TrayStrings.T("FixDetailHeader");
            RefreshSegmentCardsUi();

            // Tab 2
            lblPairTitle.Font = TrayFonts.CardTitle; lblPairTitle.Text = TrayStrings.T("PairCardTitle");
            lblPairDesc.Font = TrayFonts.Small; lblPairDesc.Text = TrayStrings.T("PairCardDesc");
            btnPairCopyTrigger.Text = TrayStrings.T("PairBtnCopyTrigger"); btnPairCopyTrigger.RefreshThemeFont();
            btnPairRefresh.Text = TrayStrings.T("PairBtnRefresh"); btnPairRefresh.RefreshThemeFont();
            btnPairApprove.Text = TrayStrings.T("PairBtnApprove"); btnPairApprove.RefreshThemeFont();
            btnPairReject.Text = TrayStrings.T("PairBtnReject"); btnPairReject.RefreshThemeFont();
            lblPairCodeCaption.Font = TrayFonts.SmallBold; lblPairCodeCaption.Text = TrayStrings.T("PairCodeCaption");
            lblPairFallbackTitle.Font = TrayFonts.SmallBold; lblPairFallbackTitle.Text = TrayStrings.T("PairFallbackTitle");
            lblPairFallbackNote.Font = TrayFonts.Small; lblPairFallbackNote.Text = TrayStrings.T("PairFallbackNote");
            btnPairOpenFolder.Text = TrayStrings.T("PairBtnOpenPwFolder"); btnPairOpenFolder.RefreshThemeFont();
            lblPairPersistTitle.Font = TrayFonts.SmallBold; lblPairPersistTitle.Text = TrayStrings.T("PairPersistTitle");
            lblPairPersistDesc.Text = TrayStrings.T("PairPersistDesc");
            btnPairCopyPersist.Text = TrayStrings.T("PairBtnCopyPersist"); btnPairCopyPersist.RefreshThemeFont();
            RefreshPairUiState();

            // Tab 3
            lblLogSelect.Font = TrayFonts.SmallBold; lblLogSelect.Text = TrayStrings.T("LogsSelectLabel");
            lblLogFilter.Font = TrayFonts.SmallBold; lblLogFilter.Text = TrayStrings.T("LogsFilterLabel");
            btnLogRefresh.Text = TrayStrings.T("LogsBtnRefresh"); btnLogRefresh.RefreshThemeFont();
            btnLogCopy.Text = TrayStrings.T("LogsBtnCopy"); btnLogCopy.RefreshThemeFont();
            btnLogOpenFolder.Text = TrayStrings.T("LogsBtnOpenFolder"); btnLogOpenFolder.RefreshThemeFont();
            ApplyLogFilter();

            // Tab 4
            for (int i = 0; i < 4; i++)
            {
                guideTitles[i].Font = TrayFonts.BodyMedium; guideTitles[i].Text = TrayStrings.T("GuideCard" + (i + 1) + "Title");
                guideDescs[i].Font = TrayFonts.Small; guideDescs[i].Text = TrayStrings.T("GuideCard" + (i + 1) + "Desc");
            }
            btnOpenTutorial.Text = TrayStrings.T("GuideBtnOpenTutorial"); btnOpenTutorial.RefreshThemeFont();
            btnOpenWorkspace.Text = TrayStrings.T("GuideBtnOpenWorkspace"); btnOpenWorkspace.RefreshThemeFont();
            btnOpenInstall.Text = TrayStrings.T("GuideBtnOpenInstall"); btnOpenInstall.RefreshThemeFont();
            btnCopyRepoGuide.Text = TrayStrings.T("BtnCopyRepoUrl"); btnCopyRepoGuide.RefreshThemeFont();
            lblAboutTitle.Font = TrayFonts.BodyMedium; lblAboutTitle.Text = TrayStrings.T("AboutSectionTitle");
            string modeLabel = Core.Sandbox ? TrayStrings.T("ModeSandboxLabel") : TrayStrings.T("ModeFullLabel");
            lblAboutMeta.Font = TrayFonts.SmallBold; lblAboutMeta.Text = TrayStrings.F("AboutMetaFmt", Core.BuildCommit, modeLabel);
            lblAboutUnofficial.Font = TrayFonts.Small; lblAboutUnofficial.Text = TrayStrings.T("AboutUnofficialBody");
            lblExitBarDesc.Font = TrayFonts.BodyMedium; lblExitBarDesc.Text = TrayStrings.T("ExitBarDesc");
            btnStopExit.Text = TrayStrings.T("BtnStopAndExit"); btnStopExit.RefreshThemeFont();

            RefreshOverview();
        }

        // ==================== INTERNAL TEST HOOKS ====================
        internal int TestCurrentTabIndex { get { return currentTabIndex; } }
        internal bool TestIsHiddenToTray { get { return hiddenToTray && !Visible; } }
        internal void TestSelectTab(int index) { SelectTab(index); }
        internal void TestToggleLanguage()
        {
            TrayStrings.SetLanguage(TrayStrings.CurrentLang == "zh-TW" ? "en" : "zh-TW");
            ApplyLocalization();
        }
        internal void TestSimulateOverviewState(string state, string ip, bool listening)
        {
            liveState = state;
            liveOverrideIp = ip;
            liveOverrideListening = listening;
            RefreshOverview();
        }
        internal void TestSimulateCheckSegments(string[][] rows, bool expandDetail, string rawDiag)
        {
            fixEverRan = true;
            ClearFixOutput();
            bool anyFail = false;
            foreach (string[] r in rows)
            {
                if (r.Length >= 3)
                {
                    if (r[1] == "FAIL") anyFail = true;
                    UpdateSegment(r[0], r[1], r[2]);
                }
            }
            if (!string.IsNullOrEmpty(rawDiag)) AppendFixOutput(rawDiag);
            RefreshSegmentCardsUi();
            SetFixStatusBanner(anyFail ? "fail" : "pass", TrayStrings.T(anyFail ? "FixHasFail" : "FixAllPass"));
            SetFixDetailExpanded(expandDetail);
        }
        internal void TestSimulatePairIncoming(string triggerText, string code, string peer)
        {
            pairState = "incoming";
            pairLastCode = code;
            pairLastPeer = peer;
            txtPairTrigger.Text = triggerText;
            RefreshPairUiState();
        }
        internal void TestSetLogLinesAndFilter(string[] rawLines, string filterText)
        {
            string[] masked = new string[rawLines.Length];
            for (int i = 0; i < rawLines.Length; i++) masked[i] = Core.MaskSecrets(rawLines[i]);
            currentLogAllLines = masked;
            currentLogMissing = false;
            txtLogFilter.Text = filterText ?? "";
            ApplyLogFilter();
        }
        internal string TestGetDisplayedLogText() { return txtLogView != null ? txtLogView.Text : ""; }
        internal void TestSimulateUserClose()
        {
            FormClosingEventArgs args = new FormClosingEventArgs(CloseReason.UserClosing, false);
            OnCompanionFormClosing(this, args);
        }
        internal bool TestSimulateEscapeKey()
        {
            Message m = new Message();
            return ProcessCmdKey(ref m, Keys.Escape);
        }
        internal void TestRefreshLogsFromDisk(string logFileName, string filterText)
        {
            for (int i = 0; i < cboLogFile.Items.Count; i++)
            {
                if (string.Equals(cboLogFile.Items[i] as string, logFileName, StringComparison.OrdinalIgnoreCase))
                {
                    cboLogFile.SelectedIndex = i;
                    break;
                }
            }
            txtLogFilter.Text = filterText ?? "";
            RefreshLogs();
        }
        internal void TestStartLoopbackPairingServer(string password, out int port, out string sessionId)
        {
            StopPairingServer();
            TrayHandoffServer createdServer = new TrayHandoffServer("100.64.9.10", 0, Core.Port, Core.Mode, Environment.MachineName, Core.BuildCommit, password, 60, false, true);
            handoffServer = createdServer;
            createdServer.IncomingRequest += delegate(string code, string peer)
            {
                SafeInvokeUi(delegate
                {
                    if (handoffServer != createdServer) return;
                    pairState = "incoming";
                    pairLastCode = code;
                    pairLastPeer = peer;
                    RefreshPairUiState();
                });
            };
            createdServer.CompletedOnce += delegate
            {
                SafeInvokeUi(delegate
                {
                    if (handoffServer != createdServer) return;
                    handoffServer = null;
                    pairState = "done";
                    RefreshPairUiState();
                });
            };
            createdServer.Expired += delegate
            {
                SafeInvokeUi(delegate
                {
                    if (handoffServer != createdServer) return;
                    handoffServer = null;
                    if (pairState == "waiting" || pairState == "incoming" || pairState == "approved")
                    {
                        pairState = "idle";
                        RefreshPairUiState();
                    }
                });
            };
            createdServer.Start();
            pairState = "waiting";
            pairErrorDetail = "";
            txtPairTrigger.Text = createdServer.TriggerSentence;
            RefreshPairUiState();
            port = createdServer.ListenPort;
            sessionId = createdServer.SessionId;
        }
        internal void TestClickPairApprove() { if (btnPairApprove != null && btnPairApprove.Enabled) btnPairApprove.PerformClick(); }
        internal void TestClickPairReject() { if (btnPairReject != null && btnPairReject.Enabled) btnPairReject.PerformClick(); }
        internal bool TestPairHasActiveServer { get { return handoffServer != null; } }
        internal string TestPairState { get { return pairState ?? ""; } }
        internal bool TestPairCopyEnabled { get { return btnPairCopyTrigger != null && btnPairCopyTrigger.Enabled; } }
        internal bool TestPairApproveEnabled { get { return btnPairApprove != null && btnPairApprove.Enabled; } }
        internal string TestPairStartStopText { get { return btnPairStartStop != null ? btnPairStartStop.Text : ""; } }
    }
}
