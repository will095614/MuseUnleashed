// MuseBridgeTray.cs - MuseUnleashed Tray runtime (internal component name: MuseBridge)
// System tray UI, Bridge Status / Logs viewer, built-in Fix bridge diagnostics & repair,
// pre-login headless boot runner (--headless), and per-minute watchdog (--watchdog).
//
// Reads environment settings from MuseBridgeTray.settings.json next to this exe
// (<MuseUnleashed>\MuseBridge\Tray\). Schema v2 requires explicit Mode ("full" or "sandbox");
// corrupt JSON, missing settings, unsupported schema versions, or sandbox running elevated
// all FAIL CLOSED (refuse to start Jupyter). Legacy v1 settings (no SchemaVersion, no Mode)
// default to "full" during migration.
//
// Build with built-in .NET Framework 4.x csc.exe (UTF-8 codepage 65001, no Visual Studio):
//   C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /codepage:65001 \
//     /win32manifest:MuseBridgeTray.manifest /win32icon:..\assets\muse-unleashed-icon.ico \
//     /resource:..\assets\muse-unleashed-icon.ico,MuseBridgeTray.app-icon.ico \
//     /resource:..\assets\muse-unleashed-icon.png,MuseBridgeTray.app-icon.png \
//     /out:Tray\MuseBridgeTray.exe \
//     /reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Windows.Forms.dll \
//     /reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Drawing.dll \
//     /reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll \
//     /reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Management.dll \
//     MuseBridgeTray.cs TrayStrings.cs TextMask.cs UiTheme.cs UiLayout.cs UiControls.cs CommandHistory.cs \
//     TrayHandoffServer.cs CompanionForm.cs
// specs/install-manifest.json lists the same sources ("tray_sources"); scripts/check-docs.py compares every copy.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using MuseUi;

namespace MuseBridgeTray
{
    static class Program
    {
        const string ShowWindowEventBase = "MuseBridgeShowWindowEvent";
        const uint LABEL_SECURITY_INFORMATION = 0x00000010;
        const int SE_KERNEL_OBJECT = 6;
        const uint SDDL_REVISION_1 = 1;

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
            string StringSecurityDescriptor, uint StringSDRevision, out IntPtr SecurityDescriptor, out uint SecurityDescriptorSize);

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetSecurityDescriptorSacl(
            IntPtr pSecurityDescriptor, out bool lpbSaclPresent, out IntPtr pSacl, out bool lpbSaclDefaulted);

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern uint SetSecurityInfo(
            IntPtr handle, int ObjectType, uint SecurityInfo, IntPtr psidOwner, IntPtr psidGroup, IntPtr pDacl, IntPtr pSacl);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr LocalFree(IntPtr hMem);

        static void ApplyMediumIntegrityLabel(EventWaitHandle ev)
        {
            if (ev == null) return;
            IntPtr sd = IntPtr.Zero;
            uint sdSize;
            try
            {
                if (!ConvertStringSecurityDescriptorToSecurityDescriptor("S:(ML;;NW;;;ME)", SDDL_REVISION_1, out sd, out sdSize))
                    return;
                bool saclPresent;
                bool saclDefaulted;
                IntPtr pSacl;
                if (GetSecurityDescriptorSacl(sd, out saclPresent, out pSacl, out saclDefaulted) && saclPresent)
                {
                    SetSecurityInfo(ev.SafeWaitHandle.DangerousGetHandle(), SE_KERNEL_OBJECT, LABEL_SECURITY_INFORMATION,
                        IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, pSacl);
                }
            }
            catch { }
            finally
            {
                if (sd != IntPtr.Zero) LocalFree(sd);
            }
        }

        static Mutex trayMutex;
        static Mutex headlessMutex;
        static Mutex uiActiveMutex;

        public static bool SignalRunningInstanceToShow()
        {
            return SignalRunningInstanceToShow(ShowWindowEventBase);
        }

        internal static bool SignalRunningInstanceToShow(string eventBaseName)
        {
            foreach (string name in new string[] { "Global\\" + eventBaseName, "Local\\" + eventBaseName })
            {
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(name, EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize))
                    {
                        ev.Set();
                        return true;
                    }
                }
                catch { }
            }
            return false;
        }

        public static EventWaitHandle CreateShowWindowEvent()
        {
            return CreateShowWindowEvent(ShowWindowEventBase);
        }

        internal static EventWaitHandle CreateShowWindowEvent(string eventBaseName)
        {
            EventWaitHandleSecurity sec = null;
            try
            {
                sec = new EventWaitHandleSecurity();
                SecurityIdentifier curUser = WindowsIdentity.GetCurrent().User;
                if (curUser != null)
                    sec.AddAccessRule(new EventWaitHandleAccessRule(curUser, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                sec.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
                sec.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
            }
            catch { sec = null; }

            foreach (string name in new string[] { "Global\\" + eventBaseName, "Local\\" + eventBaseName })
            {
                try
                {
                    bool createdNew;
                    EventWaitHandle ev = (sec != null)
                        ? new EventWaitHandle(false, EventResetMode.AutoReset, name, out createdNew, sec)
                        : new EventWaitHandle(false, EventResetMode.AutoReset, name, out createdNew);
                    // Apply Medium Mandatory Integrity Label alongside the strict user-SID DACL so a
                    // non-elevated same-user launch can wake an elevated Full-mode Tray instance while
                    // blocking Low-IL/AppContainer and all other users.
                    ApplyMediumIntegrityLabel(ev);
                    return ev;
                }
                catch { }
            }
            return null;
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try { Core.Log("tray.log", "Unhandled exception: " + e.ExceptionObject); } catch { }
                try { Core.Log("headless.log", "Unhandled exception: " + e.ExceptionObject); } catch { }
                Environment.Exit(1);
            };

            if (args.Length > 0 && args[0] == "--watchdog")
            {
                Core.ProcessMode = "watchdog";
                WatchdogCheck();
                return;
            }

            if (args.Length > 0 && args[0] == "--version")
            {
                Console.WriteLine("MuseUnleashed MuseBridgeTray commit=" + Core.BuildCommit);
                return;
            }

            bool headless = args.Length > 0 && args[0] == "--headless";
            Core.ProcessMode = headless ? "headless" : "ui";
            if (headless)
            {
                bool createdH;
                headlessMutex = CreateTrayMutex("MuseBridgeHeadlessMutex", out createdH);
                if (headlessMutex != null && !createdH) return;
                int headlessRc = Headless.Run();
                GC.KeepAlive(headlessMutex);
                if (headlessRc != 0) Environment.Exit(headlessRc);
                return;
            }

            bool showInitially = false;
            foreach (string a in args)
            {
                if (string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase)) showInitially = true;
            }

            bool created;
            bool accessDeniedGlobal;
            trayMutex = CreateTrayMutexWithGlobalCheck("MuseBridgeTrayMutex", out created, out accessDeniedGlobal);
            if (accessDeniedGlobal || (trayMutex != null && !created))
            {
                SignalRunningInstanceToShow();
                return;
            }
            bool createdUi;
            uiActiveMutex = CreateTrayMutex("MuseBridgeUIActive", out createdUi);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayApp(showInitially));
            GC.KeepAlive(trayMutex);
            GC.KeepAlive(uiActiveMutex);
        }

        static Mutex CreateTrayMutexWithGlobalCheck(string baseName, out bool created, out bool deniedExistingGlobal)
        {
            created = false;
            deniedExistingGlobal = false;
            try
            {
                Mutex gm = new Mutex(true, "Global\\" + baseName, out created);
                return gm;
            }
            catch (UnauthorizedAccessException)
            {
                // An elevated instance already holds Global\MuseBridgeTrayMutex in this session.
                deniedExistingGlobal = true;
                return null;
            }
            catch (AbandonedMutexException)
            {
                try
                {
                    Mutex gm = Mutex.OpenExisting("Global\\" + baseName);
                    created = gm.WaitOne(0);
                    return gm;
                }
                catch (UnauthorizedAccessException)
                {
                    deniedExistingGlobal = true;
                    return null;
                }
                catch { }
            }
            catch { }
            return TryCreateTrayMutex("Local\\" + baseName, out created);
        }

        static Mutex CreateTrayMutex(string baseName, out bool created)
        {
            created = false;
            Mutex m = TryCreateTrayMutex("Global\\" + baseName, out created);
            if (m != null) return m;
            m = TryCreateTrayMutex("Local\\" + baseName, out created);
            if (m == null)
            {
                try { Core.Log("tray.log", "Could not create mutex " + baseName + " (access denied in Global and Local); running without guard"); } catch { }
            }
            return m;
        }

        static Mutex TryCreateTrayMutex(string fullName, out bool created)
        {
            created = false;
            try
            {
                return new Mutex(true, fullName, out created);
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            catch (AbandonedMutexException)
            {
                try
                {
                    Mutex m = Mutex.OpenExisting(fullName);
                    created = m.WaitOne(0);
                    return m;
                }
                catch { return null; }
            }
            catch { return null; }
        }

        static int RunSchtasks(string task)
        {
            ProcessStartInfo psi = new ProcessStartInfo(@"C:\Windows\System32\schtasks.exe",
                "/run /tn \"" + task + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            using (Process sp = Process.Start(psi))
            {
                sp.WaitForExit(15000);
                try { return sp.ExitCode; } catch { return -1; }
            }
        }

        static HashSet<int> UiTrayPids(int self)
        {
            HashSet<int> set = new HashSet<int>();
            foreach (Process p in Process.GetProcessesByName("MuseBridgeTray"))
            {
                try
                {
                    if (p.Id != self && p.SessionId > 0 && IsSameBaseDirOrUnknown(p))
                        set.Add(p.Id);
                }
                catch { }
                finally { p.Dispose(); }
            }
            return set;
        }

        static bool IsSameBaseDir(Process p)
        {
            try
            {
                string file = p.MainModule.FileName;
                if (string.IsNullOrEmpty(file)) return false;
                string dir = Path.GetDirectoryName(file);
                return string.Equals(dir, Core.BaseDir, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        static bool IsSameBaseDirOrUnknown(Process p)
        {
            try
            {
                string file = p.MainModule.FileName;
                if (string.IsNullOrEmpty(file)) return true;
                string dir = Path.GetDirectoryName(file);
                return string.Equals(dir, Core.BaseDir, StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }
        }

        static bool WatchdogPaused()
        {
            try
            {
                string path = Path.Combine(Core.BaseDir, "watchdog_pause_until.txt");
                if (!File.Exists(path)) return false;
                DateTime until;
                string text = File.ReadAllText(path).Trim();
                if (!DateTime.TryParse(text, null,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out until))
                {
                    File.Delete(path);
                    return false;
                }
                DateTime now = DateTime.UtcNow;
                if (now < until)
                {
                    if ((until - now).TotalMinutes > 15)
                    {
                        DateTime clamped = now.AddMinutes(15);
                        try
                        {
                            File.WriteAllText(path, clamped.ToString("o"));
                            Core.Log("watchdog.log", "Watchdog pause clamped to 15 minutes (requested until " + text + ")");
                        }
                        catch { }
                    }
                    return true;
                }
                File.Delete(path);
                return false;
            }
            catch { return false; }
        }

        static void WatchdogCheck()
        {
            try
            {
                if (WatchdogPaused()) return;
                if (Core.IsUserStopped()) return;
                if (Core.IsInstallerOrFixActive()) return;

                int self = Process.GetCurrentProcess().Id;
                List<Process> others = new List<Process>();
                try
                {
                    foreach (Process p in Process.GetProcessesByName("MuseBridgeTray"))
                    {
                        if (p.Id == self || !IsSameBaseDir(p)) { p.Dispose(); continue; }
                        others.Add(p);
                    }

                if (others.Count > 0)
                {
                    foreach (string mode in new string[] { "ui", "headless" })
                    {
                        int hbPid;
                        long hbTicks;
                        double hbAge;
                        if (!Core.TryReadHeartbeat(mode, out hbPid, out hbTicks, out hbAge)) continue;
                        Process target = null;
                        foreach (Process p in others) { if (p.Id == hbPid) { target = p; break; } }
                        if (target == null) continue;
                        double procAge = 0;
                        try { procAge = (DateTime.Now - target.StartTime).TotalSeconds; } catch { }
                        string statePath = Path.Combine(Core.BaseDir, "watchdog_hb_state-" + mode + ".txt");
                        if (procAge <= 120 || hbAge <= 150)
                        {
                            try { File.WriteAllText(statePath, hbTicks.ToString()); } catch { }
                            continue;
                        }
                        long seenTicks = 0;
                        bool struckBefore = false;
                        try
                        {
                            if (File.Exists(statePath))
                            {
                                string[] parts = File.ReadAllText(statePath).Trim().Split(' ');
                                long.TryParse(parts[0], out seenTicks);
                                struckBefore = parts.Length > 1 && parts[1] == "struck";
                            }
                        }
                        catch { }
                        if (!(struckBefore && seenTicks == hbTicks))
                        {
                            try { File.WriteAllText(statePath, hbTicks.ToString() + " struck"); } catch { }
                            Core.Log("watchdog.log", "Tray heartbeat stale (" + mode + " pid " + hbPid + ", " + (int)hbAge + "s), first strike, waiting one cycle");
                            continue;
                        }
                        Core.Log("watchdog.log", "Tray heartbeat stale (" + mode + " pid " + hbPid + ", " + (int)hbAge + "s) on two consecutive checks, restarting tray");
                        try { target.Kill(); } catch { }
                        try { target.WaitForExit(5000); } catch { }
                        try { File.Delete(statePath); } catch { }
                        Thread.Sleep(2000);
                    }

                    List<Process> unmatched = new List<Process>();
                    foreach (Process p in others)
                    {
                        bool matched = false;
                        foreach (string mode in new string[] { "ui", "headless" })
                        {
                            int hbPid; long t; double a;
                            if (Core.TryReadHeartbeat(mode, out hbPid, out t, out a) && hbPid == p.Id) matched = true;
                        }
                        if (!matched) unmatched.Add(p);
                    }
                    if (unmatched.Count > 0)
                    {
                        double hbAge = Core.HeartbeatAgeSeconds();
                        long hbTicks = 0;
                        try { hbTicks = File.GetLastWriteTimeUtc(Path.Combine(Core.BaseDir, "heartbeat.txt")).Ticks; } catch { }
                        string statePath = Path.Combine(Core.BaseDir, "watchdog_hb_state.txt");
                        long seenTicks = 0;
                        bool struckBefore = false;
                        try
                        {
                            if (File.Exists(statePath))
                            {
                                string[] parts = File.ReadAllText(statePath).Trim().Split(' ');
                                long.TryParse(parts[0], out seenTicks);
                                struckBefore = parts.Length > 1 && parts[1] == "struck";
                            }
                        }
                        catch { }
                        bool stale = false;
                        foreach (Process p in unmatched)
                        {
                            double age = 0;
                            try { age = (DateTime.Now - p.StartTime).TotalSeconds; } catch { }
                            if (age > 120 && hbAge > 150) stale = true;
                        }
                        if (!stale)
                        {
                            try { File.WriteAllText(statePath, hbTicks.ToString()); } catch { }
                        }
                        else if (!(struckBefore && seenTicks == hbTicks))
                        {
                            try { File.WriteAllText(statePath, hbTicks.ToString() + " struck"); } catch { }
                            Core.Log("watchdog.log", "Tray heartbeat stale (" + (int)hbAge + "s, no per-mode file), first strike, waiting one cycle");
                        }
                        else
                        {
                            Core.Log("watchdog.log", "Tray heartbeat stale (" + (int)hbAge + "s, no per-mode file) on two consecutive checks, restarting tray");
                            foreach (Process p in unmatched)
                            {
                                try { p.Kill(); } catch { }
                                try { p.WaitForExit(5000); } catch { }
                            }
                            try { File.Delete(statePath); } catch { }
                            Thread.Sleep(2000);
                        }
                    }
                }

                if (others.Count > 0)
                {
                    bool anyAlive = false;
                    foreach (Process p in others)
                    {
                        try { if (!p.HasExited) anyAlive = true; } catch { anyAlive = true; }
                    }
                    if (anyAlive) return;
                }
                }
                finally
                {
                    foreach (Process p in others)
                    {
                        try { p.Dispose(); } catch { }
                    }
                }

                if (Core.IsUserStopped()) return;

                HashSet<int> before = UiTrayPids(self);
                int rc = RunSchtasks("MuseBridge-Login");
                for (int i = 0; i < 15; i++)
                {
                    Thread.Sleep(1000);
                    HashSet<int> now = UiTrayPids(self);
                    bool fresh = false;
                    foreach (int pid in now) { if (!before.Contains(pid)) fresh = true; }
                    if (fresh)
                    {
                        Core.Log("watchdog.log", "Tray missing, started MuseBridge-Login (UI)");
                        return;
                    }
                }
                if (Core.HasBootTask)
                {
                    Core.Log("watchdog.log", "Tray missing, UI task did not start (schtasks rc=" + rc + "), starting MuseBridge-Boot");
                    RunSchtasks("MuseBridge-Boot");
                }
                else
                {
                    Core.Log("watchdog.log", "Tray missing, UI task did not start (schtasks rc=" + rc + "); no Boot task installed, waiting for next cycle");
                }
            }
            catch (Exception ex)
            {
                try { Core.Log("watchdog.log", "WatchdogCheck error: " + ex.Message); } catch { }
            }
        }
    }

    static class Core
    {
        public const int SupportedSettingsSchemaMax = 2;
        public const string RepoUrl = "https://github.com/will095614/MuseUnleashed";
        public const string ReleaseUrl = "https://github.com/will095614/MuseUnleashed/releases/tag/latest";
        public static readonly string[] RequiredScheduledTasks = new string[] { "MuseBridge-Login", "MuseBridge-Boot", "MuseBridge-Watchdog" };

        public static readonly string BaseDir = InitBaseDir();
        public static readonly string InstallRoot = InitInstallRoot();
        public static int SettingsSchemaVersion = 1;
        public static readonly string SettingsError = InitSettingsAndValidate();
        public static readonly bool SettingsValid = string.IsNullOrEmpty(SettingsError);
        public static readonly string BuildCommit = InitBuildCommit();
        public static readonly string JupyterExe = InitJupyterExe();
        public static readonly string JupyterConfigDir = InitJupyterConfigDir();
        public static readonly string CommandLogDir = InitCommandLogDir();
        public static readonly string TailscaleExe = InitTailscaleExe();
        public static readonly string UserProfile = InitUserProfile();
        public static readonly int Port = InitPort();
        public static readonly bool HasBootTask = InitHasBootTask();
        public static readonly string Mode = InitMode();
        public static readonly bool Sandbox = Mode == "sandbox";
        public static readonly string SandboxDir = InitSandboxDir();
        public static readonly string RootDir = InitRootDir();
        public static readonly bool IsElevated = InitIsElevated();

        public static string ProcessMode = "ui";
        public static string BindFailureReason = "";
        // True when the reason is a missing configuration, which waiting for Tailscale cannot fix.
        public static bool BindFailureNeedsSetup = false;
        public static string LastJupyterBindIp = "";

        static Dictionary<string, object> settingsCache;

        static string InitBaseDir()
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(dir)) return dir.TrimEnd('\\');
            }
            catch { }
            return Directory.GetCurrentDirectory();
        }

        static string InitInstallRoot()
        {
            try { return Path.GetFullPath(Path.Combine(BaseDir, @"..\..")); }
            catch { return @"C:\MuseUnleashed"; }
        }

        static string InitSettingsAndValidate()
        {
            string path = Path.Combine(BaseDir, "MuseBridgeTray.settings.json");
            if (!File.Exists(path))
            {
                settingsCache = null;
                return "MuseBridgeTray.settings.json not found at " + path;
            }
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                if (raw.Length > 0 && raw[0] == '\uFEFF') raw = raw.Substring(1);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                object obj = ser.DeserializeObject(raw);
                Dictionary<string, object> d = obj as Dictionary<string, object>;
                if (d == null)
                {
                    settingsCache = null;
                    return "MuseBridgeTray.settings.json top level must be a JSON object.";
                }
                settingsCache = d;

                int schemaVer = 1;
                object svObj;
                if (d.TryGetValue("SchemaVersion", out svObj) && svObj != null)
                {
                    if (svObj is bool) return "SchemaVersion must be an integer.";
                    try { schemaVer = Convert.ToInt32(svObj); }
                    catch { return "SchemaVersion is not a valid integer."; }
                    if (schemaVer < 1 || schemaVer > SupportedSettingsSchemaMax)
                        return "Unsupported SchemaVersion " + schemaVer + " (max supported: " + SupportedSettingsSchemaMax + ").";
                }
                SettingsSchemaVersion = schemaVer;

                object modeObj;
                bool hasMode = d.TryGetValue("Mode", out modeObj) && modeObj != null && !string.IsNullOrWhiteSpace(modeObj.ToString());
                if (schemaVer >= 2 && !hasMode)
                {
                    return "SchemaVersion " + schemaVer + " settings must specify Mode ('full' or 'sandbox').";
                }
                if (hasMode)
                {
                    string m = modeObj.ToString().Trim().ToLowerInvariant();
                    if (m != "full" && m != "sandbox")
                        return "Invalid Mode value '" + modeObj + "' (must be 'full' or 'sandbox').";
                }

                object portObj;
                if (d.TryGetValue("Port", out portObj) && portObj != null)
                {
                    int port;
                    if (portObj is bool || !int.TryParse(portObj.ToString(), out port) || port < 1 || port > 65535)
                        return "Invalid Port value '" + portObj + "'.";
                }

                object langObj;
                if (d.TryGetValue("Language", out langObj) && langObj != null)
                {
                    TrayStrings.SetLanguage(langObj.ToString());
                }

                return "";
            }
            catch (Exception ex)
            {
                settingsCache = null;
                return "MuseBridgeTray.settings.json parse error: " + ex.Message;
            }
        }

        static string SettingString(string key, string fallback)
        {
            try
            {
                if (settingsCache == null) return fallback;
                object v;
                if (settingsCache.TryGetValue(key, out v) && v != null) return v.ToString();
            }
            catch { }
            return fallback;
        }

        public static void SaveLanguageSetting(string lang)
        {
            TrayStrings.SetLanguage(lang);
            try
            {
                string path = Path.Combine(BaseDir, "MuseBridgeTray.settings.json");
                if (!File.Exists(path)) return;
                string raw = File.ReadAllText(path, Encoding.UTF8);
                if (raw.Length > 0 && raw[0] == '\uFEFF') raw = raw.Substring(1);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(raw);
                if (d == null) return;
                d["Language"] = TrayStrings.CurrentLang;
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, ser.Serialize(d), new UTF8Encoding(false));
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                catch
                {
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(tmp, path);
                }
                settingsCache = d;
            }
            catch (Exception ex)
            {
                Log("tray.log", "Could not persist Language setting: " + ex.Message);
            }
        }

        static string InitBuildCommit()
        {
            string fromSettings = SettingString("BuildCommit", null);
            if (!string.IsNullOrWhiteSpace(fromSettings)) return fromSettings.Trim();
            try
            {
                string bi = Path.Combine(InstallRoot, "MuseBridge", "build-commit.txt");
                if (File.Exists(bi))
                {
                    string c = File.ReadAllText(bi).Trim();
                    if (!string.IsNullOrEmpty(c)) return c;
                }
            }
            catch { }
            return "local-source";
        }

        static string InitJupyterConfigDir()
        {
            string fromSettings = SettingString("JupyterConfigDir", null);
            if (!string.IsNullOrWhiteSpace(fromSettings)) return fromSettings.Trim();
            try
            {
                return Path.GetFullPath(Path.Combine(InstallRoot, @"MuseBridge\JupyterConfig"));
            }
            catch { return Path.Combine(InstallRoot, @"MuseBridge\JupyterConfig"); }
        }

        // command_log.py writes next to its config folder; read from the same place.
        static string InitCommandLogDir()
        {
            try { return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(JupyterConfigDir).TrimEnd('\\')), "CommandLog"); }
            catch { return Path.Combine(InstallRoot, @"MuseBridge\CommandLog"); }
        }

        static string InitMode()
        {
            string m = SettingString("Mode", null);
            if (!string.IsNullOrEmpty(m) &&
                m.Trim().Equals("sandbox", StringComparison.OrdinalIgnoreCase))
                return "sandbox";
            return "full";
        }

        static string InitSandboxDir()
        {
            string fromSettings = SettingString("SandboxDir", null);
            if (!string.IsNullOrWhiteSpace(fromSettings)) return fromSettings.Trim();
            try { return Path.GetFullPath(Path.Combine(InstallRoot, "workspace")); }
            catch { return @"C:\MuseUnleashed\workspace"; }
        }

        static string InitRootDir()
        {
            if (Sandbox)
            {
                try { Directory.CreateDirectory(SandboxDir); } catch { }
                return SandboxDir;
            }
            string fromSettings = SettingString("RootDir", null);
            if (!string.IsNullOrWhiteSpace(fromSettings)) return fromSettings.Trim();
            return @"C:\";
        }

        static string InitJupyterExe()
        {
            string fromSettings = SettingString("JupyterExe", null);
            if (!string.IsNullOrEmpty(fromSettings)) return fromSettings;
            try
            {
                return Path.GetFullPath(Path.Combine(InstallRoot, @"jupyter-env\Scripts\jupyter.exe"));
            }
            catch { return @"C:\MuseUnleashed\jupyter-env\Scripts\jupyter.exe"; }
        }

        static string InitUserProfile()
        {
            string fromSettings = SettingString("UserProfile", null);
            if (!string.IsNullOrEmpty(fromSettings)) return fromSettings;
            string profile = Environment.GetEnvironmentVariable("USERPROFILE");
            return string.IsNullOrEmpty(profile) ? "" : profile;
        }

        static int InitPort()
        {
            string raw = SettingString("Port", null);
            int port;
            if (!string.IsNullOrEmpty(raw) && int.TryParse(raw, out port)
                && port > 0 && port < 65536) return port;
            return 8888;
        }

        static bool InitHasBootTask()
        {
            try
            {
                if (settingsCache == null) return true;
                object v;
                if (settingsCache.TryGetValue("HasBootTask", out v) && v is bool) return (bool)v;
            }
            catch { }
            return true;
        }

        static string InitTailscaleExe()
        {
            string fromSettings = SettingString("TailscaleExe", null);
            if (!string.IsNullOrEmpty(fromSettings) && File.Exists(fromSettings)) return fromSettings;
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathEnv))
                {
                    foreach (string dir in pathEnv.Split(';'))
                    {
                        if (string.IsNullOrEmpty(dir)) continue;
                        try
                        {
                            string cand = Path.Combine(dir.Trim(), "tailscale.exe");
                            if (File.Exists(cand)) return cand;
                        }
                        catch { }
                    }
                }
            }
            catch { }
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Tailscale"))
                {
                    if (key != null)
                    {
                        object loc = key.GetValue("InstallLocation");
                        if (loc != null)
                        {
                            string cand = Path.Combine(loc.ToString(), "tailscale.exe");
                            if (File.Exists(cand)) return cand;
                        }
                        object uninst = key.GetValue("UninstallString");
                        if (uninst != null)
                        {
                            string s = uninst.ToString().Trim().Trim('"');
                            string dir = Path.GetDirectoryName(s);
                            if (!string.IsNullOrEmpty(dir))
                            {
                                string cand = Path.Combine(dir, "tailscale.exe");
                                if (File.Exists(cand)) return cand;
                            }
                        }
                    }
                }
            }
            catch { }
            return @"C:\Program Files\Tailscale\tailscale.exe";
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetTokenInformation(
            IntPtr TokenHandle,
            int TokenInformationClass,
            out uint TokenInformation,
            uint TokenInformationLength,
            out uint ReturnLength);

        const int TokenElevationClass = 20;

        static bool InitIsElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    if (p.IsInRole(WindowsBuiltInRole.Administrator)) return true;
                    uint elevated;
                    uint retLen;
                    if (GetTokenInformation(id.Token, TokenElevationClass, out elevated, 4, out retLen) && elevated != 0)
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsSandboxElevationViolation()
        {
            return SettingsValid && Sandbox && IsElevated;
        }

        public static bool IsStartupBlocked()
        {
            return !SettingsValid || IsSandboxElevationViolation();
        }

        public const string SandboxElevatedMessage =
            "Mode is \"sandbox\" but MuseBridgeTray is running elevated (administrator token); refusing to start Jupyter. " +
            "Re-run MuseUnleashed-Setup.exe (Repair) or fix scheduled tasks to -RunLevel Limited, exit Tray, and restart non-elevated.";

        public static bool IsInstallerOrFixActive()
        {
            foreach (string name in new string[] {
                "Global\\MuseUnleashedInstallerMutex", "Local\\MuseUnleashedInstallerMutex",
                "Global\\MuseBridgeFixMutex", "Local\\MuseBridgeFixMutex" })
            {
                try
                {
                    using (Mutex m = Mutex.OpenExisting(name))
                    {
                        return true;
                    }
                }
                catch { }
            }
            return false;
        }

        public static string UserStoppedFlagPath()
        {
            return Path.Combine(BaseDir, "user_stopped.flag");
        }

        public static bool IsUserStopped()
        {
            try { return File.Exists(UserStoppedFlagPath()); }
            catch { return false; }
        }

        public static void InvalidateBindIpCache()
        {
            cachedBindIp = null;
            cachedBindIpSec = -10000;
        }

        public static string GetListeningIp()
        {
            try
            {
                IPEndPoint[] listeners =
                    System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                foreach (IPEndPoint ep in listeners)
                {
                    if (ep.Port == Port && ep.AddressFamily == AddressFamily.InterNetwork)
                        return ep.Address.ToString();
                }
            }
            catch { }
            return null;
        }

        public static void DisconnectTailscale(string logFile)
        {
            for (int i = 0; i < 25; i++)
            {
                if (Thread.VolatileRead(ref tsBusy) == 0) break;
                Thread.Sleep(200);
            }
            Log(logFile, "Running tailscale down");
            RunCapture(TailscaleExe, "down", 30000);
            InvalidateBindIpCache();
        }

        static readonly object logLock = new object();
        static readonly long startTimestamp = Stopwatch.GetTimestamp();
        static readonly Dictionary<string, int> logWriteCounts = new Dictionary<string, int>();

        public static string MaskSecrets(string text) { return TextMask.Mask(text); }

        public static double NowSec()
        {
            return (Stopwatch.GetTimestamp() - startTimestamp) / (double)Stopwatch.Frequency;
        }

        public static void Log(string logFile, string msg)
        {
            try
            {
                lock (logLock)
                {
                    File.AppendAllText(Path.Combine(BaseDir, logFile),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + MaskSecrets(msg) + "\r\n");
                    int c;
                    logWriteCounts.TryGetValue(logFile, out c);
                    c++;
                    if (c >= 100)
                    {
                        c = 0;
                        RotateLog(logFile, 1024 * 1024);
                    }
                    logWriteCounts[logFile] = c;
                }
            }
            catch { }
        }

        public static void RotateLog(string logFile, long maxBytes)
        {
            try
            {
                string path = Path.Combine(BaseDir, logFile);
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

        public static string HeartbeatFileName(string mode)
        {
            return "heartbeat-" + mode + ".txt";
        }

        public static void WriteHeartbeat()
        {
            try
            {
                File.WriteAllText(Path.Combine(BaseDir, HeartbeatFileName(ProcessMode)),
                    "pid=" + Process.GetCurrentProcess().Id + " mode=" + ProcessMode + " " +
                    DateTime.UtcNow.ToString("o"));
            }
            catch { }
        }

        public static bool TryReadHeartbeat(string mode, out int pid, out long ticks, out double ageSeconds)
        {
            pid = -1;
            ticks = 0;
            ageSeconds = 999999;
            try
            {
                string path = Path.Combine(BaseDir, HeartbeatFileName(mode));
                if (!File.Exists(path)) return false;
                ticks = File.GetLastWriteTimeUtc(path).Ticks;
                ageSeconds = (DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalSeconds;
                string text = File.ReadAllText(path);
                foreach (string part in text.Split(' '))
                {
                    if (part.StartsWith("pid=")) int.TryParse(part.Substring(4), out pid);
                }
                return true;
            }
            catch { return false; }
        }

        public static double HeartbeatAgeSeconds()
        {
            double best = 999999;
            foreach (string mode in new string[] { "ui", "headless" })
            {
                int pid; long ticks; double age;
                if (TryReadHeartbeat(mode, out pid, out ticks, out age) && age < best) best = age;
            }
            try
            {
                string path = Path.Combine(BaseDir, "heartbeat.txt");
                if (File.Exists(path))
                {
                    double age = (DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalSeconds;
                    if (age < best) best = age;
                }
            }
            catch { }
            return best;
        }

        // ---------- 24h failure budget ----------
        public const string FailureBudgetFile = "failure_budget.json";
        public const int FailureBudgetLimit = 10;
        static readonly object budgetLock = new object();

        static Dictionary<string, object> LoadFailureBudget()
        {
            try
            {
                string path = Path.Combine(BaseDir, FailureBudgetFile);
                if (!File.Exists(path)) return null;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                return ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            }
            catch { return null; }
        }

        static void SaveFailureBudget(Dictionary<string, object> d)
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(Path.Combine(BaseDir, FailureBudgetFile), ser.Serialize(d));
            }
            catch { }
        }

        public static bool NeedsAttention()
        {
            lock (budgetLock)
            {
                Dictionary<string, object> d = LoadFailureBudget();
                if (d == null) return false;
                object v;
                if (!d.TryGetValue("needsAttention", out v) || !(v is bool) || !(bool)v) return false;
                if (d.TryGetValue("windowStartUtc", out v) && v != null)
                {
                    DateTime start;
                    if (DateTime.TryParse(v.ToString(), null,
                        System.Globalization.DateTimeStyles.RoundtripKind, out start) &&
                        (DateTime.UtcNow - start).TotalHours >= 24) return false;
                }
                return true;
            }
        }

        public static void RecordFailure(string kind)
        {
            lock (budgetLock)
            {
                Dictionary<string, object> d = LoadFailureBudget();
                DateTime now = DateTime.UtcNow;
                int count = 0;
                DateTime windowStart = now;
                if (d != null)
                {
                    object v;
                    if (d.TryGetValue("windowStartUtc", out v) && v != null)
                    {
                        DateTime parsed;
                        if (DateTime.TryParse(v.ToString(), null,
                            System.Globalization.DateTimeStyles.RoundtripKind, out parsed))
                            windowStart = parsed;
                    }
                    if ((now - windowStart).TotalHours < 24 &&
                        d.TryGetValue("failureCount", out v) && v != null)
                    {
                        try { count = Convert.ToInt32(v); } catch { count = 0; }
                    }
                    else
                    {
                        windowStart = now;
                        count = 0;
                    }
                }
                else
                {
                    d = new Dictionary<string, object>();
                }
                count++;
                d["windowStartUtc"] = windowStart.ToString("o");
                d["failureCount"] = count;
                d["budgetLimit"] = FailureBudgetLimit;
                d["needsAttention"] = count >= FailureBudgetLimit;
                d["lastFailureUtc"] = now.ToString("o");
                d["lastKind"] = kind;
                SaveFailureBudget(d);
                if (count >= FailureBudgetLimit)
                {
                    Log("tray.log", "Failure budget exhausted: " + count + "/" + FailureBudgetLimit +
                        " auto-restart failures in 24h (last: " + kind + "); needs attention");
                    Log("headless.log", "Failure budget exhausted: " + count + "/" + FailureBudgetLimit +
                        " auto-restart failures in 24h (last: " + kind + "); needs attention");
                }
            }
        }

        public static void ClearFailureBudget()
        {
            lock (budgetLock)
            {
                try { File.Delete(Path.Combine(BaseDir, FailureBudgetFile)); } catch { }
            }
        }

        // onProgress is for check-all.py, which reports "PROGRESS 2/6" lines when it is asked to.
        public static int RunCaptureStreamsWithExitCode(string exe, string args, int timeoutMs, out string stdout, out string stderr, Action<int, int> onProgress = null)
        {
            stdout = "";
            stderr = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                if (onProgress != null) psi.EnvironmentVariables["MUSE_CHECK_PROGRESS"] = "1";
                StringBuilder outSb = new StringBuilder();
                StringBuilder errSb = new StringBuilder();
                int rc = -1;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    { if (e.Data != null) { lock (outSb) outSb.AppendLine(e.Data); } };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        Match step = onProgress != null ? Regex.Match(e.Data, @"^PROGRESS (\d{1,3})/(\d{1,3})$") : Match.Empty;
                        if (step.Success) onProgress(int.Parse(step.Groups[1].Value), int.Parse(step.Groups[2].Value));
                        else lock (errSb) errSb.AppendLine(e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        p.WaitForExit(3000);
                        rc = -2;
                    }
                    else
                    {
                        p.WaitForExit();
                        rc = p.ExitCode;
                    }
                    try { p.CancelOutputRead(); } catch { }
                    try { p.CancelErrorRead(); } catch { }
                }
                lock (outSb) stdout = outSb.ToString();
                lock (errSb) stderr = errSb.ToString();
                return rc;
            }
            catch (Exception ex)
            {
                stderr = ex.Message;
                return -1;
            }
        }

        public static int RunCaptureWithExitCode(string exe, string args, int timeoutMs, out string output)
        {
            string stdout;
            string stderr;
            int rc = RunCaptureStreamsWithExitCode(exe, args, timeoutMs, out stdout, out stderr);
            if (string.IsNullOrWhiteSpace(stderr)) output = stdout;
            else if (string.IsNullOrWhiteSpace(stdout)) output = stderr;
            else output = stdout + stderr;
            return rc;
        }

        public static string RunCapture(string exe, string args, int timeoutMs)
        {
            string outText;
            RunCaptureWithExitCode(exe, args, timeoutMs, out outText);
            return outText;
        }

        public static bool TestWorkingPython(string candidate)
        {
            if (string.IsNullOrEmpty(candidate) || !File.Exists(candidate)) return false;
            try
            {
                string outText;
                int rc = RunCaptureWithExitCode(candidate, "-c \"import sys, json; print(1)\"", 10000, out outText);
                return rc == 0 && (outText ?? "").Trim() == "1";
            }
            catch { return false; }
        }

        public static string ResolveVenvPython()
        {
            string venvPy = Path.Combine(InstallRoot, @"jupyter-env\Scripts\python.exe");
            if (File.Exists(venvPy) && TestWorkingPython(venvPy)) return venvPy;
            return null;
        }

        public static string ResolveAnyPython()
        {
            string venvPy = ResolveVenvPython();
            if (!string.IsNullOrEmpty(venvPy)) return venvPy;
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string d in pathEnv.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(d)) continue;
                    string p = Path.Combine(d.Trim(), "python.exe");
                    if (File.Exists(p) && p.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) < 0 && TestWorkingPython(p))
                        return p;
                }
            }
            catch { }
            return null;
        }

        // ---------- Tailscale ----------
        static Dictionary<string, object> ParseStatus(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 4 * 1024 * 1024;
                return ser.Deserialize<Dictionary<string, object>>(json);
            }
            catch { return null; }
        }

        public static string GetStatusJson()
        {
            string stdout;
            string stderr;
            RunCaptureStreamsWithExitCode(TailscaleExe, "status --json", 10000, out stdout, out stderr);
            return stdout;
        }

        public static string GetBackendState(string json)
        {
            Dictionary<string, object> d = ParseStatus(json);
            if (d == null) return string.IsNullOrEmpty(json) ? "(no response)" : "(unknown)";
            object v;
            if (d.TryGetValue("BackendState", out v) && v != null) return v.ToString();
            return "(unknown)";
        }

        public static bool IsOnline(string json)
        {
            Dictionary<string, object> d = ParseStatus(json);
            if (d == null) return false;
            object v;
            if (!d.TryGetValue("BackendState", out v) || v == null || v.ToString() != "Running") return false;
            object selfObj;
            if (!d.TryGetValue("Self", out selfObj)) return false;
            Dictionary<string, object> self = selfObj as Dictionary<string, object>;
            if (self == null) return false;
            object online;
            if (!self.TryGetValue("Online", out online)) return false;
            return online is bool && (bool)online;
        }

        public static bool CheckTailscale()
        {
            return IsOnline(GetStatusJson());
        }

        static bool IsTailscaleIPv4(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return false;
            string[] parts = ip.Split('.');
            if (parts.Length != 4) return false;
            int a, b, c, d;
            if (!int.TryParse(parts[0], out a) || !int.TryParse(parts[1], out b) ||
                !int.TryParse(parts[2], out c) || !int.TryParse(parts[3], out d))
                return false;
            return a == 100 && b >= 64 && b <= 127 && c >= 0 && c <= 255 && d >= 0 && d <= 255;
        }

        public static string GetTailscaleIPv4()
        {
            try
            {
                Dictionary<string, object> d = ParseStatus(GetStatusJson());
                if (d == null) return null;
                object selfObj;
                if (!d.TryGetValue("Self", out selfObj)) return null;
                Dictionary<string, object> self = selfObj as Dictionary<string, object>;
                if (self == null) return null;
                object ipsObj;
                if (!self.TryGetValue("TailscaleIPs", out ipsObj)) return null;
                ArrayList ips = ipsObj as ArrayList;
                if (ips == null) return null;
                foreach (object ip in ips)
                {
                    if (ip == null) continue;
                    string s = ip.ToString().Trim();
                    if (IsTailscaleIPv4(s)) return s;
                }
                return null;
            }
            catch { return null; }
        }

        static string cachedBindIp = null;
        static double cachedBindIpSec = -10000;

        public static string GetBindIp()
        {
            double now = NowSec();
            if (cachedBindIp != null)
            {
                if (now - cachedBindIpSec < 300) return cachedBindIp;
            }
            else if (now - cachedBindIpSec < 60 && cachedBindIpSec > -10000)
            {
                return null;
            }
            string ip = GetTailscaleIPv4();
            cachedBindIp = ip;
            cachedBindIpSec = now;
            return ip;
        }

        static int tsBusy = 0;
        static double lastNeedsLoginLogSec = -10000;

        public static bool EnsureTailscale(string logFile)
        {
            if (IsUserStopped())
            {
                Log(logFile, "user_stopped.flag present; skipping EnsureTailscale");
                return false;
            }
            if (Interlocked.CompareExchange(ref tsBusy, 1, 0) != 0)
            {
                return CheckTailscale();
            }
            try
            {
                if (IsUserStopped()) return false;
                string json = GetStatusJson();
                if (IsOnline(json)) { cachedBindIp = null; cachedBindIpSec = -10000; return true; }

                string state = GetBackendState(json);
                if (state == "(no response)" || state == "(unknown)")
                {
                    if (!IsElevated)
                    {
                        Log(logFile, "Tailscale service not responding (" + state + ") and tray is not elevated; skipping sc.exe repair");
                        return false;
                    }
                    if (IsUserStopped()) return false;
                    Log(logFile, "Tailscale service not responding (" + state + "), starting service");
                    RunCapture("sc.exe", "start Tailscale", 20000);
                    Thread.Sleep(3000);
                    if (IsUserStopped()) return false;
                    json = GetStatusJson();
                    if (IsOnline(json)) { Log(logFile, "Tailscale online after service start"); cachedBindIp = null; cachedBindIpSec = -10000; return true; }
                    state = GetBackendState(json);
                    if (state == "(no response)" || state == "(unknown)")
                    {
                        if (IsUserStopped()) return false;
                        Log(logFile, "Tailscale service still down, resetting start type to auto");
                        RunCapture("sc.exe", "config Tailscale start= auto", 15000);
                        RunCapture("sc.exe", "start Tailscale", 20000);
                        Thread.Sleep(3000);
                        if (IsUserStopped()) return false;
                        json = GetStatusJson();
                        if (IsOnline(json)) { Log(logFile, "Tailscale online after service config reset"); cachedBindIp = null; cachedBindIpSec = -10000; return true; }
                        state = GetBackendState(json);
                    }
                }

                if (state == "NeedsLogin")
                {
                    if (NowSec() - lastNeedsLoginLogSec > 600)
                    {
                        lastNeedsLoginLogSec = NowSec();
                        Log(logFile, "Tailscale needs login (BackendState=NeedsLogin); manual sign-in required");
                    }
                    return false;
                }

                if (IsUserStopped()) return false;
                Log(logFile, "Tailscale not online (BackendState=" + state + "), running tailscale up");
                RunCapture(TailscaleExe, "up", 30000);
                string lastState = "";
                for (int i = 0; i < 45; i++)
                {
                    if (IsUserStopped()) return false;
                    Thread.Sleep(2000);
                    if (IsUserStopped()) return false;
                    json = GetStatusJson();
                    if (IsOnline(json)) { Log(logFile, "Tailscale online"); cachedBindIp = null; cachedBindIpSec = -10000; return true; }
                    string st = GetBackendState(json);
                    if (st != lastState) { Log(logFile, "Tailscale BackendState=" + st); lastState = st; }
                    if (st == "NeedsLogin") break;
                }
                Log(logFile, "Tailscale still not online after 90s (BackendState=" + GetBackendState(json) + ")");
                return false;
            }
            finally
            {
                Interlocked.Exchange(ref tsBusy, 0);
            }
        }

        // ---------- Jupyter ----------
        public static bool PortListening()
        {
            try
            {
                IPEndPoint[] listeners =
                    System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                foreach (IPEndPoint ep in listeners)
                {
                    if (ep.Port == Port) return true;
                }
                return false;
            }
            catch { return false; }
        }

        public static int FindPidByPort()
        {
            string s = RunCapture("netstat.exe", "-ano", 15000);
            string[] lines = s.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            string preferredAddr = !string.IsNullOrEmpty(cachedBindIp) ? (cachedBindIp + ":" + Port) : null;
            int fallbackPid = -1;
            foreach (string line in lines)
            {
                string[] parts = line.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 5 && parts[0] == "TCP" &&
                    parts[1].EndsWith(":" + Port) && parts[3] == "LISTENING")
                {
                    int pid;
                    if (int.TryParse(parts[4], out pid))
                    {
                        if (preferredAddr != null &&
                            string.Equals(parts[1], preferredAddr, StringComparison.OrdinalIgnoreCase))
                            return pid;
                        if (fallbackPid <= 0) fallbackPid = pid;
                    }
                }
            }
            return fallbackPid;
        }

        static string GetVenvBaseHome(string venvDir)
        {
            try
            {
                if (string.IsNullOrEmpty(venvDir)) return null;
                string cfg = Path.Combine(venvDir, "pyvenv.cfg");
                if (!File.Exists(cfg)) return null;
                foreach (string raw in File.ReadAllLines(cfg))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    if (string.Equals(raw.Substring(0, eq).Trim(), "home", StringComparison.OrdinalIgnoreCase))
                    {
                        string val = raw.Substring(eq + 1).Trim();
                        if (!string.IsNullOrEmpty(val))
                            return Path.GetFullPath(val).TrimEnd('\\');
                    }
                }
            }
            catch { }
            return null;
        }

        public static bool IsOurJupyterPid(int pid, out string ownerExe)
        {
            ownerExe = null;
            if (pid <= 0) return false;
            try
            {
                string fullJupyterExe = Path.GetFullPath(JupyterExe);
                string venvDir = Path.GetDirectoryName(Path.GetDirectoryName(fullJupyterExe));
                if (!string.IsNullOrEmpty(venvDir)) venvDir = venvDir.TrimEnd('\\');
                string venvPrefix = !string.IsNullOrEmpty(venvDir) ? (venvDir + Path.DirectorySeparatorChar) : null;
                string venvScriptsPrefix = !string.IsNullOrEmpty(venvDir)
                    ? (Path.Combine(venvDir, "Scripts") + Path.DirectorySeparatorChar)
                    : null;
                string venvBaseHome = GetVenvBaseHome(venvDir);

                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ExecutablePath, CommandLine FROM Win32_Process WHERE ProcessId = " + pid))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        object ep = mo["ExecutablePath"];
                        object cl = mo["CommandLine"];
                        ownerExe = ep != null ? ep.ToString() : null;
                        string cmd = cl != null ? cl.ToString() : "";
                        if (string.IsNullOrEmpty(ownerExe)) return false;

                        string normExe = Path.GetFullPath(ownerExe);
                        string exeDir = Path.GetDirectoryName(normExe);
                        if (!string.IsNullOrEmpty(exeDir)) exeDir = exeDir.TrimEnd('\\');
                        string exeName = Path.GetFileName(normExe);

                        bool exeInVenv = venvPrefix != null &&
                            normExe.StartsWith(venvPrefix, StringComparison.OrdinalIgnoreCase);
                        bool exeIsPython =
                            string.Equals(exeName, "python.exe", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(exeName, "pythonw.exe", StringComparison.OrdinalIgnoreCase);
                        bool exeIsVenvBasePython = exeIsPython && (
                            string.IsNullOrEmpty(venvBaseHome) ||
                            string.Equals(exeDir, venvBaseHome, StringComparison.OrdinalIgnoreCase));

                        if (!exeInVenv && !exeIsVenvBasePython) return false;

                        if (venvScriptsPrefix != null &&
                            normExe.StartsWith(venvScriptsPrefix, StringComparison.OrdinalIgnoreCase) &&
                            exeName.StartsWith("jupyter", StringComparison.OrdinalIgnoreCase))
                            return true;

                        bool cmdHasVenv =
                            (venvPrefix != null && cmd.IndexOf(venvPrefix, StringComparison.OrdinalIgnoreCase) >= 0) ||
                            cmd.IndexOf(fullJupyterExe, StringComparison.OrdinalIgnoreCase) >= 0;
                        bool cmdIsJupyter =
                            cmd.IndexOf("jupyter-lab", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            cmd.IndexOf("jupyter.exe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            cmd.IndexOf("jupyterlab", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            cmd.IndexOf("jupyter_server", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            (venvScriptsPrefix != null &&
                             cmd.IndexOf(venvScriptsPrefix + "jupyter", StringComparison.OrdinalIgnoreCase) >= 0);

                        return (exeInVenv || cmdHasVenv) && cmdIsJupyter;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool IsOurJupyterPid(int pid)
        {
            string ignored;
            return IsOurJupyterPid(pid, out ignored);
        }

        public static bool JupyterProcessExists()
        {
            try
            {
                Process[] a = Process.GetProcessesByName("jupyter-lab");
                bool found = a.Length > 0;
                foreach (Process p in a) p.Dispose();
                if (found) return true;
                Process[] b = Process.GetProcessesByName("jupyter");
                found = b.Length > 0;
                foreach (Process p in b) p.Dispose();
                return found;
            }
            catch { }
            return false;
        }

        static bool ProbeHttp(string path)
        {
            try
            {
                string host = GetBindIp();
                if (string.IsNullOrEmpty(host)) return false;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(
                    "http://" + host + ":" + Port + path);
                req.Timeout = 4000;
                req.Method = "GET";
                req.KeepAlive = false;
                req.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode != HttpStatusCode.OK) return false;
                    string server = resp.Headers["Server"];
                    if (server != null && server.IndexOf("Tornado", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                    {
                        char[] buf = new char[8192];
                        int n = sr.Read(buf, 0, buf.Length);
                        string body = new string(buf, 0, n);
                        return body.IndexOf("_xsrf", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               body.IndexOf("Jupyter", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               body.IndexOf("started", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               body.IndexOf("kernels", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                }
            }
            catch (WebException ex)
            {
                if (ex.Response != null)
                {
                    using (HttpWebResponse resp = (HttpWebResponse)ex.Response)
                    {
                        return resp.StatusCode == HttpStatusCode.OK;
                    }
                }
                return false;
            }
            catch { return false; }
        }

        public static bool JupyterHealthy()
        {
            int ownerPid; string ownerExe;
            if (!PortOwnerIsOurJupyter(out ownerPid, out ownerExe)) return false;
            return ProbeHttp("/login");
        }

        public static bool PortOwnerIsOurJupyter(out int ownerPid, out string ownerExe)
        {
            ownerPid = FindPidByPort();
            ownerExe = null;
            if (ownerPid <= 0) return false;
            return IsOurJupyterPid(ownerPid, out ownerExe);
        }

        public static bool IsOurJupyter()
        {
            int ownerPid; string ownerExe;
            if (!PortOwnerIsOurJupyter(out ownerPid, out ownerExe)) return false;
            if (ProbeHttp("/api/status")) return true;
            return ProbeHttp("/login");
        }

        public static Process StartJupyterGuarded(string logFile, out bool adopted, out bool conflict)
        {
            adopted = false;
            conflict = false;
            if (IsStartupBlocked())
            {
                Log(logFile, "ERROR: startup blocked (SettingsValid=" + SettingsValid + ", SandboxElevated=" + IsSandboxElevationViolation() + ")");
                return null;
            }
            if (IsUserStopped())
            {
                Log(logFile, "user_stopped.flag present; skipping Jupyter start");
                return null;
            }
            if (PortListening())
            {
                if (string.IsNullOrEmpty(GetBindIp()))
                {
                    Log(logFile, "Port " + Port + " is listening but no Tailscale bind IP is available; waiting for Tailscale");
                    return null;
                }
                if (IsOurJupyter())
                {
                    Log(logFile, "Adopted existing verified Jupyter on port " + Port);
                    adopted = true;
                    return null;
                }
                int ownerPid = FindPidByPort();
                conflict = true;
                Log(logFile, "Port " + Port + " held by non-ours pid " + (ownerPid > 0 ? ownerPid.ToString() : "unknown") + "; not adopting");
                return null;
            }
            if (JupyterProcessExists())
            {
                Log(logFile, "Jupyter process exists but port not listening yet, waiting");
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(1000);
                    if (PortListening())
                    {
                        if (string.IsNullOrEmpty(GetBindIp())) return null;
                        if (IsOurJupyter()) { adopted = true; return null; }
                        conflict = true;
                        return null;
                    }
                    if (!JupyterProcessExists()) break;
                }
            }
            return StartJupyterProcess(logFile);
        }

        static double lastBindFailLogSec = -10000;

        static Process StartJupyterProcess(string logFile)
        {
            if (IsStartupBlocked()) return null;
            if (IsUserStopped()) return null;
            RotateLog("jupyter.log", 5 * 1024 * 1024);

            string bindIp = GetBindIp();
            BindFailureNeedsSetup = false;
            if (string.IsNullOrEmpty(bindIp))
            {
                BindFailureReason = "Could not determine Tailscale IPv4 address (100.64.0.0/10); refusing to fall back to 0.0.0.0.";
                if (NowSec() - lastBindFailLogSec > 60)
                {
                    lastBindFailLogSec = NowSec();
                    Log(logFile, "Refusing to start Jupyter: " + BindFailureReason);
                }
                return null;
            }
            BindFailureReason = "";

            string quotedRootDir = RootDir;
            int trailingSlashes = 0;
            for (int i = quotedRootDir.Length - 1; i >= 0 && quotedRootDir[i] == '\\'; i--) trailingSlashes++;
            if (trailingSlashes > 0) quotedRootDir += new string('\\', trailingSlashes);

            // Hardened CLI flags: IPv4 Tailscale bind only, no browser, no port retry,
            // terminals disabled, token auth disabled (locked password only).
            string cmdArgs = "/c \"\"" + JupyterExe + "\" lab --ip=" + bindIp + " --port=" + Port +
                " --no-browser --ServerApp.port_retries=0 --ServerApp.terminals_enabled=False" +
                " --IdentityProvider.token=\"\" --ServerApp.root_dir=\"" + quotedRootDir +
                "\" >> \"" + Path.Combine(BaseDir, "jupyter.log") + "\" 2>&1\"";

            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmdArgs);
            psi.WorkingDirectory = BaseDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;

            // Isolate Jupyter configuration and runtime inside <InstallRoot> so user ~/.jupyter is never polluted.
            string isoJson = Path.Combine(JupyterConfigDir, "jupyter_server_config.json");
            string isoPy = Path.Combine(JupyterConfigDir, "jupyter_server_config.py");
            bool hasIsoJson = Directory.Exists(JupyterConfigDir) && File.Exists(isoJson);
            bool hasIsoPy = Directory.Exists(JupyterConfigDir) && File.Exists(isoPy);
            if (hasIsoJson && (!Sandbox || hasIsoPy))
            {
                psi.EnvironmentVariables["JUPYTER_CONFIG_DIR"] = JupyterConfigDir;
                psi.EnvironmentVariables["JUPYTER_CONFIG_PATH"] = JupyterConfigDir;
            }
            else if (Sandbox || SettingsSchemaVersion >= 2)
            {
                BindFailureNeedsSetup = true;
                BindFailureReason = "Isolated JupyterConfig missing (" + JupyterConfigDir + "); refusing to fall back to profile config (fail-closed). Re-run MuseUnleashed-Setup.exe -> Update or Repair.";
                Log(logFile, "ERROR: " + BindFailureReason);
                return null;
            }
            else
            {
                Log(logFile, "WARNING: legacy v1 install missing isolated JupyterConfigDir (" + JupyterConfigDir + "); using profile config (run Setup Repair to isolate)");
            }
            string runtimeDir = Path.Combine(BaseDir, "runtime");
            try { Directory.CreateDirectory(runtimeDir); } catch { }
            psi.EnvironmentVariables["JUPYTER_RUNTIME_DIR"] = runtimeDir;

            string profile = Environment.GetEnvironmentVariable("USERPROFILE");
            if (!string.IsNullOrEmpty(UserProfile) && !string.Equals(profile, UserProfile, StringComparison.OrdinalIgnoreCase))
            {
                psi.EnvironmentVariables["USERPROFILE"] = UserProfile;
                psi.EnvironmentVariables["HOME"] = UserProfile;
                psi.EnvironmentVariables["APPDATA"] = UserProfile + @"\AppData\Roaming";
                psi.EnvironmentVariables["LOCALAPPDATA"] = UserProfile + @"\AppData\Local";
                psi.EnvironmentVariables["HOMEDRIVE"] = UserProfile.Length >= 2 ? UserProfile.Substring(0, 2) : "C:";
                psi.EnvironmentVariables["HOMEPATH"] = UserProfile.Length > 2 ? UserProfile.Substring(2) : @"\Users\Default";
                psi.EnvironmentVariables["TEMP"] = UserProfile + @"\AppData\Local\Temp";
                psi.EnvironmentVariables["TMP"] = UserProfile + @"\AppData\Local\Temp";
                Log(logFile, "Adjusted child env USERPROFILE to " + UserProfile);
            }

            Process p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            p.Exited += delegate(object s, EventArgs e) { Log(logFile, "Jupyter process exited"); };
            p.Start();
            LastJupyterBindIp = bindIp;
            Log(logFile, "Jupyter started, pid " + p.Id + " (bind=" + bindIp + ", port=" + Port + ", mode=" + Mode + ")");
            return p;
        }

        public static void KillPidTree(int pid, string logFile)
        {
            if (pid <= 0) return;
            Log(logFile, "Killing pid " + pid);
            RunCapture("taskkill.exe", "/PID " + pid + " /T /F", 20000);
        }

        public static bool KillPortOwnerIfJupyter(string logFile)
        {
            int pid = FindPidByPort();
            if (pid <= 0) return true;
            if (!IsOurJupyterPid(pid))
            {
                Log(logFile, "Port " + Port + " held by non-ours pid " + pid + "; not killing");
                return false;
            }
            KillPidTree(pid, logFile);
            return true;
        }

        public static int QueryBusyKernelCount()
        {
            try
            {
                string py = ResolveAnyPython();
                string cleanupScript = Path.Combine(InstallRoot, @"jupyter\cleanup-kernels.py");
                string cfg = Path.Combine(InstallRoot, @"jupyter\config.json");
                if (string.IsNullOrEmpty(py) || !File.Exists(cleanupScript) || !File.Exists(cfg)) return 0;
                string outJson;
                string errText;
                int rc = RunCaptureStreamsWithExitCode(py,
                    "\"" + cleanupScript + "\" --dry-run --json --keep 5 --config \"" + cfg + "\"",
                    15000, out outJson, out errText);
                if (rc != 0 || string.IsNullOrWhiteSpace(outJson)) return 0;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(outJson);
                if (d != null && d.ContainsKey("protected_busy"))
                    return Convert.ToInt32(d["protected_busy"]);
            }
            catch { }
            return 0;
        }

        public static bool UiActiveExists()
        {
            foreach (string ns in new string[] { "Global\\", "Local\\" })
            {
                try
                {
                    Mutex m = Mutex.OpenExisting(ns + "MuseBridgeUIActive");
                    m.Close();
                    return true;
                }
                catch { }
            }
            try
            {
                int uiPid; long ticks; double age;
                int self = Process.GetCurrentProcess().Id;
                if (TryReadHeartbeat("ui", out uiPid, out ticks, out age) &&
                    uiPid > 0 && uiPid != self && age >= -60 && age < 120)
                {
                    using (Process p = Process.GetProcessById(uiPid))
                    {
                        if (!p.HasExited &&
                            p.SessionId > 0 &&
                            string.Equals(p.ProcessName, "MuseBridgeTray", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }

    static class Headless
    {
        const string LogFile = "headless.log";

        public static int Run()
        {
            Directory.CreateDirectory(Core.BaseDir);
            Core.RotateLog(LogFile, 1024 * 1024);
            Core.Log(LogFile, "Headless started (Mode=" + Core.Mode + ", RootDir=" + Core.RootDir + ", Elevated=" + Core.IsElevated + ", SettingsValid=" + Core.SettingsValid + ")");
            if (!Core.SettingsValid)
            {
                Core.Log(LogFile, "ERROR: " + Core.SettingsError);
                return 1;
            }
            if (Core.IsSandboxElevationViolation())
            {
                Core.Log(LogFile, "ERROR: " + Core.SandboxElevatedMessage);
                return 1;
            }
            // Reboot/boot scheduled task clears user_stopped.flag automatically per design.
            try { File.Delete(Core.UserStoppedFlagPath()); } catch { }
            Core.WriteHeartbeat();

            Thread tsThread = new Thread((ThreadStart)delegate
            {
                if (Core.IsUserStopped()) return;
                Core.EnsureTailscale(LogFile);
            });
            tsThread.IsBackground = true; tsThread.Start();

            Process child = null;
            double lastStartSec = -10000;
            double runningSinceSec = -1;
            int crashCount = 0;
            int healthRestartCount = 0;
            double healthRestartWindowSec = -10000;
            bool blocked = false;
            double blockedAtSec = 0;
            int unhealthyStreak = 0;
            int cycle = 0;
            bool portConflict = false;
            int conflictPid = -1;
            double uiSeenSec = -1;
            bool attentionLogged = false;

            while (true)
            {
                Core.WriteHeartbeat();
                cycle++;
                if (Core.IsUserStopped())
                {
                    Core.Log(LogFile, "User stop flag present, headless exiting");
                    return 0;
                }
                if (Core.NeedsAttention() && !attentionLogged)
                {
                    attentionLogged = true;
                    Core.Log(LogFile, "Failure budget exhausted (24h); auto-start paused until user restarts from Tray");
                }
                if (cycle % 12 == 0)
                {
                    Thread t = new Thread((ThreadStart)delegate
                    {
                        if (Core.IsUserStopped()) return;
                        if (!Core.CheckTailscale() && !Core.IsUserStopped())
                            Core.EnsureTailscale(LogFile);
                    });
                    t.IsBackground = true; t.Start();
                }

                if (blocked && Core.NowSec() - blockedAtSec >= 600)
                {
                    blocked = false;
                    crashCount = 0;
                    healthRestartCount = 0;
                    Core.Log(LogFile, "Auto-start cooldown over, retrying");
                }

                bool listening = Core.PortListening();
                if (!listening) portConflict = false;
                if (listening)
                {
                    bool due = portConflict ? (cycle % 12 == 0) : (cycle % 3 == 0 || unhealthyStreak > 0);
                    if (due)
                    {
                        bool healthy = Core.JupyterHealthy();
                        if (healthy)
                        {
                            unhealthyStreak = 0;
                            portConflict = false;
                            conflictPid = -1;
                            if (runningSinceSec < 0) runningSinceSec = Core.NowSec();
                            if (Core.NowSec() - runningSinceSec > 300) crashCount = 0;
                        }
                        else if (string.IsNullOrEmpty(Core.GetBindIp()))
                        {
                            Core.Log(LogFile, "No Tailscale bind IP; skipping health probe this cycle");
                        }
                        else
                        {
                            unhealthyStreak++;
                            if (unhealthyStreak >= 3)
                            {
                                unhealthyStreak = 0;
                                int ownerPid = Core.FindPidByPort();
                                if (ownerPid > 0 && !Core.IsOurJupyterPid(ownerPid))
                                {
                                    if (!portConflict || conflictPid != ownerPid)
                                        Core.Log(LogFile, "Port " + Core.Port + " held by non-ours pid " + ownerPid + "; backing off");
                                    portConflict = true;
                                    conflictPid = ownerPid;
                                }
                                else if (!blocked && !Core.NeedsAttention() && !Core.IsUserStopped())
                                {
                                    double nowSec = Core.NowSec();
                                    if (nowSec - healthRestartWindowSec > 600)
                                    {
                                        healthRestartWindowSec = nowSec;
                                        healthRestartCount = 0;
                                    }
                                    healthRestartCount++;
                                    if (healthRestartCount >= 3)
                                    {
                                        blocked = true;
                                        blockedAtSec = nowSec;
                                        Core.RecordFailure("health-restart");
                                    }
                                    Core.KillPortOwnerIfJupyter(LogFile);
                                    if (child != null) { try { child.Dispose(); } catch { } child = null; }
                                    runningSinceSec = -1;
                                    listening = false;
                                }
                            }
                        }
                    }
                }
                else
                {
                    runningSinceSec = -1;
                }

                bool uiActive = Core.UiActiveExists();
                if (uiActive && uiSeenSec < 0) uiSeenSec = Core.NowSec();

                if (!listening && !uiActive)
                {
                    bool childExited = false;
                    try { childExited = (child != null && child.HasExited); } catch { }
                    if (childExited)
                    {
                        if (Core.NowSec() - lastStartSec < 60) crashCount++;
                        if (child != null) { try { child.Dispose(); } catch { } child = null; }
                        if (crashCount >= 3)
                        {
                            blocked = true;
                            blockedAtSec = Core.NowSec();
                            Core.RecordFailure("crash");
                        }
                    }
                    if (!blocked && !Core.NeedsAttention() && !Core.IsUserStopped() && child == null)
                    {
                        try
                        {
                            bool adopted; bool conflict;
                            child = Core.StartJupyterGuarded(LogFile, out adopted, out conflict);
                            if (conflict) { portConflict = true; conflictPid = Core.FindPidByPort(); }
                            else if (!adopted) lastStartSec = Core.NowSec();
                        }
                        catch (Exception ex)
                        {
                            Core.Log(LogFile, "StartJupyter failed: " + ex.Message);
                            crashCount++;
                            if (crashCount >= 3) { blocked = true; blockedAtSec = Core.NowSec(); Core.RecordFailure("crash"); }
                        }
                    }
                }

                if (uiActive)
                {
                    bool childGone = false;
                    try { childGone = (child == null || child.HasExited); } catch { childGone = true; }
                    if (listening || blocked || childGone || Core.NowSec() - uiSeenSec > 30)
                    {
                        if (child != null) { try { child.Dispose(); } catch { } child = null; }
                        Core.Log(LogFile, "UI instance detected, handing over and exiting");
                        return 0;
                    }
                }

                Thread.Sleep(5000);
            }
        }
    }

    class TrayApp : ApplicationContext
    {
        const string LogFile = "tray.log";

        NotifyIcon tray;
        Control uiMarshaler;
        EventWaitHandle showWindowEvent;
        ToolStripMenuItem statusItem;
        System.Windows.Forms.Timer timer;

        volatile Process jupyterProc;
        volatile bool desiredRunning = true;
        volatile bool starting = false;
        volatile bool exiting = false;
        volatile bool exitConfirmOpen = false;
        volatile bool errorDialogOpen = false;
        bool shownHiddenTip = false;
        readonly bool startupBlocked = Core.IsStartupBlocked();
        readonly bool sandboxElevationBlocked = Core.IsSandboxElevationViolation();
        readonly bool settingsInvalid = !Core.SettingsValid;

        int tsRestartActive = 0;
        int restartCheckActive = 0;
        int seqActive = 0;
        volatile bool monListening = false;
        volatile bool monPortConflict = false;
        int monUnhealthyStreak = 0;
        int lastConflictPid = -1;
        int healthRestartCount = 0;
        double healthRestartWindowSec = -10000;
        int tickErrors = 0;
        volatile bool tailscaleOk = false;
        volatile bool autoStartBlocked = false;
        volatile bool bindFailed = false;
        double lastBindRetrySec = -10000;
        double blockedAtSec = 0;
        double lastStartSec = -10000;
        double runningSinceSec = -1;
        bool portConflict = false;
        int tick = 0;
        volatile int crashCount = 0;
        string lastState = "";
        string lastText = "";

        CompanionForm companionForm;

        static readonly Icon iconGreen = UiLogo.CreateTrayIcon("running");
        static readonly Icon iconGold = UiLogo.CreateTrayIcon("warning");
        static readonly Icon iconRed = UiLogo.CreateTrayIcon("error");
        static readonly Icon iconGray = UiLogo.CreateTrayIcon("stopped");

        static Icon IconFor(string state)
        {
            if (state == "running") return iconGreen;
            if (state == "crashed" || state == "conflict" || state == "attention" ||
                state == "sandboxelevated" || state == "settingserror") return iconRed;
            if (state == "stopped") return iconGray;
            return iconGold;
        }

        public TrayApp(bool showInitially)
        {
            Directory.CreateDirectory(Core.BaseDir);
            Core.RotateLog(LogFile, 1024 * 1024);
            Core.Log(LogFile, "MuseUnleashed Tray started (Mode=" + Core.Mode + ", RootDir=" + Core.RootDir +
                ", Elevated=" + Core.IsElevated + ", SettingsValid=" + Core.SettingsValid + ", Commit=" + Core.BuildCommit + ")");
            if (!startupBlocked)
            {
                // Manual UI Tray launch / Login scheduled task clears user_stopped.flag.
                try { File.Delete(Core.UserStoppedFlagPath()); } catch { }
            }
            else
            {
                Core.Log(LogFile, "ERROR: " + (settingsInvalid ? Core.SettingsError : Core.SandboxElevatedMessage));
            }
            Core.WriteHeartbeat();
            CleanupRuntimeFiles();

            tray = new NotifyIcon();
            tray.Icon = startupBlocked ? iconRed : iconGold;
            tray.Text = TrayStrings.T("AppName");
            tray.Visible = true;
            // Left-click or double-click opens the Companion App (Open JupyterLab stays removed).
            tray.MouseClick += delegate(object s, MouseEventArgs me)
            {
                if (me.Button == MouseButtons.Left) OpenCompanionTab(CompanionTab.Current);
            };
            tray.DoubleClick += delegate { OpenCompanionTab(CompanionTab.Current); };

            BuildContextMenu();

            uiMarshaler = new Control();
            IntPtr handle = uiMarshaler.Handle;

            // Single-instance wake-up listener: second launch brings Companion App to foreground.
            showWindowEvent = Program.CreateShowWindowEvent();
            if (showWindowEvent != null)
            {
                Thread wakeThread = new Thread(WakeupListenerLoop);
                wakeThread.IsBackground = true;
                wakeThread.Start();
            }

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 3000;
            timer.Tick += OnTick;
            timer.Start();

            if (showInitially)
            {
                SafeUiBeginInvoke(delegate { OpenCompanionTab(CompanionTab.Overview); });
            }

            if (startupBlocked)
            {
                desiredRunning = false;
                string st = settingsInvalid ? "settingserror" : "sandboxelevated";
                string msg = settingsInvalid ? TrayStrings.T("StateSettingsError") : TrayStrings.T("StateSandboxElevated");
                SetState(st, msg, true);
                SafeUiBeginInvoke(delegate { ShowStartupBlockedDialog(); });
                return;
            }

            Thread mon = new Thread(MonitorLoop);
            mon.IsBackground = true;
            mon.Start();

            Thread t = new Thread(StartSequence);
            t.IsBackground = true;
            t.Start();
        }

        void WakeupListenerLoop()
        {
            while (!exiting)
            {
                try
                {
                    EventWaitHandle ev = showWindowEvent;
                    if (ev == null) break;
                    if (ev.WaitOne(1000))
                    {
                        if (exiting) break;
                        SafeUiBeginInvoke(delegate { OpenCompanionTab(CompanionTab.Current); });
                    }
                }
                catch { break; }
            }
        }

        ToolStripMenuItem AddMenuItem(ContextMenuStrip menu, string key, Action onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(MenuText(TrayStrings.T(key)), null, delegate { onClick(); });
            menu.Items.Add(item);
            return item;
        }

        // A single & in a menu marks a shortcut letter and is not shown.
        static string MenuText(string text) { return text.Replace("&", "&&"); }

        void BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            statusItem = AddMenuItem(menu, "MenuStatusPrefix", delegate { });
            statusItem.Text = MenuText(TrayStrings.T("MenuStatusPrefix") + (lastText.Length > 0 ? lastText : TrayStrings.T("StateStarting")));
            statusItem.Enabled = false;
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem open = AddMenuItem(menu, "MenuOpenApp", delegate { OpenCompanionTab(CompanionTab.Overview); });
            AddMenuItem(menu, "MenuCommands", delegate { OpenCompanionTab(CompanionTab.Commands); });
            AddMenuItem(menu, "MenuCheck", delegate { OpenCompanionTab(CompanionTab.Check); });
            AddMenuItem(menu, "MenuConnect", delegate { OpenCompanionTab(CompanionTab.Connect); });
            AddMenuItem(menu, "MenuLogs", delegate { OpenCompanionTab(CompanionTab.Logs); });
            menu.Items.Add(new ToolStripSeparator());
            AddMenuItem(menu, "MenuRestartJupyter", RestartJupyterWithCheck);
            AddMenuItem(menu, "MenuRestartTailscale", RestartTailscaleService);
            AddMenuItem(menu, "MenuOpenAdmin", OpenAdminConsole);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem languages = AddMenuItem(menu, "MenuLanguage", delegate { });
            foreach (string code in TrayStrings.Languages)
            {
                string lang = code;
                languages.DropDownItems.Add(new ToolStripMenuItem(TrayStrings.NameOf(lang), null, delegate { SwitchLanguage(lang); }));
            }
            AddMenuItem(menu, "MenuAbout", delegate { OpenCompanionTab(CompanionTab.Guide); });
            menu.Items.Add(new ToolStripSeparator());
            AddMenuItem(menu, "MenuExit", ExitApp);

            UiMenuRenderer.Style(menu);
            open.Font = UiFonts.Get(UiFont.BodyStrong);
            for (int i = 0; i < TrayStrings.Languages.Length; i++)
            {
                bool now = TrayStrings.Languages[i] == TrayStrings.CurrentLang;
                languages.DropDownItems[i].Font = UiFonts.GetFor(now ? UiFont.BodyStrong : UiFont.Body, TrayStrings.Languages[i]);
            }
            tray.ContextMenuStrip = menu;
        }

        void SwitchLanguage(string lang)
        {
            Core.SaveLanguageSetting(lang);
            lastText = "";
            if (companionForm != null && !companionForm.IsDisposed) companionForm.ApplyLocalization();
            // The click may come from this very menu, so replace it only after the click is finished.
            SafeUiBeginInvoke(delegate
            {
                ContextMenuStrip old = tray.ContextMenuStrip;
                BuildContextMenu();
                if (old != null) old.Dispose();
                try { OnTickInner(); } catch { }
            });
        }

        void OpenCompanionTab(int tabIndex)
        {
            if (exiting) return;
            if (companionForm == null || companionForm.IsDisposed)
            {
                CompanionCallbacks cb = new CompanionCallbacks
                {
                    OnRestartJupyter = delegate { RestartJupyterWithCheck(); },
                    OnRestartJupyterImmediate = delegate { SafeUiBeginInvoke(delegate { RestartJupyterImmediate(); }); },
                    OnRestartTailscale = delegate { RestartTailscaleService(); },
                    OnOpenAdminConsole = delegate { OpenAdminConsole(); },
                    OnRequestExit = delegate { ExitApp(); },
                    OnLanguageChanged = delegate(string lang) { SwitchLanguage(lang); },
                    OnHiddenToTray = delegate
                    {
                        if (!shownHiddenTip)
                        {
                            shownHiddenTip = true;
                            ShowBalloon(TrayStrings.T("TrayMinimizedTipTitle"), TrayStrings.T("TrayMinimizedTipBody"), 3500);
                        }
                    },
                    AcquireFixMutex = delegate { return AcquireFixMutex(); }
                };
                companionForm = new CompanionForm(cb);
            }
            companionForm.UpdateLiveStatus(string.IsNullOrEmpty(lastState) ? "starting" : lastState, lastText);
            companionForm.ShowAndSelectTab(tabIndex);
            try
            {
                companionForm.TopMost = true;
                companionForm.TopMost = false;
                companionForm.Activate();
            }
            catch { }
        }

        static Mutex AcquireFixMutex()
        {
            foreach (string name in new string[] { "Global\\MuseBridgeFixMutex", "Local\\MuseBridgeFixMutex" })
            {
                try
                {
                    bool created;
                    Mutex m = new Mutex(true, name, out created);
                    if (created) return m;
                    m.Dispose();
                    return null;
                }
                catch (AbandonedMutexException)
                {
                    try
                    {
                        Mutex m = Mutex.OpenExisting(name);
                        if (m.WaitOne(0)) return m;
                        m.Dispose();
                        return null;
                    }
                    catch { continue; }
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                catch
                {
                    return null;
                }
            }
            return null;
        }

        void SafeUiBeginInvoke(Action action)
        {
            Control m = uiMarshaler;
            if (m == null || m.IsDisposed || !m.IsHandleCreated) return;
            try
            {
                m.BeginInvoke(new Action(delegate
                {
                    if (!m.IsDisposed) action();
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        void ShowStartupBlockedDialog()
        {
            if (exiting || errorDialogOpen) return;
            errorDialogOpen = true;
            try
            {
                if (settingsInvalid)
                {
                    MessageBox.Show(
                        TrayStrings.F("OvSettingsBody", Core.MaskSecrets(Core.SettingsError)),
                        TrayStrings.T("OvSettingsTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                else
                {
                    MessageBox.Show(
                        TrayStrings.T("OvSandboxBody"),
                        TrayStrings.T("OvSandboxTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            finally { errorDialogOpen = false; }
        }

        void CleanupRuntimeFiles()
        {
            try
            {
                string dir = Path.Combine(Core.BaseDir, "runtime");
                if (!Directory.Exists(dir)) return;
                DateTime cutoff = DateTime.Now.AddDays(-7);
                foreach (string pattern in new string[] { "jpserver-*.json", "kernel-*.json", "jpserver-*-open.html" })
                {
                    foreach (string f in Directory.GetFiles(dir, pattern))
                    {
                        try { if (File.GetLastWriteTime(f) < cutoff) File.Delete(f); } catch { }
                    }
                }
            }
            catch { }
        }

        void SetState(string state, string text, bool balloon)
        {
            if (exiting) return;
            if (uiMarshaler != null && uiMarshaler.InvokeRequired)
            {
                SafeUiBeginInvoke(delegate { SetState(state, text, balloon); });
                return;
            }
            if (state != lastState)
            {
                tray.Icon = IconFor(state);
                Core.Log(LogFile, "State -> " + state + " (" + text + ")");
                if (balloon)
                {
                    tray.BalloonTipTitle = TrayStrings.T("AppName");
                    tray.BalloonTipText = text;
                    tray.ShowBalloonTip(4000);
                }
            }
            if (text != lastText)
            {
                string tip = TrayStrings.T("AppName") + ": " + text;
                tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                statusItem.Text = MenuText(TrayStrings.T("MenuStatusPrefix") + text);
            }
            lastState = state;
            lastText = text;
            if (companionForm != null && !companionForm.IsDisposed)
                companionForm.UpdateLiveStatus(state, text);
        }

        void ShowBalloon(string title, string text, int timeoutMs)
        {
            if (exiting) return;
            if (uiMarshaler != null && uiMarshaler.InvokeRequired)
            {
                SafeUiBeginInvoke(delegate { ShowBalloon(title, text, timeoutMs); });
                return;
            }
            tray.BalloonTipTitle = title;
            tray.BalloonTipText = text;
            tray.ShowBalloonTip(timeoutMs);
        }

        void StartSequence()
        {
            if (exiting || startupBlocked || Core.IsUserStopped()) return;
            if (Interlocked.Exchange(ref seqActive, 1) == 1) return;
            try
            {
                if (exiting || Core.IsUserStopped()) return;
                starting = true;
                SetState("starting", TrayStrings.T("StateStartingTs"), false);
                tailscaleOk = Core.EnsureTailscale(LogFile);
                if (exiting || Core.IsUserStopped()) return;
                if (Core.PortListening())
                {
                    if (string.IsNullOrEmpty(Core.GetBindIp()))
                    {
                        Core.Log(LogFile, "Port " + Core.Port + " listening but no Tailscale IP yet; waiting");
                    }
                    else if (Core.IsOurJupyter())
                    {
                        monListening = true;
                        bindFailed = false;
                        Core.Log(LogFile, "Adopted existing verified Jupyter on port " + Core.Port);
                    }
                    else
                    {
                        portConflict = true;
                        bindFailed = false;
                        Core.Log(LogFile, "Port " + Core.Port + " held by non-Jupyter pid " + Core.FindPidByPort());
                    }
                }
                else if (desiredRunning && !Core.NeedsAttention() && !Core.IsUserStopped())
                {
                    StartJupyter();
                    Process jp = jupyterProc;
                    for (int i = 0; i < 30; i++)
                    {
                        if (exiting || Core.IsUserStopped() || jp == null) break;
                        if (Core.PortListening()) { monListening = true; break; }
                        bool exited = false;
                        try { exited = jp.HasExited; } catch { }
                        if (exited) break;
                        Thread.Sleep(1000);
                    }
                }
            }
            finally
            {
                starting = false;
                Interlocked.Exchange(ref seqActive, 0);
            }
        }

        void StartJupyter()
        {
            if (startupBlocked) return;
            try
            {
                bool alive = false;
                try { alive = (jupyterProc != null && !jupyterProc.HasExited); } catch { }
                if (alive) return;
                Process oldProc = jupyterProc;
                jupyterProc = null;
                if (oldProc != null) { try { oldProc.Dispose(); } catch { } }
                Core.Log(LogFile, "Starting Jupyter");
                bool adopted; bool conflict;
                jupyterProc = Core.StartJupyterGuarded(LogFile, out adopted, out conflict);
                if (conflict) { portConflict = true; bindFailed = false; }
                else if (!adopted)
                {
                    lastStartSec = Core.NowSec();
                    bindFailed = (jupyterProc == null && !string.IsNullOrEmpty(Core.BindFailureReason));
                }
                else bindFailed = false;
            }
            catch (Exception ex)
            {
                Core.Log(LogFile, "StartJupyter failed: " + ex.Message);
                crashCount++;
                if (crashCount >= 3)
                {
                    Core.RecordFailure("crash");
                    autoStartBlocked = true;
                    blockedAtSec = Core.NowSec();
                }
            }
        }

        void KillJupyter()
        {
            int pid = -1;
            Process jp = jupyterProc;
            try { if (jp != null && !jp.HasExited) pid = jp.Id; } catch { }
            if (pid > 0) Core.KillPidTree(pid, LogFile);
            else Core.KillPortOwnerIfJupyter(LogFile);
            jupyterProc = null;
            if (jp != null) { try { jp.Dispose(); } catch { } }
        }

        void RestartJupyterWithCheck()
        {
            if (exiting || Core.IsUserStopped()) return;
            if (startupBlocked) { ShowStartupBlockedDialog(); return; }
            // Counting starts a program and can take seconds, so the window must not wait for it.
            if (Interlocked.CompareExchange(ref restartCheckActive, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                int busyKernels = Core.QueryBusyKernelCount();
                SafeUiBeginInvoke(delegate
                {
                    try
                    {
                        if (exiting) return;
                        if (busyKernels > 0 && MessageBox.Show(
                            TrayStrings.F("RestartActiveBody", busyKernels),
                            TrayStrings.T("RestartActiveTitle"),
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning,
                            MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                        RestartJupyterImmediate();
                    }
                    finally { Interlocked.Exchange(ref restartCheckActive, 0); }
                });
            });
        }

        void RestartJupyterImmediate()
        {
            if (exiting || Core.IsUserStopped() || startupBlocked) return;
            desiredRunning = true;
            crashCount = 0;
            healthRestartCount = 0;
            autoStartBlocked = false;
            bindFailed = false;
            portConflict = false;
            Core.ClearFailureBudget();
            starting = true;
            Thread t = new Thread((ThreadStart)delegate
            {
                KillJupyter();
                Thread.Sleep(2000);
                StartSequence();
            });
            t.IsBackground = true; t.Start();
        }

        void RestartTailscaleService()
        {
            if (exiting || Core.IsUserStopped()) return;
            if (startupBlocked) { ShowStartupBlockedDialog(); return; }
            if (!Core.IsElevated)
            {
                Core.Log(LogFile, "Restart Tailscale service skipped: tray is not elevated (Mode=" + Core.Mode + ")");
                MessageBox.Show(
                    Core.Sandbox ? TrayStrings.T("AdminRequiredSandbox") : TrayStrings.T("AdminRequiredFull"),
                    TrayStrings.T("AdminRequiredTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            if (Interlocked.CompareExchange(ref tsRestartActive, 1, 0) != 0) return;
            Thread t = new Thread((ThreadStart)delegate
            {
                try
                {
                    Core.Log(LogFile, "User requested Tailscale service restart");
                    SetState("tsdown", TrayStrings.T("StateRestartingTs"), false);
                    Core.RunCapture("sc.exe", "stop Tailscale", 30000);
                    for (int i = 0; i < 15; i++)
                    {
                        if (exiting || Core.IsUserStopped()) return;
                        if (Core.RunCapture("sc.exe", "query Tailscale", 5000).IndexOf("STOPPED", StringComparison.OrdinalIgnoreCase) >= 0) break;
                        Thread.Sleep(1000);
                    }
                    if (exiting || Core.IsUserStopped()) return;
                    Core.RunCapture("sc.exe", "start Tailscale", 30000);
                    Core.InvalidateBindIpCache();

                    string json = ""; bool online = false; bool tsUpTried = false;
                    for (int i = 0; i < 30; i++)
                    {
                        if (exiting || Core.IsUserStopped()) return;
                        Thread.Sleep(2000);
                        json = Core.GetStatusJson();
                        if (Core.IsOnline(json)) { online = true; break; }
                        string st = Core.GetBackendState(json);
                        if (st == "NeedsLogin") break;
                        if (st == "Stopped" && !tsUpTried) { tsUpTried = true; Core.RunCapture(Core.TailscaleExe, "up", 30000); }
                    }
                    if (exiting || Core.IsUserStopped()) return;
                    if (online)
                    {
                        Core.InvalidateBindIpCache();
                        tailscaleOk = true;
                        string newIp = Core.GetBindIp();
                        string boundIp = Core.GetListeningIp();
                        if (string.IsNullOrEmpty(boundIp)) boundIp = Core.LastJupyterBindIp;
                        bool listening = Core.PortListening();
                        if (!string.IsNullOrEmpty(newIp) && listening)
                        {
                            if ((!string.IsNullOrEmpty(boundIp) && !string.Equals(boundIp, newIp, StringComparison.OrdinalIgnoreCase)) || !Core.JupyterHealthy())
                            {
                                Core.Log(LogFile, "Tailscale IP changed or Jupyter unhealthy; rebinding to " + newIp);
                                SafeUiBeginInvoke(delegate { RestartJupyterImmediate(); });
                            }
                            else
                            {
                                SetState("running", TrayStrings.T("StateRunning"), false);
                            }
                        }
                        else if (!listening && desiredRunning && !Core.NeedsAttention() && !Core.IsUserStopped())
                        {
                            StartSequence();
                        }
                    }
                    else
                    {
                        tailscaleOk = false;
                        Core.Log(LogFile, "Tailscale not online after service restart (" + Core.GetBackendState(json) + ")");
                        ShowBalloon(TrayStrings.T("AppName"), TrayStrings.T("TsNotOnline"), 5000);
                    }
                }
                finally { Interlocked.Exchange(ref tsRestartActive, 0); }
            });
            t.IsBackground = true; t.Start();
        }

        void OpenAdminConsole()
        {
            try { Process.Start("https://login.tailscale.com/admin/machines"); }
            catch (Exception ex) { Core.Log(LogFile, "OpenAdminConsole failed: " + ex.Message); }
        }

        void ExitApp()
        {
            if (exiting || exitConfirmOpen) return;
            DialogResult choice;
            exitConfirmOpen = true;
            try
            {
                choice = MessageBox.Show(
                    TrayStrings.T("ExitConfirmBody"),
                    TrayStrings.T("ExitConfirmTitle"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
            }
            finally { exitConfirmOpen = false; }
            if (choice != DialogResult.Yes) return;

            exiting = true;
            desiredRunning = false;
            timer.Stop();
            try { if (companionForm != null && !companionForm.IsDisposed) companionForm.ForceCloseForExit(); } catch { }
            try { if (showWindowEvent != null) { showWindowEvent.Set(); showWindowEvent.Dispose(); showWindowEvent = null; } } catch { }
            try { File.WriteAllText(Core.UserStoppedFlagPath(), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")); } catch { }
            Core.Log(LogFile, "Tray exiting (user confirmed stop Jupyter & Tailscale; resumes automatically after reboot)");
            Thread t = new Thread((ThreadStart)delegate
            {
                KillJupyter();
                Core.DisconnectTailscale(LogFile);
                SafeUiBeginInvoke(delegate
                {
                    tray.Visible = false;
                    try { if (tray.ContextMenuStrip != null) tray.ContextMenuStrip.Dispose(); } catch { }
                    try { tray.Dispose(); } catch { }
                    Application.Exit();
                });
            });
            t.IsBackground = true; t.Start();
        }

        void MonitorLoop()
        {
            double nextPort = 0; double nextHealth = 0; double nextTs = 30;
            while (!exiting)
            {
                try
                {
                    double now = Core.NowSec();
                    if (now >= nextPort)
                    {
                        monListening = Core.PortListening();
                        if (!monListening) { monPortConflict = false; lastConflictPid = -1; }
                        nextPort = now + 3;
                    }
                    if (monListening && now >= nextHealth)
                    {
                        if (Core.JupyterHealthy())
                        {
                            monUnhealthyStreak = 0; monPortConflict = false; lastConflictPid = -1;
                            SafeUiBeginInvoke(delegate { OnHealthOk(); });
                            nextHealth = now + 15;
                        }
                        else if (string.IsNullOrEmpty(Core.GetBindIp()))
                        {
                            nextHealth = now + 15;
                        }
                        else
                        {
                            monUnhealthyStreak++;
                            if (monUnhealthyStreak >= 3)
                            {
                                monUnhealthyStreak = 0;
                                int ownerPid = Core.FindPidByPort();
                                bool ownerIsJupyter = ownerPid <= 0 || Core.IsOurJupyterPid(ownerPid);
                                if (!ownerIsJupyter)
                                {
                                    monPortConflict = true;
                                    if (lastConflictPid != ownerPid)
                                    {
                                        lastConflictPid = ownerPid;
                                        Core.Log(LogFile, "Port " + Core.Port + " held by non-Jupyter pid " + ownerPid);
                                    }
                                    nextHealth = now + 60;
                                }
                                else nextHealth = now + 15;
                                int op = ownerPid; bool oij = ownerIsJupyter;
                                if (!exiting && !Core.IsUserStopped())
                                    SafeUiBeginInvoke(delegate { OnHealthRestart(op, oij); });
                            }
                            else nextHealth = now + 1;
                        }
                    }
                    if (now >= nextTs)
                    {
                        nextTs = now + 60;
                        Thread t = new Thread((ThreadStart)delegate
                        {
                            if (exiting || Core.IsUserStopped()) return;
                            bool ok = Core.CheckTailscale();
                            if (!ok && desiredRunning && !exiting && !Core.IsUserStopped() && Thread.VolatileRead(ref tsRestartActive) == 0)
                                ok = Core.EnsureTailscale(LogFile);
                            tailscaleOk = ok;
                        });
                        t.IsBackground = true; t.Start();
                    }
                }
                catch (Exception ex) { Core.Log(LogFile, "MonitorLoop error: " + ex.Message); }
                Thread.Sleep(250);
            }
        }

        void OnHealthOk()
        {
            if (exiting) return;
            portConflict = false;
            if (runningSinceSec < 0) runningSinceSec = Core.NowSec();
            if (Core.NowSec() - runningSinceSec > 300) crashCount = 0;
        }

        void OnHealthRestart(int ownerPid, bool ownerIsJupyter)
        {
            if (exiting || !desiredRunning || Core.IsUserStopped()) return;
            if (ownerPid > 0 && !ownerIsJupyter)
            {
                portConflict = true;
                SetState("conflict", TrayStrings.F("StateConflict", Core.Port), true);
                return;
            }
            portConflict = false;
            if (starting || autoStartBlocked || Core.NeedsAttention()) return;
            double now = Core.NowSec();
            if (now - healthRestartWindowSec > 600) { healthRestartWindowSec = now; healthRestartCount = 0; }
            healthRestartCount++;
            if (healthRestartCount >= 3)
            {
                autoStartBlocked = true;
                blockedAtSec = now;
                Core.RecordFailure("health-restart");
                SetState("crashed", TrayStrings.T("StateCrashed"), true);
                Thread tk = new Thread((ThreadStart)delegate { KillJupyter(); });
                tk.IsBackground = true; tk.Start();
                return;
            }
            starting = true;
            SetState("starting", TrayStrings.T("StateUnresponsive"), true);
            Thread tr = new Thread((ThreadStart)delegate
            {
                KillJupyter();
                Thread.Sleep(2000);
                StartSequence();
            });
            tr.IsBackground = true; tr.Start();
        }

        void OnTick(object sender, EventArgs e)
        {
            try { OnTickInner(); tickErrors = 0; }
            catch (Exception ex)
            {
                tickErrors++;
                Core.Log(LogFile, "OnTick error (" + tickErrors + "): " + ex.Message);
                if (tickErrors >= 3) Environment.Exit(1);
            }
        }

        void OnTickInner()
        {
            if (exiting) return;
            if (startupBlocked)
            {
                tick++;
                if (tick % 3 == 0) Core.WriteHeartbeat();
                SetState(settingsInvalid ? "settingserror" : "sandboxelevated",
                    settingsInvalid ? TrayStrings.T("StateSettingsError") : TrayStrings.T("StateSandboxElevated"), false);
                return;
            }
            if (Core.IsUserStopped())
            {
                SetState("stopped", TrayStrings.T("StateStopped"), false);
                return;
            }
            tick++;
            if (tick % 3 == 0) Core.WriteHeartbeat();

            if (autoStartBlocked && Core.NowSec() - blockedAtSec >= 600)
            {
                autoStartBlocked = false; crashCount = 0; healthRestartCount = 0;
                Core.Log(LogFile, "Auto-start cooldown over, retrying");
            }

            if (!desiredRunning) { SetState("stopped", TrayStrings.T("StateStopped"), false); return; }
            if (bindFailed)
            {
                if (Core.BindFailureNeedsSetup) SetState("settingserror", TrayStrings.T("StateSettingsError"), true);
                else SetState("bindfailed", TrayStrings.T("StateBindFailed"), true);
                if (Core.NowSec() - lastBindRetrySec > 60)
                {
                    lastBindRetrySec = Core.NowSec();
                    Thread t = new Thread(StartSequence); t.IsBackground = true; t.Start();
                }
                return;
            }
            if (Core.NeedsAttention()) { SetState("attention", TrayStrings.T("StateAttention"), true); return; }
            if (starting) { SetState("starting", TrayStrings.T("StateStarting"), false); return; }
            if (autoStartBlocked) { SetState("crashed", TrayStrings.T("StateCrashed"), false); return; }

            if (monListening)
            {
                if (portConflict || monPortConflict) SetState("conflict", TrayStrings.F("StateConflict", Core.Port), false);
                else if (tailscaleOk) SetState("running", TrayStrings.T("StateRunning"), false);
                else SetState("tsdown", TrayStrings.T("StateTsDown"), true);
                return;
            }

            runningSinceSec = -1; portConflict = false;
            bool childExited = false;
            try { childExited = (jupyterProc != null && jupyterProc.HasExited); } catch { }
            if (childExited)
            {
                if (Core.NowSec() - lastStartSec < 60) crashCount++;
                Process oldJp = jupyterProc;
                jupyterProc = null;
                if (oldJp != null) { try { oldJp.Dispose(); } catch { } }
                if (crashCount >= 3)
                {
                    autoStartBlocked = true; blockedAtSec = Core.NowSec();
                    Core.RecordFailure("crash");
                    SetState("crashed", TrayStrings.T("StateCrashed"), true);
                    return;
                }
            }
            if (!starting)
            {
                SetState("starting", TrayStrings.T("StateStarting"), true);
                Thread t = new Thread(StartSequence); t.IsBackground = true; t.Start();
            }
        }
    }
}
