// Preflight.cs - Read-only system preflight checks run before modifying any PC state.
// Detects OS/architecture (blocks Arm64/x86), elevation, actual interactive user profile,
// existing MuseUnleashed or legacy MuseForWindows / Seed-* installs, official Meta Muse app
// (informational only, never blocking), port 8888, disk space, path safety, and Group Policy.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        public bool InterruptedJournalFound = false;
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

        public static PreflightReport Run()
        {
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

            // Existing install detection (MuseUnleashed or legacy MuseForWindows)
            DetectExistingInstall(r);

            // Legacy Seed-* conflict detection
            DetectLegacySeed(r);

            // Port 8888 check
            DetectPort8888(r);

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

        static void DetectExistingInstall(PreflightReport r)
        {
            List<string> candidates = new List<string>();
            // 1. Check MuseBridge-Login scheduled task action path first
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

        public static string ValidateInstallPaths(string installRoot, string mode, string sandboxDir, string userProfile)
        {
            if (string.IsNullOrWhiteSpace(installRoot))
                return "Install folder path cannot be empty.";
            string fullRoot;
            try { fullRoot = Path.GetFullPath(installRoot.Trim()).TrimEnd('\\'); }
            catch (Exception ex) { return "Invalid install folder path: " + ex.Message; }

            if (fullRoot.Length <= 3) // e.g. "C:" or "C:\"
                return "Install folder cannot be a drive root (" + fullRoot + "). Choose a dedicated subfolder such as C:\\MuseUnleashed.";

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
                    return "Unsafe install path (" + fullRoot + "): cannot install inside system or public shared folder " + norm + ".";
            }
            if (!string.IsNullOrEmpty(userProfile) &&
                fullRoot.Equals(Path.GetFullPath(userProfile).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return "Install folder cannot be your user profile root directly; use a dedicated subfolder such as " + Path.Combine(userProfile, "MuseUnleashed") + ".";

            if (string.Equals(mode, "sandbox", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(sandboxDir))
                    return "SandboxDir cannot be empty in sandbox mode.";
                string fullSb;
                try { fullSb = Path.GetFullPath(sandboxDir.Trim()).TrimEnd('\\'); }
                catch (Exception ex) { return "Invalid SandboxDir path: " + ex.Message; }
                if (fullSb.Length <= 3)
                    return "SandboxDir cannot be a drive root.";

                string trayDir = Path.Combine(fullRoot, @"MuseBridge\Tray");
                string cfgDir = Path.Combine(fullRoot, @"MuseBridge\JupyterConfig");
                if (IsSameOrParent(fullSb, trayDir) || IsSameOrParent(fullSb, cfgDir))
                    return "Unsafe SandboxDir: SandboxDir must NOT contain MuseBridge\\Tray (password file and settings) or MuseBridge\\JupyterConfig.";
            }

            return "";
        }

        static bool IsSameOrParent(string parentCandidate, string childPath)
        {
            string p = Path.GetFullPath(parentCandidate).TrimEnd('\\');
            string c = Path.GetFullPath(childPath).TrimEnd('\\');
            return c.Equals(p, StringComparison.OrdinalIgnoreCase) ||
                   c.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
