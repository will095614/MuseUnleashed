// WizardForm.cs - Refined blue-and-white rounded Muse-style WinForms wizard
// for MuseUnleashed Setup (HiDPI-aware, responsive, keyboard-accessible, bilingual EN / zh-TW).
// Strictly user-facing UI chrome (no commit hashes or unofficial pill in title/header bar).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MuseUnleashedSetup
{
    class WizardForm : Form
    {
        readonly PreflightReport preflight;
        readonly InstallEngine engine;
        InstallOptions options = new InstallOptions();
        InstallOutcome lastOutcome;
        HandoffServer handoffServer;
        HandoffServer closingHandoffServer;
        bool handoffReleased = false;
        bool handoffFromFinish = false;
        volatile bool engineRunning = false;
        bool syncingModeRadios = false;
        bool syncingActionRadios = false;
        bool showingFullActionsDespiteInterrupt = false;
        bool showingAdvancedActions = false;
        bool userPickedAction = false;
        ExistingHealthReport existingHealth = null;
        bool existingHealthLoading = false;
        bool existingHealthTriggered = false;
        int existingHealthGen = 0;
        SetupAction selectedActionRadio = SetupAction.Update;
        string modePageSelectedMode = ""; // "" means unselected on FreshInstall
        string handoffLastPeer = "";
        string handoffLastCode = "";
        string handoffState = "waiting"; // waiting | incoming | done | rejected
        string handoffTriggerFallbackKey = "";
        string handoffTriggerFallbackArg = "";
        string handoffCopyFeedbackKey = "HandoffCopied";

        int currentPage = 0; // 0=Consent, 1=Action, 2=Mode, 3=GooglePack, 4=Uninstall, 5=Progress, 6=Handoff, 7=Finish

        Icon appIcon;
        ToolTip uiToolTip;
        Action contentResizeAction;
        float uiDpi = 1f;

        // Shared chrome controls
        Label lblBrandKicker;
        Label lblHeader;
        FlowLayoutPanel langSelectorPanel;
        MuseButton btnLangZhTw, btnLangZhCn, btnLangEn;
        MuseStepperBar stepperBar;
        Panel contentPanel;
        MuseButton btnBack;
        MuseButton btnNext;
        MuseButton btnCancel;

        // Welcome page controls
        TextBox txtConsentRepoUrl;
        MuseButton btnCopyRepoUrl;
        Label lblRepoUrlCopied;

        // Action page controls
        RoundedCardPanel healthCard;
        Panel healthIconBox;
        MuseIconKind healthIcon = MuseIconKind.RunningDot;
        Label lblHealthMsg;
        FlowLayoutPanel healthSegsRow;
        MuseButton btnRecheckHealth, btnToggleAdvanced;
        RadioButton rbResume, rbFreshOverwrite, rbUpdate, rbConnectMuse, rbSwitchMode, rbRotatePw, rbGooglePack, rbUninstall;
        MuseButton btnToggleRecoveryView;
        readonly List<ActionCardBinding> actionCardBindings = new List<ActionCardBinding>();

        // Finish page controls
        MuseButton btnFinishRepair;

        class ActionCardBinding
        {
            public RoundedCardPanel Card;
            public TableLayoutPanel HeaderRow;
            public RadioButton Radio;
            public MusePillBadge RecommendedBadge;
            public Label Desc;
            public SetupAction Action;
            public bool IsDanger;
            public bool Hovered;
        }

        // Mode page controls
        RoundedCardPanel fullCard, sbCard;
        TableLayoutPanel fullTop, sbTop;
        Label lblFullDesc, lblSbDesc;
        bool fullCardHovered = false;
        bool sbCardHovered = false;
        RadioButton rbModeFull, rbModeSandbox;
        RoundedInputBox boxInstallPath, boxSandboxPath, boxPort;
        TextBox txtInstallPath, txtSandboxPath, txtPort;
        MuseButton btnBrowseInstall, btnBrowseSandbox;
        CheckBox chkSkipBoot;

        // Google pack page controls
        CheckBox chkGpEnable, chkGpAgy, chkGpGeminiWeb, chkGpAiStudio;

        // Uninstall page controls
        CheckBox chkUninstRuntime, chkUninstWorkspace, chkUninstBackups;

        // Progress page controls
        class StepRowMeta
        {
            public string Id = "";
            public string RawStatus = "";
            public string RawDetail = "";
        }

        RoundedCardPanel progStatusCard;
        Panel progStatusIconBox;
        MuseIconKind progStatusIcon = MuseIconKind.RunningDot;
        Label lblProgStatus;
        MuseProgressBar progressBar;
        Label lblProgPercent;
        MuseStepsListView lvSteps;
        TableLayoutPanel progLayout;
        RoundedCardPanel logCard;
        Label lblLogTitle;
        TextBox txtLog;
        bool logExpanded = false;
        MuseButton btnToggleLog;
        MuseButton btnCopyError;
        Label lblCopyFeedback;
        System.Windows.Forms.Timer progPulseTimer;
        HashSet<string> completedSteps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int totalExpectedSteps = 9;
        string activeStepId = "";
        int subStepTicks = 0;
        bool copyErrorShown = false;

        // Handoff page controls
        MusePillBadge badgePcVerified, badgeCloudState;
        MuseIconRow handoffStep1, handoffStep2, handoffStep3;
        RoundedCardPanel handoffStatusCard;
        Panel handoffStatusIconBox;
        MuseIconKind handoffStatusIcon = MuseIconKind.WarnCircle;
        Label lblHandoffCodeCaption, lblHandoffCodeValue, lblHandoffStatus, lblHandoffFbNote, lblHandoffCopyFeedback;
        TextBox txtTrigger;
        MuseButton btnCopyTrigger, btnRefreshPairing, btnFallbackFile, btnApprove, btnReject;

        public WizardForm(PreflightReport preflightReport)
        {
            preflight = preflightReport;
            engine = new InstallEngine();
            options.InteractiveUser = preflight.InteractiveUser;
            options.InteractiveUserSid = preflight.InteractiveUserSid;
            options.InteractiveUserProfile = preflight.InteractiveUserProfile;
            options.ElevatedAccountMismatch = preflight.ElevatedAccountMismatch;
            selectedActionRadio = preflight.InterruptedCheckpointFound ? SetupAction.ResumeInterrupted : SetupAction.Update;
            ResetOptionsFromPreflight();

            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            uiDpi = MusePalette.ControlDpiScale(this);
            Rectangle wa = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea : new Rectangle(0, 0, 1920, 1080);
            int targetW = Math.Min(Math.Max(780, wa.Width - 40), Dip(920));
            int targetH = Math.Min(Math.Max(640, wa.Height - 40), Dip(796));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            Size = new Size(targetW, targetH);
            MinimumSize = Size;
            MaximumSize = Size;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = MusePalette.CanvasBg;
            ForeColor = MusePalette.InkPrimary;
            Font = MuseFonts.Body;
            FormClosing += OnFormClosing;

            appIcon = MusePalette.CreateMuseAppIcon();
            Icon = appIcon;
            uiToolTip = new ToolTip();
            uiToolTip.AutoPopDelay = 10000;
            uiToolTip.InitialDelay = 300;
            uiToolTip.ReshowDelay = 100;

            BuildChrome();
            RenderPage(0);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            MusePalette.ApplyWindows11Chrome(Handle);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                existingHealthGen++;
                StopPulseTimer();
                StopHandoffServer();
                contentResizeAction = null;
                if (uiToolTip != null) { uiToolTip.Dispose(); uiToolTip = null; }
                if (appIcon != null) { appIcon.Dispose(); appIcon = null; }
            }
            base.Dispose(disposing);
        }

        int Dip(int px)
        {
            return (int)Math.Round(px * uiDpi);
        }

        Padding DipPad(int left, int top, int right, int bottom)
        {
            return new Padding(Dip(left), Dip(top), Dip(right), Dip(bottom));
        }

        static bool IsCursorInside(Control ctrl)
        {
            if (ctrl == null || ctrl.IsDisposed) return false;
            try { return ctrl.ClientRectangle.Contains(ctrl.PointToClient(Control.MousePosition)); }
            catch { return false; }
        }

        void SafeBeginInvoke(Action action)
        {
            if (action == null || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (!IsDisposed) action();
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        SetupAction EffectiveAction()
        {
            if (options.Action == SetupAction.ResumeInterrupted)
                return options.ResumeOriginalAction;
            return options.Action;
        }

        static SetupAction ParseSavedAction(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return SetupAction.FreshInstall;
            string n = name.Trim();
            if (string.Equals(n, "FreshOverwrite", StringComparison.OrdinalIgnoreCase)) return SetupAction.FreshOverwrite;
            if (string.Equals(n, "Update", StringComparison.OrdinalIgnoreCase)) return SetupAction.Update;
            if (string.Equals(n, "Repair", StringComparison.OrdinalIgnoreCase)) return SetupAction.Repair;
            if (string.Equals(n, "SwitchMode", StringComparison.OrdinalIgnoreCase)) return SetupAction.SwitchMode;
            if (string.Equals(n, "RotatePassword", StringComparison.OrdinalIgnoreCase)) return SetupAction.RotatePassword;
            if (string.Equals(n, "ManageGooglePack", StringComparison.OrdinalIgnoreCase)) return SetupAction.ManageGooglePack;
            if (string.Equals(n, "Uninstall", StringComparison.OrdinalIgnoreCase)) return SetupAction.Uninstall;
            return SetupAction.FreshInstall;
        }

        void ResetOptionsFromPreflight()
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
                SetupCheckpoint cp = preflight.InterruptedCheckpoint;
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
            options.ResumeCompletedSteps = new List<string>();
            options.ResumeFromPhase = "";
            options.ResumeNeedsHandoff = false;
            options.ResumeOriginalAction = SetupAction.FreshInstall;
        }

        void ApplyInterruptedCheckpointToOptions()
        {
            ResetOptionsFromPreflight();
            if (!preflight.InterruptedCheckpointFound || preflight.InterruptedCheckpoint == null) return;
            SetupCheckpoint cp = preflight.InterruptedCheckpoint;
            options.InstallRoot = !string.IsNullOrWhiteSpace(cp.InstallRoot) ? cp.InstallRoot : @"C:\MuseUnleashed";
            options.Mode = string.IsNullOrWhiteSpace(cp.Mode) ? "full" : cp.Mode;
            options.SandboxDir = cp.SandboxDir ?? "";
            options.Port = (cp.Port >= 1024 && cp.Port <= 65535) ? cp.Port : 8888;
            options.HasBootTask = cp.HasBootTask;
            options.IsLegacyMigration = cp.IsLegacyMigration;
            options.PreserveUserStoppedFlag = cp.PreserveUserStoppedFlag;
            options.RemoveRuntimeData = cp.RemoveRuntimeData;
            options.RemoveWorkspaceData = cp.RemoveWorkspaceData;
            options.RemoveBackups = cp.RemoveBackups;
            options.GooglePackEnabled = cp.GooglePackEnabled;
            options.GoogleChannels = cp.GoogleChannels != null ? new List<string>(cp.GoogleChannels) : new List<string>();
            options.ResumeOriginalAction = ParseSavedAction(cp.Action);
            options.ResumeCompletedSteps = cp.CompletedSteps != null ? new List<string>(cp.CompletedSteps) : new List<string>();
            options.ResumeFromPhase = cp.Phase ?? "installing";
            options.ResumeNeedsHandoff = cp.NeedsHandoff ||
                options.ResumeOriginalAction == SetupAction.FreshInstall ||
                options.ResumeOriginalAction == SetupAction.FreshOverwrite ||
                options.ResumeOriginalAction == SetupAction.RotatePassword;
        }

        void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (engineRunning)
            {
                DialogResult ans = MessageBox.Show(
                    UiStrings.T("ConfirmCloseRunning"), UiStrings.T("WindowTitle"),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (ans != DialogResult.Yes) { e.Cancel = true; return; }
            }
            StopPulseTimer();
            StopHandoffServer();
        }

        void StopPulseTimer()
        {
            if (progPulseTimer != null)
            {
                try { progPulseTimer.Stop(); progPulseTimer.Dispose(); } catch { }
                progPulseTimer = null;
            }
        }

        void StopHandoffServer()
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

        void ClearPageControlRefs()
        {
            contentResizeAction = null;
            txtConsentRepoUrl = null;
            btnCopyRepoUrl = null;
            lblRepoUrlCopied = null;
            actionCardBindings.Clear();
            healthCard = null;
            healthIconBox = null;
            lblHealthMsg = null;
            healthSegsRow = null;
            btnRecheckHealth = null;
            btnToggleAdvanced = null;
            rbResume = rbFreshOverwrite = rbUpdate = rbConnectMuse = rbSwitchMode = rbRotatePw = rbGooglePack = rbUninstall = null;
            btnToggleRecoveryView = null;
            btnFinishRepair = null;
            fullCard = sbCard = null;
            fullTop = sbTop = null;
            lblFullDesc = lblSbDesc = null;
            rbModeFull = rbModeSandbox = null;
            boxInstallPath = boxSandboxPath = boxPort = null;
            txtInstallPath = txtSandboxPath = txtPort = null;
            btnBrowseInstall = btnBrowseSandbox = null;
            chkSkipBoot = null;
            chkGpEnable = chkGpAgy = chkGpGeminiWeb = chkGpAiStudio = null;
            chkUninstRuntime = chkUninstWorkspace = chkUninstBackups = null;
            progStatusCard = logCard = null;
            progStatusIconBox = null;
            lblProgStatus = lblProgPercent = lblCopyFeedback = null;
            progressBar = null;
            lvSteps = null;
            progLayout = null;
            lblLogTitle = null;
            txtLog = null;
            btnToggleLog = btnCopyError = null;
            badgePcVerified = badgeCloudState = null;
            handoffStep1 = handoffStep2 = handoffStep3 = null;
            handoffStatusCard = null;
            handoffStatusIconBox = null;
            lblHandoffCodeCaption = lblHandoffCodeValue = lblHandoffStatus = lblHandoffFbNote = lblHandoffCopyFeedback = null;
            txtTrigger = null;
            btnCopyTrigger = btnRefreshPairing = btnFallbackFile = btnApprove = btnReject = null;
        }

        void DisposeAndClearContent()
        {
            ClearPageControlRefs();
            contentPanel.SuspendLayout();
            try
            {
                while (contentPanel.Controls.Count > 0)
                {
                    Control c = contentPanel.Controls[0];
                    contentPanel.Controls.RemoveAt(0);
                    try { c.Dispose(); } catch { }
                }
                contentPanel.AutoScrollPosition = new Point(0, 0);
            }
            finally
            {
                contentPanel.ResumeLayout(true);
            }
        }

        int GetContentInnerWidth()
        {
            int w = contentPanel.ClientSize.Width - contentPanel.Padding.Horizontal;
            if (w < 320) w = Math.Max(320, Width - 80);
            return Math.Max(320, w - 4);
        }

        void ApplyScrollStackWidth(TableLayoutPanel stack, int innerW)
        {
            if (stack == null || stack.IsDisposed) return;
            stack.MinimumSize = new Size(innerW, 0);
            stack.MaximumSize = new Size(innerW, 0);
            stack.Width = innerW;
        }

        void TriggerContentReflow()
        {
            if (contentResizeAction != null && !IsDisposed)
                contentResizeAction();
        }

        void BuildChrome()
        {
            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 5;
            layout.Margin = Padding.Empty;
            layout.Padding = Padding.Empty;
            layout.BackColor = MusePalette.CanvasBg;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(110)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(68)));

            // Clean pure-white Muse header: refined logo, brand kicker + page heading, language pill, full-width stepper
            TableLayoutPanel topBar = new TableLayoutPanel();
            topBar.Dock = DockStyle.Fill;
            topBar.BackColor = MusePalette.Surface;
            topBar.ColumnCount = 1;
            topBar.RowCount = 2;
            topBar.Padding = DipPad(24, 10, 24, 6);
            topBar.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(52)));
            topBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            TableLayoutPanel titleRow = new TableLayoutPanel();
            titleRow.Dock = DockStyle.Fill;
            titleRow.BackColor = MusePalette.Surface;
            titleRow.ColumnCount = 3;
            titleRow.RowCount = 1;
            titleRow.Margin = Padding.Empty;
            titleRow.Padding = Padding.Empty;
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(54)));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            titleRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Panel glyphBox = new Panel();
            glyphBox.Size = new Size(Dip(42), Dip(42));
            glyphBox.Anchor = AnchorStyles.Left;
            glyphBox.Margin = DipPad(0, 4, 12, 4);
            glyphBox.BackColor = MusePalette.Surface;
            glyphBox.Paint += delegate(object s, PaintEventArgs pe)
            {
                MusePalette.DrawMuseGlyph(pe.Graphics, new Rectangle(0, 0, glyphBox.Width, glyphBox.Height));
            };

            TableLayoutPanel titleStack = new TableLayoutPanel();
            titleStack.Dock = DockStyle.Fill;
            titleStack.BackColor = MusePalette.Surface;
            titleStack.ColumnCount = 1;
            titleStack.RowCount = 2;
            titleStack.Margin = Padding.Empty;
            titleStack.Padding = DipPad(0, 2, 0, 2);
            titleStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            titleStack.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(17)));
            titleStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            lblBrandKicker = new Label();
            lblBrandKicker.Text = UiStrings.T("BrandName");
            lblBrandKicker.ForeColor = MusePalette.Primary;
            lblBrandKicker.BackColor = MusePalette.Surface;
            lblBrandKicker.Font = MuseFonts.BrandKicker;
            lblBrandKicker.Dock = DockStyle.Fill;
            lblBrandKicker.TextAlign = ContentAlignment.BottomLeft;
            lblBrandKicker.UseMnemonic = false;
            lblBrandKicker.Margin = Padding.Empty;

            lblHeader = new Label();
            lblHeader.ForeColor = MusePalette.InkPrimary;
            lblHeader.BackColor = MusePalette.Surface;
            lblHeader.Font = MuseFonts.PageTitle;
            lblHeader.Dock = DockStyle.Fill;
            lblHeader.TextAlign = ContentAlignment.MiddleLeft;
            lblHeader.AutoEllipsis = true;
            lblHeader.UseMnemonic = false;
            lblHeader.Margin = Padding.Empty;

            titleStack.Controls.Add(lblBrandKicker, 0, 0);
            titleStack.Controls.Add(lblHeader, 0, 1);

            langSelectorPanel = new FlowLayoutPanel();
            langSelectorPanel.AutoSize = true;
            langSelectorPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            langSelectorPanel.BackColor = MusePalette.Surface;
            langSelectorPanel.FlowDirection = FlowDirection.LeftToRight;
            langSelectorPanel.WrapContents = false;
            langSelectorPanel.Anchor = AnchorStyles.Right;
            langSelectorPanel.Margin = DipPad(12, 8, 0, 8);
            langSelectorPanel.Padding = Padding.Empty;

            btnLangZhTw = CreateLangChoiceButton("\u7e41\u9ad4\u4e2d\u6587", "zh-TW");
            btnLangZhCn = CreateLangChoiceButton("\u7b80\u4f53\u4e2d\u6587", "zh-CN");
            btnLangEn = CreateLangChoiceButton("English", "en");
            langSelectorPanel.Controls.Add(btnLangZhTw);
            langSelectorPanel.Controls.Add(btnLangZhCn);
            langSelectorPanel.Controls.Add(btnLangEn);

            titleRow.Controls.Add(glyphBox, 0, 0);
            titleRow.Controls.Add(titleStack, 1, 0);
            titleRow.Controls.Add(langSelectorPanel, 2, 0);

            stepperBar = new MuseStepperBar();
            stepperBar.Dock = DockStyle.Fill;
            stepperBar.BackColor = MusePalette.Surface;
            stepperBar.Margin = DipPad(0, 4, 0, 0);

            topBar.Controls.Add(titleRow, 0, 0);
            topBar.Controls.Add(stepperBar, 0, 1);

            Panel topLine = new Panel { Dock = DockStyle.Fill, BackColor = MusePalette.Hairline, Margin = Padding.Empty };

            contentPanel = new Panel();
            contentPanel.Dock = DockStyle.Fill;
            contentPanel.BackColor = MusePalette.CanvasBg;
            contentPanel.Padding = DipPad(24, 10, 24, 10);
            contentPanel.Margin = Padding.Empty;
            contentPanel.AutoScroll = true;
            contentPanel.Resize += delegate { TriggerContentReflow(); };

            Panel bottomLine = new Panel { Dock = DockStyle.Fill, BackColor = MusePalette.Hairline, Margin = Padding.Empty };

            // Balanced modern footer: Cancel on left, Back + Primary CTA on right
            TableLayoutPanel footer = new TableLayoutPanel();
            footer.Dock = DockStyle.Fill;
            footer.ColumnCount = 2;
            footer.RowCount = 1;
            footer.Padding = DipPad(24, 14, 24, 14);
            footer.Margin = Padding.Empty;
            footer.BackColor = MusePalette.Surface;
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            btnCancel = new MuseButton();
            btnCancel.Variant = MuseButtonVariant.Secondary;
            btnCancel.AutoSize = true;
            btnCancel.MinimumSize = new Size(Dip(96), Dip(38));
            btnCancel.Margin = Padding.Empty;
            btnCancel.Anchor = AnchorStyles.Left;
            btnCancel.Click += delegate { Close(); };

            FlowLayoutPanel rightBtns = new FlowLayoutPanel();
            rightBtns.Dock = DockStyle.Fill;
            rightBtns.FlowDirection = FlowDirection.RightToLeft;
            rightBtns.WrapContents = false;
            rightBtns.BackColor = MusePalette.Surface;
            rightBtns.Margin = Padding.Empty;
            rightBtns.Padding = Padding.Empty;

            btnNext = new MuseButton();
            btnNext.Variant = MuseButtonVariant.Primary;
            btnNext.AutoSize = true;
            btnNext.MinimumSize = new Size(Dip(132), Dip(38));
            btnNext.Margin = DipPad(10, 0, 0, 0);
            btnNext.Click += OnNextClicked;

            btnBack = new MuseButton();
            btnBack.Variant = MuseButtonVariant.Secondary;
            btnBack.IconKind = MuseIconKind.ChevronLeft;
            btnBack.AutoSize = true;
            btnBack.MinimumSize = new Size(Dip(106), Dip(38));
            btnBack.Margin = Padding.Empty;
            btnBack.Click += OnBackClicked;

            rightBtns.Controls.Add(btnNext);
            rightBtns.Controls.Add(btnBack);

            footer.Controls.Add(btnCancel, 0, 0);
            footer.Controls.Add(rightBtns, 1, 0);

            layout.Controls.Add(topBar, 0, 0);
            layout.Controls.Add(topLine, 0, 1);
            layout.Controls.Add(contentPanel, 0, 2);
            layout.Controls.Add(bottomLine, 0, 3);
            layout.Controls.Add(footer, 0, 4);

            Controls.Add(layout);
            AcceptButton = btnNext;
            CancelButton = btnCancel;
        }

        int StageIndexForPage(int page)
        {
            if (page == 0) return 0;
            if (page >= 1 && page <= 4) return 1;
            if (page == 5) return 2;
            if (page == 6) return 3;
            return 4;
        }

        void UpdateStepper()
        {
            if (stepperBar == null || stepperBar.IsDisposed) return;
            string[] stages = new string[]
            {
                UiStrings.T("StepWelcome"),
                UiStrings.T("StepConfigure"),
                UiStrings.T("StepInstall"),
                UiStrings.T("StepHandoff"),
                UiStrings.T("StepFinish")
            };
            stepperBar.SetSteps(stages, StageIndexForPage(currentPage));
        }

        string FriendlyModeName(string mode)
        {
            if (string.Equals(mode, "sandbox", StringComparison.OrdinalIgnoreCase))
                return UiStrings.T("ModeNameSandbox");
            return UiStrings.T("ModeNameFull");
        }

        bool NeedsCloudHandoffForAction()
        {
            SetupAction eff = EffectiveAction();
            return eff == SetupAction.FreshInstall ||
                eff == SetupAction.FreshOverwrite ||
                eff == SetupAction.RotatePassword ||
                eff == SetupAction.ConnectMuse ||
                (options.Action == SetupAction.ResumeInterrupted && options.ResumeNeedsHandoff);
        }

        MuseButton CreateLangChoiceButton(string label, string langCode)
        {
            MuseButton b = new MuseButton();
            b.Text = label;
            b.Variant = MuseButtonVariant.GhostPill;
            b.AutoSize = true;
            b.MinimumSize = new Size(Dip(68), Dip(30));
            b.Height = Dip(30);
            b.Margin = DipPad(4, 0, 0, 0);
            b.Click += delegate { SelectLanguage(langCode); };
            return b;
        }

        void UpdateLangSelectorStyles()
        {
            if (langSelectorPanel != null && !langSelectorPanel.IsDisposed)
                langSelectorPanel.Visible = (currentPage == 0);
            UpdateOneLangButton(btnLangZhTw, "zh-TW");
            UpdateOneLangButton(btnLangZhCn, "zh-CN");
            UpdateOneLangButton(btnLangEn, "en");
        }

        void UpdateOneLangButton(MuseButton btn, string langCode)
        {
            if (btn == null || btn.IsDisposed) return;
            bool active = string.Equals(UiStrings.CurrentLang, langCode, StringComparison.OrdinalIgnoreCase);
            btn.Variant = active ? MuseButtonVariant.Primary : MuseButtonVariant.GhostPill;
            btn.RefreshThemeFont();
            btn.Invalidate();
        }

        void ToggleLanguage()
        {
            string next = "en";
            if (UiStrings.CurrentLang == "zh-TW") next = "en";
            else if (UiStrings.CurrentLang == "en") next = "zh-TW";
            else next = "en";
            SelectLanguage(next);
        }

        void SelectLanguage(string langCode)
        {
            CaptureCurrentPageInputs();
            UiStrings.SetLanguage(langCode);
            if (currentPage == 5)
            {
                // Never restart InstallEngine worker on language toggle! Update text in place.
                UpdateChromeText();
                lblHeader.Text = UiStrings.T("ProgressTitle");
                btnNext.Text = UiStrings.T("BtnNext");
                if (lblProgStatus != null)
                {
                    lblProgStatus.Font = MuseFonts.CardTitle;
                    if (engineRunning)
                    {
                        lblProgStatus.Text = UiStrings.T("ProgressRunning");
                        uiToolTip.SetToolTip(lblProgStatus, "");
                    }
                    else if (lastOutcome != null && lastOutcome.Success)
                    {
                        lblProgStatus.Text = UiStrings.T(NeedsCloudHandoffForAction() ? "ProgressPcPass" : "ProgressPcPassDone");
                        uiToolTip.SetToolTip(lblProgStatus, "");
                    }
                    else if (lastOutcome != null)
                    {
                        string masked = InstallEngine.MaskSecrets(lastOutcome.ErrorMessage ?? "");
                        string singleLine = masked.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
                        lblProgStatus.Text = UiStrings.T("ProgressPcFail") + " (" + singleLine + ")";
                        uiToolTip.SetToolTip(lblProgStatus, UiStrings.T("ProgressPcFail") + " (" + masked + ")");
                    }
                }
                if (lblProgPercent != null) lblProgPercent.Font = MuseFonts.BodyMedium;
                if (lblLogTitle != null) { lblLogTitle.Font = MuseFonts.SmallBold; lblLogTitle.Text = UiStrings.T("LogSectionTitle"); }
                if (btnCopyError != null) { btnCopyError.Text = UiStrings.T("BtnCopyError"); btnCopyError.RefreshThemeFont(); }
                if (btnToggleLog != null) { btnToggleLog.Text = UiStrings.T(logExpanded ? "BtnHideLog" : "BtnShowLog"); btnToggleLog.RefreshThemeFont(); }
                if (lblCopyFeedback != null)
                {
                    lblCopyFeedback.Font = MuseFonts.BodyMedium;
                    if (!string.IsNullOrEmpty(lblCopyFeedback.Text))
                        lblCopyFeedback.Text = UiStrings.T("ErrorCopied");
                }
                RefreshStepListLocalization();
                UpdateProgressPercentLabel();
            }
            else if (currentPage == 6)
            {
                // Never kill/restart active HandoffServer on language toggle! Update text in place.
                UpdateChromeText();
                lblHeader.Text = UiStrings.T("HandoffTitle");
                btnNext.Text = UiStrings.T("BtnNext");
                btnNext.RefreshThemeFont();
                if (badgePcVerified != null) badgePcVerified.Text = UiStrings.T("StatusPcPassPill");
                if (handoffStep1 != null) handoffStep1.BodyText = UiStrings.T("HandoffStep1");
                if (handoffStep2 != null) handoffStep2.BodyText = UiStrings.T("HandoffStep2");
                if (handoffStep3 != null) handoffStep3.BodyText = UiStrings.T("HandoffStep3");
                if (btnCopyTrigger != null) { btnCopyTrigger.Text = UiStrings.T("BtnCopyTrigger"); btnCopyTrigger.RefreshThemeFont(); }
                if (btnRefreshPairing != null) { btnRefreshPairing.Text = UiStrings.T("BtnRefreshPairing"); btnRefreshPairing.RefreshThemeFont(); }
                if (btnFallbackFile != null) { btnFallbackFile.Text = UiStrings.T("BtnFallbackFile"); btnFallbackFile.RefreshThemeFont(); }
                if (btnApprove != null) { btnApprove.Text = UiStrings.T("BtnApprove"); btnApprove.RefreshThemeFont(); }
                if (btnReject != null) { btnReject.Text = UiStrings.T("BtnReject"); btnReject.RefreshThemeFont(); }
                if (lblHandoffFbNote != null) { lblHandoffFbNote.Font = MuseFonts.Small; lblHandoffFbNote.Text = UiStrings.T("HandoffFallbackNote"); }
                if (lblHandoffCopyFeedback != null)
                {
                    lblHandoffCopyFeedback.Font = MuseFonts.BodyMedium;
                    if (!string.IsNullOrEmpty(lblHandoffCopyFeedback.Text))
                        lblHandoffCopyFeedback.Text = UiStrings.T(handoffCopyFeedbackKey);
                }
                if (lblHandoffCodeCaption != null) { lblHandoffCodeCaption.Font = MuseFonts.SmallBold; lblHandoffCodeCaption.Text = UiStrings.T("HandoffCodeLabel"); }
                if (txtTrigger != null && !string.IsNullOrEmpty(handoffTriggerFallbackKey))
                {
                    txtTrigger.Text = string.IsNullOrEmpty(handoffTriggerFallbackArg)
                        ? UiStrings.T(handoffTriggerFallbackKey)
                        : UiStrings.F(handoffTriggerFallbackKey, handoffTriggerFallbackArg);
                }
                ApplyHandoffStateUi();
                TriggerContentReflow();
            }
            else
            {
                RenderPage(currentPage);
            }
        }

        void CaptureCurrentPageInputs()
        {
            if (currentPage == 1)
            {
                if (rbResume != null && rbResume.Checked) selectedActionRadio = SetupAction.ResumeInterrupted;
                else if (rbFreshOverwrite != null && rbFreshOverwrite.Checked) selectedActionRadio = SetupAction.FreshOverwrite;
                else if (rbUpdate != null && rbUpdate.Checked) selectedActionRadio = SetupAction.Update;
                else if (rbConnectMuse != null && rbConnectMuse.Checked) selectedActionRadio = SetupAction.ConnectMuse;
                else if (rbSwitchMode != null && rbSwitchMode.Checked) selectedActionRadio = SetupAction.SwitchMode;
                else if (rbRotatePw != null && rbRotatePw.Checked) selectedActionRadio = SetupAction.RotatePassword;
                else if (rbGooglePack != null && rbGooglePack.Checked) selectedActionRadio = SetupAction.ManageGooglePack;
                else if (rbUninstall != null && rbUninstall.Checked) selectedActionRadio = SetupAction.Uninstall;
            }
            else if (currentPage == 2)
            {
                if (rbModeFull != null && rbModeFull.Checked) modePageSelectedMode = "full";
                else if (rbModeSandbox != null && rbModeSandbox.Checked) modePageSelectedMode = "sandbox";
                if (txtInstallPath != null) options.InstallRoot = txtInstallPath.Text.Trim();
                if (txtSandboxPath != null) options.SandboxDir = txtSandboxPath.Text.Trim();
                int p;
                if (txtPort != null && int.TryParse(txtPort.Text.Trim(), out p) && p >= 1024 && p <= 65535)
                    options.Port = p;
                if (chkSkipBoot != null) options.HasBootTask = !chkSkipBoot.Checked;
            }
            else if (currentPage == 3 && chkGpEnable != null)
            {
                options.GooglePackEnabled = chkGpEnable.Checked;
                options.GoogleChannels = new List<string>();
                if (chkGpAgy != null && chkGpAgy.Checked) options.GoogleChannels.Add("agy");
                if (chkGpGeminiWeb != null && chkGpGeminiWeb.Checked) options.GoogleChannels.Add("gemini-web");
                if (chkGpAiStudio != null && chkGpAiStudio.Checked) options.GoogleChannels.Add("ai-studio");
            }
            else if (currentPage == 4 && chkUninstRuntime != null)
            {
                options.RemoveRuntimeData = chkUninstRuntime.Checked;
                options.RemoveWorkspaceData = chkUninstWorkspace != null && chkUninstWorkspace.Checked;
                options.RemoveBackups = chkUninstBackups != null && chkUninstBackups.Checked;
            }
        }

        void UpdateChromeText()
        {
            Text = UiStrings.T("WindowTitle");
            Font = MuseFonts.Body;
            if (lblBrandKicker != null) { lblBrandKicker.Font = MuseFonts.BrandKicker; lblBrandKicker.Text = UiStrings.T("BrandName"); }
            if (lblHeader != null) lblHeader.Font = MuseFonts.PageTitle;
            UpdateLangSelectorStyles();
            btnBack.Text = UiStrings.T("BtnBack");
            btnBack.RefreshThemeFont();
            btnCancel.Text = currentPage == 7 ? UiStrings.T("BtnClose") : UiStrings.T("BtnCancel");
            btnCancel.RefreshThemeFont();
            btnNext.RefreshThemeFont();
            UpdateStepper();
        }

        void RenderPage(int page)
        {
            currentPage = page;
            btnNext.Variant = MuseButtonVariant.Primary;
            btnNext.IconKind = (page == 0 || page == 1 || page == 5 || page == 6) ? MuseIconKind.ChevronRight : MuseIconKind.None;
            btnNext.IconOnRight = true;
            btnCancel.Visible = (page != 7);
            UpdateChromeText();
            DisposeAndClearContent();

            contentPanel.SuspendLayout();
            try
            {
                if (page == 0) RenderConsentPage();
                else if (page == 1) RenderActionPage();
                else if (page == 2) RenderModePage();
                else if (page == 3) RenderGooglePackPage();
                else if (page == 4) RenderUninstallPage();
                else if (page == 5) RenderProgressPage();
                else if (page == 6) RenderHandoffPage();
                else if (page == 7) RenderFinishPage();
                TriggerContentReflow();
            }
            finally
            {
                contentPanel.ResumeLayout(true);
            }
            contentPanel.HorizontalScroll.Maximum = 0;
            contentPanel.HorizontalScroll.Visible = false;
            TriggerContentReflow();
        }

        Panel CreateScrollStack()
        {
            TableLayoutPanel stack = new TableLayoutPanel();
            stack.ColumnCount = 1;
            stack.RowCount = 0;
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            stack.BackColor = MusePalette.CanvasBg;
            stack.Margin = Padding.Empty;
            stack.Padding = new Padding(0, 0, 0, 2);
            stack.Location = new Point(contentPanel.Padding.Left, contentPanel.Padding.Top);
            stack.AutoSize = true;
            stack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            return stack;
        }

        void AddStackItem(TableLayoutPanel stack, Control ctrl)
        {
            int idx = stack.RowCount++;
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ctrl.Dock = DockStyle.Fill;
            stack.Controls.Add(ctrl, 0, idx);
        }

        // ==================== PAGE 0: WELCOME / CONSENT ====================
        void RenderConsentPage()
        {
            lblHeader.Text = UiStrings.T("ConsentTitle");
            btnBack.Visible = false;
            btnNext.Visible = true;
            btnNext.Text = UiStrings.T("BtnNext");
            btnNext.Enabled = preflight.CanProceed;

            TableLayoutPanel stack = (TableLayoutPanel)CreateScrollStack();
            List<MuseIconRow> iconRows = new List<MuseIconRow>();
            List<Label> wrapLabels = new List<Label>();

            // 1. Hero Welcome + 2x2 Feature Highlights Card
            RoundedCardPanel heroCard = new RoundedCardPanel();
            heroCard.CornerRadius = 14f;
            heroCard.Padding = DipPad(18, 6, 18, 6);
            heroCard.Margin = new Padding(0, 0, 0, Dip(5));
            heroCard.AutoSize = true;
            heroCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel heroInner = new TableLayoutPanel();
            heroInner.Dock = DockStyle.Fill;
            heroInner.ColumnCount = 1;
            heroInner.RowCount = 4;
            heroInner.AutoSize = true;
            heroInner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            heroInner.BackColor = MusePalette.Surface;
            heroInner.Margin = Padding.Empty;
            heroInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heroInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            heroInner.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(6)));
            heroInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            heroInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblLead = new Label();
            lblLead.Text = UiStrings.T("ConsentLead");
            lblLead.Font = MuseFonts.Body;
            lblLead.ForeColor = MusePalette.InkPrimary;
            lblLead.BackColor = MusePalette.Surface;
            lblLead.AutoSize = true;
            lblLead.UseMnemonic = false;
            lblLead.Margin = new Padding(0, 0, 0, 1);
            wrapLabels.Add(lblLead);

            Panel divider = new Panel { Height = 1, Dock = DockStyle.Top, BackColor = MusePalette.RowDivider, Margin = new Padding(0, 3, 0, 3) };

            Label lblWhat = new Label();
            lblWhat.Text = UiStrings.T("ConsentWhatTitle");
            lblWhat.Font = MuseFonts.SmallBold;
            lblWhat.ForeColor = MusePalette.Primary;
            lblWhat.BackColor = MusePalette.Surface;
            lblWhat.AutoSize = true;
            lblWhat.UseMnemonic = false;
            lblWhat.Margin = new Padding(0, 0, 0, 3);

            TableLayoutPanel featGrid = new TableLayoutPanel();
            featGrid.Dock = DockStyle.Fill;
            featGrid.AutoSize = true;
            featGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            featGrid.BackColor = MusePalette.Surface;
            featGrid.ColumnCount = 2;
            featGrid.RowCount = 2;
            featGrid.Margin = Padding.Empty;
            featGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            featGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            featGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            featGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            MuseIconRow f1 = MakeFeatureRow(MuseIconKind.Folder, "ConsentFeat1Title", "ConsentFeat1Desc", DipPad(0, 0, 14, 3));
            MuseIconRow f2 = MakeFeatureRow(MuseIconKind.Shield, "ConsentFeat2Title", "ConsentFeat2Desc", DipPad(8, 0, 0, 3));
            MuseIconRow f3 = MakeFeatureRow(MuseIconKind.Lock, "ConsentFeat3Title", "ConsentFeat3Desc", DipPad(0, 0, 14, 0));
            MuseIconRow f4 = MakeFeatureRow(MuseIconKind.Sparkle, "ConsentFeat4Title", "ConsentFeat4Desc", DipPad(8, 0, 0, 0));
            featGrid.Controls.Add(f1, 0, 0);
            featGrid.Controls.Add(f2, 1, 0);
            featGrid.Controls.Add(f3, 0, 1);
            featGrid.Controls.Add(f4, 1, 1);

            heroInner.Controls.Add(lblLead, 0, 0);
            heroInner.Controls.Add(divider, 0, 1);
            heroInner.Controls.Add(lblWhat, 0, 2);
            heroInner.Controls.Add(featGrid, 0, 3);
            heroCard.Controls.Add(heroInner);
            AddStackItem(stack, heroCard);

            // 2. Smooth Setup Tip: Share Repository URL with Muse First
            RoundedCardPanel repoCard = new RoundedCardPanel();
            repoCard.CornerRadius = 12f;
            repoCard.FillColor = MusePalette.Surface;
            repoCard.BorderColor = MusePalette.SandboxCardBorder;
            repoCard.AccentBarColor = MusePalette.Primary;
            repoCard.AccentBarWidth = 4f;
            repoCard.DrawSoftShadow = false;
            repoCard.Padding = DipPad(20, 6, 16, 6);
            repoCard.Margin = new Padding(0, 0, 0, Dip(5));
            repoCard.AutoSize = true;
            repoCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel repoInner = new TableLayoutPanel();
            repoInner.Dock = DockStyle.Fill;
            repoInner.AutoSize = true;
            repoInner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            repoInner.BackColor = MusePalette.Surface;
            repoInner.ColumnCount = 1;
            repoInner.RowCount = 3;
            repoInner.Margin = Padding.Empty;
            repoInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            repoInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            repoInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            repoInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblRepoTitle = new Label
            {
                Text = UiStrings.T("ConsentRepoTitle"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.Primary,
                BackColor = MusePalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, Dip(2))
            };
            Label lblRepoDesc = new Label
            {
                Text = UiStrings.T("ConsentRepoDesc"),
                Font = MuseFonts.Small,
                ForeColor = MusePalette.InkSecondary,
                BackColor = MusePalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, Dip(3))
            };
            wrapLabels.Add(lblRepoDesc);

            TableLayoutPanel urlRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                ColumnCount = 3,
                RowCount = 1,
                Margin = Padding.Empty
            };
            urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            urlRow.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(36)));

            RoundedInputBox repoUrlBox = new RoundedInputBox
            {
                Dock = DockStyle.Fill,
                Height = Dip(34),
                ReadOnlyFillColor = MusePalette.SurfaceMuted,
                Margin = DipPad(0, 1, 8, 1)
            };
            repoUrlBox.BorderColor = MusePalette.SandboxCardBorder;
            txtConsentRepoUrl = repoUrlBox.InnerTextBox;
            txtConsentRepoUrl.ReadOnly = true;
            txtConsentRepoUrl.Font = MuseFonts.Mono;
            txtConsentRepoUrl.Text = BuildInfo.RepoUrl;

            btnCopyRepoUrl = new MuseButton
            {
                Text = UiStrings.T("BtnCopyUrl"),
                Variant = MuseButtonVariant.Primary,
                IconKind = MuseIconKind.Copy,
                AutoSize = true,
                MinimumSize = new Size(Dip(108), Dip(34)),
                Height = Dip(34),
                Anchor = AnchorStyles.Left,
                Margin = Padding.Empty
            };
            btnCopyRepoUrl.Click += delegate { CopyConsentRepoUrl(); };

            lblRepoUrlCopied = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                ForeColor = MusePalette.SuccessHover,
                BackColor = MusePalette.Surface,
                Font = MuseFonts.SmallBold,
                Anchor = AnchorStyles.Left,
                Padding = DipPad(8, 0, 0, 0),
                Text = ""
            };

            urlRow.Controls.Add(repoUrlBox, 0, 0);
            urlRow.Controls.Add(btnCopyRepoUrl, 1, 0);
            urlRow.Controls.Add(lblRepoUrlCopied, 2, 0);

            repoInner.Controls.Add(lblRepoTitle, 0, 0);
            repoInner.Controls.Add(lblRepoDesc, 0, 1);
            repoInner.Controls.Add(urlRow, 0, 2);
            repoCard.Controls.Add(repoInner);
            AddStackItem(stack, repoCard);

            // 3. Required Unofficial / Non-Affiliation Notice (inside Welcome body, never in header/title bar)
            RoundedCardPanel noticeCard = new RoundedCardPanel();
            noticeCard.CornerRadius = 12f;
            noticeCard.FillColor = MusePalette.PrimaryLight;
            noticeCard.BorderColor = MusePalette.SandboxCardBorder;
            noticeCard.AccentBarColor = MusePalette.Primary;
            noticeCard.AccentBarWidth = 4f;
            noticeCard.DrawSoftShadow = false;
            noticeCard.Padding = DipPad(20, 4, 16, 4);
            noticeCard.Margin = new Padding(0, 0, 0, Dip(5));
            noticeCard.AutoSize = true;
            noticeCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            MuseIconRow noticeRow = new MuseIconRow
            {
                IconKind = MuseIconKind.InfoCircle,
                IconSizeDip = 18,
                VerticalPadDip = 1,
                TitleText = UiStrings.T("ConsentNoticeTitle"),
                BodyText = UiStrings.T("ConsentNoticeBody"),
                TitleColor = MusePalette.PrimaryHover,
                BodyColor = MusePalette.InkSecondary,
                BackColor = MusePalette.PrimaryLight,
                Dock = DockStyle.Top,
                Margin = Padding.Empty
            };
            iconRows.Add(noticeRow);
            noticeCard.Controls.Add(noticeRow);
            AddStackItem(stack, noticeCard);

            // 4. System Readiness Checklist Card (compact 2-column grid for OK checks + full-width warnings)
            RoundedCardPanel checkCard = new RoundedCardPanel();
            checkCard.CornerRadius = 14f;
            checkCard.Padding = DipPad(18, 5, 18, 5);
            checkCard.Margin = new Padding(0, 0, 0, Dip(5));
            checkCard.AutoSize = true;
            checkCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel checkList = new TableLayoutPanel();
            checkList.Dock = DockStyle.Fill;
            checkList.AutoSize = true;
            checkList.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            checkList.BackColor = MusePalette.Surface;
            checkList.ColumnCount = 1;
            checkList.RowCount = 0;
            checkList.Margin = Padding.Empty;
            checkList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Label lblCheckTitle = new Label
            {
                Text = UiStrings.T("ConsentCheckTitle"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.Primary,
                BackColor = MusePalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, 2)
            };
            AddStackItem(checkList, lblCheckTitle);

            TableLayoutPanel checkGrid = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                ColumnCount = 2,
                RowCount = 0,
                Margin = Padding.Empty
            };
            checkGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            checkGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            List<MuseIconRow> halfCheckRows = new List<MuseIconRow>();
            List<KeyValuePair<MuseIconKind, KeyValuePair<string, Color>>> compactItems = new List<KeyValuePair<MuseIconKind, KeyValuePair<string, Color>>>();
            if (preflight.ArchitectureSupported)
                compactItems.Add(new KeyValuePair<MuseIconKind, KeyValuePair<string, Color>>(MuseIconKind.CheckCircle, new KeyValuePair<string, Color>(UiStrings.T("PreflightOsOk"), MusePalette.InkPrimary)));
            if (preflight.IsAdmin)
                compactItems.Add(new KeyValuePair<MuseIconKind, KeyValuePair<string, Color>>(MuseIconKind.CheckCircle, new KeyValuePair<string, Color>(UiStrings.T("PreflightAdminOk"), MusePalette.InkPrimary)));
            if (preflight.FreeDiskMbSystemDrive > 0)
                compactItems.Add(new KeyValuePair<MuseIconKind, KeyValuePair<string, Color>>(MuseIconKind.CheckCircle, new KeyValuePair<string, Color>(UiStrings.F("PreflightDiskOk", preflight.FreeDiskMbSystemDrive / 1024.0), MusePalette.InkPrimary)));
            if (preflight.OfficialMuseInstalled)
                compactItems.Add(new KeyValuePair<MuseIconKind, KeyValuePair<string, Color>>(MuseIconKind.CheckCircle, new KeyValuePair<string, Color>(UiStrings.T("PreflightOfficialYes"), MusePalette.InkPrimary)));
            else
                compactItems.Add(new KeyValuePair<MuseIconKind, KeyValuePair<string, Color>>(MuseIconKind.InfoCircle, new KeyValuePair<string, Color>(UiStrings.T("PreflightOfficialNo"), MusePalette.InkSecondary)));

            for (int ci = 0; ci < compactItems.Count; ci++)
            {
                int col = ci % 2;
                int rowIdx = ci / 2;
                if (col == 0)
                {
                    checkGrid.RowCount++;
                    checkGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                }
                MuseIconRow r = new MuseIconRow
                {
                    IconKind = compactItems[ci].Key,
                    IconSizeDip = 15,
                    VerticalPadDip = 1,
                    BodyText = compactItems[ci].Value.Key,
                    BodyColor = compactItems[ci].Value.Value,
                    BackColor = MusePalette.Surface,
                    Dock = DockStyle.Fill,
                    Margin = col == 0 ? DipPad(0, 0, 10, 1) : DipPad(6, 0, 0, 1)
                };
                halfCheckRows.Add(r);
                checkGrid.Controls.Add(r, col, rowIdx);
            }
            if (compactItems.Count > 0)
                AddStackItem(checkList, checkGrid);

            if (preflight.ExistingInstallFound)
            {
                string key = preflight.IsLegacyMuseForWindows ? "PreflightExistingLegacy" : "PreflightExisting";
                AddCheckRow(checkList, iconRows, MuseIconKind.InfoCircle, UiStrings.F(key, preflight.ExistingInstallRoot), MusePalette.InkPrimary);
            }
            foreach (string w in preflight.Warnings)
            {
                if (preflight.InterruptedCheckpointFound &&
                    w != null && w.StartsWith("An unfinished previous install journal was detected", StringComparison.OrdinalIgnoreCase))
                    continue;
                AddCheckRow(checkList, iconRows, MuseIconKind.WarnCircle, w, MusePalette.Warn);
            }

            checkCard.Controls.Add(checkList);
            AddStackItem(stack, checkCard);

            // 5. Bottom Readiness Status Banner
            RoundedCardPanel statusCard = new RoundedCardPanel();
            statusCard.CornerRadius = 12f;
            statusCard.DrawSoftShadow = false;
            statusCard.AccentBarWidth = 4f;
            statusCard.Padding = DipPad(20, 5, 16, 5);
            statusCard.Margin = Padding.Empty;
            statusCard.AutoSize = true;
            statusCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            if (preflight.BlockingErrors.Count > 0)
            {
                statusCard.FillColor = MusePalette.DangerBg;
                statusCard.BorderColor = MusePalette.DangerBorder;
                statusCard.AccentBarColor = MusePalette.Danger;
                StringBuilder eb = new StringBuilder();
                foreach (string err in preflight.BlockingErrors)
                {
                    if (eb.Length > 0) eb.AppendLine();
                    eb.Append("- ").Append(err);
                }
                MuseIconRow errRow = new MuseIconRow
                {
                    IconKind = MuseIconKind.ErrorCircle,
                    IconSizeDip = 18,
                    VerticalPadDip = 2,
                    TitleText = UiStrings.T("PreflightBlocked"),
                    BodyText = eb.ToString(),
                    TitleColor = MusePalette.DangerHover,
                    BodyColor = MusePalette.DangerHover,
                    BackColor = MusePalette.DangerBg,
                    Dock = DockStyle.Top,
                    Margin = Padding.Empty
                };
                iconRows.Add(errRow);
                statusCard.Controls.Add(errRow);
            }
            else if (preflight.InterruptedCheckpointFound)
            {
                statusCard.FillColor = MusePalette.WarnBg;
                statusCard.BorderColor = MusePalette.WarnBorder;
                statusCard.AccentBarColor = MusePalette.WarnAccent;
                MuseIconRow warnRow = new MuseIconRow
                {
                    IconKind = MuseIconKind.WarnCircle,
                    IconSizeDip = 18,
                    VerticalPadDip = 1,
                    TitleText = UiStrings.T("PreflightInterruptedTitle"),
                    BodyText = UiStrings.T("PreflightInterruptedBody"),
                    TitleColor = MusePalette.Warn,
                    BodyColor = MusePalette.InkPrimary,
                    BackColor = MusePalette.WarnBg,
                    Dock = DockStyle.Top,
                    Margin = Padding.Empty
                };
                iconRows.Add(warnRow);
                statusCard.Controls.Add(warnRow);
            }
            else
            {
                statusCard.FillColor = MusePalette.SuccessBg;
                statusCard.BorderColor = MusePalette.SuccessBorder;
                statusCard.AccentBarColor = MusePalette.Success;
                MuseIconRow okRow = new MuseIconRow
                {
                    IconKind = MuseIconKind.CheckCircle,
                    IconSizeDip = 18,
                    VerticalPadDip = 1,
                    TitleText = UiStrings.T("PreflightReady"),
                    TitleColor = MusePalette.SuccessHover,
                    BackColor = MusePalette.SuccessBg,
                    Dock = DockStyle.Top,
                    Margin = Padding.Empty
                };
                iconRows.Add(okRow);
                statusCard.Controls.Add(okRow);
            }
            AddStackItem(stack, statusCard);

            contentPanel.Controls.Add(stack);

            contentResizeAction = delegate
            {
                int innerW = GetContentInnerWidth();
                ApplyScrollStackWidth(stack, innerW);
                int cardBodyW = Math.Max(240, innerW - Dip(44));
                foreach (Label wl in wrapLabels)
                    wl.MaximumSize = new Size(cardBodyW, 0);

                int halfW = Math.Max(140, (cardBodyW - Dip(26)) / 2);
                f1.Height = f1.MeasureHeightForWidth(halfW);
                f2.Height = f2.MeasureHeightForWidth(halfW);
                f3.Height = f3.MeasureHeightForWidth(halfW);
                f4.Height = f4.MeasureHeightForWidth(halfW);

                foreach (MuseIconRow hr in halfCheckRows)
                    hr.Height = hr.MeasureHeightForWidth(halfW);

                foreach (MuseIconRow row in iconRows)
                    row.Height = row.MeasureHeightForWidth(cardBodyW);
            };
        }

        void CopyConsentRepoUrl()
        {
            try
            {
                Clipboard.SetText(BuildInfo.RepoUrl);
                if (lblRepoUrlCopied != null && !lblRepoUrlCopied.IsDisposed)
                    lblRepoUrlCopied.Text = UiStrings.T("RepoUrlCopied");
            }
            catch { }
        }

        MuseIconRow MakeFeatureRow(MuseIconKind icon, string titleKey, string descKey, Padding margin)
        {
            return new MuseIconRow
            {
                IconKind = icon,
                IconSizeDip = 24,
                VerticalPadDip = 1,
                TitleText = UiStrings.T(titleKey),
                BodyText = UiStrings.T(descKey),
                TitleColor = MusePalette.InkPrimary,
                BodyColor = MusePalette.InkSecondary,
                BackColor = MusePalette.Surface,
                Dock = DockStyle.Fill,
                Margin = margin
            };
        }

        void AddCheckRow(TableLayoutPanel list, List<MuseIconRow> tracker, MuseIconKind icon, string text, Color color)
        {
            MuseIconRow row = new MuseIconRow
            {
                IconKind = icon,
                IconSizeDip = 15,
                VerticalPadDip = 1,
                BodyText = text,
                BodyColor = color,
                BackColor = MusePalette.Surface,
                Margin = new Padding(0, 0, 0, 1)
            };
            tracker.Add(row);
            AddStackItem(list, row);
        }

        string FriendlyActionName(string actionName)
        {
            string key = "ActionName_" + (string.IsNullOrWhiteSpace(actionName) ? "FreshInstall" : actionName.Trim());
            string val = UiStrings.T(key);
            return val == key ? UiStrings.T("ActionName_FreshInstall") : val;
        }

        // ==================== PAGE 1: RECOVERY OR MANAGE EXISTING SETUP ====================
        void RenderActionPage()
        {
            if (preflight.InterruptedCheckpointFound && !showingFullActionsDespiteInterrupt)
            {
                RenderRecoveryActionPage();
                return;
            }

            lblHeader.Text = UiStrings.T("ActionTitle");
            btnBack.Visible = true;
            btnNext.Visible = true;
            btnNext.Enabled = true;
            btnNext.Text = UiStrings.T("BtnNext");

            if (selectedActionRadio == SetupAction.ResumeInterrupted)
                selectedActionRadio = SetupAction.Update;

            TableLayoutPanel stack = (TableLayoutPanel)CreateScrollStack();
            List<Label> wrapLabels = new List<Label>();

            // Summary header + live automatic health check card
            healthCard = new RoundedCardPanel();
            healthCard.CornerRadius = 12f;
            healthCard.FillColor = MusePalette.PrimaryLight;
            healthCard.BorderColor = MusePalette.SandboxCardBorder;
            healthCard.AccentBarColor = MusePalette.Primary;
            healthCard.AccentBarWidth = 4f;
            healthCard.DrawSoftShadow = false;
            healthCard.Padding = DipPad(18, 9, 14, 9);
            healthCard.Margin = new Padding(0, 0, 0, Dip(10));
            healthCard.AutoSize = true;
            healthCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel healthInner = new TableLayoutPanel();
            healthInner.Dock = DockStyle.Fill;
            healthInner.AutoSize = true;
            healthInner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            healthInner.BackColor = MusePalette.PrimaryLight;
            healthInner.ColumnCount = 1;
            healthInner.RowCount = 3;
            healthInner.Margin = Padding.Empty;
            healthInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            healthInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            healthInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            healthInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            TableLayoutPanel topMetaRow = new TableLayoutPanel();
            topMetaRow.Dock = DockStyle.Fill;
            topMetaRow.AutoSize = true;
            topMetaRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            topMetaRow.BackColor = MusePalette.PrimaryLight;
            topMetaRow.ColumnCount = 2;
            topMetaRow.RowCount = 1;
            topMetaRow.Margin = new Padding(0, 0, 0, Dip(5));
            topMetaRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            topMetaRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            FlowLayoutPanel metaRow = new FlowLayoutPanel();
            metaRow.Dock = DockStyle.Fill;
            metaRow.AutoSize = true;
            metaRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            metaRow.BackColor = MusePalette.PrimaryLight;
            metaRow.FlowDirection = FlowDirection.LeftToRight;
            metaRow.WrapContents = true;
            metaRow.Padding = Padding.Empty;
            metaRow.Margin = Padding.Empty;

            MusePillBadge locPill = new MusePillBadge
            {
                Text = UiStrings.F("ActionLocationLabel", preflight.ExistingInstallRoot),
                FillColor = MusePalette.Surface,
                BorderColor = MusePalette.SandboxCardBorder,
                TextColor = MusePalette.InkPrimary,
                Margin = new Padding(0, 0, 8, 2)
            };
            MusePillBadge modePill = new MusePillBadge
            {
                Text = UiStrings.F("ActionModeLabel", FriendlyModeName(preflight.ExistingMode)),
                FillColor = string.Equals(preflight.ExistingMode, "sandbox", StringComparison.OrdinalIgnoreCase)
                    ? MusePalette.Surface
                    : MusePalette.DangerBg,
                BorderColor = string.Equals(preflight.ExistingMode, "sandbox", StringComparison.OrdinalIgnoreCase)
                    ? MusePalette.BorderStrong
                    : MusePalette.DangerBorder,
                TextColor = string.Equals(preflight.ExistingMode, "sandbox", StringComparison.OrdinalIgnoreCase)
                    ? MusePalette.Primary
                    : MusePalette.DangerHover,
                Margin = new Padding(0, 0, 8, 2)
            };
            metaRow.Controls.Add(locPill);
            metaRow.Controls.Add(modePill);
            if (preflight.IsLegacyMuseForWindows)
            {
                MusePillBadge legPill = new MusePillBadge
                {
                    Text = UiStrings.T("ActionLegacyBadge"),
                    FillColor = MusePalette.WarnBg,
                    BorderColor = MusePalette.WarnBorder,
                    TextColor = MusePalette.Warn,
                    Margin = new Padding(0, 0, 8, 2)
                };
                metaRow.Controls.Add(legPill);
            }

            btnRecheckHealth = new MuseButton
            {
                Text = UiStrings.T("BtnRecheckHealth"),
                Variant = MuseButtonVariant.Secondary,
                AutoSize = true,
                MinimumSize = new Size(Dip(78), Dip(26)),
                Height = Dip(26),
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                Margin = DipPad(8, 0, 0, 0)
            };
            btnRecheckHealth.Click += delegate { StartExistingHealthCheckAsync(true); };

            topMetaRow.Controls.Add(metaRow, 0, 0);
            topMetaRow.Controls.Add(btnRecheckHealth, 1, 0);

            TableLayoutPanel healthStatusRow = new TableLayoutPanel();
            healthStatusRow.Dock = DockStyle.Fill;
            healthStatusRow.AutoSize = true;
            healthStatusRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            healthStatusRow.BackColor = MusePalette.PrimaryLight;
            healthStatusRow.ColumnCount = 2;
            healthStatusRow.RowCount = 1;
            healthStatusRow.Margin = Padding.Empty;
            healthStatusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(22)));
            healthStatusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            healthIconBox = new Panel { Width = Dip(16), Height = Dip(16), BackColor = MusePalette.PrimaryLight, Margin = DipPad(0, 2, 6, 0) };
            healthIconBox.Paint += delegate(object s, PaintEventArgs pe)
            {
                MusePalette.DrawVectorIcon(pe.Graphics, healthIcon, new RectangleF(0f, 0f, healthIconBox.Width - 1f, healthIconBox.Height - 1f), 0);
            };

            lblHealthMsg = new Label
            {
                Text = UiStrings.T("HealthChecking"),
                Font = MuseFonts.BodyMedium,
                ForeColor = MusePalette.InkPrimary,
                BackColor = MusePalette.PrimaryLight,
                AutoSize = true,
                UseMnemonic = false,
                Margin = Padding.Empty
            };
            wrapLabels.Add(lblHealthMsg);
            healthStatusRow.Controls.Add(healthIconBox, 0, 0);
            healthStatusRow.Controls.Add(lblHealthMsg, 1, 0);

            healthSegsRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.PrimaryLight,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = DipPad(22, 5, 0, 0),
                Padding = Padding.Empty,
                Visible = false
            };

            healthInner.Controls.Add(topMetaRow, 0, 0);
            healthInner.Controls.Add(healthStatusRow, 0, 1);
            healthInner.Controls.Add(healthSegsRow, 0, 2);
            healthCard.Controls.Add(healthInner);
            AddStackItem(stack, healthCard);

            // Action cards: 4 full-width horizontal rows (main) OR 3 full-width horizontal rows (advanced)
            actionCardBindings.Clear();
            Padding rowPad = DipPad(16, 9, 14, 9);
            Padding rowMargin = new Padding(0, 0, 0, Dip(7));

            if (!showingAdvancedActions)
            {
                if (selectedActionRadio != SetupAction.Update &&
                    selectedActionRadio != SetupAction.ConnectMuse &&
                    selectedActionRadio != SetupAction.SwitchMode &&
                    selectedActionRadio != SetupAction.Uninstall)
                {
                    selectedActionRadio = (existingHealth != null &&
                        string.Equals(existingHealth.RecommendedAction, "ConnectMuse", StringComparison.OrdinalIgnoreCase))
                        ? SetupAction.ConnectMuse
                        : SetupAction.Update;
                }

                rbUpdate = AddCompactActionRow(stack, wrapLabels, SetupAction.Update, "ActUpdateOrRepairTitle", "ActUpdateOrRepairDesc", false, rowMargin, rowPad);
                rbConnectMuse = AddCompactActionRow(stack, wrapLabels, SetupAction.ConnectMuse, "ActConnectMuseTitle", "ActConnectMuseDesc", false, rowMargin, rowPad);
                rbSwitchMode = AddCompactActionRow(stack, wrapLabels, SetupAction.SwitchMode, "ActSwitchModeTitle", "ActSwitchModeDesc", false, rowMargin, rowPad);
                rbUninstall = AddCompactActionRow(stack, wrapLabels, SetupAction.Uninstall, "ActUninstallTitle", "ActUninstallDesc", true, new Padding(0, 0, 0, Dip(2)), rowPad);
            }
            else
            {
                if (selectedActionRadio != SetupAction.RotatePassword &&
                    selectedActionRadio != SetupAction.FreshOverwrite &&
                    selectedActionRadio != SetupAction.ManageGooglePack)
                {
                    selectedActionRadio = SetupAction.RotatePassword;
                }

                Label lblAdvHint = new Label
                {
                    Text = UiStrings.T("ActionAdvancedHint"),
                    Font = MuseFonts.SmallBold,
                    ForeColor = MusePalette.InkSecondary,
                    BackColor = MusePalette.CanvasBg,
                    AutoSize = true,
                    UseMnemonic = false,
                    Margin = DipPad(2, 2, 0, 6)
                };
                wrapLabels.Add(lblAdvHint);
                AddStackItem(stack, lblAdvHint);

                rbRotatePw = AddCompactActionRow(stack, wrapLabels, SetupAction.RotatePassword, "ActRotatePasswordTitle", "ActRotatePasswordDesc", false, rowMargin, rowPad);
                rbFreshOverwrite = AddCompactActionRow(stack, wrapLabels, SetupAction.FreshOverwrite, "ActFreshOverwriteTitle", "ActFreshOverwriteDesc", false, rowMargin, rowPad);
                rbGooglePack = AddCompactActionRow(stack, wrapLabels, SetupAction.ManageGooglePack, "ActGooglePackTitle", "ActGooglePackDesc", false, new Padding(0, 0, 0, Dip(2)), rowPad);
            }

            FlowLayoutPanel bottomToggleRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.CanvasBg,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = DipPad(0, 6, 0, 0)
            };

            btnToggleAdvanced = new MuseButton
            {
                Text = UiStrings.T(showingAdvancedActions ? "BtnBackToMainOptions" : "BtnAdvancedOptions"),
                Variant = MuseButtonVariant.Secondary,
                IconKind = showingAdvancedActions ? MuseIconKind.ChevronLeft : MuseIconKind.ChevronRight,
                IconOnRight = !showingAdvancedActions,
                AutoSize = true,
                Height = Dip(32),
                Margin = DipPad(0, 0, 10, 0)
            };
            btnToggleAdvanced.Click += delegate
            {
                showingAdvancedActions = !showingAdvancedActions;
                RenderPage(1);
            };
            bottomToggleRow.Controls.Add(btnToggleAdvanced);

            if (preflight.InterruptedCheckpointFound)
            {
                btnToggleRecoveryView = new MuseButton
                {
                    Text = UiStrings.T("BtnBackToRecovery"),
                    Variant = MuseButtonVariant.Secondary,
                    AutoSize = true,
                    Height = Dip(32),
                    Margin = Padding.Empty
                };
                btnToggleRecoveryView.Click += delegate
                {
                    showingFullActionsDespiteInterrupt = false;
                    showingAdvancedActions = false;
                    selectedActionRadio = SetupAction.ResumeInterrupted;
                    RenderPage(1);
                };
                bottomToggleRow.Controls.Add(btnToggleRecoveryView);
            }
            AddStackItem(stack, bottomToggleRow);

            UpdateActionCardStyles();
            contentPanel.Controls.Add(stack);

            contentResizeAction = delegate
            {
                int innerW = GetContentInnerWidth();
                ApplyScrollStackWidth(stack, innerW);
                int recheckW = btnRecheckHealth != null ? btnRecheckHealth.GetPreferredSize(Size.Empty).Width + Dip(16) : 0;
                metaRow.MaximumSize = new Size(Math.Max(220, innerW - Dip(44) - recheckW), 0);
                int msgW = Math.Max(240, innerW - Dip(70));
                if (lblHealthMsg != null) lblHealthMsg.MaximumSize = new Size(msgW, 0);
                if (healthSegsRow != null) healthSegsRow.MaximumSize = new Size(msgW, 0);
                int bodyW = Math.Max(260, innerW - Dip(64));
                foreach (Label wl in wrapLabels)
                {
                    if (wl != lblHealthMsg)
                        wl.MaximumSize = new Size(bodyW, 0);
                }
            };

            if (!existingHealthTriggered)
                StartExistingHealthCheckAsync(false);
            else
                ApplyExistingHealthUi();
        }

        string FriendlyHealthSegmentLabel(string rawName)
        {
            string n = (rawName ?? "").Trim();
            if (string.Equals(n, "Tailscale", StringComparison.OrdinalIgnoreCase)) return UiStrings.T("HealthSeg_Tailscale");
            if (string.Equals(n, "Jupyter", StringComparison.OrdinalIgnoreCase)) return UiStrings.T("HealthSeg_Jupyter");
            if (string.Equals(n, "Tray", StringComparison.OrdinalIgnoreCase)) return UiStrings.T("HealthSeg_Tray");
            if (string.Equals(n, "Kernels", StringComparison.OrdinalIgnoreCase)) return UiStrings.T("HealthSeg_Kernels");
            if (n.IndexOf("agy", StringComparison.OrdinalIgnoreCase) >= 0) return UiStrings.T("HealthSeg_agy");
            if (n.IndexOf("Hidden", StringComparison.OrdinalIgnoreCase) >= 0) return UiStrings.T("HealthSeg_HiddenWindow");
            return n;
        }

        void StartExistingHealthCheckAsync(bool force)
        {
            if (force || !existingHealthTriggered)
            {
                int gen = ++existingHealthGen;
                existingHealthTriggered = true;
                existingHealthLoading = true;
                if (force) existingHealth = null;
                ApplyExistingHealthUi();

                string root = preflight.ExistingInstallRoot;
                bool isLeg = preflight.IsLegacyMuseForWindows;
                bool stopped = preflight.ExistingUserStopped;
                Thread t = new Thread((ThreadStart)delegate
                {
                    ExistingHealthReport res = Preflight.RunExistingHealthCheck(root, isLeg, stopped, BuildInfo.CommitSha);
                    SafeBeginInvoke(delegate
                    {
                        if (gen != existingHealthGen) return;
                        existingHealth = res;
                        existingHealthLoading = false;
                        ApplyExistingHealthUi();
                    });
                });
                t.IsBackground = true;
                t.Start();
            }
        }

        void ApplyExistingHealthUi()
        {
            if (healthCard == null || healthCard.IsDisposed || lblHealthMsg == null || lblHealthMsg.IsDisposed)
                return;

            Color bg = MusePalette.PrimaryLight;
            Color border = MusePalette.SandboxCardBorder;
            Color accent = MusePalette.Primary;
            Color msgColor = MusePalette.InkPrimary;
            string msg = UiStrings.T("HealthChecking");
            healthIcon = MuseIconKind.RunningDot;

            if (!existingHealthLoading && existingHealth != null)
            {
                string st = existingHealth.Status ?? "check_failed";
                if (st == "healthy_current")
                {
                    bg = MusePalette.SuccessBg;
                    border = MusePalette.SuccessBorder;
                    accent = MusePalette.Success;
                    msgColor = MusePalette.SuccessHover;
                    healthIcon = MuseIconKind.CheckCircle;
                    msg = UiStrings.T("HealthHealthyCurrent");
                }
                else if (st == "healthy_update")
                {
                    bg = MusePalette.PrimaryLight;
                    border = MusePalette.BorderStrong;
                    accent = MusePalette.Primary;
                    msgColor = MusePalette.PrimaryHover;
                    healthIcon = MuseIconKind.InfoCircle;
                    msg = UiStrings.T("HealthHealthyUpdate");
                }
                else if (st == "legacy_upgrade")
                {
                    bg = MusePalette.WarnBg;
                    border = MusePalette.WarnBorder;
                    accent = MusePalette.WarnAccent;
                    msgColor = MusePalette.Warn;
                    healthIcon = MuseIconKind.WarnCircle;
                    msg = UiStrings.T("HealthLegacyUpgrade");
                }
                else if (st == "stopped")
                {
                    bg = MusePalette.WarnBg;
                    border = MusePalette.WarnBorder;
                    accent = MusePalette.WarnAccent;
                    msgColor = MusePalette.Warn;
                    healthIcon = MuseIconKind.WarnCircle;
                    msg = UiStrings.T("HealthStopped");
                }
                else if (st == "issues")
                {
                    bg = MusePalette.DangerBg;
                    border = MusePalette.DangerBorder;
                    accent = MusePalette.Danger;
                    msgColor = MusePalette.DangerHover;
                    healthIcon = MuseIconKind.ErrorCircle;
                    List<string> friendlyFails = new List<string>();
                    foreach (string fn in existingHealth.FailedSegments)
                    {
                        string fl = FriendlyHealthSegmentLabel(fn);
                        if (!string.IsNullOrEmpty(fl)) friendlyFails.Add(fl);
                    }
                    string failList = friendlyFails.Count > 0 ? string.Join(", ", friendlyFails.ToArray()) : UiStrings.T("HealthSeg_Tray");
                    msg = UiStrings.F("HealthIssuesFmt", failList);
                }
                else
                {
                    bg = MusePalette.WarnBg;
                    border = MusePalette.WarnBorder;
                    accent = MusePalette.WarnAccent;
                    msgColor = MusePalette.Warn;
                    healthIcon = MuseIconKind.WarnCircle;
                    msg = UiStrings.T("HealthCheckFailed");
                }
            }

            healthCard.FillColor = bg;
            healthCard.BorderColor = border;
            healthCard.AccentBarColor = accent;
            foreach (Control c in healthCard.Controls) c.BackColor = bg;
            if (healthCard.Controls.Count > 0)
            {
                foreach (Control cc in healthCard.Controls[0].Controls)
                {
                    cc.BackColor = bg;
                    foreach (Control ccc in cc.Controls)
                    {
                        if (!(ccc is MusePillBadge) && !(ccc is MuseButton))
                            ccc.BackColor = bg;
                    }
                }
            }
            if (healthIconBox != null && !healthIconBox.IsDisposed) { healthIconBox.BackColor = bg; healthIconBox.Invalidate(); }
            lblHealthMsg.BackColor = bg;
            lblHealthMsg.ForeColor = msgColor;
            lblHealthMsg.Text = msg;
            if (btnRecheckHealth != null && !btnRecheckHealth.IsDisposed)
                btnRecheckHealth.Enabled = !existingHealthLoading;

            if (healthSegsRow != null && !healthSegsRow.IsDisposed)
            {
                healthSegsRow.SuspendLayout();
                try
                {
                    while (healthSegsRow.Controls.Count > 0)
                    {
                        Control old = healthSegsRow.Controls[0];
                        healthSegsRow.Controls.RemoveAt(0);
                        try { old.Dispose(); } catch { }
                    }
                    healthSegsRow.BackColor = bg;
                    if (!existingHealthLoading && existingHealth != null && existingHealth.Segments.Count > 0)
                    {
                        foreach (ExistingHealthSegment seg in existingHealth.Segments)
                        {
                            if (string.Equals(seg.State, "SKIP", StringComparison.OrdinalIgnoreCase)) continue;
                            bool ok = string.Equals(seg.State, "PASS", StringComparison.OrdinalIgnoreCase);
                            string sLabel = FriendlyHealthSegmentLabel(seg.Name);
                            healthSegsRow.Controls.Add(new MusePillBadge
                            {
                                Text = UiStrings.F(ok ? "HealthSegOkFmt" : "HealthSegFailFmt", sLabel),
                                FillColor = ok ? MusePalette.SuccessBg : MusePalette.DangerBg,
                                BorderColor = ok ? MusePalette.SuccessBorder : MusePalette.DangerBorder,
                                TextColor = ok ? MusePalette.SuccessHover : MusePalette.DangerHover,
                                Margin = new Padding(0, 0, 6, 2)
                            });
                        }
                    }
                    healthSegsRow.Visible = healthSegsRow.Controls.Count > 0;
                }
                finally
                {
                    healthSegsRow.ResumeLayout(true);
                }
            }

            SetupAction recAct = SetupAction.Update;
            bool showBadge = (!existingHealthLoading && existingHealth != null);
            if (showBadge && string.Equals(existingHealth.RecommendedAction, "ConnectMuse", StringComparison.OrdinalIgnoreCase))
                recAct = SetupAction.ConnectMuse;

            foreach (ActionCardBinding b in actionCardBindings)
            {
                if (b.RecommendedBadge != null && !b.RecommendedBadge.IsDisposed)
                {
                    b.RecommendedBadge.Text = UiStrings.T("BadgeRecommended");
                    b.RecommendedBadge.Visible = (showBadge && b.Action == recAct);
                }
            }

            if (showBadge && !userPickedAction && !showingAdvancedActions)
            {
                syncingActionRadios = true;
                try
                {
                    selectedActionRadio = recAct;
                    foreach (ActionCardBinding b in actionCardBindings)
                    {
                        if (b.Radio != null && !b.Radio.IsDisposed)
                            b.Radio.Checked = (b.Action == recAct);
                    }
                }
                finally
                {
                    syncingActionRadios = false;
                }
                UpdateActionCardStyles();
            }

            TriggerContentReflow();
        }

        void RenderRecoveryActionPage()
        {
            lblHeader.Text = UiStrings.T("RecoveryTitle");
            btnBack.Visible = true;
            btnNext.Visible = true;
            btnNext.Enabled = true;
            btnNext.Text = UiStrings.T("BtnNext");

            SetupCheckpoint cp = preflight.InterruptedCheckpoint ?? new SetupCheckpoint();
            string phase = (cp.Phase ?? "installing").Trim().ToLowerInvariant();
            string cpRoot = !string.IsNullOrWhiteSpace(cp.InstallRoot) ? cp.InstallRoot : (!string.IsNullOrWhiteSpace(preflight.ExistingInstallRoot) ? preflight.ExistingInstallRoot : @"C:\MuseUnleashed");
            string cpMode = !string.IsNullOrWhiteSpace(cp.Mode) ? cp.Mode : "full";
            int doneCount = cp.CompletedSteps != null ? cp.CompletedSteps.Count : 0;

            if (selectedActionRadio != SetupAction.ResumeInterrupted &&
                selectedActionRadio != SetupAction.FreshOverwrite &&
                selectedActionRadio != SetupAction.Uninstall)
            {
                selectedActionRadio = SetupAction.ResumeInterrupted;
            }

            TableLayoutPanel stack = (TableLayoutPanel)CreateScrollStack();
            List<Label> wrapLabels = new List<Label>();

            RoundedCardPanel summaryCard = new RoundedCardPanel();
            summaryCard.CornerRadius = 12f;
            summaryCard.FillColor = MusePalette.WarnBg;
            summaryCard.BorderColor = MusePalette.WarnBorder;
            summaryCard.AccentBarColor = MusePalette.WarnAccent;
            summaryCard.AccentBarWidth = 4.5f;
            summaryCard.DrawSoftShadow = false;
            summaryCard.Padding = DipPad(20, 14, 18, 14);
            summaryCard.Margin = new Padding(0, 0, 0, Dip(14));
            summaryCard.AutoSize = true;
            summaryCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel sumInner = new TableLayoutPanel();
            sumInner.Dock = DockStyle.Fill;
            sumInner.AutoSize = true;
            sumInner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            sumInner.BackColor = MusePalette.WarnBg;
            sumInner.ColumnCount = 1;
            sumInner.RowCount = 0;
            sumInner.Margin = Padding.Empty;
            sumInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            FlowLayoutPanel pillsRow = new FlowLayoutPanel();
            pillsRow.AutoSize = true;
            pillsRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pillsRow.BackColor = MusePalette.WarnBg;
            pillsRow.FlowDirection = FlowDirection.LeftToRight;
            pillsRow.WrapContents = true;
            pillsRow.Margin = new Padding(0, 0, 0, Dip(8));

            pillsRow.Controls.Add(new MusePillBadge
            {
                Text = UiStrings.F("ActionLocationLabel", cpRoot),
                FillColor = MusePalette.Surface,
                BorderColor = MusePalette.WarnBorder,
                TextColor = MusePalette.InkPrimary,
                Margin = new Padding(0, 0, 8, 4)
            });
            pillsRow.Controls.Add(new MusePillBadge
            {
                Text = UiStrings.F("ActionModeLabel", FriendlyModeName(cpMode)),
                FillColor = MusePalette.Surface,
                BorderColor = MusePalette.WarnBorder,
                TextColor = MusePalette.InkPrimary,
                Margin = new Padding(0, 0, 8, 4)
            });
            if (phase == "handoff")
            {
                pillsRow.Controls.Add(new MusePillBadge
                {
                    Text = UiStrings.T("RecoveryHandoffPill"),
                    FillColor = MusePalette.PrimaryLight,
                    BorderColor = MusePalette.BorderStrong,
                    TextColor = MusePalette.PrimaryHover,
                    Margin = new Padding(0, 0, 0, 4)
                });
            }
            else
            {
                pillsRow.Controls.Add(new MusePillBadge
                {
                    Text = UiStrings.F("RecoveryStagePillFmt", FriendlyActionName(cp.Action)),
                    FillColor = MusePalette.Surface,
                    BorderColor = MusePalette.WarnBorder,
                    TextColor = MusePalette.Warn,
                    Margin = new Padding(0, 0, 8, 4)
                });
                pillsRow.Controls.Add(new MusePillBadge
                {
                    Text = UiStrings.F("RecoveryProgressPillFmt", doneCount),
                    FillColor = MusePalette.Surface,
                    BorderColor = MusePalette.WarnBorder,
                    TextColor = MusePalette.InkSecondary,
                    Margin = new Padding(0, 0, 0, 4)
                });
            }
            AddStackItem(sumInner, pillsRow);

            string promptKey = "RecoveryPromptInstalling";
            if (phase == "handoff") promptKey = "RecoveryPromptHandoff";
            else if (phase == "uninstalling") promptKey = "RecoveryPromptUninstalling";
            else if (phase == "failed") promptKey = "RecoveryPromptFailed";

            Label lblPrompt = new Label
            {
                Text = UiStrings.T(promptKey),
                Font = MuseFonts.Body,
                ForeColor = MusePalette.InkPrimary,
                BackColor = MusePalette.WarnBg,
                AutoSize = true,
                UseMnemonic = false,
                Margin = Padding.Empty
            };
            wrapLabels.Add(lblPrompt);
            AddStackItem(sumInner, lblPrompt);

            if (phase == "failed" && !string.IsNullOrWhiteSpace(cp.LastError))
            {
                string safeHint = InstallEngine.MaskSecrets(cp.LastError).Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
                if (safeHint.Length > 180) safeHint = safeHint.Substring(0, 177) + "...";
                Label lblErrHint = new Label
                {
                    Text = UiStrings.F("RecoveryLastErrorHintFmt", safeHint),
                    Font = MuseFonts.Small,
                    ForeColor = MusePalette.DangerHover,
                    BackColor = MusePalette.WarnBg,
                    AutoSize = true,
                    UseMnemonic = false,
                    Margin = new Padding(0, Dip(6), 0, 0)
                };
                wrapLabels.Add(lblErrHint);
                AddStackItem(sumInner, lblErrHint);
            }

            summaryCard.Controls.Add(sumInner);
            AddStackItem(stack, summaryCard);

            actionCardBindings.Clear();
            string resumeDescKey = "ActResumeDescInstalling";
            if (phase == "handoff") resumeDescKey = "ActResumeDescHandoff";
            else if (phase == "uninstalling") resumeDescKey = "ActResumeDescUninstalling";

            rbResume = AddActionCard(stack, wrapLabels, SetupAction.ResumeInterrupted, "ActResumeTitle", resumeDescKey, false);
            rbFreshOverwrite = AddActionCard(stack, wrapLabels, SetupAction.FreshOverwrite, "ActFreshOverwriteTitle", "ActFreshOverwriteDesc", false);
            rbUninstall = AddActionCard(stack, wrapLabels, SetupAction.Uninstall, "ActAbortUninstallTitle", "ActAbortUninstallDesc", true);

            if (preflight.ExistingInstallFound)
            {
                FlowLayoutPanel toggleRow = new FlowLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    BackColor = MusePalette.CanvasBg,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false,
                    Margin = DipPad(0, 10, 0, 0)
                };
                btnToggleRecoveryView = new MuseButton
                {
                    Text = UiStrings.T("BtnShowAllActions"),
                    Variant = MuseButtonVariant.Secondary,
                    AutoSize = true,
                    Margin = Padding.Empty
                };
                btnToggleRecoveryView.Click += delegate
                {
                    showingFullActionsDespiteInterrupt = true;
                    selectedActionRadio = SetupAction.Update;
                    RenderPage(1);
                };
                toggleRow.Controls.Add(btnToggleRecoveryView);
                AddStackItem(stack, toggleRow);
            }

            UpdateActionCardStyles();
            contentPanel.Controls.Add(stack);

            contentResizeAction = delegate
            {
                int innerW = GetContentInnerWidth();
                ApplyScrollStackWidth(stack, innerW);
                pillsRow.MaximumSize = new Size(Math.Max(240, innerW - Dip(44)), 0);
                int bodyW = Math.Max(260, innerW - Dip(64));
                foreach (Label wl in wrapLabels)
                    wl.MaximumSize = new Size(bodyW, 0);
            };
        }

        RadioButton AddCompactActionRow(TableLayoutPanel stack, List<Label> wrapLabels, SetupAction action, string titleKey, string descKey, bool isDanger, Padding margin, Padding cardPadding)
        {
            RoundedCardPanel card;
            RadioButton rb = BuildActionCardControl(wrapLabels, action, titleKey, descKey, isDanger, margin, cardPadding, out card);
            AddStackItem(stack, card);
            return rb;
        }

        RadioButton AddActionCard(TableLayoutPanel stack, List<Label> wrapLabels, SetupAction action, string titleKey, string descKey, bool isDanger)
        {
            return AddCompactActionRow(stack, wrapLabels, action, titleKey, descKey, isDanger, new Padding(0, 0, 0, Dip(10)), DipPad(18, 13, 16, 13));
        }

        RadioButton BuildActionCardControl(List<Label> descTracker, SetupAction action, string titleKey, string descKey, bool isDanger, Padding margin, Padding cardPadding, out RoundedCardPanel card)
        {
            card = new RoundedCardPanel();
            card.CornerRadius = 12f;
            card.DrawSoftShadow = false;
            card.AccentBarWidth = 0f;
            card.Cursor = Cursors.Hand;
            card.Padding = cardPadding;
            card.Margin = margin;
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel inner = new TableLayoutPanel();
            inner.Dock = DockStyle.Fill;
            inner.AutoSize = true;
            inner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            inner.ColumnCount = 1;
            inner.RowCount = 2;
            inner.Margin = Padding.Empty;
            inner.BackColor = MusePalette.Surface;
            inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            TableLayoutPanel headerRow = new TableLayoutPanel();
            headerRow.Dock = DockStyle.Fill;
            headerRow.AutoSize = true;
            headerRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            headerRow.ColumnCount = 2;
            headerRow.RowCount = 1;
            headerRow.Margin = new Padding(0, 0, 0, Dip(2));
            headerRow.BackColor = MusePalette.Surface;
            headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            RadioButton rb = new RadioButton();
            rb.Text = UiStrings.T(titleKey);
            rb.Font = MuseFonts.CardTitle;
            rb.ForeColor = isDanger ? MusePalette.DangerHover : MusePalette.InkPrimary;
            rb.BackColor = MusePalette.Surface;
            rb.AutoSize = true;
            rb.UseMnemonic = false;
            rb.Cursor = Cursors.Hand;
            rb.Anchor = AnchorStyles.Left;
            rb.Margin = Padding.Empty;
            rb.Checked = (selectedActionRadio == action);

            MusePillBadge recBadge = new MusePillBadge();
            recBadge.Text = UiStrings.T("BadgeRecommended");
            recBadge.FillColor = MusePalette.PrimaryLight;
            recBadge.BorderColor = MusePalette.BorderStrong;
            recBadge.TextColor = MusePalette.PrimaryHover;
            recBadge.Anchor = AnchorStyles.Right;
            recBadge.Cursor = Cursors.Hand;
            recBadge.Margin = DipPad(8, 0, 0, 0);
            recBadge.Visible = false;

            headerRow.Controls.Add(rb, 0, 0);
            headerRow.Controls.Add(recBadge, 1, 0);

            Label desc = new Label();
            desc.Text = UiStrings.T(descKey);
            desc.Font = MuseFonts.Small;
            desc.ForeColor = MusePalette.InkSecondary;
            desc.BackColor = MusePalette.Surface;
            desc.AutoSize = true;
            desc.UseMnemonic = false;
            desc.Padding = new Padding(Dip(22), 0, 0, 0);
            desc.Margin = Padding.Empty;
            desc.Cursor = Cursors.Hand;
            descTracker.Add(desc);

            inner.Controls.Add(headerRow, 0, 0);
            inner.Controls.Add(desc, 0, 1);
            card.Controls.Add(inner);

            ActionCardBinding binding = new ActionCardBinding
            {
                Card = card,
                HeaderRow = headerRow,
                Radio = rb,
                RecommendedBadge = recBadge,
                Desc = desc,
                Action = action,
                IsDanger = isDanger
            };
            actionCardBindings.Add(binding);

            RoundedCardPanel capturedCard = card;
            rb.CheckedChanged += delegate
            {
                if (syncingActionRadios || !rb.Checked) return;
                userPickedAction = true;
                syncingActionRadios = true;
                try
                {
                    selectedActionRadio = action;
                    foreach (ActionCardBinding other in actionCardBindings)
                    {
                        if (other.Radio != rb && other.Radio != null)
                            other.Radio.Checked = false;
                    }
                }
                finally
                {
                    syncingActionRadios = false;
                }
                UpdateActionCardStyles();
            };

            EventHandler pick = delegate { userPickedAction = true; rb.Checked = true; };
            EventHandler enter = delegate
            {
                if (!binding.Hovered) { binding.Hovered = true; UpdateActionCardStyles(); }
            };
            EventHandler leave = delegate
            {
                if (binding.Hovered && !IsCursorInside(capturedCard))
                {
                    binding.Hovered = false;
                    UpdateActionCardStyles();
                }
            };
            card.Click += pick;
            inner.Click += pick;
            headerRow.Click += pick;
            recBadge.Click += pick;
            desc.Click += pick;
            card.MouseEnter += enter; card.MouseLeave += leave;
            inner.MouseEnter += enter; inner.MouseLeave += leave;
            headerRow.MouseEnter += enter; headerRow.MouseLeave += leave;
            recBadge.MouseEnter += enter; recBadge.MouseLeave += leave;
            rb.MouseEnter += enter; rb.MouseLeave += leave;
            desc.MouseEnter += enter; desc.MouseLeave += leave;

            return rb;
        }

        void UpdateActionCardStyles()
        {
            foreach (ActionCardBinding b in actionCardBindings)
            {
                if (b.Card == null || b.Card.IsDisposed || b.Radio == null) continue;
                bool on = b.Radio.Checked;
                Color bg;
                Color border;
                float thick;
                if (on)
                {
                    bg = b.IsDanger ? MusePalette.DangerBg : MusePalette.SandboxCardSelectedBg;
                    border = b.IsDanger ? MusePalette.Danger : MusePalette.Primary;
                    thick = 1.8f;
                }
                else if (b.Hovered)
                {
                    bg = b.IsDanger ? Color.FromArgb(255, 250, 250) : MusePalette.SurfaceHover;
                    border = b.IsDanger ? MusePalette.DangerBorder : MusePalette.BorderHover;
                    thick = 1.2f;
                }
                else
                {
                    bg = MusePalette.Surface;
                    border = MusePalette.Border;
                    thick = 1.0f;
                }
                b.Card.FillColor = bg;
                b.Card.BorderColor = border;
                b.Card.BorderThickness = thick;
                if (b.Card.Controls.Count > 0) b.Card.Controls[0].BackColor = bg;
                if (b.HeaderRow != null && !b.HeaderRow.IsDisposed) b.HeaderRow.BackColor = bg;
                b.Radio.BackColor = bg;
                b.Desc.BackColor = bg;
            }
        }

        // ==================== PAGE 2: MODE & FOLDER SELECTION ====================
        void RenderModePage()
        {
            lblHeader.Text = UiStrings.T("ModeTitle");
            btnBack.Visible = true;
            btnNext.Visible = true;
            btnNext.Enabled = true;
            btnNext.Text = UiStrings.T("BtnStart");

            TableLayoutPanel stack = (TableLayoutPanel)CreateScrollStack();
            List<Label> wrapLabels = new List<Label>();
            fullCardHovered = false;
            sbCardHovered = false;

            Label lblPrompt = new Label();
            lblPrompt.Text = UiStrings.T("ModePrompt");
            lblPrompt.AutoSize = true;
            lblPrompt.UseMnemonic = false;
            lblPrompt.ForeColor = MusePalette.InkPrimary;
            lblPrompt.BackColor = MusePalette.CanvasBg;
            lblPrompt.Font = MuseFonts.SectionTitle;
            lblPrompt.Margin = DipPad(2, 0, 0, 10);
            wrapLabels.Add(lblPrompt);
            AddStackItem(stack, lblPrompt);

            // Red card: FULL mode (never pre-selected on fresh install!)
            fullCard = new RoundedCardPanel();
            fullCard.CornerRadius = 14f;
            fullCard.FillColor = MusePalette.DangerBg;
            fullCard.BorderColor = MusePalette.DangerBorder;
            fullCard.AccentBarColor = MusePalette.DangerBorder;
            fullCard.AccentBarWidth = 4.5f;
            fullCard.BorderThickness = 1.2f;
            fullCard.Cursor = Cursors.Hand;
            fullCard.Padding = DipPad(20, 13, 18, 13);
            fullCard.Margin = new Padding(0, 0, 0, Dip(10));
            fullCard.AutoSize = true;
            fullCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel fullBody = new TableLayoutPanel();
            fullBody.Dock = DockStyle.Fill;
            fullBody.AutoSize = true;
            fullBody.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            fullBody.ColumnCount = 1;
            fullBody.RowCount = 2;
            fullBody.Margin = Padding.Empty;
            fullBody.BackColor = MusePalette.DangerBg;
            fullBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fullBody.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            fullBody.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            fullTop = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, BackColor = MusePalette.DangerBg, Margin = new Padding(0, 0, 0, 4) };
            fullTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fullTop.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rbModeFull = new RadioButton();
            rbModeFull.Text = UiStrings.T("ModeFullTitle");
            rbModeFull.Font = MuseFonts.CardTitle;
            rbModeFull.ForeColor = MusePalette.DangerHover;
            rbModeFull.BackColor = MusePalette.DangerBg;
            rbModeFull.AutoSize = true;
            rbModeFull.UseMnemonic = false;
            rbModeFull.Cursor = Cursors.Hand;
            rbModeFull.CheckedChanged += OnModeRadioChanged;

            MusePillBadge badgeFull = new MusePillBadge();
            badgeFull.Text = UiStrings.T("BadgeFull");
            badgeFull.FillColor = Color.FromArgb(254, 226, 226);
            badgeFull.BorderColor = MusePalette.DangerBorder;
            badgeFull.TextColor = MusePalette.DangerHover;
            badgeFull.Cursor = Cursors.Hand;
            fullTop.Controls.Add(rbModeFull, 0, 0);
            fullTop.Controls.Add(badgeFull, 1, 0);

            lblFullDesc = new Label();
            lblFullDesc.Text = UiStrings.T("ModeFullDesc");
            lblFullDesc.AutoSize = true;
            lblFullDesc.UseMnemonic = false;
            lblFullDesc.BackColor = MusePalette.DangerBg;
            lblFullDesc.ForeColor = MusePalette.InkSecondary;
            lblFullDesc.Padding = DipPad(22, 2, 4, 2);
            lblFullDesc.Margin = Padding.Empty;
            lblFullDesc.Cursor = Cursors.Hand;
            wrapLabels.Add(lblFullDesc);

            fullBody.Controls.Add(fullTop, 0, 0);
            fullBody.Controls.Add(lblFullDesc, 0, 1);
            fullCard.Controls.Add(fullBody);

            EventHandler selectFull = delegate { if (rbModeFull != null) rbModeFull.Checked = true; };
            EventHandler fullEnter = delegate { if (!fullCardHovered) { fullCardHovered = true; UpdateModeCardStyles(); } };
            EventHandler fullLeave = delegate { if (fullCardHovered && !IsCursorInside(fullCard)) { fullCardHovered = false; UpdateModeCardStyles(); } };
            fullCard.Click += selectFull; fullBody.Click += selectFull; fullTop.Click += selectFull; lblFullDesc.Click += selectFull; badgeFull.Click += selectFull;
            fullCard.MouseEnter += fullEnter; fullCard.MouseLeave += fullLeave;
            fullBody.MouseEnter += fullEnter; fullBody.MouseLeave += fullLeave;
            lblFullDesc.MouseEnter += fullEnter; lblFullDesc.MouseLeave += fullLeave;
            rbModeFull.MouseEnter += fullEnter; rbModeFull.MouseLeave += fullLeave;
            badgeFull.MouseEnter += fullEnter; badgeFull.MouseLeave += fullLeave;
            AddStackItem(stack, fullCard);

            // Blue card: STANDARD / SANDBOX mode
            sbCard = new RoundedCardPanel();
            sbCard.CornerRadius = 14f;
            sbCard.FillColor = MusePalette.SandboxCardBg;
            sbCard.BorderColor = MusePalette.SandboxCardBorder;
            sbCard.AccentBarColor = MusePalette.BorderStrong;
            sbCard.AccentBarWidth = 4.5f;
            sbCard.BorderThickness = 1.2f;
            sbCard.Cursor = Cursors.Hand;
            sbCard.Padding = DipPad(20, 13, 18, 13);
            sbCard.Margin = new Padding(0, 0, 0, Dip(12));
            sbCard.AutoSize = true;
            sbCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel sbBody = new TableLayoutPanel();
            sbBody.Dock = DockStyle.Fill;
            sbBody.AutoSize = true;
            sbBody.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            sbBody.ColumnCount = 1;
            sbBody.RowCount = 2;
            sbBody.Margin = Padding.Empty;
            sbBody.BackColor = MusePalette.SandboxCardBg;
            sbBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sbBody.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            sbBody.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            sbTop = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, BackColor = MusePalette.SandboxCardBg, Margin = new Padding(0, 0, 0, 4) };
            sbTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sbTop.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rbModeSandbox = new RadioButton();
            rbModeSandbox.Text = UiStrings.T("ModeSandboxTitle");
            rbModeSandbox.Font = MuseFonts.CardTitle;
            rbModeSandbox.ForeColor = MusePalette.PrimaryHover;
            rbModeSandbox.BackColor = MusePalette.SandboxCardBg;
            rbModeSandbox.AutoSize = true;
            rbModeSandbox.UseMnemonic = false;
            rbModeSandbox.Cursor = Cursors.Hand;
            rbModeSandbox.CheckedChanged += OnModeRadioChanged;

            MusePillBadge badgeSb = new MusePillBadge();
            badgeSb.Text = UiStrings.T("BadgeSandbox");
            badgeSb.FillColor = MusePalette.PrimaryLight;
            badgeSb.BorderColor = MusePalette.BorderStrong;
            badgeSb.TextColor = MusePalette.PrimaryHover;
            badgeSb.Cursor = Cursors.Hand;
            sbTop.Controls.Add(rbModeSandbox, 0, 0);
            sbTop.Controls.Add(badgeSb, 1, 0);

            lblSbDesc = new Label();
            lblSbDesc.Text = UiStrings.T("ModeSandboxDesc");
            lblSbDesc.AutoSize = true;
            lblSbDesc.UseMnemonic = false;
            lblSbDesc.BackColor = MusePalette.SandboxCardBg;
            lblSbDesc.ForeColor = MusePalette.InkSecondary;
            lblSbDesc.Padding = DipPad(22, 2, 4, 2);
            lblSbDesc.Margin = Padding.Empty;
            lblSbDesc.Cursor = Cursors.Hand;
            wrapLabels.Add(lblSbDesc);

            sbBody.Controls.Add(sbTop, 0, 0);
            sbBody.Controls.Add(lblSbDesc, 0, 1);
            sbCard.Controls.Add(sbBody);

            EventHandler selectSb = delegate { if (rbModeSandbox != null) rbModeSandbox.Checked = true; };
            EventHandler sbEnter = delegate { if (!sbCardHovered) { sbCardHovered = true; UpdateModeCardStyles(); } };
            EventHandler sbLeave = delegate { if (sbCardHovered && !IsCursorInside(sbCard)) { sbCardHovered = false; UpdateModeCardStyles(); } };
            sbCard.Click += selectSb; sbBody.Click += selectSb; sbTop.Click += selectSb; lblSbDesc.Click += selectSb; badgeSb.Click += selectSb;
            sbCard.MouseEnter += sbEnter; sbCard.MouseLeave += sbLeave;
            sbBody.MouseEnter += sbEnter; sbBody.MouseLeave += sbLeave;
            lblSbDesc.MouseEnter += sbEnter; lblSbDesc.MouseLeave += sbLeave;
            rbModeSandbox.MouseEnter += sbEnter; rbModeSandbox.MouseLeave += sbLeave;
            badgeSb.MouseEnter += sbEnter; badgeSb.MouseLeave += sbLeave;
            AddStackItem(stack, sbCard);

            // Paths and connection settings card
            RoundedCardPanel pathCard = new RoundedCardPanel();
            pathCard.CornerRadius = 14f;
            pathCard.Padding = DipPad(20, 14, 20, 14);
            pathCard.Margin = Padding.Empty;
            pathCard.AutoSize = true;
            pathCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel form = new TableLayoutPanel();
            form.Dock = DockStyle.Fill;
            form.AutoSize = true;
            form.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            form.BackColor = MusePalette.Surface;
            form.ColumnCount = 3;
            form.RowCount = 5;
            form.Margin = Padding.Empty;
            form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(110)));
            form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(44)));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(44)));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(44)));
            form.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblSettingsTitle = new Label
            {
                Text = UiStrings.T("ModeSettingsTitle"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.Primary,
                BackColor = MusePalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, Dip(8))
            };
            form.Controls.Add(lblSettingsTitle, 0, 0);
            form.SetColumnSpan(lblSettingsTitle, 3);

            Padding lblPad = DipPad(0, 0, 14, 0);
            Label l1 = new Label { Text = UiStrings.T("LabelInstallPath"), AutoSize = true, Anchor = AnchorStyles.Left, Padding = lblPad, ForeColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface, Font = MuseFonts.BodyMedium, UseMnemonic = false };
            boxInstallPath = new RoundedInputBox { Dock = DockStyle.Fill, Margin = DipPad(0, 4, 10, 4) };
            txtInstallPath = boxInstallPath.InnerTextBox;
            txtInstallPath.Text = options.InstallRoot;
            btnBrowseInstall = new MuseButton { Text = UiStrings.T("BtnBrowse"), Variant = MuseButtonVariant.Secondary, Dock = DockStyle.Fill, Margin = DipPad(0, 3, 0, 3) };
            btnBrowseInstall.Click += delegate { BrowseFolderInto(txtInstallPath); };
            form.Controls.Add(l1, 0, 1);
            form.Controls.Add(boxInstallPath, 1, 1);
            form.Controls.Add(btnBrowseInstall, 2, 1);

            Label l2 = new Label { Text = UiStrings.T("LabelSandboxPath"), AutoSize = true, Anchor = AnchorStyles.Left, Padding = lblPad, ForeColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface, Font = MuseFonts.BodyMedium, UseMnemonic = false };
            string defSb = string.IsNullOrWhiteSpace(options.SandboxDir) ? Path.Combine(options.InstallRoot, "workspace") : options.SandboxDir;
            boxSandboxPath = new RoundedInputBox { Dock = DockStyle.Fill, Margin = DipPad(0, 4, 10, 4) };
            txtSandboxPath = boxSandboxPath.InnerTextBox;
            txtSandboxPath.Text = defSb;
            boxSandboxPath.SetInputEnabled(false);
            btnBrowseSandbox = new MuseButton { Text = UiStrings.T("BtnBrowse"), Variant = MuseButtonVariant.Secondary, Dock = DockStyle.Fill, Margin = DipPad(0, 3, 0, 3), Enabled = false };
            btnBrowseSandbox.Click += delegate { BrowseFolderInto(txtSandboxPath); };
            form.Controls.Add(l2, 0, 2);
            form.Controls.Add(boxSandboxPath, 1, 2);
            form.Controls.Add(btnBrowseSandbox, 2, 2);

            Label l3 = new Label { Text = UiStrings.T("LabelPort"), AutoSize = true, Anchor = AnchorStyles.Left, Padding = lblPad, ForeColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface, Font = MuseFonts.BodyMedium, UseMnemonic = false };
            boxPort = new RoundedInputBox { Width = Dip(132), Height = Dip(36), Margin = DipPad(0, 4, 10, 4), Anchor = AnchorStyles.Left };
            txtPort = boxPort.InnerTextBox;
            txtPort.Text = options.Port.ToString();
            form.Controls.Add(l3, 0, 3);
            form.Controls.Add(boxPort, 1, 3);

            chkSkipBoot = new CheckBox();
            chkSkipBoot.AutoSize = true;
            chkSkipBoot.UseMnemonic = false;
            chkSkipBoot.BackColor = MusePalette.Surface;
            chkSkipBoot.ForeColor = MusePalette.InkSecondary;
            chkSkipBoot.Cursor = Cursors.Hand;
            chkSkipBoot.Margin = new Padding(0, Dip(10), 0, Dip(2));
            chkSkipBoot.Text = UiStrings.T("LabelSkipBoot");
            chkSkipBoot.Checked = !options.HasBootTask;
            form.Controls.Add(chkSkipBoot, 0, 4);
            form.SetColumnSpan(chkSkipBoot, 3);

            pathCard.Controls.Add(form);
            AddStackItem(stack, pathCard);

            if (options.Action == SetupAction.SwitchMode)
            {
                // Suggest opposite mode on explicit SwitchMode, keeping existing install folder.
                string baseExistingMode = string.IsNullOrEmpty(preflight.ExistingMode) ? options.Mode : preflight.ExistingMode;
                txtInstallPath.ReadOnly = true;
                btnBrowseInstall.Enabled = false;
                if (modePageSelectedMode == "full") rbModeFull.Checked = true;
                else if (modePageSelectedMode == "sandbox") rbModeSandbox.Checked = true;
                else if (string.Equals(baseExistingMode, "full", StringComparison.OrdinalIgnoreCase)) rbModeSandbox.Checked = true;
                else rbModeFull.Checked = true;
            }
            else if (modePageSelectedMode == "full")
            {
                rbModeFull.Checked = true;
            }
            else if (modePageSelectedMode == "sandbox")
            {
                rbModeSandbox.Checked = true;
            }
            UpdateModeCardStyles();
            contentPanel.Controls.Add(stack);

            contentResizeAction = delegate
            {
                int innerW = GetContentInnerWidth();
                ApplyScrollStackWidth(stack, innerW);
                int descW = Math.Max(240, innerW - Dip(66));
                foreach (Label wl in wrapLabels)
                    wl.MaximumSize = new Size(descW, 0);
            };
        }

        void UpdateModeCardStyles()
        {
            if (fullCard != null && !fullCard.IsDisposed && rbModeFull != null)
            {
                bool on = rbModeFull.Checked;
                Color bg = on ? MusePalette.DangerSelectedBg : (fullCardHovered ? Color.FromArgb(255, 242, 242) : MusePalette.DangerBg);
                fullCard.FillColor = bg;
                fullCard.BorderColor = on ? MusePalette.Danger : (fullCardHovered ? Color.FromArgb(248, 113, 113) : MusePalette.DangerBorder);
                fullCard.BorderThickness = on ? 2.0f : 1.15f;
                fullCard.AccentBarColor = on ? MusePalette.Danger : MusePalette.DangerBorder;
                if (fullCard.Controls.Count > 0) fullCard.Controls[0].BackColor = bg;
                if (fullTop != null) fullTop.BackColor = bg;
                rbModeFull.BackColor = bg;
                if (lblFullDesc != null) lblFullDesc.BackColor = bg;
            }
            if (sbCard != null && !sbCard.IsDisposed && rbModeSandbox != null)
            {
                bool on = rbModeSandbox.Checked;
                Color bg = on ? MusePalette.SandboxCardSelectedBg : (sbCardHovered ? Color.FromArgb(240, 247, 255) : MusePalette.SandboxCardBg);
                sbCard.FillColor = bg;
                sbCard.BorderColor = on ? MusePalette.Primary : (sbCardHovered ? MusePalette.BorderStrong : MusePalette.SandboxCardBorder);
                sbCard.BorderThickness = on ? 2.0f : 1.15f;
                sbCard.AccentBarColor = on ? MusePalette.Primary : MusePalette.BorderStrong;
                if (sbCard.Controls.Count > 0) sbCard.Controls[0].BackColor = bg;
                if (sbTop != null) sbTop.BackColor = bg;
                rbModeSandbox.BackColor = bg;
                if (lblSbDesc != null) lblSbDesc.BackColor = bg;
            }
        }

        void OnModeRadioChanged(object sender, EventArgs e)
        {
            if (syncingModeRadios) return;
            RadioButton rb = sender as RadioButton;
            if (rb == null || !rb.Checked) return;

            syncingModeRadios = true;
            try
            {
                // rbModeFull and rbModeSandbox live inside separate card Panels, so WinForms
                // does not auto-exclude them; enforce strict mutual exclusion explicitly.
                if (rb == rbModeFull && rbModeSandbox != null)
                    rbModeSandbox.Checked = false;
                else if (rb == rbModeSandbox && rbModeFull != null)
                    rbModeFull.Checked = false;
            }
            finally
            {
                syncingModeRadios = false;
            }

            UpdateModeCardStyles();

            bool isSandbox = (rb == rbModeSandbox);
            string chosenMode = isSandbox ? "sandbox" : "full";
            modePageSelectedMode = chosenMode;
            options.Mode = chosenMode;

            if (boxSandboxPath != null) boxSandboxPath.SetInputEnabled(isSandbox);
            else if (txtSandboxPath != null) txtSandboxPath.Enabled = isSandbox;
            if (btnBrowseSandbox != null) btnBrowseSandbox.Enabled = isSandbox;

            if (options.Action == SetupAction.FreshInstall || options.Action == SetupAction.FreshOverwrite)
            {
                string fullRoot = @"C:\MuseUnleashed";
                string fullSb = @"C:\MuseUnleashed\workspace";
                string sbRoot = string.IsNullOrEmpty(preflight.InteractiveUserProfile)
                    ? @"C:\MuseUnleashed"
                    : Path.Combine(preflight.InteractiveUserProfile, "MuseUnleashed");
                string sbDefault = Path.Combine(sbRoot, "workspace");

                string curRoot = txtInstallPath != null ? txtInstallPath.Text.Trim() : "";
                string curSb = txtSandboxPath != null ? txtSandboxPath.Text.Trim() : "";
                bool isDefaultRoot = string.IsNullOrEmpty(curRoot) ||
                    string.Equals(curRoot, fullRoot, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(curRoot, sbRoot, StringComparison.OrdinalIgnoreCase);
                bool isDefaultSb = string.IsNullOrEmpty(curSb) ||
                    string.Equals(curSb, fullSb, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(curSb, sbDefault, StringComparison.OrdinalIgnoreCase);

                if (isSandbox)
                {
                    if (txtInstallPath != null && isDefaultRoot) txtInstallPath.Text = sbRoot;
                    if (txtSandboxPath != null && isDefaultSb) txtSandboxPath.Text = sbDefault;
                }
                else
                {
                    if (txtInstallPath != null && isDefaultRoot) txtInstallPath.Text = fullRoot;
                    if (txtSandboxPath != null && isDefaultSb) txtSandboxPath.Text = fullSb;
                }
            }
            else if (options.Action == SetupAction.SwitchMode && isSandbox)
            {
                if (txtSandboxPath != null && string.IsNullOrWhiteSpace(txtSandboxPath.Text))
                {
                    string baseRoot = (txtInstallPath != null && !string.IsNullOrWhiteSpace(txtInstallPath.Text))
                        ? txtInstallPath.Text.Trim()
                        : options.InstallRoot;
                    txtSandboxPath.Text = Path.Combine(baseRoot, "workspace");
                }
            }
        }

        // Internal test hooks for automated non-UAC WinForms regression tests.
        internal void TestOpenModePage(SetupAction action)
        {
            options.Action = action;
            modePageSelectedMode = "";
            RenderPage(2);
        }

        internal void TestOpenPage(int page, SetupAction action, InstallOutcome outcome)
        {
            options.Action = action;
            lastOutcome = outcome;
            if (page == 5)
            {
                TestOpenProgressPageForSimulation(action);
                return;
            }
            RenderPage(page);
        }

        internal void TestSimulateHandoffIncoming(string code, string peer)
        {
            handoffState = "incoming";
            handoffLastCode = code;
            handoffLastPeer = peer;
            ApplyHandoffStateUi();
            if (btnApprove != null) btnApprove.Enabled = true;
            if (btnReject != null) btnReject.Enabled = true;
            TriggerContentReflow();
        }

        internal void TestSelectModeFull()
        {
            if (rbModeFull != null) rbModeFull.Checked = true;
        }

        internal void TestSelectModeSandbox()
        {
            if (rbModeSandbox != null) rbModeSandbox.Checked = true;
        }

        internal void TestToggleLanguage()
        {
            ToggleLanguage();
        }

        internal bool TestRadiosInSeparatePanels
        {
            get { return rbModeFull != null && rbModeSandbox != null && rbModeFull.Parent != rbModeSandbox.Parent; }
        }

        internal void TestNavigateBack()
        {
            OnBackClicked(this, EventArgs.Empty);
        }

        internal int TestPort
        {
            get { return options.Port; }
            set { if (txtPort != null) txtPort.Text = value.ToString(); }
        }

        internal bool TestHasBootTask
        {
            get { return options.HasBootTask; }
            set { if (chkSkipBoot != null) chkSkipBoot.Checked = !value; }
        }

        internal bool TestFullChecked { get { return rbModeFull != null && rbModeFull.Checked; } }
        internal bool TestSandboxChecked { get { return rbModeSandbox != null && rbModeSandbox.Checked; } }
        internal bool TestSandboxPathEnabled { get { return txtSandboxPath != null && txtSandboxPath.Enabled; } }
        internal string TestInstallPath { get { return txtInstallPath != null ? txtInstallPath.Text : ""; } }
        internal string TestSandboxPath
        {
            get { return txtSandboxPath != null ? txtSandboxPath.Text : ""; }
            set { if (txtSandboxPath != null) txtSandboxPath.Text = value; }
        }
        internal string TestOptionsMode { get { return options.Mode; } }
        internal string TestHeaderText { get { return lblHeader != null ? lblHeader.Text : ""; } }
        internal string TestWindowTitle { get { return Text ?? ""; } }
        internal int TestCurrentPage { get { return currentPage; } }
        internal string TestRepoUrlText { get { return txtConsentRepoUrl != null ? txtConsentRepoUrl.Text : ""; } }
        internal string TestCopyRepoUrlFeedback { get { return lblRepoUrlCopied != null ? lblRepoUrlCopied.Text : ""; } }
        internal void TestClickCopyRepoUrl() { CopyConsentRepoUrl(); }
        internal bool TestFinishHasRepairButton { get { return btnFinishRepair != null && !btnFinishRepair.IsDisposed && btnFinishRepair.Visible; } }
        internal void TestClickFinishRepairButton() { if (btnFinishRepair != null && !btnFinishRepair.IsDisposed) StartRepairFromFinish(); }
        internal bool TestRecoveryViewActive { get { return currentPage == 1 && preflight.InterruptedCheckpointFound && !showingFullActionsDespiteInterrupt; } }
        internal bool TestHasResumeAction { get { return rbResume != null && !rbResume.IsDisposed && rbResume.Visible; } }
        internal bool TestHasFreshOverwriteAction { get { return rbFreshOverwrite != null && !rbFreshOverwrite.IsDisposed && rbFreshOverwrite.Visible; } }
        internal SetupAction TestSelectedAction { get { return selectedActionRadio; } }
        internal SetupAction TestOptionsAction { get { return options.Action; } }
        internal bool TestInstallPathReadOnly { get { return txtInstallPath != null && txtInstallPath.ReadOnly; } }
        internal void TestToggleRecoveryView(bool showAll)
        {
            showingFullActionsDespiteInterrupt = showAll;
            showingAdvancedActions = false;
            selectedActionRadio = showAll ? SetupAction.Update : SetupAction.ResumeInterrupted;
            RenderPage(1);
        }
        internal bool TestLangSelectorVisible { get { return langSelectorPanel != null && !langSelectorPanel.IsDisposed && langSelectorPanel.Visible; } }
        internal void TestSelectLanguage(string lang) { SelectLanguage(lang); }
        internal bool TestShowingAdvancedActions { get { return showingAdvancedActions; } }
        internal void TestToggleAdvancedActions(bool showAdvanced)
        {
            showingAdvancedActions = showAdvanced;
            RenderPage(1);
        }
        internal void TestApplyExistingHealthReport(ExistingHealthReport report)
        {
            existingHealthGen++;
            existingHealthTriggered = true;
            existingHealthLoading = false;
            existingHealth = report;
            ApplyExistingHealthUi();
        }
        internal SetupAction TestRecommendedBadgeAction
        {
            get
            {
                foreach (ActionCardBinding b in actionCardBindings)
                {
                    if (b.RecommendedBadge != null && !b.RecommendedBadge.IsDisposed && b.RecommendedBadge.Visible)
                        return b.Action;
                }
                return SetupAction.FreshInstall;
            }
        }
        internal void TestUserPickAction(SetupAction action)
        {
            userPickedAction = true;
            TestSelectAction(action);
        }
        internal bool TestSkipLiveBridgeWake = false;
        internal void TestSimulateHandoffCompletedOnce()
        {
            handoffState = "done";
            handoffReleased = true;
            SetupCheckpointStore.Clear(
                options.InteractiveUserProfile,
                options.ElevatedAccountMismatch,
                options.InstallRoot,
                options.PreviousInstallRootToClean);
            preflight.InterruptedCheckpointFound = false;
            ApplyHandoffStateUi();
            TriggerContentReflow();
        }
        internal void TestSelectAction(SetupAction action)
        {
            selectedActionRadio = action;
            foreach (ActionCardBinding b in actionCardBindings)
            {
                if (b.Radio != null && b.Action == action) { b.Radio.Checked = true; break; }
            }
        }
        internal void TestClickNext() { OnNextClicked(this, EventArgs.Empty); }
        internal bool TestContentVerticalScrollVisible { get { return contentPanel != null && contentPanel.VerticalScroll.Visible; } }
        internal bool TestHandoffCopyEnabled { get { return btnCopyTrigger != null && btnCopyTrigger.Enabled; } }
        internal string TestHandoffState { get { return handoffState ?? ""; } }

        void BrowseFolderInto(TextBox target)
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                if (Directory.Exists(target.Text)) fbd.SelectedPath = target.Text;
                if (fbd.ShowDialog() == DialogResult.OK) target.Text = fbd.SelectedPath;
            }
        }

        // ==================== PAGE 3: OPTIONAL GOOGLE ADD-ONS ====================
        void RenderGooglePackPage()
        {
            lblHeader.Text = UiStrings.T("GooglePackTitle");
            btnBack.Visible = true;
            btnNext.Visible = true;
            btnNext.Enabled = true;
            btnNext.Text = UiStrings.T("BtnSave");

            TableLayoutPanel stack = (TableLayoutPanel)CreateScrollStack();
            List<MuseIconRow> iconRows = new List<MuseIconRow>();
            List<Label> wrapLabels = new List<Label>();

            RoundedCardPanel introCard = new RoundedCardPanel
            {
                CornerRadius = 12f,
                FillColor = MusePalette.PrimaryLight,
                BorderColor = MusePalette.SandboxCardBorder,
                AccentBarColor = MusePalette.Primary,
                AccentBarWidth = 4f,
                DrawSoftShadow = false,
                Padding = DipPad(20, 12, 16, 12),
                Margin = new Padding(0, 0, 0, Dip(12)),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            MuseIconRow introRow = new MuseIconRow
            {
                IconKind = MuseIconKind.InfoCircle,
                IconSizeDip = 20,
                BodyText = UiStrings.T("GooglePackIntro"),
                BodyColor = MusePalette.InkPrimary,
                BackColor = MusePalette.PrimaryLight,
                Dock = DockStyle.Top,
                Margin = Padding.Empty
            };
            iconRows.Add(introRow);
            introCard.Controls.Add(introRow);
            AddStackItem(stack, introCard);

            RoundedCardPanel optsCard = new RoundedCardPanel
            {
                CornerRadius = 14f,
                Padding = DipPad(20, 16, 20, 16),
                Margin = Padding.Empty,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };

            TableLayoutPanel inner = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                ColumnCount = 1,
                RowCount = 0,
                Margin = Padding.Empty
            };
            inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            RoundedCardPanel masterStrip = new RoundedCardPanel
            {
                CornerRadius = 10f,
                FillColor = MusePalette.SurfaceMuted,
                BorderColor = MusePalette.Border,
                DrawSoftShadow = false,
                Padding = DipPad(14, 10, 14, 10),
                Margin = new Padding(0, 0, 0, Dip(12)),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            chkGpEnable = new CheckBox
            {
                Text = UiStrings.T("GooglePackEnable"),
                AutoSize = true,
                UseMnemonic = false,
                Dock = DockStyle.Top,
                Checked = options.GooglePackEnabled,
                BackColor = MusePalette.SurfaceMuted,
                ForeColor = MusePalette.InkPrimary,
                Font = MuseFonts.CardTitle,
                Cursor = Cursors.Hand,
                Margin = Padding.Empty
            };
            masterStrip.Controls.Add(chkGpEnable);
            AddStackItem(inner, masterStrip);

            List<string> chans = options.GoogleChannels ?? new List<string>();
            Label subAgy, subGemini, subStudio;
            chkGpAgy = AddChannelOptionRow(inner, wrapLabels, "agy (Antigravity CLI)", UiStrings.T("GpAgyDesc"), chans.Contains("agy"), out subAgy);
            chkGpGeminiWeb = AddChannelOptionRow(inner, wrapLabels, "Web Gemini", UiStrings.T("GpGeminiWebDesc"), chans.Contains("gemini-web"), out subGemini);
            chkGpAiStudio = AddChannelOptionRow(inner, wrapLabels, "AI Studio Playground", UiStrings.T("GpAiStudioDesc"), chans.Contains("ai-studio"), out subStudio);

            Action syncEnabled = delegate
            {
                bool on = chkGpEnable.Checked;
                chkGpAgy.Enabled = on;
                chkGpGeminiWeb.Enabled = on;
                chkGpAiStudio.Enabled = on;
                Color subCol = on ? MusePalette.InkSecondary : MusePalette.DisabledInk;
                subAgy.ForeColor = subCol;
                subGemini.ForeColor = subCol;
                subStudio.ForeColor = subCol;
            };
            chkGpEnable.CheckedChanged += delegate { syncEnabled(); };
            syncEnabled();

            optsCard.Controls.Add(inner);
            AddStackItem(stack, optsCard);
            contentPanel.Controls.Add(stack);

            contentResizeAction = delegate
            {
                int innerW = GetContentInnerWidth();
                ApplyScrollStackWidth(stack, innerW);
                int bodyW = Math.Max(240, innerW - Dip(46));
                foreach (MuseIconRow row in iconRows)
                    row.Height = row.MeasureHeightForWidth(bodyW);
                foreach (Label wl in wrapLabels)
                    wl.MaximumSize = new Size(Math.Max(200, bodyW - Dip(40)), 0);
            };
        }

        CheckBox AddChannelOptionRow(TableLayoutPanel parent, List<Label> wrapLabels, string title, string subtitle, bool isChecked, out Label subLbl)
        {
            TableLayoutPanel row = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                ColumnCount = 1,
                RowCount = 2,
                Padding = DipPad(12, 4, 4, 8),
                Margin = Padding.Empty
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            CheckBox cb = new CheckBox
            {
                Text = title,
                AutoSize = true,
                UseMnemonic = false,
                Checked = isChecked,
                BackColor = MusePalette.Surface,
                ForeColor = MusePalette.InkPrimary,
                Font = MuseFonts.BodyMedium,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 0, Dip(2))
            };
            subLbl = new Label
            {
                Text = subtitle,
                AutoSize = true,
                UseMnemonic = false,
                BackColor = MusePalette.Surface,
                ForeColor = MusePalette.InkSecondary,
                Font = MuseFonts.Small,
                Padding = DipPad(22, 0, 0, 0),
                Margin = Padding.Empty
            };
            wrapLabels.Add(subLbl);
            row.Controls.Add(cb, 0, 0);
            row.Controls.Add(subLbl, 0, 1);
            AddStackItem(parent, row);
            return cb;
        }

        // ==================== PAGE 4: UNINSTALL ====================
        void RenderUninstallPage()
        {
            lblHeader.Text = UiStrings.T("UninstallTitle");
            btnBack.Visible = true;
            btnNext.Visible = true;
            btnNext.Enabled = true;
            btnNext.Variant = MuseButtonVariant.Danger;
            btnNext.Text = UiStrings.T("BtnUninstall");

            TableLayoutPanel stack = (TableLayoutPanel)CreateScrollStack();
            List<MuseIconRow> iconRows = new List<MuseIconRow>();

            RoundedCardPanel introCard = new RoundedCardPanel
            {
                CornerRadius = 12f,
                FillColor = MusePalette.DangerBg,
                BorderColor = MusePalette.DangerBorder,
                AccentBarColor = MusePalette.Danger,
                AccentBarWidth = 4f,
                DrawSoftShadow = false,
                Padding = DipPad(20, 12, 16, 12),
                Margin = new Padding(0, 0, 0, Dip(12)),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            MuseIconRow introRow = new MuseIconRow
            {
                IconKind = MuseIconKind.WarnCircle,
                IconSizeDip = 20,
                BodyText = UiStrings.T("UninstallIntro"),
                BodyColor = MusePalette.InkPrimary,
                BackColor = MusePalette.DangerBg,
                Dock = DockStyle.Top,
                Margin = Padding.Empty
            };
            iconRows.Add(introRow);
            introCard.Controls.Add(introRow);
            AddStackItem(stack, introCard);

            RoundedCardPanel checkCard = new RoundedCardPanel
            {
                CornerRadius = 14f,
                Padding = DipPad(20, 14, 20, 14),
                Margin = new Padding(0, 0, 0, Dip(12)),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            TableLayoutPanel checkStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                ColumnCount = 1,
                RowCount = 0,
                Margin = Padding.Empty
            };
            checkStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Label lblCleanup = new Label
            {
                Text = UiStrings.T("UninstallCleanupTitle"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.Primary,
                BackColor = MusePalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, Dip(8))
            };
            AddStackItem(checkStack, lblCleanup);

            chkUninstRuntime = new CheckBox { Text = UiStrings.T("UninstallRemoveRuntime"), AutoSize = true, UseMnemonic = false, Checked = options.RemoveRuntimeData, BackColor = MusePalette.Surface, ForeColor = MusePalette.InkPrimary, Font = MuseFonts.BodyMedium, Cursor = Cursors.Hand, Padding = DipPad(0, 5, 0, 5) };
            chkUninstWorkspace = new CheckBox { Text = UiStrings.T("UninstallRemoveWorkspace"), AutoSize = true, UseMnemonic = false, Checked = options.RemoveWorkspaceData, BackColor = MusePalette.Surface, ForeColor = MusePalette.InkPrimary, Font = MuseFonts.Body, Cursor = Cursors.Hand, Padding = DipPad(0, 5, 0, 5) };
            chkUninstBackups = new CheckBox { Text = UiStrings.T("UninstallRemoveBackups"), AutoSize = true, UseMnemonic = false, Checked = options.RemoveBackups, BackColor = MusePalette.Surface, ForeColor = MusePalette.InkPrimary, Font = MuseFonts.Body, Cursor = Cursors.Hand, Padding = DipPad(0, 5, 0, 5) };
            AddStackItem(checkStack, chkUninstRuntime);
            AddStackItem(checkStack, chkUninstWorkspace);
            AddStackItem(checkStack, chkUninstBackups);
            checkCard.Controls.Add(checkStack);
            AddStackItem(stack, checkCard);

            RoundedCardPanel noteCard = new RoundedCardPanel
            {
                CornerRadius = 12f,
                FillColor = MusePalette.SurfaceMuted,
                BorderColor = MusePalette.Border,
                DrawSoftShadow = false,
                Padding = DipPad(20, 14, 20, 14),
                Margin = Padding.Empty,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            TableLayoutPanel keptList = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.SurfaceMuted,
                ColumnCount = 1,
                RowCount = 0,
                Margin = Padding.Empty
            };
            keptList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Label lblKept = new Label
            {
                Text = UiStrings.T("UninstallKeptTitle"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.InkSecondary,
                BackColor = MusePalette.SurfaceMuted,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, Dip(6))
            };
            AddStackItem(keptList, lblKept);
            foreach (string key in new string[] { "UninstallKept1", "UninstallKept2", "UninstallKept3", "UninstallKept4" })
            {
                MuseIconRow r = new MuseIconRow
                {
                    IconKind = MuseIconKind.InfoCircle,
                    IconSizeDip = 16,
                    BodyText = UiStrings.T(key),
                    BodyColor = MusePalette.InkSecondary,
                    BackColor = MusePalette.SurfaceMuted,
                    Margin = new Padding(0, 1, 0, 2)
                };
                iconRows.Add(r);
                AddStackItem(keptList, r);
            }
            noteCard.Controls.Add(keptList);
            AddStackItem(stack, noteCard);

            contentPanel.Controls.Add(stack);

            contentResizeAction = delegate
            {
                int innerW = GetContentInnerWidth();
                ApplyScrollStackWidth(stack, innerW);
                int bodyW = Math.Max(240, innerW - Dip(46));
                foreach (MuseIconRow row in iconRows)
                    row.Height = row.MeasureHeightForWidth(bodyW);
            };
        }

        // ==================== PAGE 5: INSTALLATION PROGRESS ====================
        internal static int ExpectedStepCount(SetupAction action)
        {
            if (action == SetupAction.ManageGooglePack) return 1;
            if (action == SetupAction.Uninstall) return 4;
            return 9;
        }

        void SetCopyErrorVisible(bool show)
        {
            copyErrorShown = show;
            if (btnCopyError != null && !btnCopyError.IsDisposed)
                btnCopyError.Visible = show;
        }

        void UpdateProgressPercentLabel()
        {
            if (lblProgPercent == null || lblProgPercent.IsDisposed || progressBar == null) return;
            if (lastOutcome != null)
            {
                if (lastOutcome.Success)
                    lblProgPercent.Text = UiStrings.F("ProgressDoneFmt", totalExpectedSteps, totalExpectedSteps);
                else
                    lblProgPercent.Text = UiStrings.F("ProgressFailFmt", completedSteps.Count, totalExpectedSteps);
                return;
            }
            int displayStep = completedSteps.Count;
            if (!string.IsNullOrEmpty(activeStepId) && displayStep < totalExpectedSteps)
                displayStep++;
            if (displayStep > totalExpectedSteps) displayStep = totalExpectedSteps;
            lblProgPercent.Text = UiStrings.F("ProgressStepFmt", displayStep, totalExpectedSteps, progressBar.Value);
        }

        void UpdateProgressBarValue(bool pulse)
        {
            if (progressBar == null || progressBar.IsDisposed) return;
            int total = totalExpectedSteps > 0 ? totalExpectedSteps : 1;
            int completed = completedSteps.Count;
            double fraction = completed;
            if (!string.IsNullOrEmpty(activeStepId) && completed < total)
            {
                // Smoothly advance within the active step's slice, capped at 0.85 of that step.
                double slice = Math.Min(0.85, 0.10 + (subStepTicks * 0.05));
                fraction = pulse ? (completed + slice) : (completed + 0.10);
            }
            int target = (int)Math.Floor((fraction / total) * 100.0);
            if (target < 0) target = 0;
            if (target > 95) target = 95;
            if (target > progressBar.Value)
                progressBar.Value = target;
            UpdateProgressPercentLabel();
        }

        string FriendlyStatus(string rawStatus)
        {
            if (string.Equals(rawStatus, "PASS", StringComparison.OrdinalIgnoreCase)) return UiStrings.T("StatusPass");
            if (string.Equals(rawStatus, "FAIL", StringComparison.OrdinalIgnoreCase)) return UiStrings.T("StatusFail");
            if (string.Equals(rawStatus, "SKIP", StringComparison.OrdinalIgnoreCase)) return UiStrings.T("StatusSkip");
            return UiStrings.T("StatusRun");
        }

        string FriendlyStepLabel(string id)
        {
            string key = "StepLabel_" + id;
            string translated = UiStrings.T(key);
            return translated == key ? id : translated;
        }

        void RefreshStepListLocalization()
        {
            if (lvSteps == null || lvSteps.IsDisposed) return;
            if (lvSteps.Columns.Count >= 3)
            {
                lvSteps.Columns[0].Text = UiStrings.T("ColStatus");
                lvSteps.Columns[1].Text = UiStrings.T("ColStep");
                lvSteps.Columns[2].Text = UiStrings.T("ColDetail");
            }
            foreach (ListViewItem it in lvSteps.Items)
            {
                StepRowMeta meta = it.Tag as StepRowMeta;
                if (meta == null) continue;
                it.Text = FriendlyStatus(meta.RawStatus);
                it.SubItems[1].Text = FriendlyStepLabel(meta.Id);
            }
            lvSteps.Invalidate();
        }

        void SetLogExpanded(bool expanded)
        {
            logExpanded = expanded;
            if (progLayout != null && !progLayout.IsDisposed && progLayout.RowStyles.Count >= 4)
            {
                if (expanded)
                {
                    progLayout.RowStyles[1] = new RowStyle(SizeType.Percent, 55);
                    progLayout.RowStyles[2] = new RowStyle(SizeType.Percent, 45);
                }
                else
                {
                    progLayout.RowStyles[1] = new RowStyle(SizeType.Percent, 100);
                    progLayout.RowStyles[2] = new RowStyle(SizeType.Absolute, 0);
                }
            }
            if (logCard != null && !logCard.IsDisposed) logCard.Visible = expanded;
            if (btnToggleLog != null && !btnToggleLog.IsDisposed)
                btnToggleLog.Text = UiStrings.T(expanded ? "BtnHideLog" : "BtnShowLog");
            if (lvSteps != null && !lvSteps.IsDisposed)
                lvSteps.AutoFitColumns();
        }

        void BuildProgressUi()
        {
            StopPulseTimer();
            completedSteps.Clear();
            totalExpectedSteps = ExpectedStepCount(EffectiveAction());
            activeStepId = "";
            subStepTicks = 0;
            lastOutcome = null;
            copyErrorShown = false;
            logExpanded = false;
            progStatusIcon = MuseIconKind.RunningDot;

            lblHeader.Text = UiStrings.T("ProgressTitle");
            btnBack.Visible = false;
            btnNext.Visible = true;
            btnNext.Enabled = false;
            btnNext.Text = UiStrings.T("BtnNext");

            progLayout = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = MusePalette.CanvasBg, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
            progLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(94)));
            progLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            progLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            progLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(46)));

            // Top rounded status + animated shimmer progress bar card
            progStatusCard = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CornerRadius = 14f,
                AccentBarColor = MusePalette.Primary,
                AccentBarWidth = 4f,
                Padding = DipPad(22, 12, 20, 12),
                Margin = new Padding(0, 0, 0, Dip(12))
            };
            TableLayoutPanel statusLayout = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = MusePalette.Surface, ColumnCount = 3, RowCount = 2, Margin = Padding.Empty };
            statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(26)));
            statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, Dip(30)));
            statusLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            progStatusIconBox = new Panel { Dock = DockStyle.Fill, BackColor = MusePalette.Surface, Margin = DipPad(0, 4, 6, 4) };
            progStatusIconBox.Paint += delegate(object s, PaintEventArgs pe)
            {
                float d = Math.Min(progStatusIconBox.Width, progStatusIconBox.Height) - 2f;
                float ix = (progStatusIconBox.Width - d) / 2f;
                float iy = (progStatusIconBox.Height - d) / 2f;
                MusePalette.DrawVectorIcon(pe.Graphics, progStatusIcon, new RectangleF(ix, iy, d, d), 0);
            };

            lblProgStatus = new Label
            {
                Dock = DockStyle.Fill,
                Text = UiStrings.T("ProgressRunning"),
                ForeColor = MusePalette.InkPrimary,
                BackColor = MusePalette.Surface,
                Font = MuseFonts.CardTitle,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };
            lblProgPercent = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Padding = DipPad(12, 0, 0, 0),
                ForeColor = MusePalette.Primary,
                BackColor = MusePalette.Surface,
                Font = MuseFonts.BodyMedium,
                UseMnemonic = false,
                Text = UiStrings.F("ProgressStepFmt", 0, totalExpectedSteps, 0)
            };
            progressBar = new MuseProgressBar { Dock = DockStyle.Fill, Minimum = 0, Maximum = 100, Value = 0, State = MuseProgressState.Running, Margin = DipPad(0, 8, 0, 6) };

            statusLayout.Controls.Add(progStatusIconBox, 0, 0);
            statusLayout.Controls.Add(lblProgStatus, 1, 0);
            statusLayout.Controls.Add(lblProgPercent, 2, 0);
            statusLayout.Controls.Add(progressBar, 0, 1);
            statusLayout.SetColumnSpan(progressBar, 3);
            progStatusCard.Controls.Add(statusLayout);

            // Middle white rounded owner-drawn steps list card
            RoundedCardPanel stepsCard = new RoundedCardPanel { Dock = DockStyle.Fill, CornerRadius = 14f, Padding = DipPad(12, 10, 12, 10), Margin = new Padding(0, 0, 0, Dip(10)) };
            lvSteps = new MuseStepsListView { Dock = DockStyle.Fill };
            lvSteps.Columns.Add(UiStrings.T("ColStatus"), Dip(104));
            lvSteps.Columns.Add(UiStrings.T("ColStep"), Dip(224));
            lvSteps.Columns.Add(UiStrings.T("ColDetail"), Dip(420));
            stepsCard.Controls.Add(lvSteps);

            // Collapsible muted rounded technical log card (always populated in memory for error copy)
            logCard = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CornerRadius = 12f,
                FillColor = MusePalette.SurfaceMuted,
                BorderColor = MusePalette.Border,
                DrawSoftShadow = false,
                Padding = DipPad(14, 8, 14, 10),
                Margin = new Padding(0, 0, 0, Dip(8)),
                Visible = false
            };
            TableLayoutPanel logInner = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = MusePalette.SurfaceMuted,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty
            };
            logInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            logInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lblLogTitle = new Label
            {
                Text = UiStrings.T("LogSectionTitle"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.InkMuted,
                BackColor = MusePalette.SurfaceMuted,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, Dip(4))
            };
            txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = MusePalette.SurfaceMuted,
                ForeColor = MusePalette.InkSecondary,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                Font = MuseFonts.MonoLog
            };
            logInner.Controls.Add(lblLogTitle, 0, 0);
            logInner.Controls.Add(txtLog, 0, 1);
            logCard.Controls.Add(logInner);

            // Bottom action row with log toggle and secret-free Copy Error Message button
            FlowLayoutPanel actionRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = MusePalette.CanvasBg,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = DipPad(0, 4, 0, 0),
                Margin = Padding.Empty
            };
            btnToggleLog = new MuseButton
            {
                Variant = MuseButtonVariant.Secondary,
                IconKind = MuseIconKind.Terminal,
                Text = UiStrings.T("BtnShowLog"),
                AutoSize = true,
                MinimumSize = new Size(Dip(150), Dip(36)),
                Margin = DipPad(0, 0, 10, 0)
            };
            btnToggleLog.Click += delegate { SetLogExpanded(!logExpanded); };
            btnCopyError = new MuseButton
            {
                Variant = MuseButtonVariant.Danger,
                IconKind = MuseIconKind.Copy,
                Text = UiStrings.T("BtnCopyError"),
                AutoSize = true,
                MinimumSize = new Size(Dip(168), Dip(36)),
                Visible = false
            };
            btnCopyError.Click += delegate { CopyErrorToClipboard(); };
            lblCopyFeedback = new Label
            {
                AutoSize = true,
                ForeColor = MusePalette.SuccessHover,
                BackColor = MusePalette.CanvasBg,
                Font = MuseFonts.BodyMedium,
                UseMnemonic = false,
                Padding = DipPad(12, 9, 0, 0),
                Text = ""
            };
            actionRow.Controls.Add(btnToggleLog);
            actionRow.Controls.Add(btnCopyError);
            actionRow.Controls.Add(lblCopyFeedback);

            progLayout.Controls.Add(progStatusCard, 0, 0);
            progLayout.Controls.Add(stepsCard, 0, 1);
            progLayout.Controls.Add(logCard, 0, 2);
            progLayout.Controls.Add(actionRow, 0, 3);
            contentPanel.Controls.Add(progLayout);

            contentResizeAction = delegate
            {
                if (lvSteps != null && !lvSteps.IsDisposed) lvSteps.AutoFitColumns();
            };
        }

        void RenderProgressPage()
        {
            BuildProgressUi();
            progPulseTimer = new System.Windows.Forms.Timer();
            progPulseTimer.Interval = 2000;
            progPulseTimer.Tick += delegate
            {
                if (!engineRunning || IsDisposed) return;
                subStepTicks++;
                UpdateProgressBarValue(true);
            };
            progPulseTimer.Start();
            StartEngineWorker();
        }

        void SetProgressStatusCardTheme(Color fill, Color border, Color accent, Color statusText, Color pctText, MuseIconKind icon)
        {
            progStatusIcon = icon;
            if (progStatusCard != null && !progStatusCard.IsDisposed)
            {
                progStatusCard.FillColor = fill;
                progStatusCard.BorderColor = border;
                progStatusCard.AccentBarColor = accent;
                if (progStatusCard.Controls.Count > 0)
                    progStatusCard.Controls[0].BackColor = fill;
            }
            if (progStatusIconBox != null && !progStatusIconBox.IsDisposed)
            {
                progStatusIconBox.BackColor = fill;
                progStatusIconBox.Invalidate();
            }
            if (lblProgStatus != null && !lblProgStatus.IsDisposed)
            {
                lblProgStatus.BackColor = fill;
                lblProgStatus.ForeColor = statusText;
            }
            if (lblProgPercent != null && !lblProgPercent.IsDisposed)
            {
                lblProgPercent.BackColor = fill;
                lblProgPercent.ForeColor = pctText;
            }
        }

        void ApplyStepUpdate(string id, string status, string detail)
        {
            if (lvSteps == null || lvSteps.IsDisposed) return;
            ListViewItem found = null;
            foreach (ListViewItem it in lvSteps.Items)
            {
                StepRowMeta m = it.Tag as StepRowMeta;
                if (m != null && m.Id == id) { found = it; break; }
            }
            if (found == null)
            {
                StepRowMeta meta = new StepRowMeta { Id = id, RawStatus = status, RawDetail = detail };
                found = new ListViewItem(FriendlyStatus(status));
                found.Tag = meta;
                found.SubItems.Add(FriendlyStepLabel(id));
                found.SubItems.Add(detail);
                lvSteps.Items.Add(found);
            }
            else
            {
                StepRowMeta meta = found.Tag as StepRowMeta;
                if (meta != null)
                {
                    meta.RawStatus = status;
                    meta.RawDetail = detail;
                }
                found.Text = FriendlyStatus(status);
                found.SubItems[1].Text = FriendlyStepLabel(id);
                found.SubItems[2].Text = detail;
            }
            if (string.Equals(status, "PASS", StringComparison.OrdinalIgnoreCase))
            {
                found.ForeColor = MusePalette.SuccessHover;
                completedSteps.Add(id);
                subStepTicks = 0;
            }
            else if (string.Equals(status, "SKIP", StringComparison.OrdinalIgnoreCase))
            {
                found.ForeColor = MusePalette.InkMuted;
                completedSteps.Add(id);
                subStepTicks = 0;
            }
            else if (string.Equals(status, "FAIL", StringComparison.OrdinalIgnoreCase))
            {
                found.ForeColor = MusePalette.DangerHover;
            }
            else if (string.Equals(status, "RUN", StringComparison.OrdinalIgnoreCase))
            {
                found.ForeColor = MusePalette.Primary;
                activeStepId = id;
                subStepTicks = 0;
            }
            if (found.ListView != null && found.ListView.IsHandleCreated)
                found.EnsureVisible();
            lvSteps.AutoFitColumns();
            lvSteps.Invalidate();
            UpdateProgressBarValue(false);
        }

        void ApplyEngineOutcome(InstallOutcome res)
        {
            lastOutcome = res;
            engineRunning = false;
            StopPulseTimer();
            if (res.Success)
            {
                if (progressBar != null && !progressBar.IsDisposed)
                {
                    progressBar.State = MuseProgressState.Success;
                    progressBar.Value = 100;
                }
                SetProgressStatusCardTheme(
                    MusePalette.SuccessBg, MusePalette.SuccessBorder, MusePalette.Success,
                    MusePalette.SuccessHover, MusePalette.SuccessHover, MuseIconKind.CheckCircle);
                lblProgStatus.Text = UiStrings.T(NeedsCloudHandoffForAction() ? "ProgressPcPass" : "ProgressPcPassDone");
                uiToolTip.SetToolTip(lblProgStatus, "");
                SetCopyErrorVisible(false);
                if (lblCopyFeedback != null) lblCopyFeedback.Text = "";
                if (!NeedsCloudHandoffForAction())
                    preflight.InterruptedCheckpointFound = false;
                btnNext.Enabled = true;
            }
            else
            {
                if (progressBar != null && !progressBar.IsDisposed)
                    progressBar.State = MuseProgressState.Error;
                SetProgressStatusCardTheme(
                    MusePalette.DangerBg, MusePalette.DangerBorder, MusePalette.Danger,
                    MusePalette.DangerHover, MusePalette.DangerHover, MuseIconKind.ErrorCircle);
                ListViewItem failedItem = null;
                if (!string.IsNullOrEmpty(activeStepId) && lvSteps != null && !lvSteps.IsDisposed)
                {
                    foreach (ListViewItem it in lvSteps.Items)
                    {
                        StepRowMeta m = it.Tag as StepRowMeta;
                        if (m != null && m.Id == activeStepId && string.Equals(m.RawStatus, "RUN", StringComparison.OrdinalIgnoreCase))
                        {
                            string safeErr = InstallEngine.MaskSecrets(res.ErrorMessage ?? "");
                            m.RawStatus = "FAIL";
                            m.RawDetail = safeErr;
                            it.Text = FriendlyStatus("FAIL");
                            it.SubItems[2].Text = safeErr;
                            it.ForeColor = MusePalette.DangerHover;
                            failedItem = it;
                            break;
                        }
                    }
                }
                string safeSingleLineErr = InstallEngine.MaskSecrets(res.ErrorMessage ?? "").Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
                string failMsg = UiStrings.T("ProgressPcFail") + " (" + safeSingleLineErr + ")";
                lblProgStatus.Text = failMsg;
                uiToolTip.SetToolTip(lblProgStatus, UiStrings.T("ProgressPcFail") + " (" + InstallEngine.MaskSecrets(res.ErrorMessage ?? "") + ")");
                SetLogExpanded(true);
                if (lvSteps != null && !lvSteps.IsDisposed)
                {
                    lvSteps.PerformLayout();
                    lvSteps.AutoFitColumns();
                    if (failedItem != null && failedItem.ListView != null && failedItem.ListView.IsHandleCreated)
                        failedItem.EnsureVisible();
                    lvSteps.Invalidate();
                }
                SetCopyErrorVisible(true);
                btnBack.Visible = true;
                btnNext.Enabled = false;
            }
            UpdateProgressPercentLabel();
        }

        internal string BuildErrorCopyText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("MuseUnleashed Setup Diagnostic Report (secret-free)");
            sb.AppendLine("Commit: " + BuildInfo.CommitSha);
            sb.AppendLine("Action: " + options.Action);
            sb.AppendLine("Mode: " + options.Mode);
            sb.AppendLine("InstallRoot: " + options.InstallRoot);
            sb.AppendLine("Error: " + (lastOutcome != null ? (lastOutcome.ErrorMessage ?? "") : ""));
            sb.AppendLine("InstallLog: " + (lastOutcome != null && !string.IsNullOrEmpty(lastOutcome.LogPath) ? lastOutcome.LogPath : engine.PrimaryLogPath));
            sb.AppendLine();
            sb.AppendLine("Steps:");
            if (lvSteps != null && !lvSteps.IsDisposed)
            {
                foreach (ListViewItem it in lvSteps.Items)
                {
                    StepRowMeta m = it.Tag as StepRowMeta;
                    if (m != null)
                        sb.AppendLine("  [" + m.RawStatus + "] " + m.Id + ": " + m.RawDetail);
                    else
                        sb.AppendLine("  " + it.Text + " " + it.SubItems[1].Text + ": " + it.SubItems[2].Text);
                }
            }
            sb.AppendLine();
            sb.AppendLine("Log tail (last 60 lines):");
            if (txtLog != null && !txtLog.IsDisposed && !string.IsNullOrEmpty(txtLog.Text))
            {
                string[] lines = txtLog.Text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
                int start = Math.Max(0, lines.Length - 60);
                for (int i = start; i < lines.Length; i++)
                {
                    if (i == lines.Length - 1 && lines[i].Length == 0) continue;
                    sb.AppendLine(lines[i]);
                }
            }
            return InstallEngine.MaskSecrets(sb.ToString());
        }

        void CopyErrorToClipboard()
        {
            try
            {
                Clipboard.SetText(BuildErrorCopyText());
                if (lblCopyFeedback != null) lblCopyFeedback.Text = UiStrings.T("ErrorCopied");
            }
            catch { }
        }

        internal void TestOpenProgressPageForSimulation(SetupAction action)
        {
            options.Action = action;
            options.Mode = string.IsNullOrEmpty(options.Mode) ? "full" : options.Mode;
            if (string.IsNullOrEmpty(options.InstallRoot)) options.InstallRoot = @"C:\MuseUnleashed";
            currentPage = 5;
            btnNext.Variant = MuseButtonVariant.Primary;
            btnNext.IconKind = MuseIconKind.ChevronRight;
            btnNext.IconOnRight = true;
            btnCancel.Visible = true;
            DisposeAndClearContent();
            UpdateChromeText();
            BuildProgressUi();
            engineRunning = true;
        }

        internal void TestSimulateStep(string id, string status, string detail)
        {
            ApplyStepUpdate(id, status, detail);
        }

        internal void TestSimulateOutcome(InstallOutcome outcome)
        {
            ApplyEngineOutcome(outcome);
        }

        internal int TestProgressValue { get { return progressBar != null ? progressBar.Value : -1; } }
        internal bool TestCopyErrorVisible { get { return copyErrorShown; } }
        internal string TestCopyErrorButtonText { get { return btnCopyError != null ? btnCopyError.Text : ""; } }
        internal string TestProgressPercentText { get { return lblProgPercent != null ? lblProgPercent.Text : ""; } }
        internal string TestBuildErrorCopyText() { return BuildErrorCopyText(); }

        void StartEngineWorker()
        {
            if (engineRunning) return;
            engineRunning = true;
            engine.StepChanged += OnStepChanged;
            engine.LogLine += OnLogLine;
            Thread t = new Thread((ThreadStart)delegate
            {
                InstallOutcome res;
                try
                {
                    res = engine.Execute(options);
                }
                catch (Exception ex)
                {
                    res = new InstallOutcome { Success = false, ErrorMessage = InstallEngine.MaskSecrets(ex.Message), LogPath = engine.PrimaryLogPath };
                }
                finally
                {
                    engine.StepChanged -= OnStepChanged;
                    engine.LogLine -= OnLogLine;
                }
                SafeBeginInvoke(delegate { ApplyEngineOutcome(res); });
            });
            t.IsBackground = true;
            t.Start();
        }

        void OnStepChanged(string id, string status, string detail)
        {
            SafeBeginInvoke(delegate { ApplyStepUpdate(id, status, detail); });
        }

        void OnLogLine(string line)
        {
            SafeBeginInvoke(delegate
            {
                if (txtLog != null && !txtLog.IsDisposed)
                    txtLog.AppendText(line + "\r\n");
            });
        }

        // ==================== PAGE 6: CONNECT YOUR MUSE / HANDOFF ====================
        void RenderHandoffPage()
        {
            lblHeader.Text = UiStrings.T("HandoffTitle");
            btnBack.Visible = (options.Action == SetupAction.ConnectMuse ||
                handoffFromFinish ||
                (options.Action == SetupAction.ResumeInterrupted &&
                 string.Equals(options.ResumeFromPhase, "handoff", StringComparison.OrdinalIgnoreCase)));
            btnNext.Visible = true;
            btnNext.Enabled = true;
            btnNext.Text = UiStrings.T("BtnNext");

            handoffState = "waiting";
            handoffLastCode = "";
            handoffLastPeer = "";
            handoffTriggerFallbackKey = "";
            handoffTriggerFallbackArg = "";

            TableLayoutPanel stack = (TableLayoutPanel)CreateScrollStack();
            List<Label> wrapLabels = new List<Label>();

            // Status pills row
            FlowLayoutPanel pillsRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.CanvasBg,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0, 0, 0, 10)
            };
            badgePcVerified = new MusePillBadge
            {
                IconKind = MuseIconKind.CheckCircle,
                Text = UiStrings.T("StatusPcPassPill"),
                FillColor = MusePalette.SuccessBg,
                BorderColor = MusePalette.SuccessBorder,
                TextColor = MusePalette.SuccessHover,
                Margin = new Padding(0, 0, 10, 0)
            };
            badgeCloudState = new MusePillBadge
            {
                IconKind = MuseIconKind.RunningDot,
                Text = UiStrings.T("StatusCloudWaitPill"),
                FillColor = MusePalette.WarnBg,
                BorderColor = MusePalette.WarnBorder,
                TextColor = MusePalette.Warn,
                Margin = Padding.Empty
            };
            pillsRow.Controls.Add(badgePcVerified);
            pillsRow.Controls.Add(badgeCloudState);
            AddStackItem(stack, pillsRow);

            // Main rounded pairing card (fully responsive!)
            RoundedCardPanel mainCard = new RoundedCardPanel
            {
                CornerRadius = 14f,
                Padding = DipPad(22, 18, 22, 18),
                Margin = Padding.Empty,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            TableLayoutPanel inner = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                ColumnCount = 1,
                RowCount = 0,
                Margin = Padding.Empty
            };
            inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            handoffStep1 = new MuseIconRow { IconKind = MuseIconKind.StepBadge, StepNumber = 1, IconSizeDip = 22, BodyText = UiStrings.T("HandoffStep1"), BodyColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface, Margin = new Padding(0, 0, 0, 4) };
            handoffStep2 = new MuseIconRow { IconKind = MuseIconKind.StepBadge, StepNumber = 2, IconSizeDip = 22, BodyText = UiStrings.T("HandoffStep2"), BodyColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface, Margin = new Padding(0, 0, 0, 4) };
            handoffStep3 = new MuseIconRow { IconKind = MuseIconKind.StepBadge, StepNumber = 3, IconSizeDip = 22, BodyText = UiStrings.T("HandoffStep3"), BodyColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface, Margin = new Padding(0, 0, 0, 12) };
            AddStackItem(inner, handoffStep1);
            AddStackItem(inner, handoffStep2);
            AddStackItem(inner, handoffStep3);

            RoundedInputBox triggerBox = new RoundedInputBox
            {
                Height = Dip(56),
                ReadOnlyFillColor = MusePalette.SurfaceMuted,
                Padding = DipPad(12, 8, 12, 8),
                Margin = new Padding(0, 0, 0, Dip(10))
            };
            triggerBox.BorderColor = MusePalette.SandboxCardBorder;
            txtTrigger = triggerBox.InnerTextBox;
            txtTrigger.Multiline = true;
            txtTrigger.WordWrap = true;
            txtTrigger.ReadOnly = true;
            txtTrigger.Font = MuseFonts.Mono;
            AddStackItem(inner, triggerBox);

            FlowLayoutPanel copyRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Padding = Padding.Empty,
                Margin = new Padding(0, 0, 0, Dip(14))
            };
            btnCopyTrigger = new MuseButton { Text = UiStrings.T("BtnCopyTrigger"), Variant = MuseButtonVariant.Primary, IconKind = MuseIconKind.Copy, AutoSize = true, Margin = DipPad(0, 0, 10, 4) };
            btnCopyTrigger.Click += delegate
            {
                try
                {
                    if (!string.IsNullOrEmpty(txtTrigger.Text))
                    {
                        Clipboard.SetText(txtTrigger.Text);
                        handoffCopyFeedbackKey = "HandoffCopied";
                        if (lblHandoffCopyFeedback != null)
                            lblHandoffCopyFeedback.Text = UiStrings.T(handoffCopyFeedbackKey);
                    }
                }
                catch { }
            };
            btnRefreshPairing = new MuseButton { Text = UiStrings.T("BtnRefreshPairing"), Variant = MuseButtonVariant.Secondary, IconKind = MuseIconKind.Link, AutoSize = true, Margin = DipPad(0, 0, 10, 4) };
            btnRefreshPairing.Click += delegate
            {
                RefreshHandoffSession();
            };
            btnFallbackFile = new MuseButton { Text = UiStrings.T("BtnFallbackFile"), Variant = MuseButtonVariant.Secondary, IconKind = MuseIconKind.FolderOpen, AutoSize = true, Margin = DipPad(0, 0, 12, 4) };
            btnFallbackFile.Click += delegate
            {
                string trayDir = Path.Combine(options.InstallRoot, @"MuseBridge\Tray");
                try { if (Directory.Exists(trayDir)) Process.Start(trayDir); } catch { }
            };
            lblHandoffCopyFeedback = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                ForeColor = MusePalette.SuccessHover,
                BackColor = MusePalette.Surface,
                Font = MuseFonts.BodyMedium,
                Padding = DipPad(4, 10, 0, 0),
                Text = ""
            };
            copyRow.Controls.Add(btnCopyTrigger);
            copyRow.Controls.Add(btnRefreshPairing);
            copyRow.Controls.Add(btnFallbackFile);
            copyRow.Controls.Add(lblHandoffCopyFeedback);
            AddStackItem(inner, copyRow);

            // Live pairing status card with prominent 6-char verification code area
            handoffStatusCard = new RoundedCardPanel
            {
                CornerRadius = 12f,
                FillColor = MusePalette.WarnBg,
                BorderColor = MusePalette.WarnBorder,
                AccentBarColor = MusePalette.WarnAccent,
                AccentBarWidth = 4.5f,
                DrawSoftShadow = false,
                Padding = DipPad(20, 14, 18, 14),
                Margin = new Padding(0, 0, 0, Dip(12)),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };

            TableLayoutPanel statusGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.WarnBg,
                ColumnCount = 2,
                RowCount = 3,
                Margin = Padding.Empty
            };
            statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(32)));
            statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            statusGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            statusGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            statusGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            handoffStatusIconBox = new Panel { Width = Dip(24), Height = Dip(24), BackColor = MusePalette.WarnBg, Margin = DipPad(0, 2, 8, 0) };
            handoffStatusIconBox.Paint += delegate(object s, PaintEventArgs pe)
            {
                MusePalette.DrawVectorIcon(pe.Graphics, handoffStatusIcon, new RectangleF(1f, 1f, handoffStatusIconBox.Width - 2f, handoffStatusIconBox.Height - 2f), 0);
            };

            lblHandoffCodeCaption = new Label
            {
                Text = UiStrings.T("HandoffCodeLabel"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.Primary,
                BackColor = MusePalette.WarnBg,
                AutoSize = true,
                UseMnemonic = false,
                Visible = false,
                Margin = new Padding(0, 0, 0, Dip(2))
            };
            lblHandoffCodeValue = new Label
            {
                Text = "",
                Font = MuseFonts.PairCode,
                ForeColor = MusePalette.Primary,
                BackColor = MusePalette.WarnBg,
                AutoSize = true,
                UseMnemonic = false,
                Visible = false,
                Margin = new Padding(0, 0, 0, Dip(4))
            };
            lblHandoffStatus = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                BackColor = MusePalette.WarnBg,
                ForeColor = MusePalette.InkPrimary,
                Font = MuseFonts.BodyMedium,
                Text = UiStrings.T("HandoffWaiting"),
                Margin = DipPad(0, 2, 0, 2)
            };
            wrapLabels.Add(lblHandoffStatus);

            statusGrid.Controls.Add(handoffStatusIconBox, 0, 0);
            statusGrid.SetRowSpan(handoffStatusIconBox, 3);
            statusGrid.Controls.Add(lblHandoffCodeCaption, 1, 0);
            statusGrid.Controls.Add(lblHandoffCodeValue, 1, 1);
            statusGrid.Controls.Add(lblHandoffStatus, 1, 2);
            handoffStatusCard.Controls.Add(statusGrid);
            AddStackItem(inner, handoffStatusCard);

            FlowLayoutPanel approveRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Padding = Padding.Empty,
                Margin = new Padding(0, 0, 0, 12)
            };
            btnApprove = new MuseButton { Text = UiStrings.T("BtnApprove"), Variant = MuseButtonVariant.Success, AutoSize = true, Enabled = false, Margin = new Padding(0, 0, 10, 4) };
            btnApprove.Click += delegate
            {
                if (handoffServer != null && handoffServer.Approve())
                {
                    handoffState = "approved";
                    btnApprove.Enabled = false;
                    if (btnCopyTrigger != null) btnCopyTrigger.Enabled = false;
                    ApplyHandoffStateUi();
                    TriggerContentReflow();
                }
            };
            btnReject = new MuseButton { Text = UiStrings.T("BtnReject"), Variant = MuseButtonVariant.Secondary, AutoSize = true, Enabled = false, Margin = new Padding(0, 0, 0, 4) };
            btnReject.Click += delegate
            {
                HandoffServer rejecting = handoffServer;
                handoffServer = null;
                if (closingHandoffServer != null && closingHandoffServer != rejecting)
                {
                    try { closingHandoffServer.Dispose(); } catch { }
                }
                closingHandoffServer = rejecting;
                if (rejecting != null) rejecting.Reject();
                handoffState = "rejected";
                btnApprove.Enabled = false;
                btnReject.Enabled = false;
                if (btnCopyTrigger != null) btnCopyTrigger.Enabled = false;
                ApplyHandoffStateUi();
                TriggerContentReflow();
            };
            approveRow.Controls.Add(btnApprove);
            approveRow.Controls.Add(btnReject);
            AddStackItem(inner, approveRow);

            lblHandoffFbNote = new Label
            {
                Text = UiStrings.T("HandoffFallbackNote"),
                AutoSize = true,
                UseMnemonic = false,
                BackColor = MusePalette.Surface,
                ForeColor = MusePalette.InkMuted,
                Font = MuseFonts.Small,
                Margin = Padding.Empty
            };
            wrapLabels.Add(lblHandoffFbNote);
            AddStackItem(inner, lblHandoffFbNote);

            mainCard.Controls.Add(inner);
            AddStackItem(stack, mainCard);
            contentPanel.Controls.Add(stack);

            contentResizeAction = delegate
            {
                int innerW = GetContentInnerWidth();
                ApplyScrollStackWidth(stack, innerW);
                int cardBodyW = Math.Max(240, innerW - Dip(50));
                handoffStep1.Height = handoffStep1.MeasureHeightForWidth(cardBodyW);
                handoffStep2.Height = handoffStep2.MeasureHeightForWidth(cardBodyW);
                handoffStep3.Height = handoffStep3.MeasureHeightForWidth(cardBodyW);
                foreach (Label wl in wrapLabels)
                    wl.MaximumSize = new Size(Math.Max(220, cardBodyW - Dip(58)), 0);
            };

            StartHandoffServer();
        }

        void ApplyHandoffStateUi()
        {
            if (handoffStatusCard == null || handoffStatusCard.IsDisposed) return;
            Color bg;
            Color border;
            Color accent;
            bool showCode = false;

            if (handoffState == "incoming")
            {
                bg = MusePalette.PrimaryLight;
                border = MusePalette.Primary;
                accent = MusePalette.Primary;
                handoffStatusIcon = MuseIconKind.Shield;
                showCode = true;
                lblHandoffCodeValue.Text = handoffLastCode;
                lblHandoffStatus.Text = UiStrings.F("HandoffIncomingMeta", Environment.MachineName, FriendlyModeName(options.Mode), handoffLastPeer);
                lblHandoffStatus.Font = MuseFonts.Body;
                if (badgeCloudState != null)
                {
                    badgeCloudState.IconKind = MuseIconKind.InfoCircle;
                    badgeCloudState.FillColor = MusePalette.PrimaryLight;
                    badgeCloudState.BorderColor = MusePalette.BorderStrong;
                    badgeCloudState.TextColor = MusePalette.Primary;
                    badgeCloudState.Text = UiStrings.T("StatusCloudIncomingPill");
                }
            }
            else if (handoffState == "approved")
            {
                bg = MusePalette.PrimaryLight;
                border = MusePalette.Primary;
                accent = MusePalette.Primary;
                handoffStatusIcon = MuseIconKind.RunningDot;
                showCode = true;
                lblHandoffCodeValue.Text = handoffLastCode;
                lblHandoffStatus.Text = UiStrings.T("HandoffApproved");
                lblHandoffStatus.Font = MuseFonts.BodyMedium;
                if (badgeCloudState != null)
                {
                    badgeCloudState.IconKind = MuseIconKind.RunningDot;
                    badgeCloudState.FillColor = MusePalette.PrimaryLight;
                    badgeCloudState.BorderColor = MusePalette.BorderStrong;
                    badgeCloudState.TextColor = MusePalette.Primary;
                    badgeCloudState.Text = UiStrings.T("StatusCloudApprovedPill");
                }
            }
            else if (handoffState == "done")
            {
                bg = MusePalette.SuccessBg;
                border = MusePalette.SuccessBorder;
                accent = MusePalette.Success;
                handoffStatusIcon = MuseIconKind.CheckCircle;
                lblHandoffStatus.Text = UiStrings.T("HandoffDone");
                lblHandoffStatus.Font = MuseFonts.BodyMedium;
                if (badgeCloudState != null)
                {
                    badgeCloudState.IconKind = MuseIconKind.CheckCircle;
                    badgeCloudState.FillColor = MusePalette.SuccessBg;
                    badgeCloudState.BorderColor = MusePalette.SuccessBorder;
                    badgeCloudState.TextColor = MusePalette.SuccessHover;
                    badgeCloudState.Text = UiStrings.T("StatusCloudDonePill");
                }
            }
            else if (handoffState == "rejected")
            {
                bg = MusePalette.DangerBg;
                border = MusePalette.DangerBorder;
                accent = MusePalette.Danger;
                handoffStatusIcon = MuseIconKind.ErrorCircle;
                lblHandoffStatus.Text = UiStrings.T("HandoffRejected");
                lblHandoffStatus.Font = MuseFonts.BodyMedium;
                if (badgeCloudState != null)
                {
                    badgeCloudState.IconKind = MuseIconKind.ErrorCircle;
                    badgeCloudState.FillColor = MusePalette.DangerBg;
                    badgeCloudState.BorderColor = MusePalette.DangerBorder;
                    badgeCloudState.TextColor = MusePalette.DangerHover;
                    badgeCloudState.Text = UiStrings.T("StatusCloudRejectedPill");
                }
            }
            else if (handoffState == "unavailable")
            {
                bg = MusePalette.WarnBg;
                border = MusePalette.WarnBorder;
                accent = MusePalette.WarnAccent;
                handoffStatusIcon = MuseIconKind.WarnCircle;
                lblHandoffStatus.Text = UiStrings.T("HandoffUnavailable");
                lblHandoffStatus.Font = MuseFonts.BodyMedium;
                if (badgeCloudState != null)
                {
                    badgeCloudState.IconKind = MuseIconKind.WarnCircle;
                    badgeCloudState.FillColor = MusePalette.WarnBg;
                    badgeCloudState.BorderColor = MusePalette.WarnBorder;
                    badgeCloudState.TextColor = MusePalette.Warn;
                    badgeCloudState.Text = UiStrings.T("StatusCloudUnavailablePill");
                }
            }
            else
            {
                bg = MusePalette.WarnBg;
                border = MusePalette.WarnBorder;
                accent = MusePalette.WarnAccent;
                handoffStatusIcon = MuseIconKind.WarnCircle;
                lblHandoffStatus.Text = UiStrings.T("HandoffWaiting");
                lblHandoffStatus.Font = MuseFonts.BodyMedium;
                if (badgeCloudState != null)
                {
                    badgeCloudState.IconKind = MuseIconKind.RunningDot;
                    badgeCloudState.FillColor = MusePalette.WarnBg;
                    badgeCloudState.BorderColor = MusePalette.WarnBorder;
                    badgeCloudState.TextColor = MusePalette.Warn;
                    badgeCloudState.Text = UiStrings.T("StatusCloudWaitPill");
                }
            }

            handoffStatusCard.FillColor = bg;
            handoffStatusCard.BorderColor = border;
            handoffStatusCard.AccentBarColor = accent;
            if (handoffStatusCard.Controls.Count > 0) handoffStatusCard.Controls[0].BackColor = bg;
            if (handoffStatusIconBox != null) { handoffStatusIconBox.BackColor = bg; handoffStatusIconBox.Invalidate(); }
            if (lblHandoffCodeCaption != null) { lblHandoffCodeCaption.BackColor = bg; lblHandoffCodeCaption.Visible = showCode; }
            if (lblHandoffCodeValue != null) { lblHandoffCodeValue.BackColor = bg; lblHandoffCodeValue.Visible = showCode; }
            if (lblHandoffStatus != null) lblHandoffStatus.BackColor = bg;
        }

        void RefreshHandoffSession()
        {
            handoffLastCode = "";
            handoffLastPeer = "";
            if (btnApprove != null) btnApprove.Enabled = false;
            if (btnReject != null) btnReject.Enabled = false;
            StartHandoffServer();
            if (handoffServer != null)
            {
                handoffCopyFeedbackKey = "HandoffRefreshed";
                if (lblHandoffCopyFeedback != null)
                    lblHandoffCopyFeedback.Text = UiStrings.T(handoffCopyFeedbackKey);
            }
            TriggerContentReflow();
        }

        void StartHandoffServer()
        {
            StopHandoffServer();
            if (lastOutcome != null && lastOutcome.PasswordPreservedWithoutPlaintext && string.IsNullOrEmpty(lastOutcome.GeneratedOrCurrentPassword))
            {
                handoffTriggerFallbackKey = "HandoffMissingPasswordFile";
                handoffTriggerFallbackArg = "";
                handoffState = "unavailable";
                if (txtTrigger != null) txtTrigger.Text = UiStrings.T(handoffTriggerFallbackKey);
                if (btnCopyTrigger != null) btnCopyTrigger.Enabled = false;
                if (btnRefreshPairing != null) btnRefreshPairing.Enabled = false;
                ApplyHandoffStateUi();
                return;
            }
            if (lastOutcome == null || string.IsNullOrEmpty(lastOutcome.TailscaleIp) || string.IsNullOrEmpty(lastOutcome.GeneratedOrCurrentPassword))
            {
                handoffTriggerFallbackKey = "HandoffNoIpFallback";
                handoffTriggerFallbackArg = "";
                handoffState = "unavailable";
                if (txtTrigger != null) txtTrigger.Text = UiStrings.T(handoffTriggerFallbackKey);
                if (btnCopyTrigger != null) btnCopyTrigger.Enabled = false;
                if (btnRefreshPairing != null) btnRefreshPairing.Enabled = false;
                ApplyHandoffStateUi();
                return;
            }
            if (btnCopyTrigger != null) btnCopyTrigger.Enabled = false;
            if (btnRefreshPairing != null) btnRefreshPairing.Enabled = true;
            try
            {
                HandoffServer createdServer = new HandoffServer(
                    lastOutcome.TailscaleIp, 8887, options.Port, options.Mode,
                    Environment.MachineName, BuildInfo.CommitSha,
                    lastOutcome.GeneratedOrCurrentPassword, 600);
                handoffServer = createdServer;
                createdServer.IncomingRequest += delegate(string code, string peer)
                {
                    SafeBeginInvoke(delegate
                    {
                        if (handoffServer != createdServer) return;
                        handoffState = "incoming";
                        handoffLastCode = code;
                        handoffLastPeer = peer;
                        if (btnCopyTrigger != null) btnCopyTrigger.Enabled = false;
                        ApplyHandoffStateUi();
                        if (btnApprove != null) btnApprove.Enabled = true;
                        if (btnReject != null) btnReject.Enabled = true;
                        TriggerContentReflow();
                    });
                };
                createdServer.CompletedOnce += delegate
                {
                    SafeBeginInvoke(delegate
                    {
                        if (handoffServer != createdServer) return;
                        handoffServer = null;
                        handoffState = "done";
                        handoffReleased = true;
                        SetupCheckpointStore.Clear(
                            options.InteractiveUserProfile,
                            options.ElevatedAccountMismatch,
                            options.InstallRoot,
                            options.PreviousInstallRootToClean);
                        preflight.InterruptedCheckpointFound = false;
                        if (btnApprove != null) btnApprove.Enabled = false;
                        if (btnReject != null) btnReject.Enabled = false;
                        if (btnCopyTrigger != null) btnCopyTrigger.Enabled = false;
                        ApplyHandoffStateUi();
                        TriggerContentReflow();
                    });
                };
                createdServer.Start();
                handoffTriggerFallbackKey = "";
                handoffState = "waiting";
                if (txtTrigger != null) txtTrigger.Text = createdServer.TriggerSentence;
                if (btnCopyTrigger != null) btnCopyTrigger.Enabled = true;
                ApplyHandoffStateUi();
            }
            catch (Exception ex)
            {
                StopHandoffServer();
                handoffTriggerFallbackKey = "HandoffStartErrFallback";
                handoffTriggerFallbackArg = ex.Message;
                handoffState = "unavailable";
                if (txtTrigger != null) txtTrigger.Text = UiStrings.F(handoffTriggerFallbackKey, ex.Message);
                if (btnCopyTrigger != null) btnCopyTrigger.Enabled = false;
                ApplyHandoffStateUi();
            }
        }

        // ==================== PAGE 7: FINISH / ALL SET ====================
        void RenderFinishPage()
        {
            StopHandoffServer();
            lblHeader.Text = UiStrings.T("FinishTitle");
            btnBack.Visible = false;
            btnCancel.Visible = false;
            btnNext.Visible = true;
            btnNext.Enabled = true;
            btnNext.Variant = MuseButtonVariant.Primary;
            btnNext.Text = UiStrings.T("BtnClose");

            SetupAction eff = EffectiveAction();
            bool pcOk = lastOutcome != null && lastOutcome.Success;
            bool isPreservedAction = (eff == SetupAction.Update || eff == SetupAction.Repair || eff == SetupAction.SwitchMode);
            string headingKey;
            if (!pcOk) headingKey = "FinishHeadingFail";
            else if (eff == SetupAction.Uninstall) headingKey = "FinishHeadingUninst";
            else if (eff == SetupAction.ManageGooglePack) headingKey = "FinishHeadingGoogle";
            else if (handoffReleased && (eff == SetupAction.ConnectMuse || isPreservedAction)) headingKey = "FinishHeadingPaired";
            else if (eff == SetupAction.Update) headingKey = "FinishHeadingUpdated";
            else if (eff == SetupAction.Repair) headingKey = "FinishHeadingRepaired";
            else if (eff == SetupAction.SwitchMode) headingKey = "FinishHeadingSwitched";
            else if (eff == SetupAction.FreshOverwrite) headingKey = "FinishHeadingOverwrite";
            else headingKey = "FinishHeadingSuccess";

            string cloudPillText;
            Color cloudBg, cloudBorder, cloudInk;
            MuseIconKind cloudIcon;
            if (eff == SetupAction.Uninstall || eff == SetupAction.ManageGooglePack)
            {
                cloudPillText = UiStrings.F("FinishCloudPillFmt", UiStrings.T("FinishCloudNa"));
                cloudBg = MusePalette.SurfaceMuted;
                cloudBorder = MusePalette.Border;
                cloudInk = MusePalette.InkSecondary;
                cloudIcon = MuseIconKind.InfoCircle;
            }
            else if (handoffReleased)
            {
                cloudPillText = UiStrings.F("FinishCloudPillFmt", UiStrings.T("FinishCloudConnected"));
                cloudBg = MusePalette.SuccessBg;
                cloudBorder = MusePalette.SuccessBorder;
                cloudInk = MusePalette.SuccessHover;
                cloudIcon = MuseIconKind.CheckCircle;
            }
            else if (isPreservedAction)
            {
                cloudPillText = UiStrings.F("FinishCloudPillFmt", UiStrings.T("FinishCloudPreserved"));
                cloudBg = MusePalette.PrimaryLight;
                cloudBorder = MusePalette.BorderStrong;
                cloudInk = MusePalette.PrimaryHover;
                cloudIcon = MuseIconKind.CheckCircle;
            }
            else
            {
                cloudPillText = UiStrings.F("FinishCloudPillFmt", UiStrings.T("FinishCloudPending"));
                cloudBg = MusePalette.WarnBg;
                cloudBorder = MusePalette.WarnBorder;
                cloudInk = MusePalette.Warn;
                cloudIcon = MuseIconKind.WarnCircle;
            }

            TableLayoutPanel stack = (TableLayoutPanel)CreateScrollStack();
            List<MuseIconRow> iconRows = new List<MuseIconRow>();
            List<Label> logWrapLabels = new List<Label>();

            // 1. Hero Status Summary Card
            RoundedCardPanel heroCard = new RoundedCardPanel
            {
                CornerRadius = 14f,
                AccentBarColor = pcOk ? MusePalette.Success : MusePalette.Danger,
                AccentBarWidth = 4.5f,
                Padding = DipPad(22, 18, 22, 18),
                Margin = new Padding(0, 0, 0, Dip(12)),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };

            TableLayoutPanel heroGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                ColumnCount = 2,
                RowCount = 2,
                Margin = Padding.Empty
            };
            heroGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dip(52)));
            heroGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heroGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            heroGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Panel heroIcon = new Panel { Width = Dip(38), Height = Dip(38), BackColor = MusePalette.Surface, Margin = DipPad(0, 2, 14, 0) };
            heroIcon.Paint += delegate(object s, PaintEventArgs pe)
            {
                MusePalette.DrawVectorIcon(
                    pe.Graphics,
                    pcOk ? MuseIconKind.CheckCircle : MuseIconKind.ErrorCircle,
                    new RectangleF(1f, 1f, heroIcon.Width - 2f, heroIcon.Height - 2f),
                    0);
            };

            Label lblFinishHeading = new Label
            {
                Text = UiStrings.T(headingKey),
                Font = MuseFonts.PageTitle,
                ForeColor = MusePalette.InkPrimary,
                BackColor = MusePalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = DipPad(0, 2, 0, 8)
            };

            FlowLayoutPanel statusPills = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            MusePillBadge pcBadge = new MusePillBadge
            {
                IconKind = pcOk ? MuseIconKind.CheckCircle : MuseIconKind.ErrorCircle,
                Text = UiStrings.F("FinishPcPillFmt", UiStrings.T(pcOk ? "FinishPcReady" : "FinishPcFailed")),
                FillColor = pcOk ? MusePalette.SuccessBg : MusePalette.DangerBg,
                BorderColor = pcOk ? MusePalette.SuccessBorder : MusePalette.DangerBorder,
                TextColor = pcOk ? MusePalette.SuccessHover : MusePalette.DangerHover,
                Margin = DipPad(0, 0, 10, 4)
            };
            MusePillBadge cloudBadge = new MusePillBadge
            {
                IconKind = cloudIcon,
                Text = cloudPillText,
                FillColor = cloudBg,
                BorderColor = cloudBorder,
                TextColor = cloudInk,
                Margin = DipPad(0, 0, 0, 4)
            };
            statusPills.Controls.Add(pcBadge);
            statusPills.Controls.Add(cloudBadge);

            heroGrid.Controls.Add(heroIcon, 0, 0);
            heroGrid.SetRowSpan(heroIcon, 2);
            heroGrid.Controls.Add(lblFinishHeading, 1, 0);
            heroGrid.Controls.Add(statusPills, 1, 1);
            heroCard.Controls.Add(heroGrid);
            AddStackItem(stack, heroCard);

            // Optional password note card (localized for zh-TW / en when standard installer note)
            if (lastOutcome != null && !string.IsNullOrEmpty(lastOutcome.PasswordStatusNote))
            {
                string displayPwNote = lastOutcome.PasswordStatusNote;
                if (lastOutcome.PasswordPreservedWithoutPlaintext)
                    displayPwNote = UiStrings.T("FinishPasswordNoteNoPlaintext");
                else if (!lastOutcome.PasswordIsLocked)
                    displayPwNote = UiStrings.T("FinishPasswordNoteLegacyShort");

                RoundedCardPanel pwNoteCard = new RoundedCardPanel
                {
                    CornerRadius = 12f,
                    FillColor = MusePalette.WarnBg,
                    BorderColor = MusePalette.WarnBorder,
                    AccentBarColor = MusePalette.WarnAccent,
                    AccentBarWidth = 4f,
                    DrawSoftShadow = false,
                    Padding = DipPad(20, 11, 16, 11),
                    Margin = new Padding(0, 0, 0, Dip(12)),
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink
                };
                MuseIconRow pwRow = new MuseIconRow
                {
                    IconKind = MuseIconKind.WarnCircle,
                    IconSizeDip = 20,
                    TitleText = UiStrings.T("FinishPasswordNoteLabel"),
                    BodyText = displayPwNote,
                    TitleColor = MusePalette.Warn,
                    BodyColor = MusePalette.InkPrimary,
                    BackColor = MusePalette.WarnBg,
                    Dock = DockStyle.Top
                };
                iconRows.Add(pwRow);
                pwNoteCard.Controls.Add(pwRow);
                AddStackItem(stack, pwNoteCard);
            }

            // 2. What Happens Next Card
            RoundedCardPanel nextCard = new RoundedCardPanel
            {
                CornerRadius = 14f,
                Padding = DipPad(22, 16, 22, 16),
                Margin = new Padding(0, 0, 0, Dip(12)),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            TableLayoutPanel nextList = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.Surface,
                ColumnCount = 1,
                RowCount = 0,
                Margin = Padding.Empty
            };
            nextList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Label lblNextTitle = new Label
            {
                Text = UiStrings.T("FinishNextTitle"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.Primary,
                BackColor = MusePalette.Surface,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, Dip(8))
            };
            AddStackItem(nextList, lblNextTitle);

            if (eff == SetupAction.Uninstall)
            {
                MuseIconRow r = new MuseIconRow { IconKind = MuseIconKind.CheckCircle, IconSizeDip = 20, BodyText = UiStrings.T("FinishNextUninst"), BodyColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface };
                iconRows.Add(r);
                AddStackItem(nextList, r);
            }
            else if (eff == SetupAction.ManageGooglePack)
            {
                MuseIconRow r = new MuseIconRow { IconKind = MuseIconKind.InfoCircle, IconSizeDip = 20, BodyText = UiStrings.T("FinishNextGoogle"), BodyColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface };
                iconRows.Add(r);
                AddStackItem(nextList, r);
            }
            else if (pcOk && isPreservedAction && !handoffReleased)
            {
                string step1Key = eff == SetupAction.Update
                    ? "FinishNextUpdate1"
                    : (eff == SetupAction.Repair ? "FinishNextRepair1" : "FinishNextSwitch1");
                MuseIconRow r1 = new MuseIconRow { IconKind = MuseIconKind.CheckCircle, IconSizeDip = 20, BodyText = UiStrings.T(step1Key), BodyColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface, Margin = new Padding(0, 0, 0, 6) };
                MuseIconRow r2 = new MuseIconRow { IconKind = MuseIconKind.InfoCircle, IconSizeDip = 20, BodyText = UiStrings.T("FinishNextPreserved2"), BodyColor = MusePalette.InkSecondary, BackColor = MusePalette.Surface, Margin = new Padding(0, 0, 0, 10) };
                iconRows.Add(r1);
                iconRows.Add(r2);
                AddStackItem(nextList, r1);
                AddStackItem(nextList, r2);

                FlowLayoutPanel repairBtnRow = new FlowLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    BackColor = MusePalette.Surface,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false,
                    Padding = DipPad(30, 0, 0, 0),
                    Margin = Padding.Empty
                };
                btnFinishRepair = new MuseButton
                {
                    Text = UiStrings.T("BtnRepairWithMuse"),
                    Variant = MuseButtonVariant.Secondary,
                    IconKind = MuseIconKind.Link,
                    AutoSize = true,
                    Margin = Padding.Empty
                };
                btnFinishRepair.Click += delegate { StartRepairFromFinish(); };
                repairBtnRow.Controls.Add(btnFinishRepair);
                AddStackItem(nextList, repairBtnRow);
            }
            else
            {
                MuseIconRow r1 = new MuseIconRow { IconKind = MuseIconKind.StepBadge, StepNumber = 1, IconSizeDip = 22, BodyText = UiStrings.T("FinishNextStep1"), BodyColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface, Margin = new Padding(0, 0, 0, 6) };
                MuseIconRow r2 = new MuseIconRow { IconKind = MuseIconKind.StepBadge, StepNumber = 2, IconSizeDip = 22, BodyText = UiStrings.T("FinishNextStep2"), BodyColor = MusePalette.InkPrimary, BackColor = MusePalette.Surface };
                iconRows.Add(r1);
                iconRows.Add(r2);
                AddStackItem(nextList, r1);
                AddStackItem(nextList, r2);
            }
            nextCard.Controls.Add(nextList);
            AddStackItem(stack, nextCard);

            // 3. Support Diagnostic Logs Card
            string logPath = (lastOutcome != null && !string.IsNullOrEmpty(lastOutcome.LogPath)) ? lastOutcome.LogPath : engine.PrimaryLogPath;
            string reportPath = (lastOutcome != null && !string.IsNullOrEmpty(lastOutcome.ReportPath)) ? lastOutcome.ReportPath : "";

            RoundedCardPanel logsCard = new RoundedCardPanel
            {
                CornerRadius = 12f,
                FillColor = MusePalette.SurfaceMuted,
                BorderColor = MusePalette.Border,
                DrawSoftShadow = false,
                Padding = DipPad(20, 14, 20, 14),
                Margin = Padding.Empty,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            TableLayoutPanel logsGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = MusePalette.SurfaceMuted,
                ColumnCount = 2,
                RowCount = 3,
                Margin = Padding.Empty
            };
            logsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            logsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblLogsTitle = new Label
            {
                Text = UiStrings.T("FinishLogsTitle"),
                Font = MuseFonts.SmallBold,
                ForeColor = MusePalette.InkSecondary,
                BackColor = MusePalette.SurfaceMuted,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, Dip(6))
            };
            Label lblLogPath = new Label
            {
                Text = UiStrings.T("FinishLogLabel") + " " + logPath,
                Font = MuseFonts.MonoLog,
                ForeColor = MusePalette.InkMuted,
                BackColor = MusePalette.SurfaceMuted,
                AutoSize = true,
                UseMnemonic = false,
                Margin = DipPad(0, 0, 12, 3)
            };
            logWrapLabels.Add(lblLogPath);

            Label lblReportPath = new Label
            {
                Text = string.IsNullOrEmpty(reportPath) ? "" : (UiStrings.T("FinishReportLabel") + " " + reportPath),
                Font = MuseFonts.MonoLog,
                ForeColor = MusePalette.InkMuted,
                BackColor = MusePalette.SurfaceMuted,
                AutoSize = true,
                UseMnemonic = false,
                Visible = !string.IsNullOrEmpty(reportPath),
                Margin = DipPad(0, 0, 12, 0)
            };
            logWrapLabels.Add(lblReportPath);

            MuseButton btnOpenLogs = new MuseButton
            {
                Text = UiStrings.T("BtnOpenLogFolder"),
                Variant = MuseButtonVariant.Secondary,
                IconKind = MuseIconKind.FolderOpen,
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = DipPad(8, 2, 0, 2)
            };
            btnOpenLogs.Click += delegate
            {
                try
                {
                    string targetDir = !string.IsNullOrEmpty(reportPath) ? Path.GetDirectoryName(reportPath) : Path.GetDirectoryName(logPath);
                    if (!string.IsNullOrEmpty(targetDir) && Directory.Exists(targetDir))
                        Process.Start(targetDir);
                    else
                    {
                        string fallbackDir = Path.GetDirectoryName(logPath);
                        if (!string.IsNullOrEmpty(fallbackDir) && Directory.Exists(fallbackDir))
                            Process.Start(fallbackDir);
                    }
                }
                catch { }
            };

            logsGrid.Controls.Add(lblLogsTitle, 0, 0);
            logsGrid.Controls.Add(btnOpenLogs, 1, 0);
            logsGrid.SetRowSpan(btnOpenLogs, 3);
            logsGrid.Controls.Add(lblLogPath, 0, 1);
            logsGrid.Controls.Add(lblReportPath, 0, 2);
            logsCard.Controls.Add(logsGrid);
            AddStackItem(stack, logsCard);

            contentPanel.Controls.Add(stack);

            contentResizeAction = delegate
            {
                int innerW = GetContentInnerWidth();
                ApplyScrollStackWidth(stack, innerW);
                int bodyW = Math.Max(260, innerW - Dip(48));
                int heroTextW = Math.Max(200, bodyW - Dip(58));
                lblFinishHeading.MaximumSize = new Size(heroTextW, 0);
                int pillsNeedW = pcBadge.GetPreferredSize(Size.Empty).Width + cloudBadge.GetPreferredSize(Size.Empty).Width + Dip(14);
                bool shouldWrap = pillsNeedW > heroTextW;
                if (statusPills.WrapContents != shouldWrap)
                    statusPills.WrapContents = shouldWrap;
                statusPills.MaximumSize = new Size(heroTextW, 0);
                foreach (MuseIconRow row in iconRows)
                    row.Height = row.MeasureHeightForWidth(bodyW);
                int btnW = btnOpenLogs.GetPreferredSize(Size.Empty).Width + Dip(28);
                int logTextW = Math.Max(180, bodyW - btnW);
                foreach (Label wl in logWrapLabels)
                    wl.MaximumSize = new Size(logTextW, 0);
            };
        }

        void StartRepairFromFinish()
        {
            handoffFromFinish = true;
            handoffReleased = false;
            if (lastOutcome == null || string.IsNullOrEmpty(lastOutcome.TailscaleIp) ||
                (string.IsNullOrEmpty(lastOutcome.GeneratedOrCurrentPassword) && !lastOutcome.PasswordPreservedWithoutPlaintext))
            {
                InstallOutcome prep = engine.PrepareExistingPairingOutcome(options);
                if (lastOutcome == null)
                {
                    lastOutcome = prep;
                }
                else
                {
                    if (string.IsNullOrEmpty(lastOutcome.TailscaleIp)) lastOutcome.TailscaleIp = prep.TailscaleIp;
                    if (string.IsNullOrEmpty(lastOutcome.GeneratedOrCurrentPassword))
                    {
                        lastOutcome.GeneratedOrCurrentPassword = prep.GeneratedOrCurrentPassword;
                        lastOutcome.PasswordPreservedWithoutPlaintext = prep.PasswordPreservedWithoutPlaintext;
                    }
                }
            }
            RenderPage(6);
        }

        // ==================== NAVIGATION & CONFIRMATIONS ====================
        void OnBackClicked(object sender, EventArgs e)
        {
            if (currentPage == 1) RenderPage(0);
            else if (currentPage == 2 || currentPage == 3 || currentPage == 4)
            {
                if (preflight.ExistingInstallFound || preflight.InterruptedCheckpointFound)
                {
                    ResetOptionsFromPreflight();
                    modePageSelectedMode = "";
                }
                RenderPage((preflight.ExistingInstallFound || preflight.InterruptedCheckpointFound) ? 1 : 0);
            }
            else if (currentPage == 5)
            {
                if (preflight.ExistingInstallFound || preflight.InterruptedCheckpointFound)
                {
                    ResetOptionsFromPreflight();
                    modePageSelectedMode = "";
                }
                RenderPage((preflight.ExistingInstallFound || preflight.InterruptedCheckpointFound) ? 1 : 2);
            }
            else if (currentPage == 6)
            {
                StopHandoffServer();
                if (handoffFromFinish)
                {
                    handoffFromFinish = false;
                    RenderPage(7);
                }
                else if (options.Action == SetupAction.ConnectMuse ||
                         (options.Action == SetupAction.ResumeInterrupted &&
                          string.Equals(options.ResumeFromPhase, "handoff", StringComparison.OrdinalIgnoreCase)))
                {
                    RenderPage(1);
                }
            }
        }

        bool ConfirmBusyKernelsIfAny()
        {
            if (!preflight.ExistingInstallFound) return true;
            int busy = InstallEngine.QueryBusyKernels(options.InstallRoot);
            if (busy <= 0) return true;
            DialogResult ans = MessageBox.Show(
                UiStrings.F("ConfirmBusyKernels", busy), UiStrings.T("WindowTitle"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            return ans == DialogResult.Yes;
        }

        bool ConfirmLegacySeedIfNeeded()
        {
            if (!preflight.LegacySeedConflict) return true;
            DialogResult ans = MessageBox.Show(
                UiStrings.F("ConfirmLegacySeed", preflight.LegacySeedDetails), UiStrings.T("WindowTitle"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            return ans == DialogResult.Yes;
        }

        void OnNextClicked(object sender, EventArgs e)
        {
            if (currentPage == 0)
            {
                if (!preflight.CanProceed) return;
                if (preflight.InterruptedCheckpointFound || preflight.ExistingInstallFound)
                    RenderPage(1);
                else
                {
                    options.Action = SetupAction.FreshInstall;
                    if (string.IsNullOrEmpty(options.InstallRoot)) options.InstallRoot = @"C:\MuseUnleashed";
                    modePageSelectedMode = "";
                    RenderPage(2);
                }
                return;
            }
            if (currentPage == 1)
            {
                CaptureCurrentPageInputs();
                if (rbResume != null && rbResume.Checked)
                {
                    ApplyInterruptedCheckpointToOptions();
                    options.Action = SetupAction.ResumeInterrupted;
                    handoffFromFinish = false;
                    handoffReleased = false;
                    if (string.Equals(options.ResumeFromPhase, "handoff", StringComparison.OrdinalIgnoreCase))
                    {
                        if (InstallEngine.IsHandoffResumableOnDisk(options.InstallRoot))
                        {
                            if (TestSkipLiveBridgeWake)
                            {
                                lastOutcome = new InstallOutcome { Success = true, PasswordPreservedWithoutPlaintext = true, LogPath = engine.PrimaryLogPath };
                            }
                            else
                            {
                                InstallOptions wakeOpt = options;
                                Thread wakeThread = new Thread((ThreadStart)delegate
                                {
                                    engine.EnsureBridgeStartedForHandoff(wakeOpt);
                                });
                                wakeThread.IsBackground = true;
                                wakeThread.Start();
                                lastOutcome = engine.PrepareExistingPairingOutcome(options);
                            }
                            RenderPage(6);
                        }
                        else
                        {
                            options.ResumeFromPhase = "installing";
                            options.ResumeCompletedSteps.RemoveAll(delegate(string s)
                            {
                                return string.Equals(s, "tray_and_acl", StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(s, "verify_bridge", StringComparison.OrdinalIgnoreCase);
                            });
                            if (!ConfirmLegacySeedIfNeeded()) return;
                            RenderPage(5);
                        }
                    }
                    else
                    {
                        if (options.ResumeOriginalAction != SetupAction.Uninstall && !ConfirmLegacySeedIfNeeded())
                            return;
                        RenderPage(5);
                    }
                    return;
                }
                if (rbFreshOverwrite != null && rbFreshOverwrite.Checked)
                {
                    string prevRoot = !string.IsNullOrWhiteSpace(preflight.ExistingInstallRoot)
                        ? preflight.ExistingInstallRoot
                        : (preflight.InterruptedCheckpoint != null ? preflight.InterruptedCheckpoint.InstallRoot : "");
                    ResetOptionsFromPreflight();
                    options.Action = SetupAction.FreshOverwrite;
                    options.PreviousInstallRootToClean = prevRoot;
                    options.PreserveUserStoppedFlag = false;
                    handoffFromFinish = false;
                    handoffReleased = false;
                    modePageSelectedMode = "";
                    if (string.IsNullOrEmpty(options.InstallRoot)) options.InstallRoot = @"C:\MuseUnleashed";
                    RenderPage(2);
                    return;
                }
                ResetOptionsFromPreflight();
                if (rbUpdate != null && rbUpdate.Checked)
                {
                    bool repairOnly = (existingHealth != null &&
                        string.Equals(existingHealth.Status, "issues", StringComparison.OrdinalIgnoreCase) &&
                        existingHealth.VersionMatches);
                    options.Action = repairOnly ? SetupAction.Repair : SetupAction.Update;
                    handoffFromFinish = false;
                    handoffReleased = false;
                    if (!ConfirmLegacySeedIfNeeded() || !ConfirmBusyKernelsIfAny()) return;
                    RenderPage(5);
                }
                else if (rbConnectMuse != null && rbConnectMuse.Checked)
                {
                    options.Action = SetupAction.ConnectMuse;
                    handoffFromFinish = false;
                    handoffReleased = false;
                    lastOutcome = engine.PrepareExistingPairingOutcome(options);
                    RenderPage(6);
                }
                else if (rbSwitchMode != null && rbSwitchMode.Checked)
                {
                    options.Action = SetupAction.SwitchMode;
                    handoffFromFinish = false;
                    handoffReleased = false;
                    modePageSelectedMode = "";
                    RenderPage(2);
                }
                else if (rbRotatePw != null && rbRotatePw.Checked)
                {
                    options.Action = SetupAction.RotatePassword;
                    handoffFromFinish = false;
                    handoffReleased = false;
                    DialogResult ans = MessageBox.Show(
                        UiStrings.T("ConfirmRotatePw"), UiStrings.T("WindowTitle"),
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                    if (ans != DialogResult.Yes) return;
                    if (!ConfirmBusyKernelsIfAny()) return;
                    RenderPage(5);
                }
                else if (rbGooglePack != null && rbGooglePack.Checked)
                {
                    options.Action = SetupAction.ManageGooglePack;
                    RenderPage(3);
                }
                else if (rbUninstall != null && rbUninstall.Checked)
                {
                    options.Action = SetupAction.Uninstall;
                    RenderPage(4);
                }
                return;
            }
            if (currentPage == 2)
            {
                if (!rbModeFull.Checked && !rbModeSandbox.Checked)
                {
                    MessageBox.Show(UiStrings.T("ModeMustChoose"), UiStrings.T("WindowTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                int port;
                if (!int.TryParse(txtPort.Text.Trim(), out port) || port < 1024 || port > 65535)
                {
                    MessageBox.Show(UiStrings.T("InvalidPort"), UiStrings.T("WindowTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                options.Mode = rbModeSandbox.Checked ? "sandbox" : "full";
                options.InstallRoot = txtInstallPath.Text.Trim();
                options.SandboxDir = txtSandboxPath.Text.Trim();
                options.Port = port;
                options.HasBootTask = !chkSkipBoot.Checked;
                string err = Preflight.ValidateInstallPaths(options.InstallRoot, options.Mode, options.SandboxDir, preflight.InteractiveUserProfile);
                if (!string.IsNullOrEmpty(err))
                {
                    MessageBox.Show(err, UiStrings.T("WindowTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                if (options.Action == SetupAction.FreshOverwrite)
                {
                    DialogResult owAns = MessageBox.Show(
                        UiStrings.T("ConfirmFreshOverwrite"), UiStrings.T("WindowTitle"),
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                    if (owAns != DialogResult.Yes) return;
                    if (!ConfirmLegacySeedIfNeeded() || !ConfirmBusyKernelsIfAny()) return;
                }
                else
                {
                    if (!ConfirmLegacySeedIfNeeded()) return;
                    if (options.Action == SetupAction.SwitchMode && !ConfirmBusyKernelsIfAny()) return;
                }
                RenderPage(5);
                return;
            }
            if (currentPage == 3)
            {
                CaptureCurrentPageInputs();
                RenderPage(5);
                return;
            }
            if (currentPage == 4)
            {
                CaptureCurrentPageInputs();
                DialogResult ans = MessageBox.Show(
                    UiStrings.T("ConfirmUninstall"), UiStrings.T("WindowTitle"),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (ans != DialogResult.Yes) return;
                RenderPage(5);
                return;
            }
            if (currentPage == 5)
            {
                if (NeedsCloudHandoffForAction())
                    RenderPage(6);
                else
                    RenderPage(7);
                return;
            }
            if (currentPage == 6)
            {
                if (!handoffReleased && options.Action != SetupAction.ConnectMuse && !handoffFromFinish)
                {
                    DialogResult skipAns = MessageBox.Show(
                        UiStrings.T("ConfirmSkipHandoff"), UiStrings.T("WindowTitle"),
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                    if (skipAns != DialogResult.Yes) return;
                    SetupCheckpointStore.Clear(
                        options.InteractiveUserProfile,
                        options.ElevatedAccountMismatch,
                        options.InstallRoot,
                        options.PreviousInstallRootToClean);
                    preflight.InterruptedCheckpointFound = false;
                }
                RenderPage(7);
                return;
            }
            if (currentPage == 7)
            {
                Close();
            }
        }
    }
}
