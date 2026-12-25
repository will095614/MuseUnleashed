// InstallEngine.cs - Transactional, idempotent PC installation, update, repair,
// mode-switch, password-rotation, Google-pack-state, and uninstall engine for MuseUnleashed.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Management;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using MuseUi;

namespace MuseUnleashedSetup
{
    enum SetupAction
    {
        FreshInstall,
        FreshOverwrite,
        ResumeInterrupted,
        Update,
        Repair,
        ConnectMuse,
        SwitchMode,
        RotatePassword,
        ManageGooglePack,
        Uninstall
    }

    class InstallOptions
    {
        public SetupAction Action = SetupAction.FreshInstall;
        public string InstallRoot = @"C:\MuseUnleashed";
        public string Mode = "full";
        public string SandboxDir = "";
        public int Port = 8888;
        public bool HasBootTask = true;
        public string InteractiveUser = "";
        public string InteractiveUserSid = "";
        public string InteractiveUserProfile = "";
        public bool ElevatedAccountMismatch = false;
        public bool IsLegacyMigration = false;
        public bool PreserveUserStoppedFlag = false;

        // Resume / Overwrite options
        public SetupAction ResumeOriginalAction = SetupAction.FreshInstall;
        public List<string> ResumeCompletedSteps = new List<string>();
        public string ResumeFromPhase = "";
        public bool ResumeNeedsHandoff = false;
        public string PreviousInstallRootToClean = "";

        // Uninstall options
        public bool RemoveRuntimeData = true;
        public bool RemoveWorkspaceData = false;
        public bool RemoveBackups = false;

        // Google pack options
        public bool GooglePackEnabled = false;
        public List<string> GoogleChannels = new List<string>();
    }

    class StepResult
    {
        public string Id = "";
        public string Title = "";
        public string Status = "WAIT"; // WAIT, RUN, PASS, FAIL, SKIP
        public string Detail = "";
    }

    class InstallOutcome
    {
        public bool Success = false;
        public string TailscaleIp = "";
        public string GeneratedOrCurrentPassword = ""; // In-memory only for handoff; NEVER logged or written to report!
        public bool PasswordIsLocked = false;
        public bool PasswordPreservedWithoutPlaintext = false;
        public string PasswordStatusNote = "";
        public string BackupDir = "";
        public string LogPath = "";
        public string ReportPath = "";
        public string ErrorMessage = "";
        public string Rollback = ""; // "" = nothing to restore | done | partial
        public List<string> Leftovers = new List<string>(); // Folders an uninstall could not delete
        public List<StepResult> Steps = new List<StepResult>();
    }

    class InstallEngine
    {
        public const string PayloadResourceName = "MuseUnleashed.payload.zip";
        const string PasswordAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#%^&*-_=+";
        const string PythonDownloadUrl = "https://www.python.org/ftp/python/3.12.10/python-3.12.10-amd64.exe";
        const string TailscaleDownloadUrl = "https://pkgs.tailscale.com/stable/tailscale-setup-latest-amd64.msi";

        // Every source file of MuseBridgeTray.exe. specs/install-manifest.json holds the same list, and
        // scripts/check-docs.py compares them.
        internal static readonly string[] TraySources = new string[]
        {
            "MuseBridgeTray.cs", "TrayStrings.cs", "TextMask.cs", "WinTools.cs", "UiTheme.cs", "UiLayout.cs", "UiControls.cs",
            "CommandHistory.cs", "PairingServer.cs", "CompanionForm.cs"
        };
        // Files of earlier versions that nothing uses any more.
        static readonly string[] RetiredFiles = new string[] { @"MuseBridge\TrayTheme.cs", @"MuseBridge\TrayHandoffServer.cs" };

        readonly string primaryLogPath;
        string secondaryLogPath;
        readonly object logLock = new object();

        public event Action<string, string, string> StepChanged; // stepId, status, detail
        public event Action<string> LogLine;

        internal static string TestLogFolder = null; // Tests must not write into the log of a real installation.

        public InstallEngine()
        {
            string appData = TestLogFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(string.IsNullOrEmpty(appData) ? Path.GetTempPath() : appData, "MuseUnleashed");
            try { Directory.CreateDirectory(dir); } catch { }
            primaryLogPath = Path.Combine(dir, "install.log");
            RotateLogIfLarge(primaryLogPath, 2 * 1024 * 1024);
        }

        public string PrimaryLogPath { get { return primaryLogPath; } }

        static void RotateLogIfLarge(string path, long maxBytes)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Exists && fi.Length > maxBytes)
                {
                    string old = path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch { }
        }

        public static string MaskSecrets(string text) { return TextMask.Mask(text); }

        public void Log(string msg)
        {
            string safe = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + MaskSecrets(msg);
            lock (logLock)
            {
                try { File.AppendAllText(primaryLogPath, safe + "\r\n", new UTF8Encoding(false)); } catch { }
                if (!string.IsNullOrEmpty(secondaryLogPath))
                {
                    try { File.AppendAllText(secondaryLogPath, safe + "\r\n", new UTF8Encoding(false)); } catch { }
                }
            }
            if (LogLine != null) LogLine(safe);
        }

        void ReportStep(InstallOutcome outcome, string id, string title, string status, string detail)
        {
            StepResult existing = null;
            foreach (StepResult s in outcome.Steps) { if (s.Id == id) { existing = s; break; } }
            if (existing == null)
            {
                existing = new StepResult { Id = id, Title = title };
                outcome.Steps.Add(existing);
            }
            existing.Status = status;
            existing.Detail = detail;
            Log("[" + status + "] " + id + " - " + detail);
            if (StepChanged != null) StepChanged(id, status, detail);
        }

        // Verify embedded payload integrity without touching disk (also used by --self-test-payload).
        public static bool VerifyEmbeddedPayload(out string summary)
        {
            summary = "";
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(PayloadResourceName))
            {
                if (s == null)
                {
                    summary = "No embedded payload resource (" + PayloadResourceName + ") found in this binary.";
                    return false;
                }
                using (ZipArchive zip = new ZipArchive(s, ZipArchiveMode.Read))
                {
                    ZipArchiveEntry manifestEntry = zip.GetEntry("payload-manifest.json");
                    if (manifestEntry == null)
                    {
                        summary = "Embedded payload missing payload-manifest.json.";
                        return false;
                    }
                    string mJson;
                    using (StreamReader sr = new StreamReader(manifestEntry.Open(), Encoding.UTF8))
                        mJson = sr.ReadToEnd();
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 8 * 1024 * 1024;
                    Dictionary<string, object> manifest = ser.Deserialize<Dictionary<string, object>>(mJson);
                    object filesObj = null;
                    Dictionary<string, object> files = (manifest != null && manifest.TryGetValue("files", out filesObj))
                        ? (filesObj as Dictionary<string, object>)
                        : null;
                    if (files == null || files.Count == 0)
                    {
                        summary = "payload-manifest.json contains no files.";
                        return false;
                    }
                    int verified = 0;
                    foreach (KeyValuePair<string, object> kv in files)
                    {
                        string rel = kv.Key;
                        string expectedHash = (kv.Value ?? "").ToString().ToLowerInvariant();
                        ZipArchiveEntry entry = zip.GetEntry(rel);
                        if (entry == null)
                        {
                            summary = "Payload integrity failure: missing entry " + rel;
                            return false;
                        }
                        using (Stream es = entry.Open())
                        using (SHA256 sha = SHA256.Create())
                        {
                            byte[] h = sha.ComputeHash(es);
                            string actual = BytesToHex(h);
                            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
                            {
                                summary = "Payload SHA256 mismatch for " + rel;
                                return false;
                            }
                        }
                        verified++;
                    }
                    string commit = manifest.ContainsKey("commit") ? (manifest["commit"] ?? "").ToString() : "unknown";
                    summary = "Verified " + verified + " embedded payload file(s) for commit " + commit + ".";
                    return true;
                }
            }
        }

        static string BytesToHex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }

        public static string GenerateLockedPassword(int length)
        {
            if (length < 32) length = 32;
            char[] result = new char[length];
            byte[] buf = new byte[length * 2];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                int idx = 0;
                int limit = (256 / PasswordAlphabet.Length) * PasswordAlphabet.Length;
                while (idx < length)
                {
                    rng.GetBytes(buf);
                    for (int i = 0; i < buf.Length && idx < length; i++)
                    {
                        if (buf[i] < limit)
                        {
                            result[idx++] = PasswordAlphabet[buf[i] % PasswordAlphabet.Length];
                        }
                    }
                }
            }
            return new string(result);
        }

        static int RunHiddenStreams(string exe, string args, int timeoutMs, out string stdout, out string stderr, string stdinText)
        {
            ProgramResult r = HiddenProgram.Run(exe, args, timeoutMs, stdinText);
            stdout = r.Output;
            stderr = r.Errors;
            return r.ExitCode;
        }

        static int RunHidden(string exe, string args, int timeoutMs, out string output, string stdinText)
        {
            string stdout;
            string stderr;
            int rc = RunHiddenStreams(exe, args, timeoutMs, out stdout, out stderr, stdinText);
            if (string.IsNullOrWhiteSpace(stderr))
                output = stdout;
            else if (string.IsNullOrWhiteSpace(stdout))
                output = stderr;
            else
                output = stdout + stderr;
            return rc;
        }

        static int RunPsHidden(string script, int timeoutMs, out string stdout, out string stderr)
        {
            string wrapped = "$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8;\r\n" + script;
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapped));
            return RunHiddenStreams(WinTools.PowerShell,
                "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + b64,
                timeoutMs, out stdout, out stderr, null);
        }

        internal static int RunPsHidden(string script, int timeoutMs, out string output)
        {
            string stdout;
            string stderr;
            int rc = RunPsHidden(script, timeoutMs, out stdout, out stderr);
            if (rc == 0 && !string.IsNullOrWhiteSpace(stdout))
                output = stdout;
            else if (string.IsNullOrWhiteSpace(stderr))
                output = stdout;
            else if (string.IsNullOrWhiteSpace(stdout))
                output = stderr;
            else
                output = stdout + stderr;
            return rc;
        }

        internal static bool IsPayloadDeployedForCurrentCommit(string installRoot)
        {
            if (string.IsNullOrWhiteSpace(installRoot) || !Directory.Exists(installRoot)) return false;
            try
            {
                string commitPath = Path.Combine(installRoot, @"MuseBridge\build-commit.txt");
                if (!File.Exists(commitPath)) return false;
                string deployed = File.ReadAllText(commitPath, Encoding.UTF8).TrimStart('\uFEFF').Trim();
                if (!string.Equals(deployed, BuildInfo.CommitSha, StringComparison.OrdinalIgnoreCase))
                    return false;
                List<string> required = new List<string> {
                    @"MuseBridge\JupyterConfig\build_jupyter_config.py",
                    @"MuseBridge\JupyterConfig\command_log.py",
                    @"scripts\check-all.py"
                };
                foreach (string src in TraySources) required.Add(@"MuseBridge\" + src);
                foreach (string rel in required)
                {
                    if (!File.Exists(Path.Combine(installRoot, rel))) return false;
                }
                return true;
            }
            catch { return false; }
        }

        internal static bool IsVenvAndKernelspecHealthy(string venvDir)
        {
            if (string.IsNullOrWhiteSpace(venvDir) || !Directory.Exists(venvDir)) return false;
            string venvPy = Path.Combine(venvDir, @"Scripts\python.exe");
            string venvJup = Path.Combine(venvDir, @"Scripts\jupyter.exe");
            string kernelJson = Path.Combine(venvDir, @"share\jupyter\kernels\python3\kernel.json");
            if (!File.Exists(venvPy) || !File.Exists(venvJup) || !File.Exists(kernelJson)) return false;
            try
            {
                string outText;
                string errText;
                int rc = RunHiddenStreams(venvPy, "-c \"import jupyterlab, ipykernel; print('OK')\"", 15000, out outText, out errText, null);
                return rc == 0 && string.Equals((outText ?? "").Trim(), "OK", StringComparison.Ordinal);
            }
            catch { return false; }
        }

        internal static bool IsHandoffResumableOnDisk(string installRoot)
        {
            return Preflight.IsHandoffArtifactsIntact(installRoot);
        }

        public static bool IsPortListeningLocal(string tsIp, int port)
        {
            if (string.IsNullOrWhiteSpace(tsIp) || port < 1 || port > 65535) return false;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + tsIp + ":" + port + "/login");
                req.Timeout = 2000;
                req.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            }
            catch { return false; }
        }

        public void EnsureBridgeStartedForHandoff(InstallOptions opt)
        {
            if (opt == null || string.IsNullOrWhiteSpace(opt.InstallRoot)) return;
            try
            {
                string tsIp = QueryCurrentTailscaleIp(opt.InstallRoot);
                if (!string.IsNullOrEmpty(tsIp) && IsPortListeningLocal(tsIp, opt.Port))
                    return;
                string outText;
                RunHidden(WinTools.InSystem("schtasks.exe"), "/run /tn \"MuseBridge-Login\"", 10000, out outText, null);
            }
            catch { }
        }

        SetupCheckpoint CreateCheckpoint(InstallOptions opt, SetupAction effectiveAction, string installRoot, string sandboxDir, string phase, bool needsHandoff, IEnumerable<string> initialCompleted)
        {
            SetupCheckpoint cp = new SetupCheckpoint();
            cp.SessionId = Guid.NewGuid().ToString("N").Substring(0, 12);
            cp.Action = effectiveAction.ToString();
            cp.Phase = phase;
            cp.InstallRoot = installRoot;
            cp.Mode = string.IsNullOrWhiteSpace(opt.Mode) ? "full" : opt.Mode.Trim().ToLowerInvariant();
            cp.SandboxDir = sandboxDir ?? "";
            cp.Port = opt.Port;
            cp.HasBootTask = opt.HasBootTask;
            cp.IsLegacyMigration = opt.IsLegacyMigration;
            cp.PreserveUserStoppedFlag = opt.PreserveUserStoppedFlag;
            cp.NeedsHandoff = needsHandoff;
            cp.HandoffCompleted = false;
            cp.Commit = BuildInfo.CommitSha;
            cp.StartedUtc = DateTime.UtcNow.ToString("o");
            cp.RemoveRuntimeData = opt.RemoveRuntimeData;
            cp.RemoveWorkspaceData = opt.RemoveWorkspaceData;
            cp.RemoveBackups = opt.RemoveBackups;
            cp.GooglePackEnabled = opt.GooglePackEnabled;
            cp.GoogleChannels = opt.GoogleChannels != null ? new List<string>(opt.GoogleChannels) : new List<string>();
            if (initialCompleted != null)
            {
                foreach (string s in initialCompleted) cp.AddCompletedStep(s);
            }
            return cp;
        }

        public InstallOutcome Execute(InstallOptions opt)
        {
            InstallOutcome outcome = new InstallOutcome();
            outcome.LogPath = primaryLogPath;

            // Remove any leftover temp handoff firewall rule from prior interrupted runs.
            TemporaryFirewallRule.Remove();

            bool isResume = (opt.Action == SetupAction.ResumeInterrupted);
            SetupAction effectiveAction = isResume ? opt.ResumeOriginalAction : opt.Action;
            if (effectiveAction == SetupAction.ResumeInterrupted || effectiveAction == SetupAction.ConnectMuse)
                effectiveAction = SetupAction.FreshInstall;

            if (effectiveAction == SetupAction.Uninstall)
                return ExecuteUninstall(opt, outcome, isResume);
            if (effectiveAction == SetupAction.ManageGooglePack)
                return ExecuteManageGooglePack(opt, outcome);

            string installRoot = Path.GetFullPath(opt.InstallRoot).TrimEnd('\\');
            string trayDir = Path.Combine(installRoot, @"MuseBridge\Tray");
            string configDir = Path.Combine(installRoot, @"MuseBridge\JupyterConfig");
            string venvDir = Path.Combine(installRoot, "jupyter-env");
            string sandboxDir = string.IsNullOrWhiteSpace(opt.SandboxDir)
                ? Path.Combine(installRoot, "workspace")
                : Path.GetFullPath(opt.SandboxDir).TrimEnd('\\');

            string pathErr = Preflight.ValidateInstallPaths(installRoot, opt.Mode, sandboxDir, opt.InteractiveUserProfile);
            if (!string.IsNullOrEmpty(pathErr))
            {
                outcome.ErrorMessage = pathErr;
                ReportStep(outcome, "preflight", "Path validation", "FAIL", pathErr);
                return outcome;
            }

            bool isOverwrite = (effectiveAction == SetupAction.FreshOverwrite);
            bool isNew = isOverwrite || effectiveAction == SetupAction.FreshInstall;
            string foreign = isNew ? FindForeignItem(installRoot, sandboxDir, TrustedOwners(opt.InteractiveUserSid)) : null;
            if (foreign != null)
            {
                outcome.ErrorMessage = ForeignFolderError + foreign;
                ReportStep(outcome, "payload", "Payload verification & deployment", "FAIL", outcome.ErrorMessage);
                return outcome;
            }
            bool needsHandoff = (effectiveAction == SetupAction.FreshInstall ||
                effectiveAction == SetupAction.FreshOverwrite ||
                effectiveAction == SetupAction.RotatePassword ||
                (isResume && opt.ResumeNeedsHandoff));
            HashSet<string> prevCompleted = new HashSet<string>(
                isResume && opt.ResumeCompletedSteps != null ? opt.ResumeCompletedSteps : new List<string>(),
                StringComparer.OrdinalIgnoreCase);

            bool existedBefore = effectiveAction != SetupAction.FreshInstall && (
                File.Exists(Path.Combine(trayDir, "MuseBridgeTray.settings.json")) ||
                File.Exists(Path.Combine(trayDir, "MuseBridgeTray.exe")) ||
                File.Exists(Path.Combine(trayDir, "jupyter-password.txt")) ||
                File.Exists(Path.Combine(configDir, "jupyter_server_config.json")) ||
                File.Exists(Path.Combine(installRoot, @"jupyter\config.json")));
            string pausePath = Path.Combine(trayDir, "watchdog_pause_until.txt");

            SetupCheckpoint cp = CreateCheckpoint(opt, effectiveAction, installRoot, sandboxDir, "installing", needsHandoff, prevCompleted);
            Action<string, bool> saveCheckpointStep = delegate(string stepId, bool completed)
            {
                cp.CurrentStep = stepId;
                if (completed) cp.AddCompletedStep(stepId);
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, Directory.Exists(trayDir));
            };

            try
            {
                // Persist checkpoint BEFORE creating installRoot so even early crashes are detected!
                saveCheckpointStep("payload", false);

                if (isOverwrite)
                {
                    opt.PreserveUserStoppedFlag = false;
                    if (!string.IsNullOrWhiteSpace(opt.PreviousInstallRootToClean))
                    {
                        try
                        {
                            string prevRoot = Path.GetFullPath(opt.PreviousInstallRootToClean.Trim()).TrimEnd('\\');
                            if (!string.Equals(prevRoot, installRoot, StringComparison.OrdinalIgnoreCase))
                            {
                                StopRunningBridgeForUpdate(prevRoot);
                                string prevJournal = SetupCheckpointStore.GetJournalMirrorPath(prevRoot);
                                if (!string.IsNullOrEmpty(prevJournal) && File.Exists(prevJournal))
                                    TryDeleteFile(prevJournal);
                            }
                        }
                        catch { }
                    }
                    TryDeleteFile(Path.Combine(trayDir, "user_stopped.flag"));
                }

                Directory.CreateDirectory(installRoot);
                if (isNew)
                {
                    CloseNewInstallRoot(installRoot, opt.Mode, opt.InteractiveUserSid);
                    foreign = FindForeignItem(installRoot, sandboxDir, TrustedOwners(opt.InteractiveUserSid));
                    if (foreign != null) throw new InvalidOperationException(ForeignFolderError + foreign);
                }
                Directory.CreateDirectory(trayDir);
                secondaryLogPath = Path.Combine(trayDir, "install.log");
                Log("=== Starting MuseUnleashed Setup action=" + opt.Action + " effective=" + effectiveAction +
                    " resume=" + isResume + " mode=" + opt.Mode + " root=" + installRoot + " commit=" + BuildInfo.CommitSha + " ===");

                // Pause watchdog during install/update (never Disable-ScheduledTask).
                try { File.WriteAllText(pausePath, DateTime.UtcNow.AddMinutes(15).ToString("o")); } catch { }

                // Mirror initial checkpoint into <installRoot>\MuseBridge\Tray\install-journal.json
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, true);

                // Backup existing install OUTSIDE installRoot before overwriting anything!
                if (existedBefore)
                {
                    outcome.BackupDir = CreateExternalBackup(installRoot, trayDir, opt.InteractiveUserSid);
                    cp.BackupDir = outcome.BackupDir;
                    SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, true);
                    Log("Created ACL-protected external backup at " + outcome.BackupDir);
                }

                // Step 1: Payload extraction & integrity check
                saveCheckpointStep("payload", false);
                ReportStep(outcome, "payload", "Payload verification & deployment", "RUN", "Verifying payload SHA256...");
                if (isResume && prevCompleted.Contains("payload") && IsPayloadDeployedForCurrentCommit(installRoot))
                {
                    ReportStep(outcome, "payload", "Payload verification & deployment", "PASS", "Verified previously deployed files (resumed).");
                }
                else
                {
                    DeployVerifiedPayload(installRoot);
                    ReportStep(outcome, "payload", "Payload verification & deployment", "PASS", "All repo files verified and deployed.");
                }
                saveCheckpointStep("payload", true);

                // Step 2: Python 3.11+ native runtime
                saveCheckpointStep("python", false);
                ReportStep(outcome, "python", "Python 3.11+ native runtime", "RUN", "Checking native Python...");
                string pythonExe = EnsureNativePython(opt.InteractiveUserProfile);
                ReportStep(outcome, "python", "Python 3.11+ native runtime", "PASS", "Native Python ready: " + pythonExe);
                saveCheckpointStep("python", true);

                // Step 3: Tailscale
                saveCheckpointStep("tailscale", false);
                ReportStep(outcome, "tailscale", "Tailscale client and Tailnet IP", "RUN", "Checking Tailscale...");
                string tsIp = EnsureTailscaleReady();
                outcome.TailscaleIp = tsIp;
                ReportStep(outcome, "tailscale", "Tailscale client and Tailnet IP", "PASS", "Tailscale online: " + tsIp);
                saveCheckpointStep("tailscale", true);

                // Step 4: Venv + JupyterLab + isolated JupyterConfig
                saveCheckpointStep("venv_jupyter", false);
                ReportStep(outcome, "venv_jupyter", "Isolated Python venv & JupyterLab", "RUN", "Preparing venv and JupyterLab...");
                if (isResume && prevCompleted.Contains("venv_jupyter") && IsVenvAndKernelspecHealthy(venvDir))
                {
                    ReportStep(outcome, "venv_jupyter", "Isolated Python venv & JupyterLab", "PASS", "Verified existing isolated venv and native python3 kernelspec (resumed).");
                }
                else
                {
                    EnsureVenvAndJupyter(pythonExe, venvDir);
                    ReportStep(outcome, "venv_jupyter", "Isolated Python venv & JupyterLab", "PASS", "Isolated venv and native python3 kernelspec ready.");
                }
                saveCheckpointStep("venv_jupyter", true);

                // Step 5: Locked password + isolated JupyterConfig
                saveCheckpointStep("password", false);
                ReportStep(outcome, "password", "Locked Jupyter password & isolated config", "RUN", "Configuring password and isolated JupyterConfig...");
                string pwFile = Path.Combine(trayDir, "jupyter-password.txt");
                string pwStepSummary = SetUpPassword(opt, effectiveAction, isResume && prevCompleted.Contains("password"), installRoot, trayDir, configDir, venvDir, outcome);
                // Write PC jupyter/config.json (schema v2)
                WritePcJupyterConfig(installRoot, tsIp, pwFile, opt.Port, opt.Mode);
                ReportStep(outcome, "password", "Locked Jupyter password & isolated config", "PASS", pwStepSummary);
                saveCheckpointStep("password", true);

                // Step 6: Tray deployment, settings v2, Start Menu shortcut, and strict ACLs
                saveCheckpointStep("tray_and_acl", false);
                ReportStep(outcome, "tray_and_acl", "Tray deployment, settings v2, and strict ACLs", "RUN", "Stopping running Tray if needed and deploying Tray...");
                StopRunningBridgeForUpdate(installRoot);
                // Failures of the version before would keep the new one from starting Jupyter again by itself.
                TryDeleteFile(Path.Combine(trayDir, "failure_budget.json"));
                string trayBuildMethod;
                if (isResume && prevCompleted.Contains("tray_and_acl") &&
                    IsPayloadDeployedForCurrentCommit(installRoot) &&
                    File.Exists(Path.Combine(trayDir, "MuseBridgeTray.exe")))
                {
                    trayBuildMethod = "reused previously compiled binary (resumed)";
                }
                else
                {
                    trayBuildMethod = DeployTrayBinary(installRoot, trayDir);
                }
                if (opt.Mode == "sandbox") Directory.CreateDirectory(sandboxDir);
                WriteOrMergeTraySettings(installRoot, trayDir, opt, sandboxDir);
                CreateStartMenuShortcut(installRoot, opt.InteractiveUserProfile, opt.Mode);
                CleanupLegacyLaunchers(opt.InteractiveUserProfile, opt.InteractiveUserSid);
                ApplyStrictInstallAcls(installRoot, trayDir, configDir, venvDir, opt.Mode, opt.InteractiveUserSid);
                if (File.Exists(pwFile))
                    ApplyPasswordFileStrictAcl(pwFile, opt.InteractiveUserSid);
                ReportStep(outcome, "tray_and_acl", "Tray deployment, settings v2, and strict ACLs", "PASS",
                    "Tray deployed (" + trayBuildMethod + "), settings v2 written, strict " + opt.Mode + " ACLs applied.");
                saveCheckpointStep("tray_and_acl", true);

                // Step 7: Windows Firewall rules (MUST precede starting Jupyter externally!)
                saveCheckpointStep("firewall", false);
                ReportStep(outcome, "firewall", "Three Windows Firewall rules", "RUN", "Creating and verifying firewall rules...");
                ConfigureAndVerifyFirewallRules(opt.Port);
                ReportStep(outcome, "firewall", "Three Windows Firewall rules", "PASS", "All 3 firewall rules enabled on port " + opt.Port + ".");
                saveCheckpointStep("firewall", true);

                // Step 8: Scheduled tasks (Login, Boot, Watchdog)
                saveCheckpointStep("scheduled_tasks", false);
                ReportStep(outcome, "scheduled_tasks", "Scheduled tasks (Login, Boot, Watchdog)", "RUN", "Registering and verifying scheduled tasks...");
                ConfigureAndVerifyScheduledTasks(trayDir, opt);
                ReportStep(outcome, "scheduled_tasks", "Scheduled tasks (Login, Boot, Watchdog)", "PASS",
                    "Tasks registered with RunLevel=" + (opt.Mode == "sandbox" ? "Limited" : "Highest") + " for user " + opt.InteractiveUser + ".");
                saveCheckpointStep("scheduled_tasks", true);

                // Step 9: Start bridge & run check-all.py --json + Hidden-window audit
                saveCheckpointStep("verify_bridge", false);
                ReportStep(outcome, "verify_bridge", "Start bridge and run check-all", "RUN", "Starting Tray via MuseBridge-Login and verifying...");
                try { if (File.Exists(pausePath)) File.Delete(pausePath); } catch { }
                if (!opt.PreserveUserStoppedFlag)
                {
                    StartBridgeAndVerify(installRoot, venvDir, tsIp, opt.Port);
                    ReportStep(outcome, "verify_bridge", "Start bridge and run check-all", "PASS", "All check-all segments and Hidden-window audit passed.");
                }
                else
                {
                    ReportStep(outcome, "verify_bridge", "Start bridge and run check-all", "SKIP", "Preserved user_stopped.flag; bridge left stopped per user intent.");
                }
                saveCheckpointStep("verify_bridge", true);

                if (needsHandoff)
                {
                    cp.Phase = "handoff";
                    cp.CurrentStep = "cloud_handoff";
                    cp.NeedsHandoff = true;
                    cp.HandoffCompleted = false;
                    cp.LastError = "";
                    SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, true);
                }
                else
                {
                    SetupCheckpointStore.Clear(opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, installRoot, opt.PreviousInstallRootToClean);
                }
                outcome.Success = true;
                // Last, because going back to the old version after a failure needs all of these files.
                if (!string.IsNullOrEmpty(outcome.BackupDir)) RetireOldVersion(installRoot, venvDir, outcome.BackupDir, opt);
            }
            catch (Exception ex)
            {
                string safeMsg = MaskSecrets(ex.Message);
                outcome.Success = false;
                outcome.ErrorMessage = safeMsg;
                cp.Phase = "failed";
                cp.LastError = safeMsg;
                cp.BackupDir = outcome.BackupDir;
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, Directory.Exists(trayDir));

                for (int i = outcome.Steps.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(outcome.Steps[i].Status, "RUN", StringComparison.OrdinalIgnoreCase))
                    {
                        outcome.Steps[i].Status = "FAIL";
                        outcome.Steps[i].Detail = safeMsg;
                        break;
                    }
                }
                Log("INSTALL FAILED: " + safeMsg);
                if (!string.IsNullOrEmpty(outcome.BackupDir) && Directory.Exists(outcome.BackupDir) &&
                    !isOverwrite && effectiveAction != SetupAction.FreshInstall)
                {
                    Log("Attempting automatic rollback from backup: " + outcome.BackupDir);
                    outcome.Rollback = TryRollbackFromBackup(installRoot, trayDir, configDir, venvDir, outcome.BackupDir, opt) ? "done" : "partial";
                    // These steps were just undone. Resuming must redo them: otherwise a resumed password
                    // reset would find the restored old password and report it as the new one.
                    cp.CompletedSteps.RemoveAll(delegate(string s) { return Array.IndexOf(UndoneByRollback, s) >= 0; });
                    SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, Directory.Exists(trayDir));
                }
            }
            finally
            {
                try { if (File.Exists(pausePath)) File.Delete(pausePath); } catch { }
                outcome.ReportPath = Path.Combine(trayDir, "install-report.json");
                WriteInstallReport(outcome.ReportPath, opt, outcome);
            }

            return outcome;
        }

        public static int QueryBusyKernels(string installRoot)
        {
            try
            {
                if (string.IsNullOrEmpty(installRoot)) return 0;
                string py = Path.Combine(installRoot, @"jupyter-env\Scripts\python.exe");
                string script = Path.Combine(installRoot, @"jupyter\cleanup-kernels.py");
                string cfg = Path.Combine(installRoot, @"jupyter\config.json");
                if (!File.Exists(py) || !File.Exists(script) || !File.Exists(cfg)) return 0;
                string outJson;
                string errJson;
                int rc = RunHiddenStreams(py,
                    "\"" + script + "\" --dry-run --json --keep 5 --config \"" + cfg + "\"",
                    15000, out outJson, out errJson, null);
                if (rc != 0 || string.IsNullOrWhiteSpace(outJson)) return 0;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(outJson);
                if (d != null && d.ContainsKey("protected_busy"))
                    return Convert.ToInt32(d["protected_busy"]);
            }
            catch { }
            return 0;
        }

        string CreateExternalBackup(string installRoot, string trayDir, string userSid)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string parent = Path.GetDirectoryName(installRoot);
            string baseName = Path.GetFileName(installRoot);
            string backupDir = Path.Combine(parent ?? Path.GetTempPath(), baseName + "-backup-" + stamp);
            // A folder that is already there may belong to somebody who is waiting for the password.
            if (Directory.Exists(backupDir)) backupDir += "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            // Lock external backup directory ACL BEFORE copying any secrets (jupyter-password.txt / hashes).
            CreateClosedDirectory(backupDir);
            SetStrictDirectoryAcl(
                backupDir,
                new string[] { "S-1-5-18", "S-1-5-32-544" },
                !string.IsNullOrEmpty(userSid) ? new string[] { userSid } : null,
                null,
                null);

            string[] toCopy = new string[] {
                Path.Combine(trayDir, "MuseBridgeTray.settings.json"),
                Path.Combine(trayDir, "MuseBridgeTray.exe"),
                Path.Combine(trayDir, "jupyter-password.txt"),
                Path.Combine(trayDir, "install-state.json"),
                Path.Combine(trayDir, "failure_budget.json"),
                Path.Combine(installRoot, @"jupyter\config.json"),
                Path.Combine(installRoot, @"MuseBridge\JupyterConfig\jupyter_server_config.json"),
                Path.Combine(installRoot, @"MuseBridge\JupyterConfig\jupyter_server_config.py")
            };
            foreach (string src in toCopy)
            {
                if (!File.Exists(src)) continue;
                string rel = src.Substring(installRoot.Length).TrimStart('\\');
                string dst = Path.Combine(backupDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(src, dst, true);
            }
            return backupDir;
        }

        internal static InstallOptions BuildRestoredOptionsFromSettings(string settingsPath, InstallOptions fallbackOpt)
        {
            InstallOptions restored = new InstallOptions();
            restored.InstallRoot = fallbackOpt != null ? fallbackOpt.InstallRoot : @"C:\MuseUnleashed";
            restored.Mode = (fallbackOpt != null && !string.IsNullOrEmpty(fallbackOpt.Mode)) ? fallbackOpt.Mode : "full";
            restored.SandboxDir = fallbackOpt != null ? fallbackOpt.SandboxDir : "";
            restored.Port = (fallbackOpt != null && fallbackOpt.Port > 0) ? fallbackOpt.Port : 8888;
            restored.HasBootTask = fallbackOpt == null || fallbackOpt.HasBootTask;
            restored.InteractiveUser = fallbackOpt != null ? fallbackOpt.InteractiveUser : "";
            restored.InteractiveUserSid = fallbackOpt != null ? fallbackOpt.InteractiveUserSid : "";
            restored.InteractiveUserProfile = fallbackOpt != null ? fallbackOpt.InteractiveUserProfile : "";

            if (string.IsNullOrEmpty(settingsPath) || !File.Exists(settingsPath))
                return restored;

            try
            {
                string raw = File.ReadAllText(settingsPath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(raw);
                if (d == null) return restored;
                // When a valid prior settings file exists, missing Port/HasBootTask/SandboxDir keys
                // must revert to MuseBridge defaults rather than inheriting the failed new options.
                restored.Port = 8888;
                restored.HasBootTask = true;
                restored.SandboxDir = "";
                object v;
                if (d.TryGetValue("Mode", out v) && v != null && !string.IsNullOrWhiteSpace(v.ToString()))
                {
                    string m = v.ToString().Trim().ToLowerInvariant();
                    if (m == "full" || m == "sandbox") restored.Mode = m;
                }
                else if (!d.ContainsKey("SchemaVersion"))
                {
                    // Legacy v1 settings without Mode default to full.
                    restored.Mode = "full";
                }
                if (d.TryGetValue("Port", out v) && v != null && !(v is bool))
                {
                    int p;
                    if (int.TryParse(v.ToString(), out p) && p >= 1 && p <= 65535)
                        restored.Port = p;
                }
                if (d.TryGetValue("HasBootTask", out v) && v is bool)
                    restored.HasBootTask = (bool)v;
                if (d.TryGetValue("UserProfile", out v) && v != null && !string.IsNullOrWhiteSpace(v.ToString()))
                    restored.InteractiveUserProfile = v.ToString().Trim();
                if (d.TryGetValue("SandboxDir", out v) && v != null)
                    restored.SandboxDir = v.ToString().Trim();
            }
            catch { }
            return restored;
        }

        internal static readonly string[] UndoneByRollback = new string[] { "password", "tray_and_acl", "firewall", "scheduled_tasks", "verify_bridge" };

        // Returns true when every part of the previous installation could be restored.
        bool TryRollbackFromBackup(string installRoot, string trayDir, string configDir, string venvDir, string backupDir, InstallOptions currentOpt)
        {
            bool complete = true;
            try
            {
                Log("Rollback: stopping running bridge processes...");
                StopRunningBridgeForUpdate(installRoot);
            }
            catch (Exception ex)
            {
                complete = false;
                Log("Rollback step (stop bridge) error: " + ex.Message);
            }

            try
            {
                Log("Rollback: restoring backed-up files from " + backupDir);
                foreach (string file in Directory.GetFiles(backupDir, "*", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(backupDir.Length).TrimStart('\\');
                    string dst = Path.Combine(installRoot, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(file, dst, true);
                }
                // Remove a jupyter-password.txt that did not exist before.
                string pwFileCheck = Path.Combine(trayDir, "jupyter-password.txt");
                string backupPwFile = Path.Combine(backupDir, @"MuseBridge\Tray\jupyter-password.txt");
                if (!File.Exists(backupPwFile) && File.Exists(pwFileCheck))
                {
                    try { File.Delete(pwFileCheck); } catch { }
                }
                Log("Rollback: restored backed-up files.");
            }
            catch (Exception ex)
            {
                complete = false;
                Log("Rollback step (restore files) error: " + ex.Message);
            }

            string settingsPath = Path.Combine(trayDir, "MuseBridgeTray.settings.json");
            bool hasRestoredRuntime = File.Exists(settingsPath) || File.Exists(Path.Combine(trayDir, "MuseBridgeTray.exe"));
            if (!hasRestoredRuntime)
            {
                Log("Rollback: no prior MuseBridgeTray runtime or settings found in backup; skipping system-state re-registration.");
                return complete;
            }
            InstallOptions restoredOpt = BuildRestoredOptionsFromSettings(settingsPath, currentOpt);
            Log("Rollback: parsed restored state mode=" + restoredOpt.Mode + " port=" + restoredOpt.Port +
                " hasBootTask=" + restoredOpt.HasBootTask + " userProfile=" + restoredOpt.InteractiveUserProfile);

            try
            {
                ApplyStrictInstallAcls(installRoot, trayDir, configDir, venvDir, restoredOpt.Mode, restoredOpt.InteractiveUserSid);
                Log("Rollback: restored strict " + restoredOpt.Mode + " install ACLs.");
            }
            catch (Exception ex)
            {
                complete = false;
                Log("Rollback step (install ACLs) error: " + ex.Message);
            }

            string pwFile = Path.Combine(trayDir, "jupyter-password.txt");
            if (File.Exists(pwFile))
            {
                try
                {
                    ApplyPasswordFileStrictAcl(pwFile, restoredOpt.InteractiveUserSid);
                    Log("Rollback: restored strict ACL on jupyter-password.txt.");
                }
                catch (Exception ex)
                {
                    complete = false;
                    Log("Rollback step (password ACL) error: " + ex.Message);
                }
            }

            try
            {
                CreateStartMenuShortcut(installRoot, restoredOpt.InteractiveUserProfile, restoredOpt.Mode);
                Log("Rollback: restored Start Menu shortcut for mode=" + restoredOpt.Mode + ".");
            }
            catch (Exception ex)
            {
                complete = false;
                Log("Rollback step (Start Menu shortcut) error: " + ex.Message);
            }

            try
            {
                ConfigureAndVerifyFirewallRules(restoredOpt.Port);
                Log("Rollback: restored firewall rules on port " + restoredOpt.Port + ".");
            }
            catch (Exception ex)
            {
                complete = false;
                Log("Rollback step (firewall rules) error: " + ex.Message);
            }

            try
            {
                ConfigureAndVerifyScheduledTasks(trayDir, restoredOpt);
                Log("Rollback: restored scheduled tasks for mode=" + restoredOpt.Mode + " (HasBootTask=" + restoredOpt.HasBootTask + ").");
            }
            catch (Exception ex)
            {
                complete = false;
                Log("Rollback step (scheduled tasks) error: " + ex.Message);
            }

            try
            {
                string userStoppedFlag = Path.Combine(trayDir, "user_stopped.flag");
                if (!File.Exists(userStoppedFlag))
                {
                    string dummy;
                    RunHidden(WinTools.InSystem("schtasks.exe"), "/run /tn \"MuseBridge-Login\"", 10000, out dummy, null);
                    Log("Rollback: restarted MuseBridge-Login task.");
                }
                else
                {
                    Log("Rollback: user_stopped.flag present; bridge left stopped.");
                }
            }
            catch (Exception ex)
            {
                complete = false;
                Log("Rollback step (start bridge) error: " + ex.Message);
            }
            return complete;
        }

        void DeployVerifiedPayload(string installRoot)
        {
            string summary;
            if (!VerifyEmbeddedPayload(out summary))
                throw new InvalidOperationException("Cannot deploy payload: " + summary);
            Log(summary);

            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(PayloadResourceName))
            using (ZipArchive zip = new ZipArchive(s, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string rel = entry.FullName.Replace('/', '\\');
                    if (rel.Equals("payload-manifest.json", StringComparison.OrdinalIgnoreCase)) continue;
                    if (rel.StartsWith("_embedded\\", StringComparison.OrdinalIgnoreCase)) continue;
                    // Never overwrite user state files!
                    if (rel.Equals(@"jupyter\config.json", StringComparison.OrdinalIgnoreCase) ||
                        rel.EndsWith(".settings.json", StringComparison.OrdinalIgnoreCase) ||
                        rel.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    string dst = Path.Combine(installRoot, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    string tmp = dst + ".tmp";
                    using (Stream es = entry.Open())
                    using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                        es.CopyTo(fs);
                    if (File.Exists(dst)) File.Delete(dst);
                    File.Move(tmp, dst);
                }
            }
            foreach (string rel in RetiredFiles) TryDeleteFile(Path.Combine(installRoot, rel));
            File.WriteAllText(Path.Combine(installRoot, @"MuseBridge\build-commit.txt"), BuildInfo.CommitSha + "\n", new UTF8Encoding(false));
        }

        string EnsureNativePython(string interactiveUserProfile)
        {
            string found = FindNativePython311(interactiveUserProfile);
            if (!string.IsNullOrEmpty(found)) return found;

            Log("Native Python 3.11+ not found; downloading official installer from " + PythonDownloadUrl);
            string outText = "";
            int rc = -1;
            string folder = CreateDownloadFolder();
            try
            {
                string installer = Path.Combine(folder, "python-installer.exe");
                DownloadAndVerifySignature(PythonDownloadUrl, installer, "Python Software Foundation");
                // InstallAllUsers=1 places Python under C:\Program Files\Python312 so it is accessible
                // to the interactive desktop user even when Setup was elevated via a separate admin account.
                rc = RunHidden(installer, "/quiet InstallAllUsers=1 PrependPath=1 Include_test=0 Include_doc=0", 600000, out outText, null);
            }
            finally { TryDeleteDir(folder); }
            if (rc != 0)
                throw new InvalidOperationException("Official Python silent install failed (exit " + rc + "): " + outText);

            found = FindNativePython311(interactiveUserProfile);
            if (string.IsNullOrEmpty(found))
                throw new InvalidOperationException("Python installed but native Python 3.11+ executable could not be located.");
            return found;
        }

        static bool IsAllowedPythonCandidate(string path, string normUserProfile)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string p = path.Trim();
            if (p.IndexOf("anaconda", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.IndexOf("miniconda", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (p.StartsWith(@"C:\Users\", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(normUserProfile)) return false;
                if (!p.StartsWith(normUserProfile + "\\", StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        static void AddPythonDirsDescending(List<string> candidates, string baseDir)
        {
            if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir)) return;
            try
            {
                string[] dirs = Directory.GetDirectories(baseDir, "Python3*");
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                Array.Reverse(dirs);
                foreach (string d in dirs)
                {
                    candidates.Add(Path.Combine(d, "python.exe"));
                }
            }
            catch { }
        }

        static void AddRegistryPythonCandidates(List<string> candidates, RegistryKey rootKey, string normUserProfile, bool filterUserProfile)
        {
            try
            {
                using (RegistryKey pyCore = rootKey.OpenSubKey(@"SOFTWARE\Python\PythonCore"))
                {
                    if (pyCore == null) return;
                    string[] versions = pyCore.GetSubKeyNames();
                    Array.Sort(versions, StringComparer.OrdinalIgnoreCase);
                    Array.Reverse(versions);
                    foreach (string ver in versions)
                    {
                        try
                        {
                            using (RegistryKey ip = pyCore.OpenSubKey(ver + @"\InstallPath"))
                            {
                                if (ip == null) continue;
                                object exeObj = ip.GetValue("ExecutablePath");
                                string exePath = exeObj != null ? exeObj.ToString().Trim() : "";
                                if (string.IsNullOrEmpty(exePath))
                                {
                                    object defObj = ip.GetValue(null);
                                    if (defObj != null)
                                    {
                                        string dirPath = defObj.ToString().Trim();
                                        if (!string.IsNullOrEmpty(dirPath))
                                            exePath = Path.Combine(dirPath, "python.exe");
                                    }
                                }
                                if (string.IsNullOrEmpty(exePath)) continue;
                                if (!filterUserProfile || IsAllowedPythonCandidate(exePath, normUserProfile))
                                    candidates.Add(exePath);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        internal static string FindNativePython311(string interactiveUserProfile)
        {
            string normProfile = "";
            if (!string.IsNullOrWhiteSpace(interactiveUserProfile))
            {
                try { normProfile = Path.GetFullPath(interactiveUserProfile.Trim()).TrimEnd('\\'); }
                catch { normProfile = interactiveUserProfile.Trim().TrimEnd('\\'); }
            }

            List<string> candidates = new List<string>();
            // 1. All-users Program Files installs (readable even under separate-admin elevation)
            AddPythonDirsDescending(candidates, @"C:\Program Files");
            // 2. Interactive user's local Python installs
            if (!string.IsNullOrEmpty(normProfile))
                AddPythonDirsDescending(candidates, Path.Combine(normProfile, @"AppData\Local\Programs\Python"));
            // 3. HKLM PythonCore registry entries
            AddRegistryPythonCandidates(candidates, Registry.LocalMachine, normProfile, false);
            // 4. HKCU PythonCore registry entries (only if belonging to interactive user)
            AddRegistryPythonCandidates(candidates, Registry.CurrentUser, normProfile, true);
            // 5. py.exe launcher fallback (stdout only, no PowerShell / CLIXML)
            try
            {
                string pyOut;
                string pyErr;
                string launcher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "py.exe");
                int pyRc = RunHiddenStreams(launcher, "-3 -c \"import sys; print(sys.executable)\"", 10000, out pyOut, out pyErr, null);
                if (pyRc == 0 && !string.IsNullOrWhiteSpace(pyOut))
                {
                    foreach (string rawLine in pyOut.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string pt = rawLine.Trim();
                        if (IsAllowedPythonCandidate(pt, normProfile))
                        {
                            candidates.Add(pt);
                            break;
                        }
                    }
                }
            }
            catch { }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in candidates)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string cand = raw.Trim();
                if (!seen.Add(cand)) continue;
                if (!IsAllowedPythonCandidate(cand, normProfile)) continue;
                if (!File.Exists(cand)) continue;

                string verOut;
                string verErr;
                int rc = RunHiddenStreams(
                    cand,
                    "-c \"import sys; ok = (sys.version_info >= (3, 11)) and ('anaconda' not in sys.base_prefix.lower()) and ('miniconda' not in sys.base_prefix.lower()); print('OK' if ok else 'NO')\"",
                    10000, out verOut, out verErr, null);
                if (rc == 0 && string.Equals((verOut ?? "").Trim(), "OK", StringComparison.Ordinal))
                    return cand;
            }
            return null;
        }

        // Between checking a download and starting it nobody may exchange the file. The normal folder for
        // temporary files is open to every program of the user, so use one that only administrators can change.
        static string CreateDownloadFolder()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "MuseUnleashed-setup-" + Guid.NewGuid().ToString("N"));
            CreateClosedDirectory(dir);
            return dir;
        }

        void DownloadAndVerifySignature(string url, string destPath, string expectedPublisher)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            using (WebClient wc = new WebClient())
                wc.DownloadFile(url, destPath);

            string ps =
                "$sig = Get-AuthenticodeSignature -LiteralPath '" + destPath.Replace("'", "''") + "'; " +
                "if ($sig.Status -ne 'Valid') { Write-Output ('INVALID:' + $sig.Status); exit 1 }; " +
                "$subj = $sig.SignerCertificate.Subject; " +
                "if ($subj -notlike '*" + expectedPublisher.Replace("'", "''") + "*') { Write-Output ('WRONG_PUB:' + $subj); exit 2 }; " +
                "Write-Output ('OK:' + $subj)";
            string sigOut;
            string sigErr;
            int rc = RunPsHidden(ps, 30000, out sigOut, out sigErr);
            if (rc != 0)
            {
                try { File.Delete(destPath); } catch { }
                string detail = (sigOut + " " + sigErr).Trim();
                throw new InvalidOperationException("Authenticode signature verification failed for " + url + ": " + detail);
            }
            Log("Verified Authenticode signature: " + sigOut.Trim());
        }

        static bool Is(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        internal virtual string EnsureTailscaleReady()
        {
            string tsExe = @"C:\Program Files\Tailscale\tailscale.exe";
            string dummy;
            if (!File.Exists(tsExe))
            {
                Log("Tailscale not found; downloading official MSI from " + TailscaleDownloadUrl);
                string folder = CreateDownloadFolder();
                try
                {
                    string msi = Path.Combine(folder, "tailscale.msi");
                    DownloadAndVerifySignature(TailscaleDownloadUrl, msi, "Tailscale Inc.");
                    int rc = RunHidden(WinTools.InSystem("msiexec.exe"), "/i \"" + msi + "\" /qn /norestart", 300000, out dummy, null);
                    if (rc != 0 && rc != 3010)
                        throw new InvalidOperationException("Tailscale MSI install failed (exit " + rc + "): " + dummy);
                }
                finally { TryDeleteDir(folder); }
            }
            if (!File.Exists(tsExe))
                throw new InvalidOperationException("Tailscale executable not found after install at " + tsExe);

            string sc = WinTools.InSystem("sc.exe");
            RunHidden(sc, "config Tailscale start= auto", 15000, out dummy, null);
            return ConnectTailscale(
                delegate(string args, int timeoutMs) { return HiddenProgram.Run(tsExe, args, timeoutMs); },
                delegate { HiddenProgram.Run(sc, "start Tailscale", 20000); },
                delegate(string url) { Process.Start(url); },
                Log, Thread.Sleep);
        }

        // Connects this PC to Tailscale and returns its address there. Everything outside of this program comes
        // in as a function, so tests can play through every situation without touching the real Tailscale.
        internal static string ConnectTailscale(Func<string, int, ProgramResult> tailscale, Action startService,
            Action<string> openBrowser, Action<string> log, Action<int> wait)
        {
            string state = "", authUrl = "";
            bool online = false;
            Func<bool> ask = delegate
            {
                string json = tailscale("status --json --peers=false", 15000).Output;
                return TryParseTailscaleStatus(json, out state, out online, out authUrl) && state.Length > 0;
            };
            // A service that was started just now first answers "NoState" and "Starting", even when the user
            // signed in long ago. Taking that for "signed out" would send the user to the sign-in page again.
            Func<bool> settled = delegate { return ask() && !Is(state, "NoState") && !Is(state, "Starting"); };
            if (!settled())
            {
                startService();
                for (int i = 0; i < 20 && !settled(); i++) wait(1000);
            }
            if (Is(state, "Stopped"))
            {
                // Without any option this only connects. With one, Tailscale refuses as soon as the user has
                // other settings of their own, such as an exit node.
                log("Tailscale is stopped; running tailscale up...");
                tailscale("up", 30000);
                ask();
            }
            if (Is(state, "NeedsLogin") || Is(state, "NoState"))
            {
                log("Tailscale requires sign-in. Starting Tailscale login flow (complete sign-in in browser)...");
                Thread login = new Thread((ThreadStart)delegate { tailscale("login", 185000); });
                login.IsBackground = true;
                login.Start();
                bool browserOpened = false;
                for (int waited = 0; waited < 180000; waited += 1500)
                {
                    wait(1500);
                    if (!ask()) continue;
                    if (Is(state, "Running") && online) break;
                    if (browserOpened || !authUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        log("Tailscale AuthURL available; opening browser for sign-in.");
                        openBrowser(authUrl);
                        browserOpened = true;
                    }
                    catch (System.ComponentModel.Win32Exception ex) { log("The browser did not open: " + ex.Message); }
                }
            }
            tailscale("set --unattended=true", 15000);
            foreach (string line in tailscale("ip -4", 10000).Output.Split('\n'))
                if (PairingServer.IsTailscaleIPv4(line.Trim())) return line.Trim();
            throw new InvalidOperationException("Tailscale is not connected or did not return a 100.64.0.0/10 IPv4 address. Sign in to Tailscale and re-run Setup.");
        }

        // ==================== UPGRADING THE OLDER MuseForWindows ====================
        // The older project was installed by hand. Since December 25, 2026 it keeps the settings of its Jupyter
        // here, before that they were in the user's own .jupyter folder.
        const string OldJupyterHome = @"MuseBridge\Tray\jupyter-home";

        internal static bool HasPasswordHash(string settingsFile)
        {
            try
            {
                Dictionary<string, object> all = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(settingsFile, Encoding.UTF8).TrimStart('\uFEFF')) as Dictionary<string, object>;
                if (all == null) return false;
                foreach (string[] place in new string[][] {
                    new string[] { "IdentityProvider", "hashed_password" }, new string[] { "PasswordIdentityProvider", "hashed_password" },
                    new string[] { "ServerApp", "password" }, new string[] { "NotebookApp", "password" } })
                {
                    object section, value;
                    Dictionary<string, object> d = all.TryGetValue(place[0], out section) ? section as Dictionary<string, object> : null;
                    if (d != null && d.TryGetValue(place[1], out value) && !string.IsNullOrEmpty(value as string)) return true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return false;
        }

        // The settings file with the password that the old version's Jupyter used, or "". The order is the one
        // the old version followed itself. The user's own .jupyter folder can hold another password.
        internal static string FindOldPasswordSettings(string installRoot, string userProfile)
        {
            List<string> places = new List<string> { Path.Combine(installRoot, OldJupyterHome, @"config\jupyter_server_config.json") };
            if (!string.IsNullOrEmpty(userProfile)) places.Add(Path.Combine(userProfile, @".jupyter\jupyter_server_config.json"));
            foreach (string file in places)
                if (File.Exists(file) && HasPasswordHash(file)) return file;
            return "";
        }

        // The old version let the user keep jupyter-password.txt anywhere and noted the place in config.json.
        internal static string ReadPasswordKeptElsewhere(string installRoot)
        {
            try
            {
                Dictionary<string, object> config = new JavaScriptSerializer().DeserializeObject(
                    File.ReadAllText(Path.Combine(installRoot, @"jupyter\config.json"), Encoding.UTF8).TrimStart('\uFEFF')) as Dictionary<string, object>;
                object value;
                string file = config != null && config.TryGetValue("password_file", out value) ? Environment.ExpandEnvironmentVariables((value as string ?? "").Trim()) : "";
                if (file.Length > 0 && Path.IsPathRooted(file) && File.Exists(file) && new FileInfo(file).Length < 4096)
                    return File.ReadAllText(file, Encoding.UTF8).TrimStart('\uFEFF').Trim();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (NotSupportedException) { }
            return "";
        }

        // Puts away what only the old version used. The new version already works by now, so a problem here is
        // noted and nothing more.
        void RetireOldVersion(string installRoot, string venvDir, string backupDir, InstallOptions opt)
        {
            ProgramResult r = HiddenProgram.Run(Path.Combine(venvDir, @"Scripts\python.exe"),
                "\"" + Path.Combine(installRoot, @"scripts\retire-old-version.py") + "\" --install-root \"" + installRoot + "\" --backup \"" + backupDir +
                "\" --user-profile \"" + (opt.InteractiveUserProfile ?? "").TrimEnd('\\') + "\" --user-sid \"" + opt.InteractiveUserSid + "\"", 60000);
            foreach (string line in (r.Output + r.Errors).Split('\n'))
                if (line.Trim().Length > 0) Log("Old version: " + line.Trim());
            if (r.ExitCode != 0) Log("Old version: some files may still be there (exit " + r.ExitCode + ")");
        }

        internal virtual void EnsureVenvAndJupyter(string pythonExe, string venvDir)
        {
            string venvPy = Path.Combine(venvDir, @"Scripts\python.exe");
            string venvJup = Path.Combine(venvDir, @"Scripts\jupyter.exe");
            string outText;
            if (File.Exists(venvPy) && RunHidden(venvPy, "-c \"import sys\"", 30000, out outText, null) != 0)
            {
                Log("The Python that jupyter-env was made from is gone; making a new environment. " + outText.Trim());
                TryDeleteDir(venvDir);
            }
            if (!File.Exists(venvPy))
            {
                int rc = RunHidden(pythonExe, "-m venv \"" + venvDir + "\"", 180000, out outText, null);
                if (rc != 0 || !File.Exists(venvPy))
                    throw new InvalidOperationException("Failed to create Python venv: " + outText);
            }
            int rcPip = RunHidden(venvPy, "-m pip install --quiet --upgrade pip", 240000, out outText, null);
            if (rcPip != 0) Log("pip upgrade warning (non-fatal): " + outText);

            int rcJ = RunHidden(venvPy, "-m pip install --quiet \"jupyterlab>=4\" ipykernel", 600000, out outText, null);
            if (rcJ != 0 || !File.Exists(venvJup))
                throw new InvalidOperationException("Failed to install jupyterlab/ipykernel in venv: " + outText);

            int rcK = RunHidden(venvPy, "-m ipykernel install --prefix \"" + venvDir + "\" --name python3", 60000, out outText, null);
            if (rcK != 0)
                throw new InvalidOperationException("Failed to register native python3 kernelspec: " + outText);
        }

        void RunBuildJupyterConfig(string venvDir, string configDir, string mode, string plaintextPassword, bool preserveHash, string importHashFrom, bool allowLegacyShort)
        {
            string venvPy = Path.Combine(venvDir, @"Scripts\python.exe");
            string builder = Path.Combine(configDir, "build_jupyter_config.py");
            StringBuilder argSb = new StringBuilder();
            argSb.Append("\"").Append(builder).Append("\" --config-dir \"").Append(configDir).Append("\" --mode ").Append(mode);
            string stdinText = null;
            if (!string.IsNullOrEmpty(plaintextPassword))
            {
                argSb.Append(" --password-stdin");
                if (allowLegacyShort) argSb.Append(" --allow-legacy-short");
                stdinText = plaintextPassword;
            }
            else
            {
                if (preserveHash) argSb.Append(" --preserve-hash");
                if (!string.IsNullOrEmpty(importHashFrom)) argSb.Append(" --import-hash-from \"").Append(importHashFrom).Append("\"");
            }
            string outText;
            int rc = RunHidden(venvPy, argSb.ToString(), 30000, out outText, stdinText);
            if (rc != 0)
                throw new InvalidOperationException("Failed to build isolated JupyterConfig: " + outText);
        }

        // Makes a new password, or keeps the one that is in use. Returns what to tell in the log.
        string SetUpPassword(InstallOptions opt, SetupAction effectiveAction, bool resumed, string installRoot, string trayDir, string configDir, string venvDir, InstallOutcome outcome)
        {
            string pwFile = Path.Combine(trayDir, "jupyter-password.txt");
            string isolatedJson = Path.Combine(configDir, "jupyter_server_config.json");
            string legacyJupyterJson = FindOldPasswordSettings(installRoot, opt.InteractiveUserProfile);
            bool needGeneratePw = (effectiveAction == SetupAction.FreshInstall ||
                effectiveAction == SetupAction.FreshOverwrite ||
                effectiveAction == SetupAction.RotatePassword);
            string activePassword = "";
            string pwStepSummary = "";
            bool reusedResumedPassword = false;

            if (resumed && needGeneratePw && File.Exists(pwFile) && File.Exists(isolatedJson))
            {
                try
                {
                    string existingPw = File.ReadAllText(pwFile, Encoding.UTF8).TrimStart('\uFEFF').Trim();
                    if (existingPw.Length >= 32)
                    {
                        WritePasswordFileStrictAcl(pwFile, existingPw, opt.InteractiveUserSid);
                        VerifyPasswordHashMatches(venvDir, configDir, pwFile);
                        activePassword = existingPw;
                        outcome.PasswordIsLocked = true;
                        outcome.PasswordPreservedWithoutPlaintext = false;
                        outcome.PasswordStatusNote = "";
                        pwStepSummary = "Verified previously generated 36-char locked password (resumed).";
                        reusedResumedPassword = true;
                    }
                }
                catch (Exception resPwEx)
                {
                    Log("Could not reuse previous resumed password (" + MaskSecrets(resPwEx.Message) + "); generating a fresh locked password.");
                    reusedResumedPassword = false;
                }
            }

            if (!reusedResumedPassword && needGeneratePw)
            {
                activePassword = GenerateLockedPassword(36);
                outcome.PasswordIsLocked = true;
                outcome.PasswordPreservedWithoutPlaintext = false;
                outcome.PasswordStatusNote = "";
                WritePasswordFileStrictAcl(pwFile, activePassword, opt.InteractiveUserSid);
                RunBuildJupyterConfig(venvDir, configDir, opt.Mode, activePassword, false, null, false);
                VerifyPasswordHashMatches(venvDir, configDir, pwFile);
                pwStepSummary = "Generated 36-char locked password and verified hash match.";
            }
            else if (!reusedResumedPassword)
            {
                // Update / Repair / SwitchMode / legacy migration: NEVER silently regenerate a password!
                bool hasLegacyJson = legacyJupyterJson.Length > 0;
                // An upgrade that failed earlier may have left our settings next to the old version, which went on
                // working and may have got another password since.
                bool hasIsolated = File.Exists(isolatedJson) && !(hasLegacyJson && Preflight.IsOldVersion(installRoot));
                if (!File.Exists(pwFile) && !hasIsolated)
                {
                    string elsewhere = ReadPasswordKeptElsewhere(installRoot);
                    if (elsewhere.Length > 0) WritePasswordFileStrictAcl(pwFile, elsewhere, opt.InteractiveUserSid);
                }
                if (File.Exists(pwFile) && !hasIsolated && hasLegacyJson)
                {
                    // The old Jupyter used the hash, so that is the password Muse knows. A file that does not
                    // match was left over from an earlier password.
                    RunBuildJupyterConfig(venvDir, configDir, opt.Mode, null, false, legacyJupyterJson, false);
                    hasIsolated = true;
                    if (!PasswordHashMatches(venvDir, configDir, pwFile))
                    {
                        Log("jupyter-password.txt does not belong to the password that is in use; it stays in the backup only.");
                        File.Delete(pwFile);
                    }
                }
                bool hasPwFile = File.Exists(pwFile);

                if (hasPwFile)
                {
                    activePassword = File.ReadAllText(pwFile, Encoding.UTF8).TrimStart('\uFEFF').Trim();
                    if (string.IsNullOrEmpty(activePassword))
                        throw new InvalidOperationException("Existing jupyter-password.txt is empty. Re-run Setup and choose Reset Connection Password explicitly.");
                    outcome.PasswordIsLocked = activePassword.Length >= 32;
                    outcome.PasswordPreservedWithoutPlaintext = false;
                    WritePasswordFileStrictAcl(pwFile, activePassword, opt.InteractiveUserSid);
                    if (hasIsolated)
                    {
                        try
                        {
                            RunBuildJupyterConfig(venvDir, configDir, opt.Mode, null, true, hasLegacyJson ? legacyJupyterJson : null, false);
                        }
                        catch (Exception isoEx)
                        {
                            Log("Isolated jupyter_server_config.json did not contain a valid hash (" + isoEx.Message + "); rebuilding hash from preserved jupyter-password.txt.");
                            RunBuildJupyterConfig(venvDir, configDir, opt.Mode, activePassword, false, null, true);
                        }
                    }
                    else
                    {
                        RunBuildJupyterConfig(venvDir, configDir, opt.Mode, activePassword, false, null, true);
                    }
                    VerifyPasswordHashMatches(venvDir, configDir, pwFile);
                    if (!outcome.PasswordIsLocked)
                    {
                        outcome.PasswordStatusNote =
                            "Preserved existing legacy password (<32 chars) — it is NOT installer-locked. " +
                            "Cloud login remains connected; choose Reset Connection Password anytime to upgrade to a 36-char locked password.";
                        Log("WARNING: " + outcome.PasswordStatusNote);
                        pwStepSummary = outcome.PasswordStatusNote;
                    }
                    else
                    {
                        outcome.PasswordStatusNote = "";
                        pwStepSummary = "Preserved existing locked password and verified hash match.";
                    }
                }
                else
                {
                    // PC plaintext jupyter-password.txt was removed (e.g. intentionally deleted after Cloud Handoff,
                    // or legacy install storing only a hash in ~/.jupyter/jupyter_server_config.json).
                    activePassword = "";
                    outcome.PasswordIsLocked = false;
                    outcome.PasswordPreservedWithoutPlaintext = true;
                    if (hasIsolated)
                    {
                        RunBuildJupyterConfig(venvDir, configDir, opt.Mode, null, true, hasLegacyJson ? legacyJupyterJson : null, false);
                    }
                    else if (hasLegacyJson)
                    {
                        RunBuildJupyterConfig(venvDir, configDir, opt.Mode, null, false, legacyJupyterJson, false);
                    }
                    else
                    {
                        throw new InvalidOperationException(
                            "No existing Jupyter password hash found in isolated JupyterConfig or legacy ~/.jupyter/jupyter_server_config.json, " +
                            "and PC jupyter-password.txt is absent. Setup refuses to silently generate a new password that could disconnect cloud Muse. " +
                            "Re-run Setup and explicitly choose Reset Connection Password to generate a new 36-char locked password.");
                    }
                    outcome.PasswordStatusNote =
                        "Preserved existing Jupyter password hash while PC plaintext jupyter-password.txt is absent " +
                        "(not installer-locked; cloud login remains connected). Re-run Setup and choose Reset Connection Password anytime to generate a new 36-char locked password.";
                    Log("INFO: " + outcome.PasswordStatusNote);
                    pwStepSummary = outcome.PasswordStatusNote;
                }
            }
            outcome.GeneratedOrCurrentPassword = activePassword;
            return pwStepSummary;
        }

        static ProgramResult CheckPasswordHash(string venvDir, string configDir, string pwFile)
        {
            return HiddenProgram.Run(Path.Combine(venvDir, @"Scripts\python.exe"),
                "\"" + Path.Combine(configDir, "build_jupyter_config.py") + "\" --config-dir \"" + configDir + "\" --mode full --verify-password-file \"" + pwFile + "\"", 30000);
        }

        void VerifyPasswordHashMatches(string venvDir, string configDir, string pwFile)
        {
            ProgramResult r = CheckPasswordHash(venvDir, configDir, pwFile);
            if (r.ExitCode != 0)
                throw new InvalidOperationException("Jupyter password hash verification failed: " + r.Output + r.Errors);
        }

        // Only "does not match" is an answer here. Anything else means that the check itself did not work.
        static bool PasswordHashMatches(string venvDir, string configDir, string pwFile)
        {
            ProgramResult r = CheckPasswordHash(venvDir, configDir, pwFile);
            if (r.ExitCode == 0) return true;
            if (r.Errors.Contains("does not match")) return false;
            throw new InvalidOperationException("Could not check the Jupyter password: " + r.Errors);
        }

        static SecurityIdentifier TryParseSid(string sid)
        {
            if (string.IsNullOrWhiteSpace(sid)) return null;
            try { return new SecurityIdentifier(sid.Trim()); }
            catch { return null; }
        }

        // ==================== KEEPING OTHER WINDOWS ACCOUNTS OUT ====================
        // On many PCs every Windows account may create folders directly under C:\ and change what is in new
        // ones. Setup runs programs from the install folder as administrator, so a new installation refuses
        // files that another account put there first, and closes the folder before anything goes in.
        const string ForeignFolderError = "The install folder contains files from another Windows account: ";
        const string AdministratorsSid = "S-1-5-32-544";

        internal static HashSet<string> TrustedOwners(string interactiveUserSid)
        {
            HashSet<string> sids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            sids.Add("S-1-5-18"); // SYSTEM
            sids.Add(AdministratorsSid);
            sids.Add("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"); // TrustedInstaller
            using (WindowsIdentity me = WindowsIdentity.GetCurrent()) sids.Add(me.User.Value);
            if (!string.IsNullOrEmpty(interactiveUserSid)) sids.Add(interactiveUserSid);
            return sids;
        }

        // Returns the first file or folder that belongs to somebody else, or null. The workspace is skipped:
        // Setup runs nothing from it.
        internal static string FindForeignItem(string root, string workspace, HashSet<string> trustedOwners)
        {
            if (!Directory.Exists(root)) return null;
            Stack<string> folders = new Stack<string>();
            folders.Push(root);
            while (folders.Count > 0)
            {
                string folder = folders.Pop();
                try
                {
                    if (!IsOwnedBy(Directory.GetAccessControl(folder, AccessControlSections.Owner), trustedOwners)) return folder;
                    // A link leads somewhere else; what matters here is who made it.
                    if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (string file in Directory.GetFiles(folder))
                        if (!IsOwnedBy(File.GetAccessControl(file, AccessControlSections.Owner), trustedOwners)) return file;
                    foreach (string sub in Directory.GetDirectories(folder))
                        if (!string.Equals(sub, workspace, StringComparison.OrdinalIgnoreCase)) folders.Push(sub);
                }
                catch (UnauthorizedAccessException) { return folder; }
                catch (PathTooLongException) { }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            return null;
        }

        static bool IsOwnedBy(ObjectSecurity security, HashSet<string> trustedOwners)
        {
            IdentityReference owner = security.GetOwner(typeof(SecurityIdentifier));
            return owner != null && trustedOwners.Contains(owner.Value);
        }

        internal static void CloseNewInstallRoot(string installRoot, string mode, string userSid)
        {
            // Closed already, by an earlier installation.
            if (Directory.GetAccessControl(installRoot, AccessControlSections.Access).AreAccessRulesProtected) return;
            string[] admins = new string[] { "S-1-5-18", AdministratorsSid };
            if (string.Equals(mode, "sandbox", StringComparison.OrdinalIgnoreCase))
                SetStrictDirectoryAcl(installRoot, admins, !string.IsNullOrEmpty(userSid) ? new string[] { userSid } : null, null, null);
            else
                SetStrictDirectoryAcl(installRoot, admins, null, new string[] { "S-1-5-32-545" }, null);
        }

        // Owners may change permissions whenever they like, so what Setup locks belongs to Administrators.
        // Only an elevated process can hand something over; the tests run without elevation.
        static void HandOverToAdministrators(ObjectSecurity security)
        {
            if (Preflight.IsCurrentProcessAdmin()) security.SetOwner(new SecurityIdentifier(AdministratorsSid));
        }

        internal static void SetStrictDirectoryAcl(
            string dirPath,
            string[] fullControlSids,
            string[] modifySids,
            string[] readExecuteSids,
            string[] readSids)
        {
            // Constructing a brand-new DirectorySecurity with SetAccessRuleProtection(true, false)
            // atomically strips BOTH inherited ACEs AND any stale explicit ACEs (for example,
            // BUILTIN\Users from a prior Full install or user Modify from a prior Sandbox install).
            DirectorySecurity ds = new DirectorySecurity();
            ds.SetAccessRuleProtection(true, false);
            InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            if (fullControlSids != null)
            {
                foreach (string s in fullControlSids)
                {
                    SecurityIdentifier sid = TryParseSid(s);
                    if (sid != null)
                        ds.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                }
            }
            if (modifySids != null)
            {
                foreach (string s in modifySids)
                {
                    SecurityIdentifier sid = TryParseSid(s);
                    if (sid != null)
                        ds.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Modify | FileSystemRights.Synchronize, inh, PropagationFlags.None, AccessControlType.Allow));
                }
            }
            if (readExecuteSids != null)
            {
                foreach (string s in readExecuteSids)
                {
                    SecurityIdentifier sid = TryParseSid(s);
                    if (sid != null)
                        ds.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, inh, PropagationFlags.None, AccessControlType.Allow));
                }
            }
            if (readSids != null)
            {
                foreach (string s in readSids)
                {
                    SecurityIdentifier sid = TryParseSid(s);
                    if (sid != null)
                        ds.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Read | FileSystemRights.Synchronize, inh, PropagationFlags.None, AccessControlType.Allow));
                }
            }
            HandOverToAdministrators(ds);
            Directory.SetAccessControl(dirPath, ds);
        }

        internal static void SetStrictFileAcl(
            string filePath,
            string[] fullControlSids,
            string[] modifySids,
            string[] readSids)
        {
            FileSecurity fs = new FileSecurity();
            fs.SetAccessRuleProtection(true, false);
            if (fullControlSids != null)
            {
                foreach (string s in fullControlSids)
                {
                    SecurityIdentifier sid = TryParseSid(s);
                    if (sid != null)
                        fs.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
                }
            }
            if (modifySids != null)
            {
                foreach (string s in modifySids)
                {
                    SecurityIdentifier sid = TryParseSid(s);
                    if (sid != null)
                        fs.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Modify | FileSystemRights.Synchronize, AccessControlType.Allow));
                }
            }
            if (readSids != null)
            {
                foreach (string s in readSids)
                {
                    SecurityIdentifier sid = TryParseSid(s);
                    if (sid != null)
                        fs.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Read | FileSystemRights.Synchronize, AccessControlType.Allow));
                }
            }
            HandOverToAdministrators(fs);
            File.SetAccessControl(filePath, fs);
        }

        internal static void ApplyPasswordFileStrictAcl(string pwFile, string userSid)
        {
            try
            {
                SetStrictFileAcl(
                    pwFile,
                    new string[] { "S-1-5-18", "S-1-5-32-544" },
                    !string.IsNullOrEmpty(userSid) ? new string[] { userSid } : null,
                    null);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to set strict ACL on jupyter-password.txt: " + ex.Message, ex);
            }
        }

        void WritePasswordFileStrictAcl(string pwFile, string password, string userSid)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pwFile));
            // Create/lock ACL BEFORE writing plaintext bytes so there is no readable TOCTOU window.
            // Grant interactive user Modify (M) so they can also delete the plaintext copy cleanly if desired.
            if (!File.Exists(pwFile))
            {
                using (FileStream fs = new FileStream(pwFile, FileMode.Create, FileAccess.Write, FileShare.None)) { }
            }
            ApplyPasswordFileStrictAcl(pwFile, userSid);
            File.WriteAllText(pwFile, password + "\n", new UTF8Encoding(false));
        }

        void WritePcJupyterConfig(string installRoot, string tsIp, string pwFile, int port, string mode)
        {
            string cfgPath = Path.Combine(installRoot, @"jupyter\config.json");
            WriteJsonFile(cfgPath, new Dictionary<string, object>
            {
                { "schema_version", 2 },
                { "host", tsIp },
                { "password_file", pwFile },
                { "ports", new int[] { port } },
                { "device_name", Environment.MachineName },
                { "mode", mode },
                { "updated_at_utc", DateTime.UtcNow.ToString("o") }
            });
        }

        // Does a program belong to this Python environment? A program that only has one of its files open, such
        // as an editor, does not.
        internal static bool RunsFrom(string venv, string name, string exe, string command)
        {
            string inside = venv.TrimEnd('\\') + "\\";
            if (exe != null && exe.StartsWith(inside, StringComparison.OrdinalIgnoreCase)) return true;
            // An environment runs the Python it was made from, so only the command tells where that belongs.
            return name != null && name.StartsWith("python", StringComparison.OrdinalIgnoreCase) &&
                command != null && command.IndexOf(inside, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Stops the app first, because it would start Jupyter again, and then everything that runs from the
        // Python environment of this installation.
        internal virtual void StopRunningBridgeForUpdate(string installRoot)
        {
            foreach (Process p in Process.GetProcessesByName("MuseBridgeTray")) StopProcess(p);
            string venv = Path.Combine(installRoot, "jupyter-env");
            try
            {
                using (ManagementObjectSearcher all = new ManagementObjectSearcher("SELECT ProcessId, Name, ExecutablePath, CommandLine FROM Win32_Process"))
                using (ManagementObjectCollection found = all.Get())
                    foreach (ManagementObject o in found)
                        using (o)
                        {
                            if (!RunsFrom(venv, o["Name"] as string, o["ExecutablePath"] as string, o["CommandLine"] as string)) continue;
                            try { StopProcess(Process.GetProcessById(Convert.ToInt32(o["ProcessId"]))); }
                            catch (ArgumentException) { } // Ended together with another one.
                        }
            }
            catch (ManagementException ex) { Log("Could not list running programs: " + ex.Message); }
        }

        static void StopProcess(Process p)
        {
            using (p)
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }

        static string FindTailscaleExePath()
        {
            string defPath = @"C:\Program Files\Tailscale\tailscale.exe";
            if (File.Exists(defPath)) return defPath;
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string d in pathEnv.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(d)) continue;
                    string cand = Path.Combine(d.Trim(), "tailscale.exe");
                    if (File.Exists(cand)) return cand;
                }
            }
            catch { }
            return defPath;
        }

        public static string QueryCurrentTailscaleIp(string installRoot)
        {
            try
            {
                string tsExe = FindTailscaleExePath();
                if (File.Exists(tsExe))
                {
                    string ipOut;
                    string ipErr;
                    RunHiddenStreams(tsExe, "ip -4", 8000, out ipOut, out ipErr, null);
                    foreach (string ln in (ipOut ?? "").Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string cand = ln.Trim();
                        if (PairingServer.IsTailscaleIPv4(cand)) return cand;
                    }
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(installRoot))
            {
                try
                {
                    string cfgPath = Path.Combine(installRoot, @"jupyter\config.json");
                    if (File.Exists(cfgPath))
                    {
                        string raw = File.ReadAllText(cfgPath, Encoding.UTF8).TrimStart('\uFEFF');
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(raw);
                        object h;
                        if (d != null && d.TryGetValue("host", out h) && h != null)
                        {
                            string cand = h.ToString().Trim();
                            if (PairingServer.IsTailscaleIPv4(cand)) return cand;
                        }
                    }
                }
                catch { }
            }
            return "";
        }

        // Non-mutating helper for Connect / Re-pair with Muse: keeps existing password without rotating it.
        public InstallOutcome PrepareExistingPairingOutcome(InstallOptions opt)
        {
            InstallOutcome outcome = new InstallOutcome
            {
                Success = true,
                LogPath = primaryLogPath
            };
            if (opt == null || string.IsNullOrEmpty(opt.InstallRoot))
                return outcome;

            outcome.TailscaleIp = QueryCurrentTailscaleIp(opt.InstallRoot);
            string pwFile = Path.Combine(opt.InstallRoot, @"MuseBridge\Tray\jupyter-password.txt");
            if (File.Exists(pwFile))
            {
                try
                {
                    string pw = File.ReadAllText(pwFile, Encoding.UTF8).TrimStart('\uFEFF').Trim();
                    if (!string.IsNullOrEmpty(pw))
                    {
                        outcome.GeneratedOrCurrentPassword = pw;
                        outcome.PasswordIsLocked = pw.Length >= 32;
                        outcome.PasswordPreservedWithoutPlaintext = false;
                        return outcome;
                    }
                }
                catch { }
            }
            outcome.GeneratedOrCurrentPassword = "";
            outcome.PasswordPreservedWithoutPlaintext = true;
            return outcome;
        }

        string DeployTrayBinary(string installRoot, string trayDir)
        {
            string targetExe = Path.Combine(trayDir, "MuseBridgeTray.exe");
            string winManifest = Path.Combine(installRoot, @"MuseBridge\MuseBridgeTray.manifest");
            StringBuilder sources = new StringBuilder();
            bool allSources = true;
            foreach (string name in TraySources)
            {
                string src = Path.Combine(installRoot, "MuseBridge", name);
                allSources &= File.Exists(src);
                sources.Append(" \"").Append(src).Append("\"");
            }
            string iconIco = Path.Combine(installRoot, @"assets\muse-unleashed-icon.ico");
            string iconPng = Path.Combine(installRoot, @"assets\muse-unleashed-icon.png");
            if (File.Exists(Preflight.Csc64Path) && File.Exists(winManifest) && allSources)
            {
                string staged = Path.Combine(trayDir, "MuseBridgeTray.new.exe");
                string refs =
                    "/reference:C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.Windows.Forms.dll " +
                    "/reference:C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.Drawing.dll " +
                    "/reference:C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.Web.Extensions.dll " +
                    "/reference:C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.Management.dll";
                StringBuilder resArgs = new StringBuilder();
                resArgs.Append(" \"/win32manifest:").Append(winManifest).Append("\"");
                if (File.Exists(iconIco))
                {
                    resArgs.Append(" \"/win32icon:").Append(iconIco).Append("\"");
                    resArgs.Append(" \"/resource:").Append(iconIco).Append(",MuseBridgeTray.app-icon.ico\"");
                }
                if (File.Exists(iconPng))
                {
                    resArgs.Append(" \"/resource:").Append(iconPng).Append(",MuseBridgeTray.app-icon.png\"");
                }
                string outText;
                int rc = RunHidden(Preflight.Csc64Path,
                    "/nologo /target:winexe /codepage:65001 \"/out:" + staged + "\" " + refs + resArgs.ToString() + sources.ToString(),
                    60000, out outText, null);
                if (rc == 0 && File.Exists(staged))
                {
                    if (File.Exists(targetExe)) File.Delete(targetExe);
                    File.Move(staged, targetExe);
                    return "compiled locally via csc.exe";
                }
                Log("Local csc.exe compile failed (rc=" + rc + "), falling back to verified embedded Tray binary: " + outText);
            }

            // Fallback: extract SHA256-verified embedded precompiled MuseBridgeTray.exe
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(PayloadResourceName))
            using (ZipArchive zip = new ZipArchive(s, ZipArchiveMode.Read))
            {
                ZipArchiveEntry trayEntry = zip.GetEntry("_embedded/MuseBridgeTray.exe");
                if (trayEntry == null)
                    throw new InvalidOperationException("csc.exe unavailable and no embedded MuseBridgeTray.exe fallback present.");
                string tmp = targetExe + ".tmp";
                using (Stream es = trayEntry.Open())
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                    es.CopyTo(fs);
                if (File.Exists(targetExe)) File.Delete(targetExe);
                File.Move(tmp, targetExe);
            }
            return "verified embedded fallback";
        }

        void WriteOrMergeTraySettings(string installRoot, string trayDir, InstallOptions opt, string sandboxDir)
        {
            string settingsPath = Path.Combine(trayDir, "MuseBridgeTray.settings.json");
            Dictionary<string, object> d = new Dictionary<string, object>();
            if (File.Exists(settingsPath))
            {
                try
                {
                    string raw = File.ReadAllText(settingsPath, Encoding.UTF8).TrimStart('\uFEFF');
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> existing = ser.Deserialize<Dictionary<string, object>>(raw);
                    if (existing != null) d = existing;
                }
                catch { d = new Dictionary<string, object>(); }
            }
            // The old version could be told to use a Jupyter somewhere else. Setup has just prepared our own.
            if (!d.ContainsKey("SchemaVersion")) d.Remove("JupyterExe");
            d["SchemaVersion"] = 2;
            d["UserProfile"] = opt.InteractiveUserProfile;
            d["Mode"] = opt.Mode;
            d["Port"] = opt.Port;
            d["HasBootTask"] = opt.HasBootTask;
            d["JupyterConfigDir"] = Path.Combine(installRoot, @"MuseBridge\JupyterConfig");
            d["BuildCommit"] = BuildInfo.CommitSha;
            d["Language"] = UiStrings.CurrentLang;
            if (opt.Mode == "sandbox")
            {
                d["SandboxDir"] = sandboxDir;
            }
            WriteJsonFile(settingsPath, d);
        }

        internal static string CommandLogDirFor(string configDir)
        {
            return Path.Combine(Path.GetDirectoryName(configDir.TrimEnd('\\')), "CommandLog");
        }

        // Creates a folder that nobody but the system and administrators can use, not even for a moment.
        static void CreateClosedDirectory(string dir)
        {
            DirectorySecurity closed = new DirectorySecurity();
            closed.SetAccessRuleProtection(true, false);
            foreach (string s in new string[] { "S-1-5-18", AdministratorsSid })
                closed.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(s), FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(dir, closed);
        }

        internal static void ApplyStrictInstallAcls(string installRoot, string trayDir, string configDir, string venvDir, string mode, string userSid)
        {
            // Full mode:
            //   - installRoot, trayDir, venvDir: SYSTEM + Administrators (F), BUILTIN\Users (RX).
            //   - configDir (MuseBridge\JupyterConfig): SYSTEM + Administrators (F) + interactive user (R) ONLY
            //     (NEVER grant BUILTIN\Users on JupyterConfig so other local users cannot read password hashes).
            //   - MuseBridge\CommandLog: same as configDir, because commands can contain private details.
            // Sandbox mode:
            //   - All 5 dirs: SYSTEM + Administrators (F) + installing user (M); no broad groups.
            // Uses brand-new protected DirectorySecurity/FileSecurity so stale explicit ACEs from
            // prior modes or older installs are completely removed.
            bool isSandbox = string.Equals(mode, "sandbox", StringComparison.OrdinalIgnoreCase);
            string[] adminSids = new string[] { "S-1-5-18", "S-1-5-32-544" };
            string[] userOnly = !string.IsNullOrEmpty(userSid) ? new string[] { userSid } : null;
            string[] builtinUsers = new string[] { "S-1-5-32-545" };

            string commandLogDir = CommandLogDirFor(configDir);
            // command_log.py starts recording as soon as this folder exists, so it must be closed from the start.
            if (!Directory.Exists(commandLogDir) && Directory.Exists(Path.GetDirectoryName(commandLogDir))) CreateClosedDirectory(commandLogDir);
            foreach (string dir in new string[] { installRoot, trayDir, configDir, venvDir, commandLogDir })
            {
                if (!Directory.Exists(dir)) continue;
                bool isConfigDir = dir == configDir || dir == commandLogDir;
                try
                {
                    if (isSandbox)
                        SetStrictDirectoryAcl(dir, adminSids, userOnly, null, null);
                    else if (isConfigDir)
                        SetStrictDirectoryAcl(dir, adminSids, null, null, userOnly);
                    else
                        SetStrictDirectoryAcl(dir, adminSids, null, builtinUsers, null);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("Failed to apply strict ACL on " + dir + ": " + ex.Message, ex);
                }
            }

            // Also lock generated files inside configDir explicitly so no stale explicit broad ACE survives migration.
            foreach (string cfgName in new string[] { "jupyter_server_config.json", "jupyter_server_config.py" })
            {
                string cfgFile = Path.Combine(configDir, cfgName);
                if (!File.Exists(cfgFile)) continue;
                try
                {
                    if (isSandbox)
                        SetStrictFileAcl(cfgFile, adminSids, userOnly, null);
                    else
                        SetStrictFileAcl(cfgFile, adminSids, null, userOnly);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("Failed to apply strict ACL on " + cfgFile + ": " + ex.Message, ex);
                }
            }
        }

        internal static void PatchShortcutRunAsFlag(string lnkPath, bool runAsAdmin)
        {
            byte[] bytes = File.ReadAllBytes(lnkPath);
            if (bytes.Length < 0x4C || bytes[0] != 0x4C || bytes[1] != 0x00 || bytes[2] != 0x00 || bytes[3] != 0x00)
                throw new InvalidOperationException("Invalid .lnk shortcut header: " + lnkPath);
            if (runAsAdmin)
                bytes[0x15] = (byte)(bytes[0x15] | 0x20);
            else
                bytes[0x15] = (byte)(bytes[0x15] & ~0x20);
            File.WriteAllBytes(lnkPath, bytes);
        }

        internal static void CreateShortcutFile(string lnkPath, string targetPath, string workingDir, string description, string mode)
        {
            CreateShortcutFile(lnkPath, targetPath, workingDir, description, mode, "");
        }

        internal static void CreateShortcutFile(string lnkPath, string targetPath, string workingDir, string description, string mode, string arguments)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            object link = null;
            try
            {
                link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Action<string, string> set = delegate(string name, string value) { link.GetType().InvokeMember(name, BindingFlags.SetProperty, null, link, new object[] { value }); };
                set("TargetPath", targetPath);
                if (!string.IsNullOrEmpty(arguments)) set("Arguments", arguments);
                set("WorkingDirectory", workingDir);
                set("Description", description);
                link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException("Failed to create Start Menu shortcut: " + (ex.InnerException ?? ex).Message, ex);
            }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject(link);
                Marshal.FinalReleaseComObject(shell);
            }
            if (!File.Exists(lnkPath)) throw new InvalidOperationException("Failed to create Start Menu shortcut " + lnkPath);
            PatchShortcutRunAsFlag(lnkPath, string.Equals(mode, "full", StringComparison.OrdinalIgnoreCase));
        }

        void CreateStartMenuShortcut(string installRoot, string userProfile, string mode)
        {
            if (string.IsNullOrEmpty(userProfile)) return;
            string programsDir = Path.Combine(userProfile, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\MuseUnleashed");
            string lnk = Path.Combine(programsDir, "Start MuseUnleashed.lnk");
            string target = Path.Combine(installRoot, @"MuseBridge\Tray\MuseBridgeTray.exe");
            CreateShortcutFile(lnk, target, Path.GetDirectoryName(target), "Start MuseUnleashed Tray (MuseBridge)", mode, "--show");
        }

        // Where a user's Desktop really is. OneDrive often moves it, and this program may run as somebody else.
        internal static string DesktopOf(string userProfile, string userSid)
        {
            try
            {
                // Only when both belong together. Otherwise files of somebody else could be deleted.
                if (!Is((Preflight.ReadProfilePathForSid(userSid) ?? "").TrimEnd('\\'), userProfile.TrimEnd('\\'))) return Path.Combine(userProfile, "Desktop");
                using (RegistryKey folders = Registry.Users.OpenSubKey(userSid + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                {
                    string path = folders != null ? folders.GetValue("Desktop", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string : null;
                    if (!string.IsNullOrEmpty(path))
                    {
                        int at = path.IndexOf("%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
                        if (at >= 0) path = path.Remove(at, 13).Insert(at, userProfile);
                        if (path.IndexOf('%') < 0 && Path.IsPathRooted(path)) return path;
                    }
                }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            return Path.Combine(userProfile, "Desktop");
        }

        void CleanupLegacyLaunchers(string userProfile, string userSid)
        {
            if (string.IsNullOrEmpty(userProfile)) return;
            try
            {
                string startupLnk = Path.Combine(userProfile, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\MuseBridge.lnk");
                if (File.Exists(startupLnk)) { File.Delete(startupLnk); Log("Removed legacy Startup MuseBridge.lnk"); }
                string desktop = DesktopOf(userProfile, userSid);
                foreach (string name in new string[] { "Start MuseBridge.bat", "\u555f\u52d5 MuseBridge.bat" })
                {
                    string f = Path.Combine(desktop, name);
                    if (File.Exists(f)) { File.Delete(f); Log("Removed legacy Desktop launcher: " + f); }
                }
            }
            catch { }
        }

        internal virtual void ConfigureAndVerifyFirewallRules(int port)
        {
            string ps =
                "$ErrorActionPreference = 'Stop'; " +
                "Remove-NetFirewallRule -DisplayName 'MuseBridge-Allow-Tailnet' -ErrorAction SilentlyContinue; " +
                "New-NetFirewallRule -DisplayName 'MuseBridge-Allow-Tailnet' -Direction Inbound -LocalPort " + port + " -Protocol TCP -RemoteAddress '100.64.0.0/10','127.0.0.1' -Action Allow | Out-Null; " +
                "Remove-NetFirewallRule -DisplayName 'MuseBridge-Block-LAN' -ErrorAction SilentlyContinue; " +
                "New-NetFirewallRule -DisplayName 'MuseBridge-Block-LAN' -Direction Inbound -LocalPort " + port + " -Protocol TCP -RemoteAddress '10.0.0.0/8','172.16.0.0/12','192.168.0.0/16' -Action Block | Out-Null; " +
                "Remove-NetFirewallRule -DisplayName 'MuseBridge-Block-Public' -ErrorAction SilentlyContinue; " +
                "New-NetFirewallRule -DisplayName 'MuseBridge-Block-Public' -Direction Inbound -LocalPort " + port + " -Protocol TCP -RemoteAddress Any -Action Block -Profile Public | Out-Null; " +
                "$rules = Get-NetFirewallRule -DisplayName 'MuseBridge-Allow-Tailnet','MuseBridge-Block-LAN','MuseBridge-Block-Public'; " +
                "if (($rules | Where-Object { $_.Enabled -eq 'True' }).Count -lt 3) { throw 'Firewall rules verification failed' }";
            string outText;
            int rc = RunPsHidden(ps, 30000, out outText);
            if (rc != 0)
                throw new InvalidOperationException("Failed to create/verify firewall rules: " + outText);
        }

        internal virtual void ConfigureAndVerifyScheduledTasks(string trayDir, InstallOptions opt)
        {
            string trayExe = Path.Combine(trayDir, "MuseBridgeTray.exe").Replace("'", "''");
            string userId = (string.IsNullOrEmpty(opt.InteractiveUser) ? Environment.UserName : opt.InteractiveUser).Replace("'", "''");
            string runLevel = string.Equals(opt.Mode, "sandbox", StringComparison.OrdinalIgnoreCase) ? "Limited" : "Highest";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("$trayExe = '" + trayExe + "'");
            sb.AppendLine("$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)");
            sb.AppendLine("$a1 = New-ScheduledTaskAction -Execute $trayExe");
            sb.AppendLine("$t1 = New-ScheduledTaskTrigger -AtLogOn; $t1.Delay = 'PT30S'");
            sb.AppendLine("$p1 = New-ScheduledTaskPrincipal -UserId '" + userId + "' -LogonType Interactive -RunLevel " + runLevel);
            sb.AppendLine("Register-ScheduledTask -TaskName 'MuseBridge-Login' -Action $a1 -Trigger $t1 -Principal $p1 -Settings $settings -Force | Out-Null");
            if (opt.HasBootTask)
            {
                sb.AppendLine("$a2 = New-ScheduledTaskAction -Execute $trayExe -Argument '--headless'");
                sb.AppendLine("$t2 = New-ScheduledTaskTrigger -AtStartup");
                sb.AppendLine("$p2 = New-ScheduledTaskPrincipal -UserId '" + userId + "' -LogonType S4U -RunLevel " + runLevel);
                sb.AppendLine("Register-ScheduledTask -TaskName 'MuseBridge-Boot' -Action $a2 -Trigger $t2 -Principal $p2 -Settings $settings -Force | Out-Null");
            }
            else
            {
                sb.AppendLine("Unregister-ScheduledTask -TaskName 'MuseBridge-Boot' -Confirm:$false -ErrorAction SilentlyContinue");
            }
            sb.AppendLine("$a3 = New-ScheduledTaskAction -Execute $trayExe -Argument '--watchdog'");
            sb.AppendLine("$t3 = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 1)");
            sb.AppendLine("$p3 = New-ScheduledTaskPrincipal -UserId '" + userId + "' -LogonType S4U -RunLevel " + runLevel);
            sb.AppendLine("Register-ScheduledTask -TaskName 'MuseBridge-Watchdog' -Action $a3 -Trigger $t3 -Principal $p3 -Settings $settings -Force | Out-Null");

            string outText;
            int rc = RunPsHidden(sb.ToString(), 30000, out outText);
            if (rc != 0)
                throw new InvalidOperationException("Failed to register scheduled tasks: " + outText);
        }

        internal virtual void StartBridgeAndVerify(string installRoot, string venvDir, string tsIp, int port)
        {
            string outText;
            // Launch Tray via scheduled task MuseBridge-Login so sandbox runs strictly Limited!
            RunHidden(WinTools.InSystem("schtasks.exe"), "/run /tn \"MuseBridge-Login\"", 15000, out outText, null);

            bool ready = false;
            for (DateTime end = DateTime.UtcNow.AddSeconds(90); !ready && DateTime.UtcNow < end; )
            {
                Thread.Sleep(500);
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + tsIp + ":" + port + "/login");
                    req.Timeout = 3000;
                    req.Proxy = null;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        ready = resp.StatusCode == HttpStatusCode.OK;
                    }
                }
                catch { }
            }
            if (!ready)
                throw new InvalidOperationException("Timed out waiting for Jupyter to answer on http://" + tsIp + ":" + port + "/login.");

            string venvPy = Path.Combine(venvDir, @"Scripts\python.exe");
            string checkScript = Path.Combine(installRoot, @"scripts\check-all.py");
            string checkErr;
            int rc = RunHiddenStreams(venvPy,
                "\"" + checkScript + "\" --install-root \"" + installRoot + "\" --json",
                60000, out outText, out checkErr, null);
            Log("check-all.py exit=" + rc + "\r\n" + outText + (string.IsNullOrWhiteSpace(checkErr) ? "" : ("\r\n[stderr]\r\n" + checkErr)));
            if (rc != 0)
                throw new InvalidOperationException("check-all verification failed (exit " + rc + "). Inspect details in install.log.");
        }

        InstallOutcome ExecuteManageGooglePack(InstallOptions opt, InstallOutcome outcome)
        {
            string installRoot = Path.GetFullPath(opt.InstallRoot).TrimEnd('\\');
            SetupCheckpoint cp = CreateCheckpoint(opt, SetupAction.ManageGooglePack, installRoot, opt.SandboxDir, "installing", false, null);
            try
            {
                cp.CurrentStep = "google_pack";
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);
                string statePath = Path.Combine(installRoot, @"MuseBridge\Tray\install-state.json");
                ReportStep(outcome, "google_pack", "Save install-state.json", "RUN", "Saving optional add-on preferences...");
                Dictionary<string, object> state = new Dictionary<string, object>();
                if (File.Exists(statePath))
                {
                    try
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        state = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(statePath, Encoding.UTF8).TrimStart('\uFEFF')) ?? state;
                    }
                    catch { }
                }
                string[] activeChannels = (opt.GooglePackEnabled && opt.GoogleChannels != null)
                    ? opt.GoogleChannels.ToArray()
                    : new string[0];
                state["schema_version"] = 1;
                state["project"] = "MuseUnleashed";
                state["google_pack_asked"] = true;
                state["google_pack_enabled"] = opt.GooglePackEnabled;
                state["selected_channels"] = activeChannels;
                state["updated_at_utc"] = DateTime.UtcNow.ToString("o");
                WriteJsonFile(statePath, state);
                ReportStep(outcome, "google_pack", "Save install-state.json", "PASS",
                    "google_pack_enabled=" + opt.GooglePackEnabled + ", channels=" + (activeChannels.Length > 0 ? string.Join(",", activeChannels) : "none"));
                SetupCheckpointStore.Clear(opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, installRoot, opt.PreviousInstallRootToClean);
                outcome.Success = true;
            }
            catch (Exception ex)
            {
                string safeMsg = MaskSecrets(ex.Message);
                cp.Phase = "failed";
                cp.LastError = safeMsg;
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);
                outcome.Success = false;
                outcome.ErrorMessage = safeMsg;
                ReportStep(outcome, "google_pack", "Save install-state.json", "FAIL", safeMsg);
            }
            return outcome;
        }

        InstallOutcome ExecuteUninstall(InstallOptions opt, InstallOutcome outcome, bool isResume)
        {
            string installRoot = Path.GetFullPath(opt.InstallRoot).TrimEnd('\\');
            SetupCheckpoint cp = CreateCheckpoint(
                opt, SetupAction.Uninstall, installRoot, opt.SandboxDir, "uninstalling", false,
                isResume ? opt.ResumeCompletedSteps : null);
            Log("=== Starting MuseUnleashed Uninstall for " + installRoot + (isResume ? " (resumed)" : "") + " ===");
            try
            {
                // 1. Delete scheduled tasks FIRST so watchdog cannot relaunch Tray
                cp.CurrentStep = "uninst_tasks";
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);
                ReportStep(outcome, "uninst_tasks", "Delete scheduled tasks", "RUN", "Removing MuseBridge-* tasks...");
                string psTasks =
                    "foreach ($t in 'MuseBridge-Login','MuseBridge-Boot','MuseBridge-Watchdog') { " +
                    "  schtasks.exe /delete /tn $t /f 2>$null | Out-Null }";
                string dummy;
                RunPsHidden(psTasks, 20000, out dummy);
                ReportStep(outcome, "uninst_tasks", "Delete scheduled tasks", "PASS", "Scheduled tasks removed.");
                cp.AddCompletedStep("uninst_tasks");
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);

                // 2. Stop Tray and venv Jupyter
                cp.CurrentStep = "uninst_procs";
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);
                ReportStep(outcome, "uninst_procs", "Stop Tray & Jupyter", "RUN", "Stopping running bridge processes...");
                StopRunningBridgeForUpdate(installRoot);
                ReportStep(outcome, "uninst_procs", "Stop Tray & Jupyter", "PASS", "Processes stopped.");
                cp.AddCompletedStep("uninst_procs");
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);

                // 3. Remove firewall rules (including temp handoff rule)
                cp.CurrentStep = "uninst_fw";
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);
                ReportStep(outcome, "uninst_fw", "Delete firewall rules", "RUN", "Removing MuseBridge-* firewall rules...");
                string psFw =
                    "foreach ($r in 'MuseBridge-Allow-Tailnet','MuseBridge-Block-LAN','MuseBridge-Block-Public','MuseBridge-Handoff-Temp') { " +
                    "  Remove-NetFirewallRule -DisplayName $r -ErrorAction SilentlyContinue }";
                RunPsHidden(psFw, 20000, out dummy);
                ReportStep(outcome, "uninst_fw", "Delete firewall rules", "PASS", "Firewall rules removed.");
                cp.AddCompletedStep("uninst_fw");
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);

                // 4. Optional local data & shortcuts cleanup
                cp.CurrentStep = "uninst_data";
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);
                ReportStep(outcome, "uninst_data", "Optional local data cleanup", "RUN", "Cleaning shortcuts and selected local folders...");
                if (!string.IsNullOrEmpty(opt.InteractiveUserProfile))
                {
                    string smDir = Path.Combine(opt.InteractiveUserProfile, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\MuseUnleashed");
                    TryDeleteDir(smDir);
                }
                CleanupLegacyLaunchers(opt.InteractiveUserProfile, opt.InteractiveUserSid);

                List<string> toDelete = new List<string>();
                if (opt.RemoveRuntimeData)
                {
                    toDelete.Add(Path.Combine(installRoot, @"MuseBridge\Tray"));
                    toDelete.Add(Path.Combine(installRoot, @"MuseBridge\JupyterConfig"));
                    toDelete.Add(Path.Combine(installRoot, @"MuseBridge\CommandLog"));
                    toDelete.Add(Path.Combine(installRoot, "jupyter-env"));
                    TryDeleteFile(Path.Combine(installRoot, @"jupyter\config.json"));
                    TryDeleteFile(Path.Combine(installRoot, "RunLocalMuse.bat"));
                }
                if (opt.RemoveWorkspaceData)
                {
                    string sb = string.IsNullOrWhiteSpace(opt.SandboxDir) ? Path.Combine(installRoot, "workspace") : opt.SandboxDir;
                    if (IsSafeToDeleteDirectory(sb, opt.InteractiveUserProfile))
                        toDelete.Add(sb);
                    else
                    {
                        outcome.Leftovers.Add(sb);
                        Log("Skipped unsafe workspace delete path: " + sb);
                    }
                }
                if (opt.RemoveBackups)
                {
                    string parent = Path.GetDirectoryName(installRoot);
                    string prefix = Path.GetFileName(installRoot) + "-backup-";
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        foreach (string d in Directory.GetDirectories(parent, prefix + "*"))
                        {
                            if (IsSafeToDeleteDirectory(d, opt.InteractiveUserProfile))
                                toDelete.Add(d);
                        }
                    }
                }
                foreach (string d in toDelete)
                {
                    TryDeleteDir(d);
                    // Passwords and command history may be inside, so say so when something is still there.
                    if (Directory.Exists(d)) outcome.Leftovers.Add(d);
                }
                if (outcome.Leftovers.Count > 0) Log("WARNING: could not delete completely: " + string.Join("; ", outcome.Leftovers.ToArray()));
                ReportStep(outcome, "uninst_data", "Optional local data cleanup", "PASS",
                    "runtime=" + opt.RemoveRuntimeData + ", workspace=" + opt.RemoveWorkspaceData + ", backups=" + opt.RemoveBackups);
                SetupCheckpointStore.Clear(opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, installRoot, opt.PreviousInstallRootToClean);
                outcome.Success = true;
            }
            catch (Exception ex)
            {
                string safeMsg = MaskSecrets(ex.Message);
                cp.Phase = "failed";
                cp.LastError = safeMsg;
                SetupCheckpointStore.Save(cp, opt.InteractiveUserProfile, opt.ElevatedAccountMismatch, false);
                outcome.Success = false;
                outcome.ErrorMessage = safeMsg;
                ReportStep(outcome, "uninstall", "Uninstall error", "FAIL", safeMsg);
            }
            return outcome;
        }

        internal static bool TryParseTailscaleStatus(string statusJson, out string backendState, out bool selfOnline, out string authUrl)
        {
            backendState = "";
            selfOnline = false;
            authUrl = "";
            if (string.IsNullOrWhiteSpace(statusJson)) return false;
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 4 * 1024 * 1024;
                Dictionary<string, object> stObj = ser.Deserialize<Dictionary<string, object>>(statusJson);
                if (stObj == null) return false;
                object bsObj;
                if (stObj.TryGetValue("BackendState", out bsObj) && bsObj != null)
                    backendState = bsObj.ToString().Trim();
                object selfObj;
                if (stObj.TryGetValue("Self", out selfObj))
                {
                    Dictionary<string, object> selfDict = selfObj as Dictionary<string, object>;
                    object onlineObj;
                    if (selfDict != null && selfDict.TryGetValue("Online", out onlineObj) && onlineObj is bool)
                        selfOnline = (bool)onlineObj;
                }
                object urlObj;
                if (stObj.TryGetValue("AuthURL", out urlObj) && urlObj != null)
                    authUrl = urlObj.ToString().Trim();
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsSafeToDeleteDirectory(string path, string userProfile)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string full;
            try
            {
                full = Path.GetFullPath(path.Trim()).TrimEnd('\\', '/');
            }
            catch
            {
                return false;
            }
            if (string.IsNullOrEmpty(full)) return false;
            string root;
            try
            {
                root = (Path.GetPathRoot(full) ?? "").TrimEnd('\\', '/');
            }
            catch
            {
                return false;
            }
            if (string.IsNullOrEmpty(root) || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                return false;

            List<string> forbiddenExactOrAncestor = new List<string>();
            Action<string> addProtected = delegate(string p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                try
                {
                    string np = Path.GetFullPath(p.Trim()).TrimEnd('\\', '/');
                    if (!string.IsNullOrEmpty(np)) forbiddenExactOrAncestor.Add(np);
                }
                catch { }
            };
            addProtected(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            addProtected(Environment.GetFolderPath(Environment.SpecialFolder.System));
            addProtected(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            addProtected(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            addProtected(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            addProtected(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            addProtected(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            addProtected(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            addProtected(userProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                try { addProtected(Path.GetDirectoryName(Path.GetFullPath(userProfile.Trim()).TrimEnd('\\', '/'))); } catch { }
            }

            foreach (string prot in forbiddenExactOrAncestor)
            {
                // Refuse deleting a protected directory itself OR any ancestor of a protected directory (e.g. C:\Users).
                if (string.Equals(full, prot, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (prot.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            // Refuse deleting anything inside Windows or System directories.
            string winDir = "";
            try { winDir = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)).TrimEnd('\\', '/'); } catch { }
            if (!string.IsNullOrEmpty(winDir) && full.StartsWith(winDir + "\\", StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }

        static void TryDeleteDir(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
        }

        static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        static void WriteJsonFile(string path, Dictionary<string, object> data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            JavaScriptSerializer ser = new JavaScriptSerializer();
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, ser.Serialize(data) + "\n", new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        void WriteInstallReport(string reportPath, InstallOptions opt, InstallOutcome outcome)
        {
            // Machine-readable report for Muse — STRICTLY ZERO SECRETS (never includes password)!
            try
            {
                List<Dictionary<string, object>> stepList = new List<Dictionary<string, object>>();
                foreach (StepResult s in outcome.Steps)
                {
                    stepList.Add(new Dictionary<string, object>
                    {
                        { "id", s.Id },
                        { "title", s.Title },
                        { "status", s.Status },
                        { "detail", MaskSecrets(s.Detail) }
                    });
                }
                Dictionary<string, object> report = new Dictionary<string, object>
                {
                    { "schema_version", 1 },
                    { "project", "MuseUnleashed" },
                    { "build_commit", BuildInfo.CommitSha },
                    { "timestamp_utc", DateTime.UtcNow.ToString("o") },
                    { "action", opt.Action.ToString() },
                    { "success", outcome.Success },
                    { "install_root", opt.InstallRoot },
                    { "mode", opt.Mode },
                    { "port", opt.Port },
                    { "has_boot_task", opt.HasBootTask },
                    { "tailscale_ip", outcome.TailscaleIp },
                    { "password_locked", outcome.PasswordIsLocked },
                    { "password_plaintext_present", !outcome.PasswordPreservedWithoutPlaintext },
                    { "password_status_note", MaskSecrets(outcome.PasswordStatusNote) },
                    { "backup_dir", outcome.BackupDir },
                    { "error", MaskSecrets(outcome.ErrorMessage) },
                    { "steps", stepList }
                };
                WriteJsonFile(reportPath, report);
            }
            catch { }
        }
    }
}
