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

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            PreflightReport report = StartupForm.RunPreflight();
            if (report != null) Application.Run(new WizardForm(report));
            GC.KeepAlive(installerMutex);
            return 0;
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
