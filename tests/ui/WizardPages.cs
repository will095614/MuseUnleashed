// WizardPages.cs - Opens every page and state of MuseUnleashed-Setup.exe for LayoutAudit.cs. Nothing is installed.
// Arguments: <picture folder or -> <languages, comma separated> <display scale> <screen, such as 1366x728> <empty profile folder>

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using MuseUi;

namespace MuseUnleashedSetup
{
    static class WizardPages
    {
        const string PairMessage = "Connect my Windows PC with MuseUnleashed: https://github.com/will095614/MuseUnleashed (pair 100.64.10.20:8887/0f8a4c2b9d7e6a5f3c1b0d9e8f7a6b5c)";
        const string InstallError = "Failed to install jupyterlab/ipykernel in venv: ERROR: Could not find a version that satisfies the requirement jupyterlab (from versions: none) No matching distribution found for jupyterlab";
        const string FirewallError = "Failed to create/verify firewall rules: Access denied";
        const string LogFile = @"C:\Users\alice\AppData\Local\MuseUnleashed\install.log";
        static readonly string[] InstallSteps = new string[] { "payload", "python", "tailscale", "venv_jupyter", "password", "tray_and_acl", "firewall", "scheduled_tasks", "verify_bridge" };
        static string folder, prefix, profile;
        static WizardForm form;

        static void Page(string name)
        {
            LayoutAudit.Check(form, prefix + name, folder);
            // On a small screen the window is lower than designed, and scrolling is fine.
            if (form.TestContentVerticalScrollVisible && form.Height >= UiScale.Px(796)) Console.WriteLine("SCROLLS " + name);
        }

        static PreflightReport HealthyPc()
        {
            return new PreflightReport
            {
                Architecture = "x64", ArchitectureSupported = true, IsAdmin = true, FreeDiskMbSystemDrive = 98304,
                OfficialMuseInstalled = true, InteractiveUser = "Alex", InteractiveUserProfile = profile
            };
        }

        static PreflightReport InstalledPc()
        {
            PreflightReport p = HealthyPc();
            p.ExistingInstallFound = true;
            p.ExistingInstallRoot = @"C:\MuseUnleashed";
            p.ExistingMode = "full";
            return p;
        }

        static void Open(PreflightReport report)
        {
            if (form != null) form.Dispose();
            form = new WizardForm(report);
            LayoutAudit.Open(form, 920, 796, WizardForm.TestScreen);
        }

        static void ShowHealth(string status, params string[] failed)
        {
            ExistingHealthReport h = new ExistingHealthReport { Status = status, RecommendedAction = status == "healthy_current" ? "ConnectMuse" : "Update" };
            h.FailedSegments.AddRange(failed);
            form.TestApplyExistingHealthReport(h);
        }

        [STAThread]
        static int Main(string[] args)
        {
            folder = args[0];
            profile = args[4];
            Console.OutputEncoding = new UTF8Encoding(false);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            UiScale.SetForTests(float.Parse(args[2], CultureInfo.InvariantCulture));
            SetupCheckpointStore.TestAppDataRootOverride = Path.Combine(profile, "appdata");
            LayoutAudit.EnglishAllowed = new string[] { InstallError, FirewallError };
            WizardForm.TestScreen = LayoutAudit.ReadSize(args[3]);
            bool small = WizardForm.TestScreen.Width < 1400;

            foreach (string lang in args[1].Split(','))
            {
                UiStrings.SetLanguage(lang);
                LayoutAudit.Chinese = lang != "en";
                prefix = "wiz_" + lang + "_" + args[2] + (small ? "s" : "") + "_";
                Startup();
                Welcome();
                Choose();
                Progress();
                Pairing();
                Finish();
                Unfinished();
            }
            form.Dispose();
            Console.WriteLine("DONE " + LayoutAudit.Defects);
            return 0;
        }

        static void Startup()
        {
            StartupForm.TestStayOpen = true;
            using (StartupForm start = new StartupForm())
            {
                start.StartPosition = FormStartPosition.Manual;
                start.Location = new Point(-32000, -32000);
                start.ShowInTaskbar = false;
                start.Show();
                DateTime painted = DateTime.UtcNow.AddMilliseconds(folder == "-" ? 0 : 1000); // A picture shows the finished mark.
                UiProgressBar bar = new UiProgressBar();
                bar.Track(2, 6, 0.01);
                System.Threading.Thread.Sleep(100);
                bar.StepStarted = bar.StepStarted; // Moves the bar to where it belongs by now.
                if (bar.Value <= 33 || bar.Value >= 50) Console.WriteLine("DEFECT progress bar left its step: " + bar.Value);
                bar.Track(6, 6, 0.01);
                if (bar.Value != 100) Console.WriteLine("DEFECT progress bar is not full at the end: " + bar.Value);
                bar.Dispose();
                do { Application.DoEvents(); System.Threading.Thread.Sleep(10); } while (DateTime.UtcNow < painted);
                LayoutAudit.Check(start, prefix + "00_startup", folder);
            }
        }

        static void Welcome()
        {
            Open(HealthyPc());
            Page("0a_welcome");
            form.TestClickNext();
            Page("2a_mode_none");
            form.TestSelectModeFull();
            Page("2b_mode_full");
            form.TestSelectModeSandbox();
            Page("2c_mode_standard");
            form.TestPort = "80";
            form.TestClickNext();
            Page("2d_mode_badport");
            form.TestPort = "8888";
            form.TestInstallPath = @"C:\";
            form.TestClickNext();
            Page("2e_mode_badpath");

            PreflightReport blocked = HealthyPc();
            blocked.Architecture = "Arm64";
            blocked.ArchitectureSupported = false;
            blocked.IsAdmin = false;
            blocked.FreeDiskMbSystemDrive = 700;
            blocked.OfficialMuseInstalled = false;
            blocked.BlockingErrors.AddRange(new string[] { "a", "b", "c" });
            Open(blocked);
            Page("0b_welcome_blocked");

            PreflightReport warnings = InstalledPc();
            warnings.ElevatedAccountMismatch = true;
            warnings.ExistingSettingsCorrupt = true;
            warnings.Port8888InUse = true;
            warnings.Port8888Owner = "node";
            warnings.PolicyBlocksScripts = true;
            warnings.OfficialMuseInstalled = false;
            Open(warnings);
            Page("0c_welcome_warnings");
        }

        static void Choose()
        {
            Open(InstalledPc());
            ShowHealth("healthy_current");
            form.TestClickNext();
            form.TestShowHealthRunning(2);
            Page("1_choose_checking");
            ShowHealth("healthy_current");
            Page("1a_choose_ok");
            ShowHealth("healthy_update");
            Page("1b_choose_update");
            ShowHealth("issues", "Tailscale", "Tray", "Hidden-window audit");
            Page("1c_choose_issues");
            ShowHealth("legacy_upgrade");
            Page("1d_choose_legacy");
            ShowHealth("stopped");
            Page("1e_choose_stopped");
            ShowHealth("check_failed");
            Page("1f_choose_failed");
            form.TestToggleAdvancedActions(true);
            Page("1g_choose_more");
            form.TestSelectAction(SetupAction.ManageGooglePack);
            form.TestClickNext();
            Page("3_google");
            form.TestNavigateBack();
            form.TestToggleAdvancedActions(false);
            form.TestSelectAction(SetupAction.Uninstall);
            form.TestClickNext();
            Page("4_uninstall");
            form.TestNavigateBack();
            form.TestSelectAction(SetupAction.SwitchMode);
            form.TestClickNext();
            Page("2f_mode_switch");
        }

        // Runs through the first steps, then leaves one running.
        static void Run(SetupAction action, int finished)
        {
            form.TestOpenProgressPageForSimulation(action);
            for (int i = 0; i < finished; i++) form.TestSimulateStep(InstallSteps[i], "PASS", "ok");
            if (finished < InstallSteps.Length) form.TestSimulateStep(InstallSteps[finished], "RUN", "Working");
        }

        static void Progress()
        {
            form.TestOpenProgressPageForSimulation(SetupAction.FreshInstall);
            Page("5a_progress_start");
            Run(SetupAction.FreshInstall, 2);
            Page("5b_progress");
            Run(SetupAction.FreshInstall, 3);
            for (int i = 0; i < 30; i++) form.TestLogLine("2026-12-25 05:00:" + i.ToString("00") + " [RUN] venv_jupyter - Preparing venv and JupyterLab...");
            form.TestSimulateOutcome(new InstallOutcome { ErrorMessage = InstallError, LogPath = LogFile });
            Page("5c_progress_failed");
            form.TestShowLog(true);
            Page("5d_progress_log");
            Run(SetupAction.Update, 6);
            form.TestSimulateOutcome(new InstallOutcome { ErrorMessage = FirewallError, Rollback = "done" });
            Page("5e_progress_rolledback");
            Run(SetupAction.FreshInstall, InstallSteps.Length);
            form.TestSimulateOutcome(new InstallOutcome { Success = true });
            Page("5f_progress_done");
        }

        static void Pairing()
        {
            form.TestOpenPage(WizardPage.Pairing, SetupAction.FreshInstall, new InstallOutcome { Success = true, PasswordPreservedWithoutPlaintext = true, TailscaleIp = "100.64.0.1" });
            string settled = form.TestHandoffState;
            Page("6a_pair_nopassword_" + settled);
            foreach (string s in new string[] { "starting", "waiting", "incoming", "approved", "done", "rejected", "expired", "error" })
            {
                form.TestSimulatePairState(s, PairMessage, "7K9-M4P", "Muse Cloud VM (100.64.0.9)");
                Page("6_pair_" + s);
            }
        }

        static void Finish()
        {
            foreach (SetupAction a in new SetupAction[] { SetupAction.FreshInstall, SetupAction.Update, SetupAction.SwitchMode, SetupAction.ConnectMuse, SetupAction.ManageGooglePack, SetupAction.Uninstall })
            {
                form.TestOpenPage(WizardPage.Finish, a, new InstallOutcome { Success = true, LogPath = LogFile });
                Page("7_finish_" + a);
            }
            form.TestOpenPage(WizardPage.Finish, SetupAction.Repair, new InstallOutcome { Success = true, PasswordStatusNote = "x", LogPath = LogFile });
            Page("7_finish_note");
            InstallOutcome left = new InstallOutcome { Success = true, LogPath = LogFile };
            left.Leftovers.Add(@"C:\MuseUnleashed\jupyter-env");
            form.TestOpenPage(WizardPage.Finish, SetupAction.Uninstall, left);
            Page("7_finish_leftover");
            // The older project with a short password: the most that this page ever shows after an upgrade.
            PreflightReport old = InstalledPc();
            old.IsLegacyMuseForWindows = true;
            old.ExistingInstallRoot = @"C:\MuseForWindows";
            Open(old);
            form.TestOpenPage(WizardPage.Finish, SetupAction.Update, new InstallOutcome { Success = true, PasswordStatusNote = "x", LogPath = LogFile });
            Page("7_finish_upgraded");
        }

        static void Unfinished()
        {
            PreflightReport p = HealthyPc();
            p.InterruptedCheckpointFound = true;
            p.InterruptedCheckpoint = new SetupCheckpoint { Action = "FreshInstall", Phase = "failed", InstallRoot = @"C:\MuseUnleashed", Mode = "sandbox", LastError = InstallError };
            Open(p);
            Page("0d_welcome_unfinished");
            form.TestClickNext();
            Page("1h_recovery");
            p.InterruptedCheckpoint.Phase = "handoff";
            Open(p);
            form.TestClickNext();
            Page("1i_recovery_handoff");
        }
    }
}
