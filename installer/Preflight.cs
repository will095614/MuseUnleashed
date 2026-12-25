// Preflight.cs - Read-only system preflight checks run before modifying any PC state.
// Detects OS/architecture (blocks Arm64/x86), elevation, actual interactive user profile,
// existing MuseUnleashed or legacy MuseForWindows / Seed-* installs, official Meta Muse app
// (informational only, never blocking), port 8888, disk space, path safety, and Group Policy.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MuseUnleashedSetup
{
    class ExistingHealthSegment
    {
        public string Name = "";
        public string State = "";
    }

    class ExistingHealthReport
    {
        public string Status = "checking"; // checking | healthy_current | healthy_update | legacy_upgrade | stopped | issues | check_failed
        public string RecommendedAction = "Update"; // Update | ConnectMuse
        public string InstalledCommit = "";
        public string TargetCommit = "";
        public bool VersionMatches = false;
        public bool UserStopped = false;
        public bool IsLegacy = false;
        public List<string> FailedSegments = new List<string>();
        public List<ExistingHealthSegment> Segments = new List<ExistingHealthSegment>();
    }

    class SetupCheckpoint
    {
        public int SchemaVersion = 1;
        public string SessionId = "";
        public string Action = "";
        public string Phase = ""; // installing | uninstalling | handoff | failed
        public string InstallRoot = "";
        public string Mode = "full";
        public string SandboxDir = "";
        public int Port = 8888;
        public bool HasBootTask = true;
        public bool IsLegacyMigration = false;
        public bool PreserveUserStoppedFlag = false;
        public bool NeedsHandoff = false;
        public bool HandoffCompleted = false;
        public string CurrentStep = "";
        public List<string> CompletedSteps = new List<string>();
        public string BackupDir = "";
        public string LastError = "";
        public string Commit = "";
        public string StartedUtc = "";
        public string UpdatedUtc = "";

        public bool RemoveRuntimeData = true;
        public bool RemoveWorkspaceData = false;
        public bool RemoveBackups = false;

        public bool GooglePackEnabled = false;
        public List<string> GoogleChannels = new List<string>();

        public SetupCheckpoint Clone()
        {
            SetupCheckpoint c = new SetupCheckpoint();
            c.SchemaVersion = SchemaVersion;
            c.SessionId = SessionId ?? "";
            c.Action = Action ?? "";
            c.Phase = Phase ?? "";
            c.InstallRoot = InstallRoot ?? "";
            c.Mode = Mode ?? "full";
            c.SandboxDir = SandboxDir ?? "";
            c.Port = Port;
            c.HasBootTask = HasBootTask;
            c.IsLegacyMigration = IsLegacyMigration;
            c.PreserveUserStoppedFlag = PreserveUserStoppedFlag;
            c.NeedsHandoff = NeedsHandoff;
            c.HandoffCompleted = HandoffCompleted;
            c.CurrentStep = CurrentStep ?? "";
            c.CompletedSteps = CompletedSteps != null ? new List<string>(CompletedSteps) : new List<string>();
            c.BackupDir = BackupDir ?? "";
            c.LastError = LastError ?? "";
            c.Commit = Commit ?? "";
            c.StartedUtc = StartedUtc ?? "";
            c.UpdatedUtc = UpdatedUtc ?? "";
            c.RemoveRuntimeData = RemoveRuntimeData;
            c.RemoveWorkspaceData = RemoveWorkspaceData;
            c.RemoveBackups = RemoveBackups;
            c.GooglePackEnabled = GooglePackEnabled;
            c.GoogleChannels = GoogleChannels != null ? new List<string>(GoogleChannels) : new List<string>();
            return c;
        }

        public bool HasCompletedStep(string stepId)
        {
            if (string.IsNullOrEmpty(stepId) || CompletedSteps == null) return false;
            foreach (string s in CompletedSteps)
            {
                if (string.Equals(s, stepId, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public void AddCompletedStep(string stepId)
        {
            if (string.IsNullOrEmpty(stepId)) return;
            if (CompletedSteps == null) CompletedSteps = new List<string>();
            if (!HasCompletedStep(stepId)) CompletedSteps.Add(stepId);
        }

        public void RemoveCompletedStep(string stepId)
        {
            if (string.IsNullOrEmpty(stepId) || CompletedSteps == null) return;
            for (int i = CompletedSteps.Count - 1; i >= 0; i--)
            {
                if (string.Equals(CompletedSteps[i], stepId, StringComparison.OrdinalIgnoreCase))
                    CompletedSteps.RemoveAt(i);
            }
        }
    }

    static class SetupCheckpointStore
    {
        internal static string TestAppDataRootOverride = null;

        public static List<string> GetCheckpointPaths(string interactiveUserProfile, bool includeProcessFallback)
        {
            List<string> paths = new List<string>();
            if (!string.IsNullOrEmpty(TestAppDataRootOverride))
            {
                paths.Add(Path.Combine(TestAppDataRootOverride, "setup-checkpoint.json"));
                return paths;
            }
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(interactiveUserProfile))
            {
                string p1 = Path.Combine(interactiveUserProfile.Trim(), @"AppData\Local\MuseUnleashed\setup-checkpoint.json");
                if (seen.Add(p1)) paths.Add(p1);
            }
            if (includeProcessFallback || string.IsNullOrWhiteSpace(interactiveUserProfile))
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrWhiteSpace(localApp))
                {
                    string p2 = Path.Combine(localApp, @"MuseUnleashed\setup-checkpoint.json");
                    if (seen.Add(p2)) paths.Add(p2);
                }
            }
            return paths;
        }

        public static string GetJournalMirrorPath(string installRoot)
        {
            if (string.IsNullOrWhiteSpace(installRoot)) return "";
            try { return Path.Combine(Path.GetFullPath(installRoot.Trim()).TrimEnd('\\'), @"MuseBridge\Tray\install-journal.json"); }
            catch { return ""; }
        }

        static Dictionary<string, object> ToDictionary(SetupCheckpoint cp)
        {
            return new Dictionary<string, object>
            {
                { "schema_version", cp.SchemaVersion > 0 ? cp.SchemaVersion : 1 },
                { "session_id", cp.SessionId ?? "" },
                { "action", cp.Action ?? "" },
                { "phase", cp.Phase ?? "installing" },
                { "install_root", cp.InstallRoot ?? "" },
                { "mode", string.IsNullOrWhiteSpace(cp.Mode) ? "full" : cp.Mode.Trim().ToLowerInvariant() },
                { "sandbox_dir", cp.SandboxDir ?? "" },
                { "port", (cp.Port >= 1024 && cp.Port <= 65535) ? cp.Port : 8888 },
                { "has_boot_task", cp.HasBootTask },
                { "is_legacy_migration", cp.IsLegacyMigration },
                { "preserve_user_stopped_flag", cp.PreserveUserStoppedFlag },
                { "needs_handoff", cp.NeedsHandoff },
                { "handoff_completed", cp.HandoffCompleted },
                { "current_step", cp.CurrentStep ?? "" },
                { "completed_steps", cp.CompletedSteps != null ? cp.CompletedSteps.ToArray() : new string[0] },
                { "backup_dir", cp.BackupDir ?? "" },
                { "last_error", InstallEngine.MaskSecrets(cp.LastError ?? "") },
                { "commit", cp.Commit ?? "" },
                { "started_utc", cp.StartedUtc ?? "" },
                { "updated_utc", cp.UpdatedUtc ?? "" },
                { "remove_runtime_data", cp.RemoveRuntimeData },
                { "remove_workspace_data", cp.RemoveWorkspaceData },
                { "remove_backups", cp.RemoveBackups },
                { "google_pack_enabled", cp.GooglePackEnabled },
                { "google_channels", cp.GoogleChannels != null ? cp.GoogleChannels.ToArray() : new string[0] }
            };
        }

        static void WriteAtomicJson(string path, string json)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp." + Process.GetCurrentProcess().Id;
            File.WriteAllText(tmp, json + "\n", new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, null);
                    return;
                }
                catch
                {
                    try { File.Delete(path); } catch { }
                }
            }
            File.Move(tmp, path);
        }

        public static void Save(SetupCheckpoint cp, string interactiveUserProfile, bool includeProcessFallback, bool mirrorJournal)
        {
            if (cp == null) return;
            if (string.IsNullOrEmpty(cp.SessionId))
                cp.SessionId = Guid.NewGuid().ToString("N").Substring(0, 12);
            if (string.IsNullOrEmpty(cp.StartedUtc))
                cp.StartedUtc = DateTime.UtcNow.ToString("o");
            cp.UpdatedUtc = DateTime.UtcNow.ToString("o");
            cp.LastError = InstallEngine.MaskSecrets(cp.LastError ?? "");

            JavaScriptSerializer ser = new JavaScriptSerializer();
            string json = ser.Serialize(ToDictionary(cp));

            foreach (string p in GetCheckpointPaths(interactiveUserProfile, includeProcessFallback))
            {
                try { WriteAtomicJson(p, json); } catch { }
            }

            if (mirrorJournal && !string.IsNullOrWhiteSpace(cp.InstallRoot))
            {
                try
                {
                    string trayDir = Path.Combine(Path.GetFullPath(cp.InstallRoot.Trim()).TrimEnd('\\'), @"MuseBridge\Tray");
                    if (Directory.Exists(trayDir))
                    {
                        string jPath = Path.Combine(trayDir, "install-journal.json");
                        WriteAtomicJson(jPath, json);
                    }
                }
                catch { }
            }
        }

        public static void Clear(string interactiveUserProfile, bool includeProcessFallback, string installRoot, string extraInstallRoot)
        {
            foreach (string p in GetCheckpointPaths(interactiveUserProfile, includeProcessFallback))
            {
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
            string j1 = GetJournalMirrorPath(installRoot);
            if (!string.IsNullOrEmpty(j1))
            {
                try { if (File.Exists(j1)) File.Delete(j1); } catch { }
            }
            string j2 = GetJournalMirrorPath(extraInstallRoot);
            if (!string.IsNullOrEmpty(j2) && !string.Equals(j2, j1, StringComparison.OrdinalIgnoreCase))
            {
                try { if (File.Exists(j2)) File.Delete(j2); } catch { }
            }
        }

        static string GetString(Dictionary<string, object> d, string key, string fallback)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return v.ToString().Trim();
            return fallback;
        }

        static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            object v;
            if (d.TryGetValue(key, out v) && v is bool) return (bool)v;
            return fallback;
        }

        static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null && !(v is bool))
            {
                int parsed;
                if (int.TryParse(v.ToString(), out parsed)) return parsed;
            }
            return fallback;
        }

        static List<string> GetStringList(Dictionary<string, object> d, string key)
        {
            List<string> result = new List<string>();
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return result;
            System.Collections.IEnumerable seq = v as System.Collections.IEnumerable;
            if (seq == null || v is string) return result;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object item in seq)
            {
                if (item == null) continue;
                string s = item.ToString().Trim();
                if (!string.IsNullOrEmpty(s) && seen.Add(s)) result.Add(s);
            }
            return result;
        }

        public static SetupCheckpoint TryLoadFromFile(string path, string fallbackInstallRoot, out bool corrupt)
        {
            corrupt = false;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                if (raw.Length > 0 && raw[0] == '\uFEFF') raw = raw.Substring(1);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    corrupt = true;
                    return null;
                }
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(raw);
                if (d == null || d.Count == 0)
                {
                    corrupt = true;
                    return null;
                }

                SetupCheckpoint cp = new SetupCheckpoint();
                cp.SchemaVersion = GetInt(d, "schema_version", 1);
                cp.SessionId = GetString(d, "session_id", "");
                cp.Action = GetString(d, "action", "FreshInstall");
                if (string.IsNullOrEmpty(cp.Action)) cp.Action = "FreshInstall";

                string phase = GetString(d, "phase", "").ToLowerInvariant();
                if (phase != "installing" && phase != "uninstalling" && phase != "handoff" && phase != "failed")
                    phase = string.Equals(cp.Action, "Uninstall", StringComparison.OrdinalIgnoreCase) ? "uninstalling" : "installing";
                cp.Phase = phase;

                cp.InstallRoot = GetString(d, "install_root", fallbackInstallRoot ?? "");
                string mode = GetString(d, "mode", "full").ToLowerInvariant();
                cp.Mode = (mode == "sandbox") ? "sandbox" : "full";
                cp.SandboxDir = GetString(d, "sandbox_dir", "");
                int port = GetInt(d, "port", 8888);
                cp.Port = (port >= 1024 && port <= 65535) ? port : 8888;
                cp.HasBootTask = GetBool(d, "has_boot_task", true);
                cp.IsLegacyMigration = GetBool(d, "is_legacy_migration", false);
                cp.PreserveUserStoppedFlag = GetBool(d, "preserve_user_stopped_flag", false);

                bool defaultNeedsHandoff =
                    string.Equals(cp.Action, "FreshInstall", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cp.Action, "FreshOverwrite", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cp.Action, "RotatePassword", StringComparison.OrdinalIgnoreCase);
                cp.NeedsHandoff = GetBool(d, "needs_handoff", defaultNeedsHandoff);
                cp.HandoffCompleted = GetBool(d, "handoff_completed", false);
                cp.CurrentStep = GetString(d, "current_step", "");
                cp.CompletedSteps = GetStringList(d, "completed_steps");
                cp.BackupDir = GetString(d, "backup_dir", "");
                cp.LastError = InstallEngine.MaskSecrets(GetString(d, "last_error", ""));
                cp.Commit = GetString(d, "commit", "");
                cp.StartedUtc = GetString(d, "started_utc", "");
                cp.UpdatedUtc = GetString(d, "updated_utc", "");
                cp.RemoveRuntimeData = GetBool(d, "remove_runtime_data", true);
                cp.RemoveWorkspaceData = GetBool(d, "remove_workspace_data", false);
                cp.RemoveBackups = GetBool(d, "remove_backups", false);
                cp.GooglePackEnabled = GetBool(d, "google_pack_enabled", false);
                cp.GoogleChannels = GetStringList(d, "google_channels");
                return cp;
            }
            catch
            {
                corrupt = true;
                return null;
            }
        }

        static DateTime GetCheckpointTimestampUtc(SetupCheckpoint cp, string path)
        {
            if (cp != null)
            {
                DateTime dt;
                if (!string.IsNullOrEmpty(cp.UpdatedUtc) &&
                    DateTime.TryParse(cp.UpdatedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                    return dt.ToUniversalTime();
                if (!string.IsNullOrEmpty(cp.StartedUtc) &&
                    DateTime.TryParse(cp.StartedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                    return dt.ToUniversalTime();
            }
            try { return File.GetLastWriteTimeUtc(path); } catch { return DateTime.MinValue; }
        }

        public static SetupCheckpoint TryLoadLatest(
            string interactiveUserProfile,
            bool includeProcessFallback,
            string existingInstallRoot,
            out bool corruptFound,
            out string loadedSourcePath)
        {
            corruptFound = false;
            loadedSourcePath = "";
            List<string> candidates = GetCheckpointPaths(interactiveUserProfile, includeProcessFallback);
            string jPath = GetJournalMirrorPath(existingInstallRoot);
            if (!string.IsNullOrEmpty(jPath))
            {
                bool already = false;
                foreach (string c in candidates)
                {
                    if (string.Equals(c, jPath, StringComparison.OrdinalIgnoreCase)) { already = true; break; }
                }
                if (!already) candidates.Add(jPath);
            }

            SetupCheckpoint best = null;
            DateTime bestTs = DateTime.MinValue;
            bool anyCorrupt = false;
            foreach (string path in candidates)
            {
                if (!File.Exists(path)) continue;
                bool isCorrupt;
                string fallbackRoot = string.Equals(path, jPath, StringComparison.OrdinalIgnoreCase) ? existingInstallRoot : "";
                SetupCheckpoint cp = TryLoadFromFile(path, fallbackRoot, out isCorrupt);
                if (isCorrupt)
                {
                    anyCorrupt = true;
                    continue;
                }
                if (cp != null)
                {
                    DateTime ts = GetCheckpointTimestampUtc(cp, path);
                    if (best == null || ts >= bestTs)
                    {
                        best = cp;
                        bestTs = ts;
                        loadedSourcePath = path;
                    }
                }
            }
            corruptFound = (best == null && anyCorrupt);
            return best;
        }
    }

    class PreflightReport
    {
        public string OsDescription = "";
        public string Architecture = "";
        public bool ArchitectureSupported = false;
        public bool IsAdmin = false;
        public string InteractiveUser = "";
        public string InteractiveUserSid = "";
        public string InteractiveUserProfile = "";
        public bool ElevatedAccountMismatch = false;

        public bool OfficialMuseInstalled = false;
        public string OfficialMuseVersion = "";

        public bool ExistingInstallFound = false;
        public bool IsLegacyMuseForWindows = false;
        public string ExistingInstallRoot = "";
        public string ExistingMode = "";
        public string ExistingSandboxDir = "";
        public int ExistingPort = 8888;
        public bool ExistingHasBootTask = true;
        public bool ExistingUserStopped = false;
        public bool ExistingSettingsCorrupt = false;
        public bool InterruptedJournalFound = false;
        public bool InterruptedCheckpointFound = false;
        public bool InterruptedCheckpointCorrupt = false;
        public SetupCheckpoint InterruptedCheckpoint = null;
        public string InterruptedCheckpointSource = "";
        public bool ExistingGooglePackEnabled = false;
        public List<string> ExistingGoogleChannels = new List<string>();

        public bool LegacySeedConflict = false;
        public string LegacySeedDetails = "";

        public bool Port8888InUse = false;
        public int Port8888Pid = -1;
        public string Port8888Owner = "";
        public bool Port8888IsOurJupyter = false;

        public long FreeDiskMbSystemDrive = 0;
        public bool PolicyBlocksScripts = false;
        public string ExecutionPolicySummary = "";
        public bool HasCscCompiler = false;

        public List<string> BlockingErrors = new List<string>();
        public List<string> Warnings = new List<string>();
        public List<string> InfoLines = new List<string>();

        public bool CanProceed { get { return BlockingErrors.Count == 0; } }
    }

    static class Preflight
    {
        public const long MinFreeDiskMb = 1500;
        public const string Csc64Path = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe";

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool IsWow64Process2(IntPtr hProcess, out ushort processMachine, out ushort nativeMachine);

        const ushort IMAGE_FILE_MACHINE_ARM64 = 0xAA64;
        const ushort IMAGE_FILE_MACHINE_AMD64 = 0x8664;

        public static string DetectNativeArchitecture()
        {
            try
            {
                ushort procMachine;
                ushort nativeMachine;
                if (IsWow64Process2(Process.GetCurrentProcess().Handle, out procMachine, out nativeMachine))
                {
                    if (nativeMachine == IMAGE_FILE_MACHINE_ARM64) return "Arm64";
                    if (nativeMachine == IMAGE_FILE_MACHINE_AMD64) return "x64";
                }
            }
            catch { }
            string procArch = (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ??
                               Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "").Trim();
            if (procArch.IndexOf("ARM64", StringComparison.OrdinalIgnoreCase) >= 0) return "Arm64";
            if (Environment.Is64BitOperatingSystem || procArch.Equals("AMD64", StringComparison.OrdinalIgnoreCase)) return "x64";
            return "x86";
        }

        public static bool IsCurrentProcessAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        static string RunHidden(string exe, string args, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                using (Process p = Process.Start(psi))
                {
                    // Drain stderr asynchronously to prevent pipe deadlocks while returning stdout only.
                    p.ErrorDataReceived += delegate { };
                    p.BeginErrorReadLine();
                    string outText = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                    else { p.WaitForExit(); }
                    return outText ?? "";
                }
            }
            catch { return ""; }
        }

        public static void ResolveInteractiveUser(PreflightReport r)
        {
            // When elevated via UAC under a separate administrator account,
            // Environment.UserName points to the admin account rather than the
            // interactive desktop user. Inspect explorer.exe's owner SID first
            // and map it via ProfileList so paths and tasks belong to the actual user.
            string curUser = Environment.UserName ?? "";
            string curProfile = Environment.GetEnvironmentVariable("USERPROFILE") ?? "";
            string curSid = "";
            try { curSid = WindowsIdentity.GetCurrent().User.Value; } catch { }

            r.InteractiveUser = curUser;
            r.InteractiveUserSid = curSid;
            r.InteractiveUserProfile = curProfile;

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT ProcessId, SessionId FROM Win32_Process WHERE Name = 'explorer.exe'"))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        object[] sidArgs = new object[1];
                        mo.InvokeMethod("GetOwnerSid", sidArgs);
                        string sid = sidArgs[0] != null ? sidArgs[0].ToString() : "";
                        object[] ownerArgs = new object[2];
                        mo.InvokeMethod("GetOwner", ownerArgs);
                        string user = ownerArgs[0] != null ? ownerArgs[0].ToString() : "";
                        if (!string.IsNullOrEmpty(sid) && sid.StartsWith("S-1-5-21-"))
                        {
                            string prof = ReadProfilePathForSid(sid);
                            if (!string.IsNullOrEmpty(prof) && Directory.Exists(prof))
                            {
                                r.InteractiveUserSid = sid;
                                if (!string.IsNullOrEmpty(user)) r.InteractiveUser = user;
                                r.InteractiveUserProfile = prof;
                                if (!string.IsNullOrEmpty(curSid) &&
                                    !string.Equals(curSid, sid, StringComparison.OrdinalIgnoreCase))
                                {
                                    r.ElevatedAccountMismatch = true;
                                }
                                break;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        static string ReadProfilePathForSid(string sid)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\" + sid))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("ProfileImagePath");
                        if (v != null) return Environment.ExpandEnvironmentVariables(v.ToString());
                    }
                }
            }
            catch { }
            return null;
        }

        public const int RunSteps = 4;

        // onStep hears how many of the RunSteps are done.
        public static PreflightReport Run(Action<int> onStep = null)
        {
            if (onStep == null) onStep = delegate { };
            PreflightReport r = new PreflightReport();
            r.OsDescription = Environment.OSVersion.VersionString;
            r.Architecture = DetectNativeArchitecture();
            r.ArchitectureSupported = string.Equals(r.Architecture, "x64", StringComparison.OrdinalIgnoreCase);
            r.IsAdmin = IsCurrentProcessAdmin();
            r.HasCscCompiler = File.Exists(Csc64Path);

            ResolveInteractiveUser(r);

            if (!r.ArchitectureSupported)
            {
                r.BlockingErrors.Add(
                    "Unsupported CPU architecture: " + r.Architecture +
                    ". MuseUnleashed currently supports Windows 10/11 x64 only (Arm64 and x86 are blocked before making any changes).");
            }
            if (!r.IsAdmin)
            {
                r.BlockingErrors.Add(
                    "Administrator privileges are required to register Windows Firewall rules and scheduled tasks (even in Sandbox mode, where tasks run Limited). Right-click and choose Run as administrator.");
            }
            if (r.ElevatedAccountMismatch)
            {
                r.Warnings.Add(
                    "Elevated token belongs to a different account than the interactive desktop user. Setup will target interactive user '" +
                    r.InteractiveUser + "' (" + r.InteractiveUserProfile + ").");
            }

            // Disk space on system drive
            try
            {
                string sysDrive = Path.GetPathRoot(Environment.SystemDirectory);
                DriveInfo di = new DriveInfo(sysDrive);
                r.FreeDiskMbSystemDrive = di.AvailableFreeSpace / (1024L * 1024L);
                if (r.FreeDiskMbSystemDrive < MinFreeDiskMb)
                {
                    r.BlockingErrors.Add(
                        "Insufficient free disk space on " + sysDrive + " (" + r.FreeDiskMbSystemDrive +
                        " MB free; at least " + MinFreeDiskMb + " MB required for Python venv and backups).");
                }
            }
            catch { }

            onStep(1);

            // Official Meta Muse Windows app detection (INFORMATIONAL ONLY — never blocks!)
            try
            {
                string museOut = RunHidden("powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -Command " +
                    "\"$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $p = Get-AppxPackage -Name 'Facebook.Muse' -ErrorAction SilentlyContinue | Select-Object -First 1; if ($p) { $p.Version }\"",
                    10000).Trim();
                if (!string.IsNullOrEmpty(museOut))
                {
                    r.OfficialMuseInstalled = true;
                    r.OfficialMuseVersion = museOut;
                    r.InfoLines.Add("[INFO] Official Meta Muse Windows app detected (version " + museOut + ") — MuseUnleashed will coexist cleanly.");
                }
                else
                {
                    r.InfoLines.Add("[INFO] Official Meta Muse Windows app (Facebook.Muse) not detected. This is optional — you can still complete Core Cloud Handoff using Muse on web or mobile.");
                }
            }
            catch { }

            onStep(2);

            // Existing install detection (MuseUnleashed or legacy MuseForWindows)
            DetectExistingInstall(r);

            // Legacy Seed-* conflict detection
            DetectLegacySeed(r);

            // Port 8888 check
            DetectPort8888(r);
            onStep(3);

            // PowerShell Group Policy ExecutionPolicy check
            try
            {
                string pol = RunHidden("powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -Command " +
                    "\"$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; Get-ExecutionPolicy -List | ForEach-Object { $_.Scope.ToString() + '=' + $_.ExecutionPolicy.ToString() }\"",
                    10000).Trim();
                r.ExecutionPolicySummary = pol.Replace("\r\n", ", ").Replace("\n", ", ");
                if (pol.IndexOf("MachinePolicy=Restricted", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    pol.IndexOf("UserPolicy=Restricted", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    pol.IndexOf("MachinePolicy=AllSigned", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    pol.IndexOf("UserPolicy=AllSigned", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    r.PolicyBlocksScripts = true;
                    r.Warnings.Add(
                        "Windows Group Policy restricts PowerShell scripts (" + r.ExecutionPolicySummary +
                        "). Managed/corporate policies are never overridden.");
                }
            }
            catch { }

            r.InfoLines.Add("[INFO] Target user: " + r.InteractiveUser + " (" + r.InteractiveUserProfile + ")");
            r.InfoLines.Add("[INFO] Architecture: " + r.Architecture + " | Local csc.exe: " + (r.HasCscCompiler ? "Available" : "Missing (will use SHA256-verified embedded Tray fallback)"));
            r.InfoLines.Add("[INFO] Free disk on system drive: " + r.FreeDiskMbSystemDrive + " MB (estimated download ~350 MB, disk ~900 MB)");
            return r;
        }

        internal static bool HasInstalledRuntime(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            string settings = Path.Combine(dir, @"MuseBridge\Tray\MuseBridgeTray.settings.json");
            string trayExe = Path.Combine(dir, @"MuseBridge\Tray\MuseBridgeTray.exe");
            string journal = Path.Combine(dir, @"MuseBridge\Tray\install-journal.json");
            return File.Exists(settings) || File.Exists(trayExe) || File.Exists(journal);
        }

        internal static bool HasPartialInstallArtifacts(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return File.Exists(Path.Combine(dir, @"MuseBridge\build-commit.txt")) ||
                File.Exists(Path.Combine(dir, @"jupyter-env\Scripts\python.exe")) ||
                File.Exists(Path.Combine(dir, @"MuseBridge\Tray\install-journal.json")) ||
                File.Exists(Path.Combine(dir, @"MuseBridge\JupyterConfig\jupyter_server_config.json"));
        }

        internal static bool IsHandoffArtifactsIntact(string installRoot)
        {
            if (string.IsNullOrWhiteSpace(installRoot) || !Directory.Exists(installRoot)) return false;
            string root = Path.GetFullPath(installRoot.Trim()).TrimEnd('\\');
            return File.Exists(Path.Combine(root, @"MuseBridge\Tray\MuseBridgeTray.exe")) &&
                File.Exists(Path.Combine(root, @"MuseBridge\Tray\MuseBridgeTray.settings.json")) &&
                File.Exists(Path.Combine(root, @"MuseBridge\JupyterConfig\jupyter_server_config.json"));
        }

        internal static void LoadInterruptedCheckpointIntoReport(PreflightReport r)
        {
            if (r == null) return;
            bool corrupt;
            string src;
            SetupCheckpoint cp = SetupCheckpointStore.TryLoadLatest(
                r.InteractiveUserProfile,
                r.ElevatedAccountMismatch,
                r.ExistingInstallRoot,
                out corrupt,
                out src);

            if (cp != null)
            {
                if (string.IsNullOrWhiteSpace(cp.InstallRoot) && !string.IsNullOrWhiteSpace(r.ExistingInstallRoot))
                    cp.InstallRoot = r.ExistingInstallRoot;
                if (string.IsNullOrWhiteSpace(cp.InstallRoot))
                    cp.InstallRoot = @"C:\MuseUnleashed";

                // Self-healing: if checkpoint claims PC setup finished (phase=handoff), confirm on-disk runtime is intact.
                if (string.Equals(cp.Phase, "handoff", StringComparison.OrdinalIgnoreCase) &&
                    !IsHandoffArtifactsIntact(cp.InstallRoot))
                {
                    cp.Phase = "installing";
                    cp.CurrentStep = "tray_and_acl";
                    cp.RemoveCompletedStep("tray_and_acl");
                    cp.RemoveCompletedStep("verify_bridge");
                }

                r.InterruptedCheckpointFound = true;
                r.InterruptedCheckpointCorrupt = false;
                r.InterruptedCheckpoint = cp;
                r.InterruptedCheckpointSource = src;
                r.InterruptedJournalFound = true;
                r.InfoLines.Add("[INFO] Interrupted setup checkpoint detected (phase=" + cp.Phase +
                    ", action=" + cp.Action + ", step=" + cp.CurrentStep + ", root=" + cp.InstallRoot + ")");
                return;
            }

            if (corrupt)
            {
                SetupCheckpoint fallback = new SetupCheckpoint();
                fallback.Action = r.ExistingInstallFound ? "Repair" : "FreshInstall";
                fallback.Phase = "failed";
                fallback.InstallRoot = !string.IsNullOrWhiteSpace(r.ExistingInstallRoot) ? r.ExistingInstallRoot : @"C:\MuseUnleashed";
                fallback.Mode = string.IsNullOrWhiteSpace(r.ExistingMode) ? "full" : r.ExistingMode;
                fallback.SandboxDir = r.ExistingSandboxDir ?? "";
                fallback.Port = r.ExistingPort > 0 ? r.ExistingPort : 8888;
                fallback.HasBootTask = r.ExistingHasBootTask;
                fallback.NeedsHandoff = !r.ExistingInstallFound;
                fallback.CurrentStep = "preflight";

                r.InterruptedCheckpointCorrupt = true;
                r.InterruptedCheckpointFound = true;
                r.InterruptedCheckpoint = fallback;
                r.InterruptedJournalFound = true;
                r.InfoLines.Add("[INFO] Corrupted setup checkpoint detected; synthesized safe recovery state for " + fallback.InstallRoot);
                return;
            }

            if (!r.ExistingInstallFound)
            {
                List<string> partialRoots = new List<string>();
                if (string.IsNullOrEmpty(SetupCheckpointStore.TestAppDataRootOverride))
                    partialRoots.Add(@"C:\MuseUnleashed");
                if (!string.IsNullOrWhiteSpace(r.InteractiveUserProfile))
                    partialRoots.Add(Path.Combine(r.InteractiveUserProfile.Trim(), "MuseUnleashed"));

                foreach (string cand in partialRoots)
                {
                    if (HasPartialInstallArtifacts(cand))
                    {
                        SetupCheckpoint synth = new SetupCheckpoint();
                        synth.Action = "FreshInstall";
                        synth.Phase = "installing";
                        synth.InstallRoot = cand;
                        synth.Mode = string.Equals(cand, @"C:\MuseUnleashed", StringComparison.OrdinalIgnoreCase) ? "full" : "sandbox";
                        synth.SandboxDir = Path.Combine(cand, "workspace");
                        synth.Port = 8888;
                        synth.HasBootTask = true;
                        synth.NeedsHandoff = true;
                        synth.CurrentStep = "tray_and_acl";
                        if (File.Exists(Path.Combine(cand, @"MuseBridge\build-commit.txt")))
                            synth.AddCompletedStep("payload");
                        if (File.Exists(Path.Combine(cand, @"jupyter-env\Scripts\python.exe")))
                            synth.AddCompletedStep("venv_jupyter");

                        r.InterruptedCheckpointFound = true;
                        r.InterruptedCheckpoint = synth;
                        r.InterruptedJournalFound = true;
                        r.InfoLines.Add("[INFO] Partial unfinished setup folder detected at " + cand);
                        return;
                    }
                }
            }
        }

        static void DetectExistingInstall(PreflightReport r)
        {
            List<string> candidates = new List<string>();

            // 0. Check any checkpoint's custom InstallRoot first so interrupted non-default paths are discovered
            bool earlyCorrupt;
            string earlySrc;
            SetupCheckpoint earlyCp = SetupCheckpointStore.TryLoadLatest(
                r.InteractiveUserProfile, r.ElevatedAccountMismatch, "", out earlyCorrupt, out earlySrc);
            if (earlyCp != null && !string.IsNullOrWhiteSpace(earlyCp.InstallRoot))
                candidates.Add(earlyCp.InstallRoot);

            // 1. Check MuseBridge-Login scheduled task action path next
            try
            {
                string taskExe = RunHidden("powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -Command " +
                    "\"$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; try { (Get-ScheduledTask -TaskName 'MuseBridge-Login' -ErrorAction Stop).Actions[0].Execute } catch { '' }\"",
                    8000).Trim().Trim('"');
                if (!string.IsNullOrEmpty(taskExe) && taskExe.IndexOf(@"\MuseBridge\Tray\", StringComparison.OrdinalIgnoreCase) > 0)
                {
                    string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(taskExe), @"..\.."));
                    candidates.Add(root);
                }
            }
            catch { }

            candidates.Add(@"C:\MuseUnleashed");
            if (!string.IsNullOrEmpty(r.InteractiveUserProfile))
                candidates.Add(Path.Combine(r.InteractiveUserProfile, "MuseUnleashed"));
            candidates.Add(@"C:\MuseForWindows"); // legacy migration detection
            if (!string.IsNullOrEmpty(r.InteractiveUserProfile))
                candidates.Add(Path.Combine(r.InteractiveUserProfile, "MuseForWindows")); // legacy migration detection

            foreach (string cand in candidates)
            {
                if (HasInstalledRuntime(cand))
                {
                    string settings = Path.Combine(cand, @"MuseBridge\Tray\MuseBridgeTray.settings.json");
                    string journal = Path.Combine(cand, @"MuseBridge\Tray\install-journal.json");
                    r.ExistingInstallFound = true;
                    r.ExistingInstallRoot = cand;
                    r.IsLegacyMuseForWindows = Path.GetFileName(cand.TrimEnd('\\')).Equals("MuseForWindows", StringComparison.OrdinalIgnoreCase);
                    r.ExistingUserStopped = File.Exists(Path.Combine(cand, @"MuseBridge\Tray\user_stopped.flag"));
                    r.InterruptedJournalFound = File.Exists(journal);
                    ReadExistingSettings(r, settings);
                    ReadExistingInstallState(r, Path.Combine(cand, @"MuseBridge\Tray\install-state.json"));
                    r.InfoLines.Add("[INFO] Existing install found at " + cand +
                        (r.IsLegacyMuseForWindows ? " (legacy MuseForWindows layout — will migrate in place without moving folder)" : "") +
                        ", Mode=" + (string.IsNullOrEmpty(r.ExistingMode) ? "full" : r.ExistingMode));
                    if (r.InterruptedJournalFound)
                        r.Warnings.Add("An unfinished previous install journal was detected at " + journal + "; Repair or Update will reconcile it cleanly.");
                    break;
                }
            }

            LoadInterruptedCheckpointIntoReport(r);
        }

        static void ReadExistingSettings(PreflightReport r, string settingsPath)
        {
            r.ExistingMode = "full";
            if (!File.Exists(settingsPath)) return;
            try
            {
                string raw = File.ReadAllText(settingsPath, Encoding.UTF8);
                if (raw.Length > 0 && raw[0] == '\uFEFF') raw = raw.Substring(1);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(raw);
                if (d == null) return;
                object v;
                if (d.TryGetValue("Mode", out v) && v != null && !string.IsNullOrWhiteSpace(v.ToString()))
                    r.ExistingMode = v.ToString().Trim().ToLowerInvariant();
                if (d.TryGetValue("SandboxDir", out v) && v != null)
                    r.ExistingSandboxDir = v.ToString().Trim();
                if (d.TryGetValue("Port", out v) && v != null)
                {
                    int p;
                    if (!(v is bool) && int.TryParse(v.ToString(), out p) && p >= 1 && p <= 65535)
                        r.ExistingPort = p;
                }
                if (d.TryGetValue("HasBootTask", out v) && v is bool)
                    r.ExistingHasBootTask = (bool)v;
            }
            catch
            {
                r.ExistingSettingsCorrupt = true;
                r.Warnings.Add("Existing MuseBridgeTray.settings.json is unreadable or corrupted; Repair will rebuild it safely.");
            }
        }

        static void ReadExistingInstallState(PreflightReport r, string statePath)
        {
            if (!File.Exists(statePath)) return;
            try
            {
                string raw = File.ReadAllText(statePath, Encoding.UTF8);
                if (raw.Length > 0 && raw[0] == '\uFEFF') raw = raw.Substring(1);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(raw);
                if (d == null) return;
                object v;
                if (d.TryGetValue("google_pack_enabled", out v) && v is bool)
                    r.ExistingGooglePackEnabled = (bool)v;
                if (d.TryGetValue("selected_channels", out v) && v is System.Collections.ArrayList)
                {
                    foreach (object item in (System.Collections.ArrayList)v)
                    {
                        if (item != null) r.ExistingGoogleChannels.Add(item.ToString().Trim().ToLowerInvariant());
                    }
                }
            }
            catch { }
        }

        static void DetectLegacySeed(PreflightReport r)
        {
            try
            {
                string outText = RunHidden("powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -Command " +
                    "\"$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $t = Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -like 'Seed-*' -and $_.State -ne 'Disabled' }; " +
                    "$p = Get-Process -Name 'SeedJupyterTray' -ErrorAction SilentlyContinue; " +
                    "@($t | ForEach-Object { 'Task:' + $_.TaskName }) + @($p | ForEach-Object { 'Proc:' + $_.ProcessName + '(' + $_.Id + ')' }) -join '; '\"",
                    8000).Trim();
                if (!string.IsNullOrEmpty(outText))
                {
                    r.LegacySeedConflict = true;
                    r.LegacySeedDetails = outText;
                    r.Warnings.Add("Active legacy Seed installation detected (" + outText + "). Setup will not silently kill it; disable legacy Seed tasks or stop SeedJupyterTray before starting MuseUnleashed on port 8888.");
                }
            }
            catch { }
        }

        static void DetectPort8888(PreflightReport r)
        {
            try
            {
                string ns = RunHidden("netstat.exe", "-ano", 8000);
                foreach (string line in ns.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] parts = line.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 5 && parts[0] == "TCP" && parts[1].EndsWith(":8888") && parts[3] == "LISTENING")
                    {
                        int pid;
                        if (int.TryParse(parts[4], out pid) && pid > 0)
                        {
                            r.Port8888InUse = true;
                            r.Port8888Pid = pid;
                            try
                            {
                                using (Process p = Process.GetProcessById(pid))
                                    r.Port8888Owner = p.ProcessName;
                            }
                            catch { r.Port8888Owner = "unknown"; }
                            if (r.ExistingInstallFound &&
                                (r.Port8888Owner.IndexOf("jupyter", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 r.Port8888Owner.IndexOf("python", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                r.Port8888IsOurJupyter = true;
                                r.InfoLines.Add("[INFO] Port 8888 is currently in use by existing Jupyter (PID " + pid + ").");
                            }
                            else
                            {
                                r.Warnings.Add("Port 8888 is occupied by PID " + pid + " (" + r.Port8888Owner + "). Close that app or pick a different port before starting the bridge.");
                            }
                            break;
                        }
                    }
                }
            }
            catch { }
        }

        // Checks the chosen folders. Returns "" when they are fine, otherwise the end of a UiStrings key
        // ("Path_" + result); detail is the text that belongs into that message.
        internal static string CheckInstallPaths(string installRoot, string mode, string sandboxDir, string userProfile, out string detail)
        {
            detail = "";
            if (string.IsNullOrWhiteSpace(installRoot)) return "InstallEmpty";
            string fullRoot;
            try { fullRoot = Path.GetFullPath(installRoot.Trim()).TrimEnd('\\'); }
            catch (Exception ex) { detail = ex.Message; return "InstallInvalid"; }
            if (fullRoot.Length <= 3) return "InstallDriveRoot"; // e.g. "C:" or "C:\"

            string[] bannedPrefixes = new string[] {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"C:\Users\Public"
            };
            foreach (string bp in bannedPrefixes)
            {
                if (string.IsNullOrEmpty(bp)) continue;
                string norm = Path.GetFullPath(bp).TrimEnd('\\');
                if (fullRoot.Equals(norm, StringComparison.OrdinalIgnoreCase) ||
                    fullRoot.StartsWith(norm + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    detail = norm;
                    return "InstallSystem";
                }
            }
            if (!string.IsNullOrEmpty(userProfile) &&
                fullRoot.Equals(Path.GetFullPath(userProfile).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                detail = Path.Combine(userProfile, "MuseUnleashed");
                return "InstallProfile";
            }

            if (string.Equals(mode, "sandbox", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(sandboxDir)) return "WorkspaceEmpty";
                string fullSb;
                try { fullSb = Path.GetFullPath(sandboxDir.Trim()).TrimEnd('\\'); }
                catch (Exception ex) { detail = ex.Message; return "WorkspaceInvalid"; }
                if (fullSb.Length <= 3) return "WorkspaceDriveRoot";
                // Muse can browse the workspace, so it must not reach the password file, the settings, or the command history.
                foreach (string dir in new string[] { "Tray", "JupyterConfig", "CommandLog" })
                    if (IsSameOrParent(fullSb, Path.Combine(fullRoot, "MuseBridge", dir))) return "WorkspaceUnsafe";
            }
            return "";
        }

        // The same check as an English sentence, for logs and reports.
        public static string ValidateInstallPaths(string installRoot, string mode, string sandboxDir, string userProfile)
        {
            string detail;
            string problem = CheckInstallPaths(installRoot, mode, sandboxDir, userProfile, out detail);
            return problem.Length == 0 ? "" : string.Format(UiStrings.TextFor("en", "Path_" + problem), detail);
        }

        static bool IsSameOrParent(string parentCandidate, string childPath)
        {
            string p = Path.GetFullPath(parentCandidate).TrimEnd('\\');
            string c = Path.GetFullPath(childPath).TrimEnd('\\');
            return c.Equals(p, StringComparison.OrdinalIgnoreCase) ||
                   c.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase);
        }

        internal static ExistingHealthReport EvaluateExistingHealth(
            bool isLegacy,
            bool userStopped,
            string installedCommit,
            string targetCommit,
            bool checkRan,
            int checkExitCode,
            string checkJson)
        {
            ExistingHealthReport hr = new ExistingHealthReport();
            hr.IsLegacy = isLegacy;
            hr.UserStopped = userStopped;
            hr.InstalledCommit = (installedCommit ?? "").Trim();
            hr.TargetCommit = (targetCommit ?? "").Trim();
            hr.VersionMatches = !string.IsNullOrEmpty(hr.InstalledCommit) &&
                !string.IsNullOrEmpty(hr.TargetCommit) &&
                string.Equals(hr.InstalledCommit, hr.TargetCommit, StringComparison.OrdinalIgnoreCase);

            string overall = "";
            bool jsonValid = false;
            if (checkRan && !string.IsNullOrWhiteSpace(checkJson))
            {
                try
                {
                    string raw = checkJson.Trim();
                    int braceIdx = raw.IndexOf('{');
                    int lastBrace = raw.LastIndexOf('}');
                    if (braceIdx >= 0 && lastBrace > braceIdx)
                        raw = raw.Substring(braceIdx, lastBrace - braceIdx + 1);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(raw);
                    if (d != null)
                    {
                        jsonValid = true;
                        object oVal;
                        if (d.TryGetValue("overall", out oVal) && oVal != null)
                            overall = oVal.ToString().Trim().ToUpperInvariant();
                        object fObj;
                        if (d.TryGetValue("failed", out fObj) && fObj is System.Collections.IEnumerable && !(fObj is string))
                        {
                            foreach (object item in (System.Collections.IEnumerable)fObj)
                            {
                                if (item == null) continue;
                                string s = item.ToString().Trim();
                                if (!string.IsNullOrEmpty(s)) hr.FailedSegments.Add(s);
                            }
                        }
                        object segsObj;
                        if (d.TryGetValue("segments", out segsObj) && segsObj is System.Collections.IEnumerable && !(segsObj is string))
                        {
                            foreach (object item in (System.Collections.IEnumerable)segsObj)
                            {
                                Dictionary<string, object> sd = item as Dictionary<string, object>;
                                if (sd == null) continue;
                                object nObj, stObj;
                                string name = (sd.TryGetValue("name", out nObj) && nObj != null) ? nObj.ToString().Trim() : "";
                                string state = (sd.TryGetValue("state", out stObj) && stObj != null) ? stObj.ToString().Trim().ToUpperInvariant() : "";
                                if (!string.IsNullOrEmpty(name))
                                    hr.Segments.Add(new ExistingHealthSegment { Name = name, State = state });
                            }
                        }
                    }
                }
                catch
                {
                    jsonValid = false;
                }
            }

            if (isLegacy)
            {
                hr.Status = "legacy_upgrade";
                hr.RecommendedAction = "Update";
            }
            else if (userStopped)
            {
                hr.Status = "stopped";
                hr.RecommendedAction = "Update";
            }
            else if (!checkRan || !jsonValid)
            {
                hr.Status = "check_failed";
                hr.RecommendedAction = "Update";
            }
            else if (overall != "PASS" || checkExitCode != 0 || hr.FailedSegments.Count > 0)
            {
                hr.Status = "issues";
                hr.RecommendedAction = "Update";
            }
            else if (!hr.VersionMatches)
            {
                hr.Status = "healthy_update";
                hr.RecommendedAction = "Update";
            }
            else
            {
                hr.Status = "healthy_current";
                hr.RecommendedAction = "ConnectMuse";
            }
            return hr;
        }

        public static ExistingHealthReport RunExistingHealthCheck(
            string installRoot,
            bool isLegacy,
            bool userStopped,
            string targetCommit,
            Action<int, int> onProgress = null)
        {
            string installedCommit = "";
            if (!string.IsNullOrWhiteSpace(installRoot))
            {
                try
                {
                    string commitPath = Path.Combine(installRoot.Trim(), @"MuseBridge\build-commit.txt");
                    if (File.Exists(commitPath))
                        installedCommit = File.ReadAllText(commitPath, Encoding.UTF8).TrimStart('\uFEFF').Trim();
                }
                catch { }
            }

            if (isLegacy || userStopped)
            {
                return EvaluateExistingHealth(isLegacy, userStopped, installedCommit, targetCommit, false, 0, "");
            }

            if (string.IsNullOrWhiteSpace(installRoot) || !Directory.Exists(installRoot))
            {
                return EvaluateExistingHealth(isLegacy, userStopped, installedCommit, targetCommit, false, -1, "");
            }

            string venvPy = Path.Combine(installRoot.Trim(), @"jupyter-env\Scripts\python.exe");
            string checkScript = Path.Combine(installRoot.Trim(), @"scripts\check-all.py");
            if (!File.Exists(venvPy) || !File.Exists(checkScript))
            {
                return EvaluateExistingHealth(isLegacy, userStopped, installedCommit, targetCommit, false, -1, "");
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(
                    venvPy,
                    "\"" + checkScript + "\" --install-root \"" + installRoot.Trim().TrimEnd('\\') + "\" --json");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.EnvironmentVariables["MUSE_CHECK_PROGRESS"] = "1";
                // An older installation does not report its steps, so it counts as one long step.
                if (onProgress != null) onProgress(0, File.ReadAllText(checkScript).Contains("MUSE_CHECK_PROGRESS") ? 6 : 1);
                using (Process p = Process.Start(psi))
                {
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        System.Text.RegularExpressions.Match step = System.Text.RegularExpressions.Regex.Match(e.Data ?? "", @"^PROGRESS (\d{1,3})/(\d{1,3})$");
                        if (step.Success && onProgress != null) onProgress(int.Parse(step.Groups[1].Value), int.Parse(step.Groups[2].Value));
                    };
                    p.BeginErrorReadLine();
                    string outText = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(25000))
                    {
                        try { p.Kill(); } catch { }
                        return EvaluateExistingHealth(isLegacy, userStopped, installedCommit, targetCommit, false, -2, "");
                    }
                    p.WaitForExit();
                    return EvaluateExistingHealth(isLegacy, userStopped, installedCommit, targetCommit, true, p.ExitCode, outText ?? "");
                }
            }
            catch
            {
                return EvaluateExistingHealth(isLegacy, userStopped, installedCommit, targetCommit, false, -1, "");
            }
        }
    }
}
