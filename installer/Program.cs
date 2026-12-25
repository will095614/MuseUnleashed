// Program.cs - Entry point for MuseUnleashed-Setup.exe.
// Enforces single-instance execution and mutual exclusion with Tray Fix.
// Supports non-mutating CLI self-test flags (--version, --self-test-payload, --self-test-preflight).

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MuseUnleashedSetup
{
    static class Program
    {
        static Mutex installerMutex;

        [DllImport("kernel32.dll")]
        static extern bool AttachConsole(int dwProcessId);
        const int ATTACH_PARENT_PROCESS = -1;

        [DllImport("kernel32.dll")]
        static extern bool SetDefaultDllDirectories(uint directories);
        const uint OnlySystem32 = 0x800;

        // Setup runs as administrator and usually from the Downloads folder, where any website can place a file.
        // Nothing may be taken from there: libraries come from Windows only (see also WinTools.cs), and Python
        // must not be sent elsewhere by settings that the user made for another Python.
        internal static void TrustOnlyWindows()
        {
            try { SetDefaultDllDirectories(OnlySystem32); }
            catch (EntryPointNotFoundException) { } // Very old Windows versions, which Setup refuses later.
            Environment.SetEnvironmentVariable("PYTHONHOME", null);
            Environment.SetEnvironmentVariable("PYTHONPATH", null);
        }

        static void WriteCliOutput(string[] args, string text)
        {
            string outFile = GetArgValue(args, "--out-file");
            if (!string.IsNullOrEmpty(outFile))
            {
                File.WriteAllText(outFile, text + "\n", new UTF8Encoding(false));
            }
            try { Console.WriteLine(text); } catch { }
        }

        [STAThread]
        static int Main(string[] args)
        {
            TrustOnlyWindows();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--language" && i + 1 < args.Length)
                    UiStrings.SetLanguage(args[i + 1]);
            }

            if (HasFlag(args, "--version"))
            {
                try { AttachConsole(ATTACH_PARENT_PROCESS); } catch { }
                WriteCliOutput(args, "MuseUnleashed-Setup commit=" + BuildInfo.CommitSha + " built=" + BuildInfo.BuiltUtc);
                return 0;
            }

            if (HasFlag(args, "--self-test-payload"))
            {
                try { AttachConsole(ATTACH_PARENT_PROCESS); } catch { }
                string summary;
                bool ok = InstallEngine.VerifyEmbeddedPayload(out summary);
                WriteCliOutput(args, (ok ? "PASS: " : "FAIL: ") + summary);
                return ok ? 0 : 1;
            }

            if (HasFlag(args, "--self-test-preflight"))
            {
                try { AttachConsole(ATTACH_PARENT_PROCESS); } catch { }
                PreflightReport r = Preflight.Run();
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> dto = new Dictionary<string, object>
                {
                    { "commit", BuildInfo.CommitSha },
                    { "architecture", r.Architecture },
                    { "architecture_supported", r.ArchitectureSupported },
                    { "is_admin", r.IsAdmin },
                    { "official_muse_installed", r.OfficialMuseInstalled },
                    { "official_muse_version", r.OfficialMuseVersion },
                    { "interrupted_checkpoint_found", r.InterruptedCheckpointFound },
                    { "interrupted_phase", r.InterruptedCheckpoint != null ? r.InterruptedCheckpoint.Phase : "" },
                    { "has_csc", r.HasCscCompiler },
                    { "blocking_errors", r.BlockingErrors },
                    { "warnings", r.Warnings },
                    { "can_proceed", r.CanProceed }
                };
                WriteCliOutput(args, ser.Serialize(dto));
                return 0;
            }

            // Mutual exclusion with another installer or Tray Fix
            bool created;
            installerMutex = TryCreateMutex("Global\\MuseUnleashedInstallerMutex", out created);
            if (installerMutex == null)
                installerMutex = TryCreateMutex("Local\\MuseUnleashedInstallerMutex", out created);
            if (installerMutex != null && !created)
            {
                MessageBox.Show(UiStrings.T("AlreadyRunning"), UiStrings.T("WindowTitle"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 2;
            }
            if (MutexExists("Global\\MuseBridgeFixMutex") || MutexExists("Local\\MuseBridgeFixMutex"))
            {
                MessageBox.Show(UiStrings.T("AlreadyRunning"), UiStrings.T("WindowTitle"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 2;
            }

            ExplainCrashes();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            PreflightReport report = StartupForm.RunPreflight();
            if (report != null) Application.Run(new WizardForm(report));
            GC.KeepAlive(installerMutex);
            return 0;
        }

        internal static Action<string> TellForTests = null;

        // Without this, Windows would only say in English that the program has stopped working.
        internal static void ExplainCrashes()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            bool told = false;
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                // Setup goes on, because an installation may be running. A window that keeps failing tells it once.
                bool first = !told;
                told = true;
                Explain(first ? "UnexpectedError" : "", e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Explain("Crashed", e.ExceptionObject as Exception);
                Environment.Exit(1);
            };
        }

        static void Explain(string key, Exception problem)
        {
            InstallEngine engine = new InstallEngine();
            if (TellForTests == null) engine.Log("Unexpected error: " + problem);
            if (key.Length == 0) return;
            string text = UiStrings.F(key, problem != null ? InstallEngine.MaskSecrets(problem.Message) : "", engine.PrimaryLogPath);
            if (TellForTests != null) TellForTests(text);
            else MessageBox.Show(text, UiStrings.T("WindowTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        static bool HasFlag(string[] args, string flag)
        {
            foreach (string a in args)
                if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string GetArgValue(string[] args, string flag)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        static Mutex TryCreateMutex(string name, out bool created)
        {
            created = false;
            try { return new Mutex(true, name, out created); }
            catch (AbandonedMutexException)
            {
                try { Mutex m = Mutex.OpenExisting(name); created = m.WaitOne(0); return m; }
                catch { return null; }
            }
            catch { return null; }
        }

        static bool MutexExists(string name)
        {
            try { using (Mutex m = Mutex.OpenExisting(name)) return true; }
            catch { return false; }
        }
    }
}
