// WizardForm.cs - The window of MuseUnleashed-Setup.exe.
// Welcome -> (choose an action) -> access mode -> progress -> connect Muse -> done. The steps shown at the
// top follow the chosen action. The look comes from the shared UiTheme.cs, UiLayout.cs, and UiControls.cs
// in MuseBridge\, which the Companion App uses too. Translated text lives in UiStrings.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.AccessControl;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MuseUi;

namespace MuseUnleashedSetup
{
    static class WizardPage
    {
        public const int Welcome = 0;
        public const int Choose = 1;
        public const int Mode = 2;
        public const int Google = 3;
        public const int Uninstall = 4;
        public const int Progress = 5;
        public const int Pairing = 6;
        public const int Finish = 7;
    }

    // Checking the PC takes a few seconds. Without this window nothing would show that Setup has started.
    class StartupForm : UiWindow
    {
        // Checking takes a moment on most PCs. A window that only flashes looks like a fault, so it stays
        // until the logo has been painted once.
        const int ShownAtLeast = 1200;

        PreflightReport report;
        readonly UiProgressBar bar;

        internal static bool TestStayOpen = false; // Shows the window without checking the PC.

        internal StartupForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Text = UiStrings.T("WindowTitle");
            Icon = UiLogo.CreateWindowIcon();
            ClientSize = new Size(UiScale.Px(430), UiScale.Px(140));
            UiRow row = new UiRow(26f);
            row.Dock = DockStyle.Fill;
            row.BackColor = UiColors.Surface;
            row.Padding = UiScale.Pad(32, 20, 28, 20);
            row.Add(new UiMarkBox(UiMarkStyle.Painted, UiMark.Red, 104f));
            UiStack texts = row.Add(new UiStack(14f));
            texts.Add(new UiLabel(UiStrings.T("Starting"), UiFont.Heading));
            bar = texts.Add(new UiProgressBar());
            row.Stretch = texts;
            Controls.Add(row);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            bar.Track(0, Preflight.RunSteps, 1.5);
            if (TestStayOpen) return;
            Stopwatch shown = Stopwatch.StartNew();
            Thread t = new Thread((ThreadStart)delegate
            {
                PreflightReport found = Preflight.Run(delegate(int done) { OnUi(delegate { bar.Track(done, Preflight.RunSteps, 1.5); }); });
                OnUi(delegate { bar.Track(Preflight.RunSteps, Preflight.RunSteps, 1.5); });
                Thread.Sleep((int)Math.Max(0, ShownAtLeast - shown.ElapsedMilliseconds));
                OnUi(delegate { report = found; Close(); });
            });
            t.IsBackground = true;
            t.Start();
        }

        void OnUi(Action action)
        {
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { } // The window was closed first.
        }

        // Returns null when the user closed the window before the check was done.
        public static PreflightReport RunPreflight()
        {
            using (StartupForm f = new StartupForm())
            {
                Application.Run(f);
                return f.report;
            }
        }
    }

    class WizardForm : UiWindow
    {
        readonly PreflightReport preflight;
        readonly InstallEngine engine = new InstallEngine();
        readonly InstallOptions options = new InstallOptions();
        InstallOutcome lastOutcome;
        volatile bool engineRunning;
        int currentPage;

        // Frame
        readonly Icon appIcon;
        readonly ToolTip tips = new ToolTip();
        readonly List<Action> pageTexts = new List<Action>();
        Action pageRefresh;
        UiStack root, body;
        UiRow head, langRow, footer;
        UiLabel header;
        string headerKey = "";
        UiStepper stepper;
        Panel host;
        UiScrollPage page;
        UiButton btnBack, btnNext, btnCancel;
        string nextKey = "BtnNext";
        readonly Dictionary<string, UiButton> langButtons = new Dictionary<string, UiButton>();

        // Welcome
        UiButton btnCopyUrl;
        UiLabel lblRepoUrl;

        // Choose an action
        SetupAction choice = SetupAction.Update;
        bool pickedByUser, syncingChoice, showAllDespiteInterrupt, showMore;
        UiBanner chooseBanner;
        UiButton btnRecheck;
        UiProgressBar healthBar;
        readonly Dictionary<SetupAction, UiOption> actionOptions = new Dictionary<SetupAction, UiOption>();
        ExistingHealthReport health;
        bool healthRunning, healthStarted;
        int healthRun, healthFinished, healthTotal;
        DateTime healthStepStarted;

        // Access mode and folders. chosenMode stays "" until the user decides.
        string chosenMode = "";
        string modeProblem = "";
        string modeProblemDetail = "";
        UiOption optFull, optStandard;
        UiInput boxInstall, boxWorkspace, boxPort;
        UiButton btnBrowseInstall;
        UiRow rowWorkspace;
        UiCheck chkSkipBoot;
        UiLabel lblModeProblem;

        // Optional add-ons and uninstall
        UiCheck chkAgy, chkGemini, chkStudio;
        UiCheck chkRuntime, chkWorkspace, chkBackups;

        // Progress
        class StepRow
        {
            public string Id;
            public string Status = "WAIT";
            public string Detail = "";
            public UiStepItem Item = new UiStepItem();
        }

        readonly List<StepRow> steps = new List<StepRow>();
        readonly List<string> logLines = new List<string>();
        UiBanner progressBanner;
        UiProgressBar progressBar;
        UiLabel lblTechnical;
        UiStepList stepList;
        UiButton btnCopyError, btnLog;
        UiTextArea logView;
        bool logShown;
        string activeStep = "";
        int pulse;
        System.Windows.Forms.Timer pulseTimer;

        // Connect Muse
        string pairState = "idle";
        UiPairing pairing;
        PairingServer pairingServer, closingPairing;
        volatile PairingServer startedPairing;
        static readonly object pairGate = new object();
        int pairRun;
        string pairCode = "", pairPeer = "", pairErrorKey = "", pairErrorArg = "";
        DateTime pairExpires;
        bool handoffReleased, handoffFromFinish;

        // Finish
        UiButton btnPairAgain;

        // Lets the automated checks lay the window out for a smaller screen than the real one.
        internal static Size TestScreen = Size.Empty;

        public WizardForm(PreflightReport preflightReport)
        {
            preflight = preflightReport;
            options.InteractiveUser = preflight.InteractiveUser;
            options.InteractiveUserSid = preflight.InteractiveUserSid;
            options.InteractiveUserProfile = preflight.InteractiveUserProfile;
            ResetOptions();
            if (preflight.InterruptedCheckpointFound) choice = SetupAction.ResumeInterrupted;

            AutoScaleMode = AutoScaleMode.None;
            Size area = !TestScreen.IsEmpty ? TestScreen
                : (Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea.Size : new Size(1920, 1040));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Size = new Size(Math.Min(UiScale.Px(920), area.Width), Math.Min(UiScale.Px(796), area.Height));
            MinimumSize = Size;
            MaximumSize = Size;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = UiColors.Canvas;
            appIcon = UiLogo.CreateWindowIcon();
            Icon = appIcon;
            FormClosing += OnClosingForm;

            using (UiLayout.Batch()) BuildFrame();
            ShowPage(WizardPage.Welcome);
        }

        // ==================== WINDOW ====================
        void OnClosingForm(object sender, FormClosingEventArgs e)
        {
            if (engineRunning && !Ask("ConfirmClose")) { e.Cancel = true; return; }
            StopTimers();
            StopPairing(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                healthRun++;
                StopTimers();
                StopPairing(true);
                tips.Dispose();
                appIcon.Dispose();
            }
            base.Dispose(disposing);
        }

        void StopTimers()
        {
            if (pulseTimer != null) { pulseTimer.Dispose(); pulseTimer = null; }
        }

        void OnUi(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(delegate { if (!IsDisposed) action(); })); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        bool Ask(string key, params object[] args)
        {
            return MessageBox.Show(this, UiStrings.F(key, args), UiStrings.T("WindowTitle"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        static void OpenPath(string path)
        {
            try { if (Directory.Exists(path)) Process.Start(path); } catch { }
        }

        static void CopyText(string text, UiButton button)
        {
            button.Copy(text, UiStrings.T("BtnCopied"), UiStrings.T("BtnCopyFailed"));
        }

        // ==================== FRAME ====================
        void BuildFrame()
        {
            root = new UiStack(0f);
            root.Dock = DockStyle.Fill;
            root.BackColor = UiColors.Surface;

            head = root.Add(new UiRow(14f));
            head.Padding = UiScale.Pad(24, 14, 20, 4);
            head.Add(new UiMarkBox(UiMarkStyle.Solid, UiMark.Black, 56f));
            header = head.Add(new UiLabel("", UiFont.Title));
            head.Stretch = header;
            langRow = head.Add(new UiRow(2f));
            foreach (string code in UiStrings.Languages)
            {
                string lang = code;
                UiButton b = langRow.Add(new UiButton(UiStrings.NameOf(lang), UiButtonKind.Quiet));
                b.Small = true;
                b.FontLanguage = lang;
                b.Click += delegate { SelectLanguage(lang); };
                langButtons[lang] = b;
            }
            UiRow stepRow = root.Add(new UiRow());
            stepRow.Padding = UiScale.Pad(24, 8, 24, 12);
            stepper = stepRow.Add(new UiStepper());
            stepRow.Stretch = stepper;
            root.Add(new UiHairline());

            host = root.Add(new Panel());
            host.Margin = Padding.Empty;
            host.BackColor = UiColors.Canvas;
            root.Fill = host;

            root.Add(new UiHairline());
            footer = root.Add(new UiRow(10f));
            footer.Padding = UiScale.Pad(24, 14, 24, 14);
            btnCancel = footer.Add(new UiButton("", UiButtonKind.Secondary));
            btnCancel.Click += delegate { Close(); };
            footer.Stretch = footer.Add(new UiLabel("", UiFont.Body));
            btnBack = footer.Add(new UiButton("", UiButtonKind.Secondary));
            btnBack.Click += delegate { GoBack(); };
            btnNext = footer.Add(new UiButton("", UiButtonKind.Primary));
            btnNext.MinimumSize = new Size(UiScale.Px(120), 0);
            btnNext.Click += delegate { GoNext(); };
            Controls.Add(root);
            CancelButton = btnCancel;
        }

        // Remembers which text a control shows, so a language change updates every one of them.
        T Say<T>(T control, string key) where T : Control
        {
            pageTexts.Add(delegate { control.Text = UiStrings.T(key); });
            return control;
        }

        UiButton NewButton(string key, UiButtonKind kind, UiIcon icon, Action onClick)
        {
            UiButton b = Say(new UiButton("", kind, icon), key);
            b.Click += delegate { onClick(); };
            return b;
        }

        void SetFooter(bool back, string key, UiButtonKind kind, bool enabled)
        {
            nextKey = key;
            btnNext.Kind = kind;
            btnNext.Enabled = enabled;
            btnNext.Text = UiStrings.T(key);
            UiLayout.SetShown(btnBack, back);
            UiLayout.SetShown(btnCancel, currentPage != WizardPage.Finish);
        }

        void ShowPage(int number)
        {
            StopTimers();
            currentPage = number;
            pageTexts.Clear();
            pageRefresh = null;
            actionOptions.Clear();
            btnPairAgain = null;
            optFull = optStandard = null;
            pairing = null;
            UiScrollPage old = page;
            using (UiLayout.Batch())
            {
                page = new UiScrollPage(12f);
                page.Padding = UiScale.Pad(24, 16, 24, 16);
                page.Dock = DockStyle.Fill;
                body = page.Body;
                AcceptButton = btnNext;
                switch (number)
                {
                    case WizardPage.Welcome: BuildWelcome(); break;
                    case WizardPage.Choose: BuildChoose(); break;
                    case WizardPage.Mode: BuildMode(); break;
                    case WizardPage.Google: BuildGoogle(); break;
                    case WizardPage.Uninstall: BuildUninstall(); break;
                    case WizardPage.Progress: BuildProgress(); break;
                    case WizardPage.Pairing: BuildPairing(); break;
                    case WizardPage.Finish: BuildFinish(); break;
                }
                UiLayout.SetShown(langRow, number == WizardPage.Welcome);
                host.Controls.Add(page);
                if (old != null) host.Controls.Remove(old);
                RefreshTexts();
            }
            // The click that got us here may still be running inside the old page.
            if (old != null)
            {
                if (IsHandleCreated) BeginInvoke(new Action(old.Dispose));
                else old.Dispose();
            }
            Control first = FirstChoice();
            if (first != null) ActiveControl = first;
            else if (btnNext.Enabled) ActiveControl = btnNext;
        }

        // Where the keyboard starts. Landing on a choice never selects it (see UiOption).
        Control FirstChoice()
        {
            UiOption o;
            if (currentPage == WizardPage.Choose && actionOptions.TryGetValue(choice, out o)) return o;
            if (currentPage == WizardPage.Mode) return optStandard.Checked ? optStandard : optFull;
            return null;
        }

        void RefreshTexts()
        {
            using (UiLayout.Batch())
            {
                Text = UiStrings.T("WindowTitle");
                header.Text = UiStrings.T(headerKey);
                btnBack.Text = UiStrings.T("BtnBack");
                btnCancel.Text = UiStrings.T("BtnCancel");
                btnNext.Text = UiStrings.T(nextKey);
                foreach (KeyValuePair<string, UiButton> b in langButtons) b.Value.Selected = b.Key == UiStrings.CurrentLang;
                foreach (Action a in pageTexts) a();
                if (pageRefresh != null) pageRefresh();
                RefreshStepper();
                UiLayout.Reflow(root);
                UiLayout.Reflow(page.Body);
            }
        }

        void SelectLanguage(string lang)
        {
            UiStrings.SetLanguage(lang);
            RefreshTexts();
            Invalidate(true);
        }

        // ==================== WHICH STEPS LIE AHEAD ====================
        static bool NeedsPairing(SetupAction a)
        {
            return a == SetupAction.FreshInstall || a == SetupAction.FreshOverwrite || a == SetupAction.RotatePassword || a == SetupAction.ConnectMuse;
        }

        // What is really being done: a resumed setup continues the action it was interrupted in.
        SetupAction EffectiveAction()
        {
            return options.Action == SetupAction.ResumeInterrupted ? options.ResumeOriginalAction : options.Action;
        }

        bool PairingFollows
        {
            get { return NeedsPairing(EffectiveAction()) || (options.Action == SetupAction.ResumeInterrupted && options.ResumeNeedsHandoff); }
        }

        bool HasChoosePage { get { return preflight.ExistingInstallFound || preflight.InterruptedCheckpointFound; } }

        static bool IsPhase(string phase, string wanted) { return string.Equals(phase, wanted, StringComparison.OrdinalIgnoreCase); }

        void RefreshStepper()
        {
            bool undecided = currentPage <= WizardPage.Choose;
            SetupAction action = !undecided ? options.Action : (HasChoosePage ? choice : SetupAction.FreshInstall);
            bool resume = action == SetupAction.ResumeInterrupted;
            SetupAction real = action;
            bool pairingOnly = action == SetupAction.ConnectMuse;
            if (resume)
            {
                SetupCheckpoint cp = preflight.InterruptedCheckpoint;
                real = undecided ? ParseAction(cp != null ? cp.Action : "") : options.ResumeOriginalAction;
                pairingOnly = IsPhase(undecided ? (cp != null ? cp.Phase : "") : options.ResumeFromPhase, "handoff");
            }

            List<int> path = new List<int>();
            path.Add(WizardPage.Welcome);
            if (HasChoosePage || currentPage == WizardPage.Choose) path.Add(WizardPage.Choose);
            if (!resume && (real == SetupAction.FreshInstall || real == SetupAction.FreshOverwrite || real == SetupAction.SwitchMode)) path.Add(WizardPage.Mode);
            if (!resume && real == SetupAction.ManageGooglePack) path.Add(WizardPage.Google);
            if (!resume && real == SetupAction.Uninstall) path.Add(WizardPage.Uninstall);
            if (!pairingOnly) path.Add(WizardPage.Progress);
            if (NeedsPairing(real) || pairingOnly || handoffFromFinish || currentPage == WizardPage.Pairing) path.Add(WizardPage.Pairing);
            path.Add(WizardPage.Finish);

            string[] labels = new string[path.Count];
            for (int i = 0; i < labels.Length; i++)
            {
                string key;
                switch (path[i])
                {
                    case WizardPage.Welcome: key = "StepWelcome"; break;
                    case WizardPage.Choose: key = "StepChoose"; break;
                    case WizardPage.Mode: key = "StepMode"; break;
                    case WizardPage.Google: key = "StepGoogle"; break;
                    case WizardPage.Uninstall: key = "StepUninstall"; break;
                    case WizardPage.Progress: key = "StepRun_" + real; break;
                    case WizardPage.Pairing: key = "StepConnect"; break;
                    default: key = "StepFinish"; break;
                }
                labels[i] = UiStrings.T(key);
            }
            bool failed = currentPage == WizardPage.Progress && lastOutcome != null && !lastOutcome.Success;
            stepper.SetSteps(labels, Math.Max(0, path.IndexOf(currentPage)), failed);
        }

        // ==================== OPTIONS ====================
        static SetupAction ParseAction(string name)
        {
            SetupAction a;
            if (!Enum.TryParse((name ?? "").Trim(), true, out a) || a == SetupAction.ResumeInterrupted || a == SetupAction.ConnectMuse)
                return SetupAction.FreshInstall;
            return a;
        }

        void ResetOptions()
        {
            options.ElevatedAccountMismatch = preflight.ElevatedAccountMismatch;
            if (preflight.ExistingInstallFound)
            {
                options.InstallRoot = preflight.ExistingInstallRoot;
                options.Mode = string.IsNullOrEmpty(preflight.ExistingMode) ? "full" : preflight.ExistingMode;
                options.SandboxDir = preflight.ExistingSandboxDir;
                options.Port = preflight.ExistingPort > 0 ? preflight.ExistingPort : 8888;
                options.HasBootTask = preflight.ExistingHasBootTask;
                options.IsLegacyMigration = preflight.IsLegacyMuseForWindows;
                options.PreserveUserStoppedFlag = preflight.ExistingUserStopped;
                options.GooglePackEnabled = preflight.ExistingGooglePackEnabled;
                options.GoogleChannels = new List<string>(preflight.ExistingGoogleChannels);
            }
            else if (preflight.InterruptedCheckpointFound && preflight.InterruptedCheckpoint != null)
            {
                CopyCheckpointSettings(preflight.InterruptedCheckpoint);
            }
            options.ResumeCompletedSteps = new List<string>();
            options.ResumeFromPhase = "";
            options.ResumeNeedsHandoff = false;
            options.ResumeOriginalAction = SetupAction.FreshInstall;
        }

        void CopyCheckpointSettings(SetupCheckpoint cp)
        {
            options.InstallRoot = !string.IsNullOrWhiteSpace(cp.InstallRoot) ? cp.InstallRoot : @"C:\MuseUnleashed";
            options.Mode = string.IsNullOrWhiteSpace(cp.Mode) ? "full" : cp.Mode;
            options.SandboxDir = cp.SandboxDir ?? "";
            options.Port = (cp.Port >= 1024 && cp.Port <= 65535) ? cp.Port : 8888;
            options.HasBootTask = cp.HasBootTask;
            options.IsLegacyMigration = cp.IsLegacyMigration;
            options.PreserveUserStoppedFlag = cp.PreserveUserStoppedFlag;
            options.GooglePackEnabled = cp.GooglePackEnabled;
            options.GoogleChannels = cp.GoogleChannels != null ? new List<string>(cp.GoogleChannels) : new List<string>();
        }

        void ResumeFrom(SetupAction action, IEnumerable<string> completed, string phase, bool needsHandoff)
        {
            options.Action = SetupAction.ResumeInterrupted;
            options.ResumeOriginalAction = action;
            options.ResumeCompletedSteps = new List<string>(completed);
            options.ResumeFromPhase = phase;
            options.ResumeNeedsHandoff = needsHandoff || NeedsPairing(action);
        }

        void ResumeCheckpoint()
        {
            ResetOptions();
            SetupCheckpoint cp = preflight.InterruptedCheckpoint ?? new SetupCheckpoint();
            CopyCheckpointSettings(cp);
            options.RemoveRuntimeData = cp.RemoveRuntimeData;
            options.RemoveWorkspaceData = cp.RemoveWorkspaceData;
            options.RemoveBackups = cp.RemoveBackups;
            ResumeFrom(ParseAction(cp.Action), cp.CompletedSteps ?? new List<string>(), string.IsNullOrEmpty(cp.Phase) ? "installing" : cp.Phase, cp.NeedsHandoff);
        }

        // ==================== WELCOME ====================
        static string ModeName(string mode)
        {
            return UiStrings.T(string.Equals(mode, "sandbox", StringComparison.OrdinalIgnoreCase) ? "ModeStandard" : "ModeFull");
        }

        UiRow AddNote(UiContainer parent, UiIcon icon, Func<string> text)
        {
            UiRow row = parent.Add(new UiRow(9f));
            row.AlignTop = true;
            UiRow mark = new UiRow(); // Centers the icon on the first line of text.
            mark.Padding = UiScale.Pad(0, 2, 0, 0);
            mark.Add(new UiIconBox(icon, 16f, UiColors.Primary));
            row.Add(mark);
            UiLabel label = row.Add(new UiLabel("", UiFont.Body, icon == UiIcon.WarnCircle ? UiColors.Ink : UiColors.InkSoft));
            row.Stretch = label;
            pageTexts.Add(delegate { label.Text = text(); });
            return row;
        }

        string BlockingText()
        {
            List<string> all = new List<string>();
            if (!preflight.ArchitectureSupported) all.Add(UiStrings.F("BlockArch", preflight.Architecture));
            if (!preflight.IsAdmin) all.Add(UiStrings.T("BlockAdmin"));
            if (preflight.FreeDiskMbSystemDrive > 0 && preflight.FreeDiskMbSystemDrive < Preflight.MinFreeDiskMb)
                all.Add(UiStrings.F("BlockDisk", preflight.FreeDiskMbSystemDrive, Preflight.MinFreeDiskMb));
            // Never leave the reason out, even if a new check has no translation yet.
            return string.Join("\n", (all.Count >= preflight.BlockingErrors.Count ? all : preflight.BlockingErrors).ToArray());
        }

        void BuildWelcome()
        {
            headerKey = "WelcomeTitle";
            SetFooter(false, "BtnNext", UiButtonKind.Primary, preflight.CanProceed);

            if (!preflight.CanProceed || preflight.InterruptedCheckpointFound)
            {
                UiBanner notice = body.Add(new UiBanner());
                pageTexts.Add(delegate
                {
                    if (!preflight.CanProceed) notice.Set(UiTone.Danger, UiStrings.T("BlockedTitle"), BlockingText());
                    else notice.Set(UiTone.Warn, UiStrings.T("InterruptedTitle"), UiStrings.T("InterruptedBody"));
                });
            }
            UiRow lead = body.Add(new UiRow(20f));
            lead.Padding = UiScale.Pad(4, 0, 4, 0);
            lead.Stretch = lead.Add(Say(new UiLabel("", UiFont.Heading), "WelcomeLead"));

            UiColumns pair = null;
            // With a notice at the top the user has seen this before, or cannot install at all.
            if (preflight.CanProceed && !preflight.InterruptedCheckpointFound)
            {
                UiCard what = body.Add(new UiCard(14f));
                what.Add(Say(new UiLabel("", UiFont.BodyStrong), "WelcomeWhat"));
                UiIcon[] icons = new UiIcon[] { UiIcon.Folder, UiIcon.Shield, UiIcon.Lock, UiIcon.Sparkle };
                for (int i = 0; i < 4; i++)
                {
                    if (i % 2 == 0) pair = what.Add(new UiColumns(24f, 1f, 1f));
                    UiFeature f = pair.Add(new UiFeature(icons[i], "", ""));
                    Say(f.Title, "Feat" + (i + 1) + "Title");
                    Say(f.Body, "Feat" + (i + 1) + "Body");
                }
            }

            UiCard pc = body.Add(new UiCard(7f));
            pc.Add(Say(new UiLabel("", UiFont.BodyStrong), "CheckTitle"));
            List<KeyValuePair<UiIcon, Func<string>>> facts = new List<KeyValuePair<UiIcon, Func<string>>>();
            if (preflight.ArchitectureSupported) facts.Add(new KeyValuePair<UiIcon, Func<string>>(UiIcon.CheckCircle, delegate { return UiStrings.T("CheckOs"); }));
            if (preflight.IsAdmin) facts.Add(new KeyValuePair<UiIcon, Func<string>>(UiIcon.CheckCircle, delegate { return UiStrings.T("CheckAdmin"); }));
            if (preflight.FreeDiskMbSystemDrive >= Preflight.MinFreeDiskMb)
                facts.Add(new KeyValuePair<UiIcon, Func<string>>(UiIcon.CheckCircle, delegate { return UiStrings.F("CheckDisk", preflight.FreeDiskMbSystemDrive / 1024.0); }));
            facts.Add(new KeyValuePair<UiIcon, Func<string>>(preflight.OfficialMuseInstalled ? UiIcon.CheckCircle : UiIcon.InfoCircle,
                delegate { return UiStrings.T(preflight.OfficialMuseInstalled ? "CheckMuseYes" : "CheckMuseNo"); }));
            for (int i = 0; i < facts.Count; i++)
            {
                if (i % 2 == 0) pair = pc.Add(new UiColumns(24f, 1f, 1f));
                AddNote(pair, facts[i].Key, facts[i].Value);
            }
            if (preflight.ExistingInstallFound)
                AddNote(pc, UiIcon.InfoCircle, delegate { return UiStrings.F(preflight.IsLegacyMuseForWindows ? "CheckLegacy" : "CheckExisting", preflight.ExistingInstallRoot); });
            if (preflight.ElevatedAccountMismatch) AddNote(pc, UiIcon.WarnCircle, delegate { return UiStrings.F("WarnAccount", preflight.InteractiveUser); });
            if (preflight.ExistingSettingsCorrupt) AddNote(pc, UiIcon.WarnCircle, delegate { return UiStrings.T("WarnSettings"); });
            if (preflight.LegacySeedConflict) AddNote(pc, UiIcon.WarnCircle, delegate { return UiStrings.F("WarnSeed", preflight.LegacySeedDetails); });
            else if (preflight.Port8888InUse && !preflight.Port8888IsOurJupyter) AddNote(pc, UiIcon.WarnCircle, delegate { return UiStrings.F("WarnPort", preflight.Port8888Owner); });
            if (preflight.PolicyBlocksScripts) AddNote(pc, UiIcon.WarnCircle, delegate { return UiStrings.T("WarnPolicy"); });

            UiCard link = body.Add(new UiCard(0f));
            link.Padding = UiScale.Pad(20, 12, 16, 12);
            UiRow row = link.Add(new UiRow(16f));
            UiStack texts = row.Add(new UiStack(2f));
            texts.Add(Say(new UiLabel("", UiFont.BodyStrong), "LinkTitle"));
            texts.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkSoft), "LinkBody"));
            lblRepoUrl = texts.Add(new UiLabel(BuildInfo.RepoUrl, UiFont.Small, UiColors.Primary));
            row.Stretch = texts;
            btnCopyUrl = row.Add(Say(new UiButton("", UiButtonKind.Secondary, UiIcon.Copy), "BtnCopyUrl"));
            btnCopyUrl.Click += delegate { CopyText(BuildInfo.RepoUrl, btnCopyUrl); };

            UiStack legal = body.Add(new UiStack(0f));
            legal.Padding = UiScale.Pad(4, 0, 4, 0);
            legal.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkMuted), "Unofficial"));
        }

        // ==================== CHOOSE AN ACTION ====================
        bool RecoveryView { get { return preflight.InterruptedCheckpointFound && !showAllDespiteInterrupt; } }

        UiOption AddAction(UiStack list, SetupAction action, string titleKey, string bodyKey)
        {
            UiOption o = list.Add(new UiOption("", ""));
            pageTexts.Add(delegate { o.Text = UiStrings.T(titleKey); o.Description = UiStrings.T(bodyKey); });
            o.Checked = action == choice;
            o.CheckedChanged += delegate
            {
                if (!o.Checked || syncingChoice) return;
                pickedByUser = true;
                choice = action;
                RefreshStepper();
            };
            actionOptions[action] = o;
            return o;
        }

        void BuildChoose()
        {
            bool recovery = RecoveryView;
            headerKey = recovery ? "InterruptedTitle" : "ChooseTitle";
            SetFooter(true, "BtnNext", UiButtonKind.Primary, true);
            chooseBanner = body.Add(new UiBanner());
            healthBar = chooseBanner.Add(new UiProgressBar(), 12f);
            UiLayout.SetShown(healthBar, false);
            btnRecheck = null;

            SetupAction[] offered = recovery
                ? new SetupAction[] { SetupAction.ResumeInterrupted, SetupAction.FreshOverwrite, SetupAction.Uninstall }
                : showMore
                    ? new SetupAction[] { SetupAction.RotatePassword, SetupAction.FreshOverwrite, SetupAction.ManageGooglePack }
                    : new SetupAction[] { SetupAction.Update, SetupAction.ConnectMuse, SetupAction.SwitchMode, SetupAction.Uninstall };
            if (Array.IndexOf(offered, choice) < 0) choice = !recovery && !showMore ? RecommendedAction() : offered[0];

            UiStack list = body.Add(new UiStack(8f));
            foreach (SetupAction a in offered)
            {
                switch (a)
                {
                    case SetupAction.ResumeInterrupted: AddAction(list, a, "ActResumeTitle", ResumeBodyKey()); break;
                    case SetupAction.Update: AddAction(list, a, "ActUpdateTitle", "ActUpdateBody"); break;
                    case SetupAction.ConnectMuse: AddAction(list, a, "ActConnectTitle", "ActConnectBody"); break;
                    case SetupAction.SwitchMode: AddAction(list, a, "ActSwitchTitle", "ActSwitchBody"); break;
                    case SetupAction.RotatePassword: AddAction(list, a, "ActRotateTitle", "ActRotateBody"); break;
                    case SetupAction.FreshOverwrite: AddAction(list, a, "ActOverwriteTitle", "ActOverwriteBody"); break;
                    case SetupAction.ManageGooglePack: AddAction(list, a, "ActGoogleTitle", "ActGoogleBody"); break;
                    case SetupAction.Uninstall:
                        AddAction(list, a, recovery ? "ActAbortTitle" : "ActUninstallTitle", recovery ? "ActAbortBody" : "ActUninstallBody");
                        break;
                }
            }

            UiRow links = body.Add(new UiRow());
            if (!recovery)
            {
                btnRecheck = chooseBanner.Row.Add(NewButton("BtnRecheck", UiButtonKind.Quiet, UiIcon.Refresh, delegate { StartHealthCheck(true); }));
                btnRecheck.Small = true;
                links.Add(NewButton(showMore ? "BtnLess" : "BtnMore", UiButtonKind.Quiet, showMore ? UiIcon.ChevronLeft : UiIcon.ChevronRight,
                    delegate { showMore = !showMore; ShowPage(WizardPage.Choose); })).IconRight = !showMore;
            }
            if (preflight.InterruptedCheckpointFound && (preflight.ExistingInstallFound || !recovery))
                links.Add(NewButton(recovery ? "BtnAllActions" : "BtnBackToRecovery", UiButtonKind.Quiet, UiIcon.None, delegate { ShowRecovery(!recovery); }));
            pageRefresh = RefreshChoose;
            if (!recovery && !healthStarted) StartHealthCheck(false);
            else if (healthRunning) TrackHealth();
        }

        void ShowRecovery(bool recovery)
        {
            showAllDespiteInterrupt = !recovery;
            showMore = false;
            choice = recovery ? SetupAction.ResumeInterrupted : SetupAction.Update;
            ShowPage(WizardPage.Choose);
        }

        string ResumeBodyKey()
        {
            string phase = preflight.InterruptedCheckpoint != null ? preflight.InterruptedCheckpoint.Phase : "";
            return IsPhase(phase, "handoff") ? "ResumeHandoff" : IsPhase(phase, "uninstalling") ? "ResumeUninstalling" : "ResumeInstalling";
        }

        SetupAction RecommendedAction()
        {
            return health != null && health.RecommendedAction == "ConnectMuse" ? SetupAction.ConnectMuse : SetupAction.Update;
        }

        void RefreshChoose()
        {
            if (RecoveryView) RefreshRecoveryBanner();
            else RefreshHealthBanner();
        }

        void RefreshRecoveryBanner()
        {
            SetupCheckpoint cp = preflight.InterruptedCheckpoint ?? new SetupCheckpoint();
            string key = IsPhase(cp.Phase, "handoff") ? "RecoveryHandoff" : IsPhase(cp.Phase, "uninstalling") ? "RecoveryUninstalling"
                : IsPhase(cp.Phase, "failed") ? "RecoveryFailed" : "RecoveryInstalling";
            StringBuilder detail = new StringBuilder(cp.InstallRoot + "  \u00B7  " + ModeName(cp.Mode));
            if (IsPhase(cp.Phase, "failed") && !string.IsNullOrWhiteSpace(cp.LastError))
            {
                string error = OneLine(cp.LastError);
                detail.Append('\n').Append(UiStrings.F("TechnicalMessage", error.Length > 200 ? error.Substring(0, 200) + "\u2026" : error));
            }
            chooseBanner.Set(UiTone.Warn, UiStrings.T(key), detail.ToString());
        }

        static string OneLine(string text)
        {
            return InstallEngine.MaskSecrets(text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        static string SegmentName(string raw)
        {
            string n = (raw ?? "").Trim();
            if (n.StartsWith("agy", StringComparison.OrdinalIgnoreCase)) n = "agy";
            else if (n.StartsWith("Hidden", StringComparison.OrdinalIgnoreCase)) n = "HiddenWindow";
            return UiStrings.Has("HealthSeg_" + n) ? UiStrings.T("HealthSeg_" + n) : n;
        }

        void RefreshHealthBanner()
        {
            UiTone tone = UiTone.None;
            UiIcon icon = UiIcon.Running;
            string text = UiStrings.T("HealthChecking");
            if (!healthRunning && health != null)
            {
                switch (health.Status)
                {
                    case "healthy_current": icon = UiIcon.CheckCircle; text = UiStrings.T("HealthCurrent"); break;
                    case "healthy_update": icon = UiIcon.CheckCircle; text = UiStrings.T("HealthUpdate"); break;
                    case "legacy_upgrade": icon = UiIcon.InfoCircle; text = UiStrings.T("HealthLegacy"); break;
                    case "stopped": icon = UiIcon.Skipped; text = UiStrings.T("HealthStopped"); break;
                    case "issues":
                        List<string> names = new List<string>();
                        foreach (string s in health.FailedSegments) names.Add(SegmentName(s));
                        tone = UiTone.Warn; icon = UiIcon.WarnCircle;
                        text = UiStrings.F("HealthIssues", string.Join(UiStrings.T("ListSeparator"), names.ToArray()));
                        break;
                    default: tone = UiTone.Warn; icon = UiIcon.WarnCircle; text = UiStrings.T("HealthFailed"); break;
                }
            }
            using (UiLayout.Batch())
            {
                chooseBanner.Set(tone, icon, text, preflight.ExistingInstallRoot + "  \u00B7  " + ModeName(preflight.ExistingMode));
                if (btnRecheck != null) btnRecheck.Enabled = !healthRunning;
                UiLayout.SetShown(healthBar, healthRunning);
                bool known = !healthRunning && health != null;
                SetupAction best = RecommendedAction();
                foreach (KeyValuePair<SetupAction, UiOption> o in actionOptions)
                    o.Value.Badge = known && o.Key == best ? UiStrings.T("BadgeRecommended") : "";
                if (known && !pickedByUser && !showMore && actionOptions.ContainsKey(best)) PickAction(best);
            }
        }

        void PickAction(SetupAction action)
        {
            choice = action;
            UiOption o;
            if (!actionOptions.TryGetValue(action, out o)) return;
            syncingChoice = true;
            o.Checked = true;
            syncingChoice = false;
            RefreshStepper();
        }

        void StartHealthCheck(bool again)
        {
            int run = ++healthRun;
            healthStarted = true;
            healthRunning = true;
            ShowHealthProgress(0, 6);
            if (again) RefreshChoose();
            string installRoot = preflight.ExistingInstallRoot;
            bool legacy = preflight.IsLegacyMuseForWindows, stopped = preflight.ExistingUserStopped;
            Thread t = new Thread((ThreadStart)delegate
            {
                ExistingHealthReport found = Preflight.RunExistingHealthCheck(installRoot, legacy, stopped, BuildInfo.CommitSha,
                    delegate(int finished, int total) { OnUi(delegate { if (run == healthRun) ShowHealthProgress(finished, total); }); });
                OnUi(delegate { if (run == healthRun) ShowHealth(found); });
            });
            t.IsBackground = true;
            t.Start();
        }

        void ShowHealthProgress(int finished, int total)
        {
            healthFinished = finished;
            healthTotal = total;
            healthStepStarted = DateTime.UtcNow;
            if (healthRunning && currentPage == WizardPage.Choose) TrackHealth();
        }

        void TrackHealth()
        {
            healthBar.Track(healthFinished, healthTotal, healthTotal > 1 ? 4 : 15);
            healthBar.StepStarted = healthStepStarted;
        }

        void ShowHealth(ExistingHealthReport found)
        {
            health = found;
            healthRunning = false;
            if (currentPage == WizardPage.Choose) healthBar.StopTracking();
            if (currentPage == WizardPage.Choose) RefreshChoose();
        }

        // ==================== ACCESS MODE AND FOLDERS ====================
        UiRow AddSetting(UiCard card, string key, UiInput box)
        {
            UiRow row = card.Add(new UiRow(12f));
            UiLabel name = row.Add(Say(new UiLabel("", UiFont.Body, UiColors.InkSoft), key));
            name.FixedWidthDip = 124f;
            row.Add(box);
            pageTexts.Add(delegate { box.Box.AccessibleName = UiStrings.T(key); box.RefreshFont(); });
            return row;
        }

        UiButton AddBrowse(UiRow row, UiInput box)
        {
            row.Stretch = box;
            return row.Add(NewButton("BtnBrowse", UiButtonKind.Secondary, UiIcon.None, delegate
            {
                using (FolderBrowserDialog dialog = new FolderBrowserDialog())
                {
                    if (Directory.Exists(box.Box.Text)) dialog.SelectedPath = box.Box.Text;
                    if (dialog.ShowDialog(this) == DialogResult.OK) box.Box.Text = dialog.SelectedPath;
                }
            }));
        }

        void BuildMode()
        {
            bool switching = options.Action == SetupAction.SwitchMode;
            headerKey = "ModeTitle";
            SetFooter(true, switching ? "BtnSwitch" : options.Action == SetupAction.FreshOverwrite ? "BtnReinstall" : "BtnInstall", UiButtonKind.Primary, false);
            modeProblem = "";
            body.Add(Say(new UiLabel("", UiFont.Heading), "ModePrompt"));

            // Nothing is selected on a new installation: how much access Muse gets is the user's own decision.
            UiStack modes = body.Add(new UiStack(8f));
            optFull = modes.Add(new UiOption("", ""));
            optStandard = modes.Add(new UiOption("", ""));
            pageTexts.Add(delegate
            {
                optFull.Text = UiStrings.T("ModeFull");
                optFull.Description = UiStrings.T("ModeFullBody");
                optFull.Caution = UiStrings.T("ModeFullCaution");
                optStandard.Text = UiStrings.T("ModeStandard");
                optStandard.Description = UiStrings.T("ModeStandardBody");
                optStandard.Badge = UiStrings.T("ModeStandardBadge");
            });

            UiCard card = body.Add(new UiCard(10f));
            card.Add(Say(new UiLabel("", UiFont.BodyStrong), "ModeSettings"));
            boxInstall = new UiInput();
            boxInstall.Box.Text = options.InstallRoot;
            boxInstall.Box.ReadOnly = switching;
            btnBrowseInstall = AddBrowse(AddSetting(card, "LabelInstallPath", boxInstall), boxInstall);
            btnBrowseInstall.Enabled = !switching;
            boxWorkspace = new UiInput();
            boxWorkspace.Box.Text = string.IsNullOrWhiteSpace(options.SandboxDir) ? Path.Combine(options.InstallRoot, "workspace") : options.SandboxDir;
            rowWorkspace = AddSetting(card, "LabelWorkspace", boxWorkspace);
            AddBrowse(rowWorkspace, boxWorkspace);
            boxPort = new UiInput();
            boxPort.Width = UiScale.Px(96);
            boxPort.Box.Text = options.Port.ToString();
            boxPort.Box.MaxLength = 5;
            UiRow portRow = AddSetting(card, "LabelPort", boxPort);
            portRow.Stretch = portRow.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkMuted), "PortNote"));
            chkSkipBoot = card.Add(Say(new UiCheck("", ""), "LabelSkipBoot"));
            pageTexts.Add(delegate { chkSkipBoot.Description = UiStrings.T("SkipBootNote"); });
            chkSkipBoot.Checked = !options.HasBootTask;
            lblModeProblem = card.Add(new UiLabel("", UiFont.BodyStrong, UiColors.Danger));
            foreach (UiInput box in new UiInput[] { boxInstall, boxWorkspace, boxPort })
                box.Box.TextChanged += delegate { ShowModeProblem("", ""); };
            pageRefresh = RefreshMode;

            string mode = chosenMode;
            if (mode.Length == 0 && switching) mode = string.Equals(options.Mode, "full", StringComparison.OrdinalIgnoreCase) ? "sandbox" : "full";
            optFull.CheckedChanged += delegate { if (optFull.Checked) ChooseMode("full"); };
            optStandard.CheckedChanged += delegate { if (optStandard.Checked) ChooseMode("sandbox"); };
            if (mode == "full") optFull.Checked = true;
            else if (mode == "sandbox") optStandard.Checked = true;
        }

        void ChooseMode(string mode)
        {
            chosenMode = mode;
            options.Mode = mode;
            bool standard = mode == "sandbox";
            string userRoot = string.IsNullOrEmpty(preflight.InteractiveUserProfile) ? @"C:\MuseUnleashed" : Path.Combine(preflight.InteractiveUserProfile, "MuseUnleashed");
            if (options.Action == SetupAction.FreshInstall || options.Action == SetupAction.FreshOverwrite)
            {
                // Each mode has its own usual folder. Folders the user typed are never replaced.
                string root = standard ? userRoot : @"C:\MuseUnleashed";
                if (IsAny(boxInstall.Box.Text, "", @"C:\MuseUnleashed", userRoot)) boxInstall.Box.Text = root;
                if (IsAny(boxWorkspace.Box.Text, "", @"C:\MuseUnleashed\workspace", Path.Combine(userRoot, "workspace"))) boxWorkspace.Box.Text = Path.Combine(root, "workspace");
            }
            else if (standard && string.IsNullOrWhiteSpace(boxWorkspace.Box.Text))
            {
                boxWorkspace.Box.Text = Path.Combine(boxInstall.Box.Text.Trim(), "workspace");
            }
            RefreshMode();
        }

        static bool IsAny(string text, params string[] known)
        {
            foreach (string k in known)
                if (string.Equals((text ?? "").Trim(), k, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void RefreshMode()
        {
            using (UiLayout.Batch())
            {
                btnNext.Enabled = chosenMode.Length > 0;
                UiLayout.SetShown(rowWorkspace, chosenMode == "sandbox");
                lblModeProblem.Text = modeProblem.Length == 0 ? "" : UiStrings.F(modeProblem, modeProblemDetail);
                UiLayout.SetShown(lblModeProblem, modeProblem.Length > 0);
            }
        }

        void ShowModeProblem(string key, string detail)
        {
            if (modeProblem == key && modeProblemDetail == detail) return;
            modeProblem = key;
            modeProblemDetail = detail;
            RefreshMode();
        }

        // Copies the page into options. Returns false, with the reason on the page, when something is not usable.
        bool ReadModePage()
        {
            int port;
            if (!int.TryParse(boxPort.Box.Text.Trim(), out port) || port < 1024 || port > 65535)
            {
                ShowModeProblem("InvalidPort", "");
                boxPort.Box.Focus();
                return false;
            }
            string detail;
            string problem = Preflight.CheckInstallPaths(boxInstall.Box.Text, chosenMode, boxWorkspace.Box.Text, preflight.InteractiveUserProfile, out detail);
            if (problem.Length > 0)
            {
                ShowModeProblem("Path_" + problem, detail);
                (problem.StartsWith("Workspace", StringComparison.Ordinal) ? boxWorkspace : boxInstall).Box.Focus();
                return false;
            }
            options.Mode = chosenMode;
            options.InstallRoot = boxInstall.Box.Text.Trim();
            options.SandboxDir = boxWorkspace.Box.Text.Trim();
            options.Port = port;
            options.HasBootTask = !chkSkipBoot.Checked;
            return true;
        }

        // ==================== OPTIONAL ADD-ONS ====================
        UiCheck AddCheck(UiCard card, string titleKey, Func<string> description, bool on)
        {
            UiCheck c = card.Add(Say(new UiCheck("", ""), titleKey));
            pageTexts.Add(delegate { c.Description = description(); });
            c.Checked = on;
            return c;
        }

        void BuildGoogle()
        {
            headerKey = "GoogleTitle";
            SetFooter(true, "BtnSave", UiButtonKind.Primary, true);
            body.Add(Say(new UiLabel("", UiFont.Body, UiColors.InkSoft), "GoogleIntro"));
            UiCard card = body.Add(new UiCard(12f));
            Func<string, bool> has = delegate(string channel) { return options.GooglePackEnabled && options.GoogleChannels.Contains(channel); };
            chkAgy = AddCheck(card, "GpAgyTitle", delegate { return UiStrings.T("GpAgyBody"); }, has("agy"));
            chkGemini = AddCheck(card, "GpGeminiTitle", delegate { return UiStrings.T("GpGeminiBody"); }, has("gemini-web"));
            chkStudio = AddCheck(card, "GpStudioTitle", delegate { return UiStrings.T("GpStudioBody"); }, has("ai-studio"));
        }

        // ==================== UNINSTALL ====================
        void BuildUninstall()
        {
            headerKey = "UninstallTitle";
            SetFooter(true, "BtnUninstall", UiButtonKind.Danger, true);
            string workspace = string.IsNullOrWhiteSpace(options.SandboxDir) ? Path.Combine(options.InstallRoot, "workspace") : options.SandboxDir;
            UiCard always = body.Add(new UiCard(0f));
            UiFeature f = always.Add(new UiFeature(UiIcon.Delete, "", ""));
            Say(f.Title, "UninstallAlwaysTitle");
            Say(f.Body, "UninstallAlways");
            UiCard files = body.Add(new UiCard(12f));
            files.Add(Say(new UiLabel("", UiFont.BodyStrong), "UninstallChoose"));
            chkRuntime = AddCheck(files, "UninstallRuntime", delegate { return UiStrings.T("UninstallRuntimeBody"); }, options.RemoveRuntimeData);
            chkWorkspace = AddCheck(files, "UninstallWorkspace", delegate { return workspace; }, options.RemoveWorkspaceData);
            chkBackups = AddCheck(files, "UninstallBackups", delegate { return UiStrings.T("UninstallBackupsBody"); }, options.RemoveBackups);
            UiCard kept = body.Add(new UiCard(0f));
            f = kept.Add(new UiFeature(UiIcon.Shield, "", ""));
            Say(f.Title, "UninstallKeptTitle");
            Say(f.Body, "UninstallKept");
        }

        // ==================== PROGRESS ====================
        static string[] StepIds(SetupAction action)
        {
            if (action == SetupAction.ManageGooglePack) return new string[] { "google_pack" };
            if (action == SetupAction.Uninstall) return new string[] { "uninst_tasks", "uninst_procs", "uninst_fw", "uninst_data" };
            return new string[] { "payload", "python", "tailscale", "venv_jupyter", "password", "tray_and_acl", "firewall", "scheduled_tasks", "verify_bridge" };
        }

        void BuildProgress()
        {
            SetupAction action = EffectiveAction();
            headerKey = "Run_" + action;
            SetFooter(false, "BtnNext", UiButtonKind.Primary, false);
            lastOutcome = null;
            activeStep = "";
            pulse = 0;
            logShown = false;
            steps.Clear();
            logLines.Clear();

            progressBanner = body.Add(new UiBanner(true));
            btnCopyError = progressBanner.Row.Add(Say(new UiButton("", UiButtonKind.Secondary, UiIcon.Copy), "BtnCopyError"));
            btnCopyError.Click += delegate { CopyText(BuildErrorCopyText(), btnCopyError); };
            progressBar = progressBanner.Add(new UiProgressBar(), 14f);
            lblTechnical = progressBanner.Add(new UiLabel("", UiFont.Small, UiColors.InkSoft), 12f);
            lblTechnical.MaxLines = 3;

            UiCard card = body.Add(new UiCard(0f));
            card.Padding = UiScale.Pad(20, 6, 20, 6);
            stepList = card.Add(new UiStepList());
            foreach (string id in StepIds(action)) steps.Add(new StepRow { Id = id });
            foreach (StepRow s in steps) stepList.Items.Add(s.Item);

            UiRow buttons = body.Add(new UiRow());
            btnLog = buttons.Add(new UiButton("", UiButtonKind.Quiet));
            btnLog.Small = true;
            btnLog.Click += delegate { logShown = !logShown; RefreshProgress(); if (logShown) page.ScrollControlIntoView(logView); };
            logView = body.Add(new UiTextArea(true, 220f));
            pageRefresh = RefreshProgress;
        }

        void StartEngine()
        {
            engineRunning = true;
            pulseTimer = new System.Windows.Forms.Timer();
            pulseTimer.Interval = 2000;
            pulseTimer.Tick += delegate { pulse++; RefreshProgress(); };
            pulseTimer.Start();
            engine.StepChanged += OnEngineStep;
            engine.LogLine += OnEngineLog;
            Thread t = new Thread((ThreadStart)delegate
            {
                InstallOutcome result;
                try { result = engine.Execute(options); }
                catch (Exception ex)
                {
                    result = new InstallOutcome { ErrorMessage = InstallEngine.MaskSecrets(ex.Message), LogPath = engine.PrimaryLogPath };
                }
                engine.StepChanged -= OnEngineStep;
                engine.LogLine -= OnEngineLog;
                OnUi(delegate { ShowOutcome(result); });
            });
            t.IsBackground = true;
            t.Start();
        }

        void OnEngineStep(string id, string status, string detail) { OnUi(delegate { ShowStep(id, status, detail); }); }
        void OnEngineLog(string line) { OnUi(delegate { logLines.Add(line); if (logShown) RefreshLog(); }); }

        static string StepLabel(string id)
        {
            return UiStrings.Has("StepLabel_" + id) ? UiStrings.T("StepLabel_" + id) : id;
        }

        // The engine reports in English for the log; the list shows its own short wording.
        static string StepNote(StepRow s)
        {
            string kind = s.Status == "RUN" ? "StepRun" : s.Status == "PASS" ? "StepDone" : s.Status == "SKIP" ? "StepSkip" : "";
            if (s.Status == "FAIL") return UiStrings.T("StepFailed");
            if (kind.Length == 0) return "";
            if (UiStrings.Has(kind + "_" + s.Id)) return UiStrings.T(kind + "_" + s.Id);
            return UiStrings.T(kind == "StepSkip" ? "StepSkipped" : kind);
        }

        StepRow FindStep(string id)
        {
            foreach (StepRow s in steps) if (s.Id == id) return s;
            StepRow added = new StepRow { Id = id };
            steps.Add(added);
            stepList.Items.Add(added.Item);
            return added;
        }

        void ShowStep(string id, string status, string detail)
        {
            if (currentPage != WizardPage.Progress) return;
            StepRow s = FindStep(id);
            s.Status = status.ToUpperInvariant();
            s.Detail = detail ?? "";
            activeStep = id;
            pulse = 0;
            RefreshProgress();
        }

        int FinishedSteps
        {
            get
            {
                int n = 0;
                foreach (StepRow s in steps) if (s.Status == "PASS" || s.Status == "SKIP") n++;
                return n;
            }
        }

        void ShowOutcome(InstallOutcome result)
        {
            engineRunning = false;
            StopTimers();
            lastOutcome = result;
            if (currentPage != WizardPage.Progress) return;
            if (result.Success)
            {
                if (!PairingFollows) preflight.InterruptedCheckpointFound = false;
                SetFooter(false, "BtnNext", UiButtonKind.Primary, true);
                ActiveControl = btnNext;
            }
            else
            {
                foreach (StepRow s in steps)
                {
                    if (s.Status != "RUN") continue;
                    s.Status = "FAIL";
                    s.Detail = InstallEngine.MaskSecrets(result.ErrorMessage ?? "");
                    activeStep = s.Id;
                }
                SetFooter(true, "BtnRetry", UiButtonKind.Primary, true);
                healthStarted = false; // What was found before no longer has to be true.
            }
            RefreshProgress();
            RefreshStepper();
        }

        static bool Has(string text, params string[] parts)
        {
            foreach (string p in parts)
                if ((text ?? "").IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // One sentence about the cause and what to do, instead of the raw English error.
        static string ExplainFailure(string step, string error)
        {
            if (step == "preflight") return error;
            if (Has(error, "from another Windows account")) return UiStrings.T("Fail_foreign_files");
            if (Has(error, "signature verification failed")) return UiStrings.T("Fail_signature");
            if ((step == "python" || step == "tailscale") && Has(error, "remote name", "remote server", "unable to connect", "connection was closed", "timed out", "SSL/TLS"))
                return UiStrings.T("Fail_download");
            if (step == "password" && Has(error, "No existing Jupyter password hash", "is empty")) return UiStrings.T("Fail_password_missing");
            return UiStrings.T(UiStrings.Has("Fail_" + step) ? "Fail_" + step : "Fail_other");
        }

        void RefreshProgress()
        {
            if (stepList == null) return;
            int total = steps.Count, finished = FinishedSteps;
            bool failed = lastOutcome != null && !lastOutcome.Success, success = lastOutcome != null && lastOutcome.Success;
            using (UiLayout.Batch())
            {
                foreach (StepRow s in steps)
                {
                    s.Item.Label = StepLabel(s.Id);
                    s.Item.Detail = StepNote(s);
                    s.Item.State = s.Status == "PASS" ? UiStepState.Done : s.Status == "SKIP" ? UiStepState.Skipped
                        : s.Status == "FAIL" ? UiStepState.Failed : s.Status == "RUN" ? UiStepState.Running : UiStepState.Pending;
                }
                stepList.ItemsChanged();

                if (success)
                {
                    string key = PairingFollows ? "ProgressReady" : "ProgressDone";
                    progressBanner.Set(UiTone.None, UiIcon.CheckCircle, UiStrings.T(key + "Title"), UiStrings.T(key + "Body"));
                }
                else if (failed)
                {
                    StringBuilder why = new StringBuilder(ExplainFailure(activeStep, OneLine(lastOutcome.ErrorMessage)));
                    if (lastOutcome.Rollback == "done") why.Append('\n').Append(UiStrings.T("RollbackDone"));
                    else if (lastOutcome.Rollback == "partial") why.Append('\n').Append(UiStrings.T("RollbackPartial"));
                    else if (finished > 0) why.Append('\n').Append(UiStrings.F("ProgressFailCount", finished, total));
                    progressBanner.Set(UiTone.Danger, activeStep.Length > 0 ? UiStrings.F("ProgressFailTitle", StepLabel(activeStep)) : UiStrings.T("StepFailed"), why.ToString());
                }
                else
                {
                    progressBanner.Set(UiTone.None, UiIcon.Running, UiStrings.T(headerKey), UiStrings.F("ProgressStep", Math.Min(total, finished + 1), total));
                }
                lblTechnical.Text = failed ? UiStrings.F("TechnicalMessage", OneLine(lastOutcome.ErrorMessage)) : "";
                UiLayout.SetShown(lblTechnical, failed);

                // Within a step the bar moves on slowly, so a long download does not look stuck.
                double part = activeStep.Length > 0 && finished < total ? Math.Min(0.85, 0.10 + pulse * 0.05) : 0;
                int value = success ? 100 : Math.Min(95, (int)((finished + part) / Math.Max(1, total) * 100));
                progressBar.Value = success ? 100 : Math.Max(lastOutcome == null ? progressBar.Value : 0, value);
                progressBar.State = success ? UiProgressState.Success : failed ? UiProgressState.Error : UiProgressState.Running;

                btnLog.Text = UiStrings.T(logShown ? "BtnHideLog" : "BtnShowLog");
                UiLayout.SetShown(btnCopyError, failed);
                UiLayout.SetShown(logView, logShown);
                UiLayout.Reflow(body);
            }
            if (logShown) RefreshLog();
        }

        void RefreshLog()
        {
            int from = Math.Max(0, logLines.Count - 400);
            logView.Value = string.Join("\n", logLines.GetRange(from, logLines.Count - from).ToArray());
            logView.ScrollToEnd();
        }

        internal string BuildErrorCopyText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("MuseUnleashed Setup Diagnostic Report (secret-free)");
            sb.AppendLine("Commit: " + BuildInfo.CommitSha);
            sb.AppendLine("Action: " + options.Action + (options.Action == SetupAction.ResumeInterrupted ? " (" + options.ResumeOriginalAction + ")" : ""));
            sb.AppendLine("Mode: " + options.Mode);
            sb.AppendLine("InstallRoot: " + options.InstallRoot);
            sb.AppendLine("Windows: " + Environment.OSVersion.Version + ", language " + UiStrings.CurrentLang);
            sb.AppendLine("Error: " + (lastOutcome != null ? lastOutcome.ErrorMessage : ""));
            sb.AppendLine("Rollback: " + (lastOutcome != null && lastOutcome.Rollback.Length > 0 ? lastOutcome.Rollback : "not needed"));
            sb.AppendLine("InstallLog: " + LogPath);
            sb.AppendLine();
            sb.AppendLine("Steps:");
            foreach (StepRow s in steps) sb.AppendLine("  [" + s.Status + "] " + s.Id + ": " + s.Detail);
            sb.AppendLine();
            sb.AppendLine("Log tail (last 60 lines):");
            for (int i = Math.Max(0, logLines.Count - 60); i < logLines.Count; i++) sb.AppendLine(logLines[i]);
            return InstallEngine.MaskSecrets(sb.ToString());
        }

        string LogPath
        {
            get { return lastOutcome != null && !string.IsNullOrEmpty(lastOutcome.LogPath) ? lastOutcome.LogPath : engine.PrimaryLogPath; }
        }

        // Runs the same action again. A new installation keeps the steps that are already done.
        void PrepareRetry()
        {
            SetupAction action = EffectiveAction();
            if (action != SetupAction.FreshInstall && action != SetupAction.FreshOverwrite && action != SetupAction.RotatePassword) return;
            bool undone = lastOutcome.Rollback.Length > 0;
            List<string> done = new List<string>();
            foreach (StepRow s in steps)
            {
                if (s.Status != "PASS" && s.Status != "SKIP") continue;
                if (!undone || Array.IndexOf(InstallEngine.UndoneByRollback, s.Id) < 0) done.Add(s.Id);
            }
            ResumeFrom(action, done, "installing", true);
        }

        void RunEngine()
        {
            ShowPage(WizardPage.Progress);
            StartEngine();
        }

        // ==================== CONNECT MUSE ====================
        void BuildPairing()
        {
            headerKey = "PairPageTitle";
            bool canGoBack = options.Action == SetupAction.ConnectMuse || handoffFromFinish ||
                (options.Action == SetupAction.ResumeInterrupted && IsPhase(options.ResumeFromPhase, "handoff"));
            SetFooter(canGoBack, "BtnLater", UiButtonKind.Secondary, true);
            pairing = body.Add(new UiPairing());
            pairing.StepsWhileWaiting = true;
            for (int i = 0; i < 3; i++) Say(pairing.Steps.Lines[i], "PairStep" + (i + 1));
            Say(pairing.Approve, "PairBtnApprove").Click += delegate { if (pairingServer != null && pairingServer.Approve()) SetPairState("approved"); };
            Say(pairing.Reject, "PairBtnReject").Click += delegate { RejectPairing(); };
            Say(pairing.CopyMessage, "PairBtnCopy").Click += delegate { CopyText(pairing.Message.Label.Text, pairing.CopyMessage); };
            Say(pairing.NewCode, "PairBtnRefresh").Click += delegate { StartPairing(); };
            Say(pairing.Start, "PairBtnAgain").Click += delegate { StartPairing(); };

            UiCard fallback = body.Add(new UiCard(0f));
            fallback.Padding = UiScale.Pad(20, 12, 16, 12);
            UiRow row = fallback.Add(new UiRow(16f));
            UiStack texts = row.Add(new UiStack(2f));
            texts.Add(Say(new UiLabel("", UiFont.BodyStrong), "PairFallbackTitle"));
            texts.Add(Say(new UiLabel("", UiFont.Small, UiColors.InkSoft), "PairFallbackBody"));
            row.Stretch = texts;
            row.Add(NewButton("PairBtnFolder", UiButtonKind.Secondary, UiIcon.Folder, delegate { OpenPath(Path.Combine(options.InstallRoot, @"MuseBridge\Tray")); }));

            pageRefresh = RefreshPairing;
            StartPairing();
        }

        void SetPairState(string state)
        {
            pairState = state;
            if (currentPage != WizardPage.Pairing || pairing == null) return;
            RefreshPairing();
            if (state == "done") ActiveControl = btnNext;
        }

        void RefreshPairing()
        {
            string s = pairState;
            string name = char.ToUpperInvariant(s[0]) + s.Substring(1);
            using (UiLayout.Batch())
            {
                pairing.Title.Text = UiStrings.T("Pair" + name + "Title");
                if (s == "starting") pairing.Body.Text = "";
                else if (s == "incoming") pairing.Body.Text = UiStrings.T("PairStep3");
                else if (s == "error") pairing.Body.Text = UiStrings.F(pairErrorKey, pairErrorArg);
                else pairing.Body.Text = UiStrings.F("Pair" + name + "Body", pairExpires.ToString("HH:mm"));
                pairing.Code.Text = pairCode;
                pairing.Origin.Text = UiStrings.F("PairIncomingMeta", pairPeer, Environment.MachineName, ModeName(options.Mode));
                pairing.SetState(s);
                UiPairing.Offer(pairing.Start, s == "rejected" || s == "expired" || (s == "error" && pairErrorKey != "PairNoPassword"));
                bool done = s == "done";
                nextKey = done ? "BtnNext" : "BtnLater";
                btnNext.Text = UiStrings.T(nextKey);
                btnNext.Kind = done ? UiButtonKind.Primary : UiButtonKind.Secondary;
                AcceptButton = done ? btnNext : null; // Enter must not skip pairing by accident.
                UiLayout.Reflow(pairing);
            }
        }

        // Opening and closing change a temporary firewall rule, which takes a moment, so both run in the
        // background. The lock keeps an old session's cleanup from removing the new session's rule.
        void StartPairing()
        {
            PairingServer[] old = DetachServers();
            int run = pairRun;
            SetPairState("starting");
            InstallOutcome known = lastOutcome ?? new InstallOutcome { Success = true, LogPath = engine.PrimaryLogPath };
            string mode = options.Mode;
            int port = options.Port;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string problem = "", detail = "";
                PairingServer server = null;
                lock (pairGate)
                {
                    CloseServers(old);
                    if (run != Thread.VolatileRead(ref pairRun)) return;
                    if (string.IsNullOrEmpty(known.TailscaleIp) ||
                        (string.IsNullOrEmpty(known.GeneratedOrCurrentPassword) && !known.PasswordPreservedWithoutPlaintext))
                    {
                        InstallOutcome found = engine.PrepareExistingPairingOutcome(options);
                        if (string.IsNullOrEmpty(known.TailscaleIp)) known.TailscaleIp = found.TailscaleIp;
                        if (string.IsNullOrEmpty(known.GeneratedOrCurrentPassword))
                        {
                            known.GeneratedOrCurrentPassword = found.GeneratedOrCurrentPassword;
                            known.PasswordPreservedWithoutPlaintext = found.PasswordPreservedWithoutPlaintext;
                        }
                    }
                    if (string.IsNullOrEmpty(known.GeneratedOrCurrentPassword)) problem = "PairNoPassword";
                    else if (string.IsNullOrEmpty(known.TailscaleIp)) problem = "PairNoIp";
                    else
                    {
                        try
                        {
                            server = new PairingServer(new PairingOffer
                            {
                                Host = known.TailscaleIp, JupyterPort = port, Mode = mode, DeviceName = Environment.MachineName,
                                BuildCommit = BuildInfo.CommitSha, RepoUrl = BuildInfo.RepoUrl, Password = known.GeneratedOrCurrentPassword
                            }, 8887, 600, true);
                            ListenTo(server);
                            server.Start();
                            startedPairing = server;
                        }
                        catch (Exception ex)
                        {
                            CloseServers(server);
                            server = null;
                            problem = "PairStartError";
                            detail = OneLine(ex.Message);
                        }
                    }
                }
                OnUi(delegate
                {
                    if (run != pairRun) { ThreadPool.QueueUserWorkItem(delegate { CloseServers(server); }); return; }
                    lastOutcome = known;
                    if (problem.Length > 0)
                    {
                        pairErrorKey = problem;
                        pairErrorArg = detail;
                        SetPairState("error");
                        return;
                    }
                    pairingServer = server;
                    pairExpires = server.ExpiresUtc.ToLocalTime();
                    if (pairing != null) pairing.Message.Label.Text = server.TriggerSentence;
                    SetPairState("waiting");
                });
            });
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
            server.CompletedOnce += delegate
            {
                OnUi(delegate
                {
                    if (pairingServer != server) return;
                    pairingServer = null;
                    CompletePairing();
                });
            };
            server.Expired += delegate
            {
                OnUi(delegate
                {
                    if (pairingServer != server) return;
                    pairingServer = null;
                    SetPairState("expired");
                });
            };
            server.Logged += engine.Log;
        }

        void CompletePairing()
        {
            handoffReleased = true;
            ForgetCheckpoint();
            SetPairState("done");
        }

        void ForgetCheckpoint()
        {
            SetupCheckpointStore.Clear(options.InteractiveUserProfile, options.ElevatedAccountMismatch, options.InstallRoot, options.PreviousInstallRootToClean);
            preflight.InterruptedCheckpointFound = false;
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

        // wait is for closing Setup: nothing may stay open, not even a session that was just starting.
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

        // ==================== FINISH ====================
        void BuildFinish()
        {
            headerKey = "FinishTitle";
            SetFooter(false, "BtnClose", UiButtonKind.Primary, true);
            SetupAction action = EffectiveAction();
            bool kept = action == SetupAction.Update || action == SetupAction.Repair || action == SetupAction.SwitchMode;
            bool ours = action != SetupAction.Uninstall && action != SetupAction.ManageGooglePack;

            UiBanner hero = body.Add(new UiBanner(true));
            pageTexts.Add(delegate
            {
                string title, text;
                UiIcon icon = UiIcon.CheckCircle;
                if (action == SetupAction.Uninstall) { title = UiStrings.T("FinishRemovedTitle"); text = UiStrings.T("FinishRemovedBody"); }
                else if (action == SetupAction.ManageGooglePack) { title = UiStrings.T("FinishGoogleTitle"); text = UiStrings.T("FinishGoogleBody"); }
                else if (handoffReleased && (kept || action == SetupAction.ConnectMuse)) { title = UiStrings.T("FinishPairedTitle"); text = UiStrings.T("FinishConnectedBody"); }
                else if (kept)
                {
                    title = action == SetupAction.SwitchMode ? UiStrings.F("FinishSwitchedTitle", ModeName(options.Mode))
                        : UiStrings.T(action == SetupAction.Update ? "FinishUpdatedTitle" : "FinishRepairedTitle");
                    text = UiStrings.T("FinishKeptBody");
                }
                else if (action == SetupAction.ConnectMuse) { icon = UiIcon.InfoCircle; title = UiStrings.T("FinishNotPairedTitle"); text = UiStrings.T("FinishUnpairedBody"); }
                else { title = UiStrings.T("FinishReadyTitle"); text = UiStrings.T(handoffReleased ? "FinishConnectedBody" : "FinishUnpairedBody"); }
                hero.Set(UiTone.None, icon, title, text);
            });

            if (lastOutcome != null && lastOutcome.Leftovers.Count > 0)
            {
                UiBanner left = body.Add(new UiBanner());
                pageTexts.Add(delegate { left.Set(UiTone.Warn, UiStrings.T("LeftoverTitle"), UiStrings.T("LeftoverBody") + "\n" + string.Join("\n", lastOutcome.Leftovers.ToArray())); });
            }
            if (ours && lastOutcome != null && !string.IsNullOrEmpty(lastOutcome.PasswordStatusNote))
            {
                UiBanner note = body.Add(new UiBanner());
                string key = lastOutcome.PasswordPreservedWithoutPlaintext ? "PasswordNoFile" : "PasswordShort";
                pageTexts.Add(delegate { note.Set(UiTone.Warn, UiStrings.T(key + "Title"), UiStrings.T(key + "Body")); });
            }

            if (ours)
            {
                UiCard next = body.Add(new UiCard(14f));
                next.Add(Say(new UiLabel("", UiFont.BodyStrong), "NextTitle"));
                if (kept && options.IsLegacyMigration) AddNext(next, UiIcon.Link, "NextSyncTitle", "NextLegacyBody");
                else if (action == SetupAction.Update) AddNext(next, UiIcon.Link, "NextSyncTitle", "NextUpdateBody");
                if (action == SetupAction.SwitchMode) AddNext(next, UiIcon.Link, "NextSyncTitle", "NextSwitchBody");
                if (!kept) AddNext(next, UiIcon.Globe, "NextExpiryTitle", "NextExpiryBody");
                if (action == SetupAction.FreshInstall || action == SetupAction.FreshOverwrite) AddNext(next, UiIcon.Package, "NextAddonsTitle", "NextAddonsBody");
                AddNext(next, UiIcon.History, "NextHistoryTitle", "NextHistoryBody");
                UiRow buttons = next.Add(new UiRow());
                if (CompanionAppIsRunning()) buttons.Add(NewButton("BtnOpenApp", UiButtonKind.Secondary, UiIcon.Pc, OpenCompanionApp));
                if (kept && !handoffReleased) btnPairAgain = buttons.Add(NewButton("BtnPairAgain", UiButtonKind.Secondary, UiIcon.Link, PairFromFinish));
            }

            UiRow log = body.Add(new UiRow(10f));
            log.Padding = UiScale.Pad(4, 0, 0, 0);
            UiLabel path = log.Add(new UiLabel("", UiFont.Small, UiColors.InkMuted));
            string logPath = LogPath;
            pageTexts.Add(delegate { path.Text = UiStrings.F("LogNote", logPath); });
            log.Stretch = path;
            log.Add(NewButton("BtnOpenLogs", UiButtonKind.Quiet, UiIcon.Folder, delegate { OpenPath(Path.GetDirectoryName(logPath)); })).Small = true;
        }

        void AddNext(UiCard card, UiIcon icon, string titleKey, string bodyKey)
        {
            UiFeature f = card.Add(new UiFeature(icon, "", ""));
            Say(f.Title, titleKey);
            Say(f.Body, bodyKey);
        }

        // Asks the running Companion App to show its window. Setup never starts it itself: Setup has
        // administrator rights, and in Standard Mode the app must not inherit them.
        static EventWaitHandle FindCompanionApp()
        {
            foreach (string scope in new string[] { "Global\\", "Local\\" })
            {
                try { return EventWaitHandle.OpenExisting(scope + "MuseBridgeShowWindowEvent", EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize); }
                catch (WaitHandleCannotBeOpenedException) { }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
            return null;
        }

        static bool CompanionAppIsRunning()
        {
            using (EventWaitHandle ev = FindCompanionApp()) return ev != null;
        }

        static void OpenCompanionApp()
        {
            using (EventWaitHandle ev = FindCompanionApp()) if (ev != null) ev.Set();
        }

        void PairFromFinish()
        {
            handoffFromFinish = true;
            handoffReleased = false;
            ShowPage(WizardPage.Pairing);
        }

        // ==================== NAVIGATION ====================
        void GoBack()
        {
            if (currentPage == WizardPage.Pairing)
            {
                StopPairing(false);
                bool toFinish = handoffFromFinish;
                handoffFromFinish = false;
                ShowPage(toFinish ? WizardPage.Finish : WizardPage.Choose);
                return;
            }
            if (currentPage > WizardPage.Choose && HasChoosePage)
            {
                ResetOptions();
                chosenMode = "";
                ShowPage(WizardPage.Choose);
                return;
            }
            ShowPage(currentPage == WizardPage.Progress ? WizardPage.Mode : WizardPage.Welcome);
        }

        void Begin(SetupAction action)
        {
            options.Action = action;
            handoffFromFinish = false;
            handoffReleased = false;
            chosenMode = "";
        }

        bool ConfirmSeed()
        {
            return !preflight.LegacySeedConflict || Ask("ConfirmSeed", preflight.LegacySeedDetails);
        }

        // Asking the running server what it is doing takes a moment, so the window must not wait for it.
        void AfterBusyCheck(Action proceed)
        {
            if (!preflight.ExistingInstallFound) { proceed(); return; }
            string installRoot = options.InstallRoot;
            int from = currentPage;
            footer.Enabled = false;
            page.Enabled = false;
            UseWaitCursor = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                int busy = InstallEngine.QueryBusyKernels(installRoot);
                OnUi(delegate
                {
                    footer.Enabled = true;
                    page.Enabled = true;
                    UseWaitCursor = false;
                    if (currentPage == from && (busy <= 0 || Ask("ConfirmBusy", busy))) proceed();
                });
            });
        }

        void GoNext()
        {
            switch (currentPage)
            {
                case WizardPage.Welcome:
                    if (!preflight.CanProceed) return;
                    if (HasChoosePage) { ShowPage(WizardPage.Choose); return; }
                    Begin(SetupAction.FreshInstall);
                    ShowPage(WizardPage.Mode);
                    return;
                case WizardPage.Choose:
                    LeaveChoose();
                    return;
                case WizardPage.Mode:
                    if (chosenMode.Length == 0 || !ReadModePage()) return;
                    if (options.Action == SetupAction.FreshOverwrite && !Ask("ConfirmOverwrite")) return;
                    if (!ConfirmSeed()) return;
                    if (options.Action == SetupAction.FreshInstall) RunEngine();
                    else AfterBusyCheck(RunEngine);
                    return;
                case WizardPage.Google:
                    options.GoogleChannels = new List<string>();
                    if (chkAgy.Checked) options.GoogleChannels.Add("agy");
                    if (chkGemini.Checked) options.GoogleChannels.Add("gemini-web");
                    if (chkStudio.Checked) options.GoogleChannels.Add("ai-studio");
                    options.GooglePackEnabled = options.GoogleChannels.Count > 0;
                    RunEngine();
                    return;
                case WizardPage.Uninstall:
                    options.RemoveRuntimeData = chkRuntime.Checked;
                    options.RemoveWorkspaceData = chkWorkspace.Checked;
                    options.RemoveBackups = chkBackups.Checked;
                    if (Ask("ConfirmUninstall")) RunEngine();
                    return;
                case WizardPage.Progress:
                    if (lastOutcome == null) return;
                    if (!lastOutcome.Success)
                    {
                        PrepareRetry();
                        RunEngine();
                    }
                    else ShowPage(PairingFollows ? WizardPage.Pairing : WizardPage.Finish);
                    return;
                case WizardPage.Pairing:
                    if (!handoffReleased && options.Action != SetupAction.ConnectMuse && !handoffFromFinish)
                    {
                        if (!Ask("ConfirmSkipPairing")) return;
                        ForgetCheckpoint();
                    }
                    StopPairing(false);
                    ShowPage(WizardPage.Finish);
                    return;
                default:
                    Close();
                    return;
            }
        }

        void LeaveChoose()
        {
            if (choice == SetupAction.ResumeInterrupted)
            {
                Begin(choice);
                ResumeCheckpoint();
                if (IsPhase(options.ResumeFromPhase, "handoff"))
                {
                    if (InstallEngine.IsHandoffResumableOnDisk(options.InstallRoot))
                    {
                        lastOutcome = TestSkipLiveBridgeWake ? new InstallOutcome { Success = true, PasswordPreservedWithoutPlaintext = true, TailscaleIp = "100.64.0.1" } : null;
                        if (!TestSkipLiveBridgeWake) ThreadPool.QueueUserWorkItem(delegate { engine.EnsureBridgeStartedForHandoff(options); });
                        ShowPage(WizardPage.Pairing);
                        return;
                    }
                    options.ResumeFromPhase = "installing";
                    options.ResumeCompletedSteps.Remove("tray_and_acl");
                    options.ResumeCompletedSteps.Remove("verify_bridge");
                }
                if (options.ResumeOriginalAction == SetupAction.Uninstall || ConfirmSeed()) RunEngine();
                return;
            }

            ResetOptions();
            Begin(choice);
            switch (choice)
            {
                case SetupAction.Update:
                    // Same version with a problem: call it what it is.
                    if (health != null && health.Status == "issues" && health.VersionMatches) options.Action = SetupAction.Repair;
                    if (ConfirmSeed()) AfterBusyCheck(RunEngine);
                    return;
                case SetupAction.ConnectMuse:
                    lastOutcome = null;
                    ShowPage(WizardPage.Pairing);
                    return;
                case SetupAction.RotatePassword:
                    if (Ask("ConfirmRotate")) AfterBusyCheck(RunEngine);
                    return;
                case SetupAction.FreshOverwrite:
                    options.PreviousInstallRootToClean = !string.IsNullOrWhiteSpace(preflight.ExistingInstallRoot) ? preflight.ExistingInstallRoot
                        : (preflight.InterruptedCheckpoint != null ? preflight.InterruptedCheckpoint.InstallRoot : "");
                    options.PreserveUserStoppedFlag = false;
                    ShowPage(WizardPage.Mode);
                    return;
                case SetupAction.SwitchMode: ShowPage(WizardPage.Mode); return;
                case SetupAction.ManageGooglePack: ShowPage(WizardPage.Google); return;
                case SetupAction.Uninstall: ShowPage(WizardPage.Uninstall); return;
            }
        }

        // ==================== INTERNAL TEST HOOKS ====================
        internal bool TestSkipLiveBridgeWake { get; set; }

        internal void TestOpenModePage(SetupAction action)
        {
            Begin(action);
            ShowPage(WizardPage.Mode);
        }

        internal void TestOpenPage(int number, SetupAction action, InstallOutcome outcome)
        {
            options.Action = action;
            handoffReleased = false;
            if (number == WizardPage.Progress) { TestOpenProgressPageForSimulation(action); return; }
            lastOutcome = outcome;
            ShowPage(number);
        }

        internal void TestOpenProgressPageForSimulation(SetupAction action)
        {
            options.Action = action;
            ShowPage(WizardPage.Progress);
        }

        internal void TestSimulateStep(string id, string status, string detail) { ShowStep(id, status, detail); }
        internal void TestSimulateOutcome(InstallOutcome outcome) { ShowOutcome(outcome); }
        internal void TestLogLine(string line) { logLines.Add(line); }
        internal void TestShowLog(bool show) { logShown = show; RefreshProgress(); }
        internal string TestBuildErrorCopyText() { return BuildErrorCopyText(); }
        internal int TestProgressValue { get { return progressBar.Value; } }
        internal string TestProgressPercentText { get { return progressBanner.BodyLabel.Text; } }
        internal bool TestCopyErrorVisible { get { return ((UiContainer)btnCopyError.Parent).Shows(btnCopyError); } }
        internal string TestCopyErrorButtonText { get { return btnCopyError.Text; } }
        internal List<string> TestRetryKeepsSteps()
        {
            PrepareRetry();
            return options.ResumeCompletedSteps;
        }

        internal string[] TestStepperLabels { get { return stepper.Steps; } }
        internal int TestStepperIndex { get { return stepper.ActiveIndex; } }
        internal bool TestNextEnabled { get { return btnNext.Enabled; } }
        internal void TestSelectModeFull() { optFull.Checked = true; }
        internal void TestSelectModeSandbox() { optStandard.Checked = true; }
        internal void TestFocusModes() { optFull.Focus(); optStandard.Focus(); optFull.Focus(); }
        internal bool TestFullChecked { get { return optFull.Checked; } }
        internal bool TestSandboxChecked { get { return optStandard.Checked; } }
        internal bool TestSandboxPathEnabled { get { return ((UiContainer)rowWorkspace.Parent).Shows(rowWorkspace); } }
        internal string TestInstallPath { get { return boxInstall.Box.Text; } set { boxInstall.Box.Text = value; } }
        internal bool TestInstallPathReadOnly { get { return boxInstall.Box.ReadOnly; } }
        internal string TestSandboxPath { get { return boxWorkspace.Box.Text; } set { boxWorkspace.Box.Text = value; } }
        internal string TestModeProblem { get { return modeProblem; } }
        internal string TestPort { get { return boxPort.Box.Text; } set { boxPort.Box.Text = value; } }
        internal bool TestHasBootTask { get { return !chkSkipBoot.Checked; } set { chkSkipBoot.Checked = !value; } }
        internal string TestOptionsMode { get { return options.Mode; } }
        internal int TestOptionsPort { get { return options.Port; } }
        internal SetupAction TestOptionsAction { get { return options.Action; } }

        internal string TestHeaderText { get { return header.Text; } }
        internal string TestWindowTitle { get { return Text; } }
        internal int TestCurrentPage { get { return currentPage; } }
        internal bool TestContentVerticalScrollVisible { get { return page.Scrolls; } }
        internal bool TestLangSelectorVisible { get { return head.Shows(langRow); } }
        internal void TestToggleLanguage() { SelectLanguage(UiStrings.CurrentLang == "en" ? "zh-TW" : "en"); }
        internal void TestNavigateBack() { GoBack(); }
        internal void TestClickNext() { if (btnNext.Enabled) GoNext(); }

        internal string TestRepoUrlText { get { return lblRepoUrl.Text; } }
        internal void TestClickCopyRepoUrl() { btnCopyUrl.PerformClick(); }
        internal string TestCopyRepoUrlFeedback { get { return btnCopyUrl.FlashedText; } }

        internal bool TestRecoveryViewActive { get { return currentPage == WizardPage.Choose && RecoveryView; } }
        internal bool TestHasResumeAction { get { return actionOptions.ContainsKey(SetupAction.ResumeInterrupted); } }
        internal bool TestHasFreshOverwriteAction { get { return actionOptions.ContainsKey(SetupAction.FreshOverwrite); } }
        internal SetupAction TestSelectedAction { get { return choice; } }
        internal void TestSelectAction(SetupAction action) { PickAction(action); }
        internal void TestUserPickAction(SetupAction action) { pickedByUser = true; PickAction(action); }
        internal void TestToggleRecoveryView(bool showAll) { ShowRecovery(!showAll); }
        internal bool TestShowingAdvancedActions { get { return showMore; } }
        internal void TestToggleAdvancedActions(bool more) { showMore = more; ShowPage(WizardPage.Choose); }
        internal void TestApplyExistingHealthReport(ExistingHealthReport report) { healthRun++; healthStarted = true; ShowHealth(report); }
        internal void TestShowHealthRunning(int finished) { healthRun++; healthStarted = healthRunning = true; ShowHealthProgress(finished, 6); RefreshChoose(); }
        internal SetupAction TestRecommendedBadgeAction
        {
            get
            {
                foreach (KeyValuePair<SetupAction, UiOption> o in actionOptions) if (o.Value.Badge.Length > 0) return o.Key;
                return SetupAction.FreshInstall;
            }
        }

        // Pairing starts in the background; this waits until it is open or has failed.
        internal string TestHandoffState
        {
            get
            {
                for (int i = 0; i < 600 && pairState == "starting"; i++) { Thread.Sleep(20); Application.DoEvents(); }
                return pairState;
            }
        }
        internal bool TestHandoffCopyEnabled { get { return pairing.CopyMessage.Enabled; } }
        internal void TestSimulatePairState(string state, string message, string code, string peer)
        {
            Interlocked.Increment(ref pairRun);
            pairCode = code ?? "";
            pairPeer = peer ?? "";
            pairing.Message.Label.Text = message ?? "";
            if (state == "error") { pairErrorKey = "PairNoIp"; pairErrorArg = ""; }
            pairExpires = DateTime.Today.AddHours(14).AddMinutes(35);
            SetPairState(state);
        }
        internal void TestSimulateHandoffIncoming(string code, string peer) { TestSimulatePairState("incoming", "", code, peer); }
        internal void TestSimulateHandoffCompletedOnce() { CompletePairing(); }

        internal bool TestFinishHasRepairButton { get { return btnPairAgain != null; } }
        internal void TestClickFinishRepairButton() { btnPairAgain.PerformClick(); }
    }
}
