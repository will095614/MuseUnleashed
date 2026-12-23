// TrayStrings.cs - Dedicated bilingual UI string table (English / Traditional Chinese) for MuseBridgeTray.
// Keep comments and code identifiers in English; only UI display values below carry zh-TW translations.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace MuseBridgeTray
{
    static class TrayStrings
    {
        public static string CurrentLang = DetectDefaultLang();

        public static string DetectDefaultLang()
        {
            try
            {
                string name = CultureInfo.CurrentUICulture.Name;
                if (!string.IsNullOrEmpty(name))
                {
                    if (name.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("zh-MO", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))
                    {
                        return "zh-TW";
                    }
                }
            }
            catch { }
            return "en";
        }

        public static void SetLanguage(string lang)
        {
            if (!string.IsNullOrEmpty(lang) &&
                (lang.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                 lang.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase)))
            {
                CurrentLang = "zh-TW";
            }
            else
            {
                CurrentLang = "en";
            }
        }

        public static string T(string key)
        {
            Dictionary<string, string> dict = (CurrentLang == "zh-TW") ? ZhTw : En;
            string val;
            if (dict.TryGetValue(key, out val)) return val;
            if (En.TryGetValue(key, out val)) return val;
            return key;
        }

        public static string F(string key, params object[] args)
        {
            try { return string.Format(T(key), args); }
            catch { return T(key); }
        }

        static readonly Dictionary<string, string> En = new Dictionary<string, string>
        {
            { "AppName", "MuseUnleashed" },
            { "WindowTitle", "MuseUnleashed" },
            { "BrandSubtitle", "PC Bridge Companion" },
            { "LangToggle", "繁體中文" },

            // Context menu
            { "MenuStatusPrefix", "Status: " },
            { "MenuOpenApp", "Open MuseUnleashed" },
            { "MenuStatusLogs", "View Logs" },
            { "MenuFixBridge", "Check & Repair (Fix bridge)" },
            { "MenuConnectMuse", "Connect / Pair with Muse" },
            { "MenuRestartJupyter", "Restart Jupyter" },
            { "MenuRestartTailscale", "Restart Tailscale service" },
            { "MenuOpenAdmin", "Open Tailscale admin console" },
            { "MenuLanguage", "Language" },
            { "MenuAbout", "About MuseUnleashed" },
            { "MenuExit", "Exit (stop Jupyter & Tailscale)" },

            // Tray hide balloon
            { "TrayMinimizedTipTitle", "MuseUnleashed is still running" },
            { "TrayMinimizedTipBody", "Closing this window hides it to the system tray — your PC bridge stays online. Click the tray icon anytime to reopen, or use Exit to stop." },

            // Tabs
            { "TabOverview", "Overview" },
            { "TabCheckRepair", "Check & Repair" },
            { "TabConnect", "Connect Muse" },
            { "TabLogs", "Logs" },
            { "TabGuideAbout", "Guide & About" },

            // Live status pills & text
            { "PillConnected", "Connected" },
            { "PillConnecting", "Starting" },
            { "PillTsOffline", "Tailscale Offline" },
            { "PillAttention", "Needs Attention" },
            { "PillStopped", "Stopped" },

            { "StateStarting", "Starting up..." },
            { "StateStartingTs", "Starting: checking Tailscale connection" },
            { "StateRunning", "Jupyter running, Tailscale connected" },
            { "StateTsDown", "Jupyter running, Tailscale disconnected" },
            { "StateStopped", "Bridge stopped (resumes automatically after reboot)" },
            { "StateBindFailed", "Waiting for Tailscale IPv4; Jupyter not started" },
            { "StateAttention", "Needs attention: 24h auto-restart limit reached" },
            { "StateCrashed", "Jupyter stopped unexpectedly; auto-retrying in 10 min" },
            { "StateConflict", "Port {0} is already used by another app" },
            { "StateSandboxElevated", "Blocked: Standard Mode launched with administrator token" },
            { "StateSettingsError", "Blocked: settings file missing or invalid" },
            { "StateRestartingTs", "Restarting Tailscale service..." },
            { "StateUnresponsive", "Jupyter unresponsive, restarting..." },

            // Overview tab
            { "OverviewHeroRunning", "Your PC is connected and ready for Muse" },
            { "OverviewHeroRunningSub", "Local tasks run quietly in the background over your private encrypted Tailscale network." },
            { "OverviewHeroStarting", "Starting your PC bridge..." },
            { "OverviewHeroStartingSub", "Checking Tailscale and starting your private background workspace." },
            { "OverviewHeroTsDown", "Tailscale is currently disconnected" },
            { "OverviewHeroTsDownSub", "Sign in to Tailscale or click Restart Tailscale below so Muse can reach this PC." },
            { "OverviewHeroStopped", "Bridge is currently stopped" },
            { "OverviewHeroStoppedSub", "You previously stopped MuseUnleashed. Restart from Start Menu -> Start MuseUnleashed, or reboot to resume automatically." },
            { "OverviewHeroError", "Bridge needs your attention" },
            { "OverviewHeroErrorSub", "Open the Check & Repair tab to see what went wrong and fix it safely." },

            { "AlertStoppedTitle", "Manually stopped for this session" },
            { "AlertStoppedBody", "Automatic recovery is paused because you chose Exit. Re-launch Start MuseUnleashed from the Start Menu or reboot to resume." },
            { "AlertTsDownTitle", "Tailscale connection offline" },
            { "AlertTsDownBody", "Muse reaches this PC through Tailscale. Open Tailscale or click Restart Tailscale to reconnect." },
            { "AlertConflictTitle", "Connection port conflict" },
            { "AlertConflictBody", "Another program is using port {0}. Stop that program or run MuseUnleashed-Setup.exe to choose another port." },
            { "AlertAttentionTitle", "Auto-restart paused after repeated failures" },
            { "AlertAttentionBody", "Open Check & Repair or click Restart Jupyter to reset and inspect the cause." },
            { "AlertSettingsErrTitle", "Configuration error (fail-closed)" },
            { "AlertSandboxElevTitle", "Standard Mode elevation mismatch (fail-closed)" },
            { "AlertSandboxElevBody", "MuseUnleashed is configured for Standard Mode (non-admin) but was launched with administrator privileges. Jupyter was blocked to protect isolation. Re-run MuseUnleashed-Setup.exe -> Repair, or exit and restart non-elevated." },

            { "OverviewConnTitle", "Connection Details" },
            { "OverviewEnvTitle", "Environment & Access" },
            { "OverviewQuickActions", "Quick Actions" },
            { "OverviewTailscaleIp", "Tailscale IPv4" },
            { "OverviewPort", "Connection Port" },
            { "OverviewMachine", "PC Name" },
            { "OverviewMode", "Access Mode" },
            { "OverviewPrivilege", "Process Privilege" },
            { "OverviewBootStart", "Pre-Login Startup" },
            { "OverviewInstallFolder", "Install Folder" },
            { "OverviewListening", "Listening" },
            { "OverviewNotListening", "Not listening" },
            { "OverviewCloseTip", "Closing this window (X or Esc) hides it to the system tray and keeps your bridge running." },

            { "ModeFullLabel", "Full Mode (Administrator)" },
            { "ModeSandboxLabel", "Standard Mode (Limited)" },
            { "StatusElevated", "Administrator (Elevated)" },
            { "StatusLimited", "Standard (Non-Elevated)" },
            { "StatusNotConnected", "Not connected" },
            { "BootEnabled", "Enabled (runs before sign-in)" },
            { "BootLoginOnly", "After Windows sign-in only" },
            { "StatusYes", "Yes" },
            { "StatusNo", "No" },

            { "BtnRefresh", "Refresh" },
            { "BtnCopyIp", "Copy IP" },
            { "BtnCopyRepoUrl", "Copy Repo URL" },
            { "BtnRestartJupyter", "Restart Jupyter" },
            { "BtnRestartTailscale", "Restart Tailscale" },
            { "BtnOpenAdmin", "Tailscale Admin Console" },
            { "CopiedFeedback", "Copied!" },

            // Check & Repair tab
            { "FixIntro", "Run a full 6-part health check of your PC bridge, repair common issues locally, or copy a secret-free diagnostic report." },
            { "FixRunning", "Running diagnostics (6 checks + no-popup audit)..." },
            { "FixAlreadyRunning", "Another check, repair, or MuseUnleashed Setup is already running." },
            { "FixUserStoppedWarn", "Bridge is currently stopped (user_stopped.flag is present). Diagnostics only — your manual stop will not be overridden. Re-launch Start MuseUnleashed from the Start Menu or reboot to resume." },
            { "FixBtnRunCheck", "Re-run Check" },
            { "FixBtnRepair", "Repair Broken Stages" },
            { "FixBtnCleanKernels", "Clean Idle Kernels..." },
            { "FixBtnCopyReport", "Copy Report" },
            { "FixBtnShowDetail", "Show Output" },
            { "FixBtnHideDetail", "Hide Output" },
            { "FixDetailHeader", "Diagnostic Output (secret-free)" },
            { "FixReportCopied", "Report copied!" },
            { "FixNotRunYet", "Click 'Re-run Check' to inspect all 6 health checks." },

            { "SegTailscale", "Tailscale Network" },
            { "SegJupyter", "Local Bridge (Jupyter)" },
            { "SegTray", "Helper, Tasks & Firewall" },
            { "SegKernels", "Active Kernels" },
            { "SegAgy", "Optional CLI Add-on" },
            { "SegHidden", "No-Popup Audit" },
            { "SegStatusPass", "OK" },
            { "SegStatusFail", "Issue" },
            { "SegStatusSkip", "Skipped" },
            { "SegStatusWait", "Checking..." },
            { "SegStatusPending", "Ready" },
            { "SegPendingDetail", "Waiting for diagnostic check" },

            { "FixNativeFallbackTitle", "Python environment unavailable — running built-in fallback check" },
            { "FixNativeFallbackHint", "The isolated Python environment appears missing or broken. Re-run MuseUnleashed-Setup.exe and select Repair." },
            { "FixSandboxAdminLimit", "Standard Mode runs with non-admin privileges, so scheduled tasks, firewall rules, and the Tailscale Windows service require re-running MuseUnleashed-Setup.exe -> Repair." },
            { "FixKernelConfirmTitle", "Confirm Idle Kernel Cleanup" },
            { "FixKernelConfirmBody", "Found {0} idle kernel(s) eligible for cleanup (keeping the newest 5 idle kernels and skipping {1} active/busy kernel(s)).\n\nWARNING: Removing a kernel stops any process started directly inside that kernel. Long-running background tasks run safely via WMI.\n\nClean up {0} idle kernel(s) now?" },
            { "FixKernelNone", "No excess idle kernels need cleanup (total: {0}, active/protected: {1}, keeping up to 5 idle)." },
            { "FixKernelDone", "Cleaned up {0} idle kernel(s). Re-running check..." },
            { "FixRepairDone", "Repair pass finished. Updating check results..." },
            { "FixAllPass", "All checks passed — your PC bridge is healthy." },
            { "FixHasFail", "One or more checks need attention. Review the cards below or click Repair Broken Stages." },

            // Connect / Pair with Muse tab
            { "PairCardTitle", "One-Time Pairing (Keeps Your Existing Password)" },
            { "PairCardDesc", "Connect a new Muse chat or re-pair this PC without changing your password. Start pairing, paste the password-free message into Muse, match the 6-character code, and click Approve." },
            { "PairBtnStart", "Start One-Time Pairing" },
            { "PairBtnStop", "Stop Pairing" },
            { "PairBtnCopyTrigger", "Copy Pairing Message" },
            { "PairBtnRefresh", "Refresh Code" },
            { "PairBtnApprove", "Approve & Connect Once" },
            { "PairBtnReject", "Decline" },
            { "PairTriggerIdle", "Click 'Start One-Time Pairing' to generate a temporary 10-minute pairing message (no password included)." },
            { "PairWaiting", "Waiting for Muse to connect over Tailscale (expires automatically in 10 minutes)..." },
            { "PairIdleStatus", "Pairing listener is off. Start it only when you are ready to connect Muse." },
            { "PairCodeCaption", "6-Character Verification Code" },
            { "PairIncomingMeta", "PC: {0}  |  Mode: {1}  |  From: {2} — verify this code matches Muse before clicking Approve." },
            { "PairApproved", "Approved! Waiting for Muse to finish connecting (keep this tab open until it turns green). If Muse timed out, click Refresh Code to start over." },
            { "PairDone", "Connected! Password delivered once and the temporary pairing listener is now closed." },
            { "PairRejected", "Pairing canceled. Click 'Start One-Time Pairing' or 'Refresh Code' to try again." },
            { "PairCopied", "Pairing message copied!" },
            { "PairRefreshed", "New pairing code generated!" },
            { "PairMissingPwNote", "Your local password file (jupyter-password.txt) was previously removed from this PC. Direct re-pairing with the old password is unavailable — run MuseUnleashed-Setup.exe -> Reset Connection Password if you need to pair again." },
            { "PairNoIpNote", "Tailscale IPv4 is not connected yet. Connect Tailscale first, or use the password folder fallback below." },
            { "PairSandboxHint", "Standard Mode note: non-admin Tray cannot add a temporary firewall rule for port 8887. If Muse cannot connect directly, use Open Password File Folder below or run Setup -> Connect / Re-pair with Muse." },
            { "PairStartErrFmt", "Could not start pairing listener ({0}). You can still use Open Password File Folder below." },

            { "PairFallbackTitle", "Manual File Fallback & Persistent Muse Instructions" },
            { "PairFallbackNote", "If direct pairing is blocked by a Tailnet policy, open the password folder and attach jupyter-password.txt as a file in Muse chat (never paste passwords as text)." },
            { "PairBtnOpenPwFolder", "Open Password File Folder" },
            { "PairPersistTitle", "Persistent Muse Instructions (3 lines)" },
            { "PairPersistDesc", "Paste these 3 lines into your Muse Space or user instructions so every new chat automatically remembers your connected Windows PC:" },
            { "PairBtnCopyPersist", "Copy 3-Line Instructions" },
            { "PairPersistCopied", "Copied!" },

            // Logs tab
            { "LogsSelectLabel", "Log file:" },
            { "LogsFilterLabel", "Search:" },
            { "LogsBtnRefresh", "Refresh" },
            { "LogsBtnCopy", "Copy Redacted Log" },
            { "LogsBtnOpenFolder", "Open Log Folder" },
            { "LogsCopied", "Redacted log copied!" },
            { "LogsLineCountFmt", "Showing {0} of {1} lines (secrets masked)" },
            { "LogsMissingFile", "(This log file has not been created yet: {0})" },
            { "LogsNoMatches", "(No log lines matched '{0}'.)" },

            // Guide & About tab
            { "GuideCard1Title", "Closing Window vs. Stopping Bridge" },
            { "GuideCard1Desc", "Clicking X or pressing Esc only hides this window to the system tray — Muse stays connected. Use Stop & Exit below only when you want to shut down Jupyter and Tailscale." },
            { "GuideCard2Title", "Reading the Tray Status Dot" },
            { "GuideCard2Desc", "Green = connected and ready; Yellow = starting or Tailscale offline; Red = needs attention (open Check & Repair); Gray = stopped until Start MuseUnleashed or reboot." },
            { "GuideCard3Title", "Keeping Your PC Reachable" },
            { "GuideCard3Desc", "Muse can only connect while this PC is awake. Disable Tailscale's 180-day key expiry in Tailscale Admin Console so long-term connections never expire." },
            { "GuideCard4Title", "Updates, Modes & Password Reset" },
            { "GuideCard4Desc", "Re-run MuseUnleashed-Setup.exe anytime to update, repair, switch between Standard and Full Mode, reset your locked password, or cleanly uninstall." },

            { "GuideBtnOpenTutorial", "Open Visual Guide (HTML)" },
            { "GuideBtnOpenWorkspace", "Open Workspace Folder" },
            { "GuideBtnOpenInstall", "Open Install Folder" },
            { "GuideTutorialMissing", "Could not find MuseBridge-Tutorial.html in the install folder." },

            { "AboutSectionTitle", "About MuseUnleashed" },
            { "AboutMetaFmt", "MuseUnleashed (internal component: MuseBridge)  |  Commit: {0}  |  Mode: {1}  |  MIT License" },
            { "AboutUnofficialBody", "Unofficial Community Patch: MuseUnleashed is an independent open-source project and is NOT affiliated with, endorsed by, or sponsored by Meta Platforms, Inc. Zero telemetry." },
            { "ExitBarDesc", "Need to completely stop Jupyter and disconnect this PC from Tailscale?" },
            { "BtnStopAndExit", "Stop & Exit" },

            // Dialogs
            { "RestartActiveWarnTitle", "Confirm Restart Jupyter" },
            { "RestartActiveWarnBody", "Detected {0} active/busy kernel(s) currently running on Jupyter.\nRestarting Jupyter will interrupt active kernel execution (WMI detached tasks will keep running).\n\nRestart Jupyter anyway?" },

            { "ExitConfirmTitle", "Confirm Stop & Exit - MuseUnleashed" },
            { "ExitConfirmBody", "Stop Jupyter & Tailscale and exit MuseUnleashed?\n\nThis will stop Jupyter and run \"tailscale down\", which:\n1. Disconnects this PC from your Muse workspace.\n2. Disconnects any other Tailscale connections on this PC (\"tailscale down\" leaves the entire tailnet).\n\nAuto-recovery (Watchdog) and Check & Repair will stay paused for this boot.\nAfter you reboot, scheduled startup tasks automatically clear the stop flag and resume the bridge.\nTo restart manually before rebooting, open Start Menu -> Start MuseUnleashed or re-run MuseUnleashed-Setup.exe." },

            { "AdminRequiredTitle", "MuseUnleashed - Administrator Required" },
            { "AdminRequiredSandbox", "Restarting the Tailscale Windows service requires administrator privileges.\n\nMuseUnleashed is running in Standard Mode (non-elevated), so it cannot restart the Windows service directly. Please restart Tailscale from an administrator PowerShell or re-run MuseUnleashed-Setup.exe -> Repair." },
            { "AdminRequiredFull", "Restarting the Tailscale Windows service requires administrator privileges.\n\nMuseUnleashed is not running elevated. Please restart Tailscale from an administrator PowerShell, or exit and launch via MuseBridge-Login." },

            { "SandboxErrTitle", "MuseUnleashed - Standard Mode Elevation Error" },
            { "SettingsErrTitle", "MuseUnleashed - Configuration Error" },
            { "SettingsErrBody", "MuseBridgeTray.settings.json is missing, unreadable, invalid, or uses an unsupported schema version:\n\n{0}\n\nJupyter has NOT been started (fail-closed). Re-run MuseUnleashed-Setup.exe and select Repair." }
        };

        static readonly Dictionary<string, string> ZhTw = new Dictionary<string, string>
        {
            { "AppName", "MuseUnleashed" },
            { "WindowTitle", "MuseUnleashed" },
            { "BrandSubtitle", "本機橋接控制台" },
            { "LangToggle", "English" },

            // Context menu
            { "MenuStatusPrefix", "狀態：" },
            { "MenuOpenApp", "開啟 MuseUnleashed" },
            { "MenuStatusLogs", "檢視紀錄檔" },
            { "MenuFixBridge", "檢查與修復 (Fix bridge)" },
            { "MenuConnectMuse", "配對 Muse" },
            { "MenuRestartJupyter", "重新啟動 Jupyter" },
            { "MenuRestartTailscale", "重新啟動 Tailscale 服務" },
            { "MenuOpenAdmin", "開啟 Tailscale 管理主控台" },
            { "MenuLanguage", "介面語言 (Language)" },
            { "MenuAbout", "關於 MuseUnleashed" },
            { "MenuExit", "結束（停止 Jupyter 與 Tailscale）" },

            // Tray hide balloon
            { "TrayMinimizedTipTitle", "MuseUnleashed 仍在背景執行" },
            { "TrayMinimizedTipBody", "關閉視窗只會縮小到系統列，不會中斷電腦連線。隨時點擊系統列圖示即可重新開啟；若要停止橋接請選擇「結束」。" },

            // Tabs
            { "TabOverview", "總覽" },
            { "TabCheckRepair", "檢查與修復" },
            { "TabConnect", "配對 Muse" },
            { "TabLogs", "紀錄檔" },
            { "TabGuideAbout", "說明與關於" },

            // Live status pills & text
            { "PillConnected", "已連線" },
            { "PillConnecting", "啟動中" },
            { "PillTsOffline", "Tailscale 未連線" },
            { "PillAttention", "需要注意" },
            { "PillStopped", "已停止" },

            { "StateStarting", "啟動中..." },
            { "StateStartingTs", "啟動中：正在檢查 Tailscale 連線" },
            { "StateRunning", "Jupyter 執行中，Tailscale 已連線" },
            { "StateTsDown", "Jupyter 執行中，Tailscale 未連線" },
            { "StateStopped", "橋接已停止（重開機後自動恢復）" },
            { "StateBindFailed", "等待取得 Tailscale IPv4；暫未啟動 Jupyter" },
            { "StateAttention", "需要注意：24 小時自動重啟次數已達上限" },
            { "StateCrashed", "Jupyter 連續啟動失敗；10 分鐘後自動重試" },
            { "StateConflict", "連接埠 {0} 已被其他程式占用" },
            { "StateSandboxElevated", "已封鎖：安全模式不允許以管理員身分執行" },
            { "StateSettingsError", "已封鎖：設定檔遺失或格式錯誤" },
            { "StateRestartingTs", "正在重新啟動 Tailscale 服務..." },
            { "StateUnresponsive", "Jupyter 無回應，正在重新啟動..." },

            // Overview tab
            { "OverviewHeroRunning", "你的電腦已連線並準備好支援 Muse" },
            { "OverviewHeroRunningSub", "本機工作透過你的專屬加密 Tailscale 網路在背景安靜執行。" },
            { "OverviewHeroStarting", "正在啟動電腦橋接..." },
            { "OverviewHeroStartingSub", "正在檢查 Tailscale 連線並啟動隔離的背景工作環境。" },
            { "OverviewHeroTsDown", "Tailscale 目前未連線" },
            { "OverviewHeroTsDownSub", "請確認 Tailscale 已登入，或點擊下方「重新啟動 Tailscale」重新連線。" },
            { "OverviewHeroStopped", "橋接目前已手動停止" },
            { "OverviewHeroStoppedSub", "先前已選擇停止連線。從開始功能表執行「Start MuseUnleashed」或重新開機即可恢復。" },
            { "OverviewHeroError", "橋接狀態需要注意" },
            { "OverviewHeroErrorSub", "請切換到「檢查與修復」分頁檢視原因並一鍵修復。" },

            { "AlertStoppedTitle", "本次開機已手動暫停橋接" },
            { "AlertStoppedBody", "由於你先前選擇了「結束」，自動恢復功能已暫停。請從開始功能表執行「Start MuseUnleashed」或重新開機。" },
            { "AlertTsDownTitle", "Tailscale 尚未連線" },
            { "AlertTsDownBody", "Muse 需要透過 Tailscale 連接這台電腦。請確認 Tailscale 狀態或重新啟動服務。" },
            { "AlertConflictTitle", "連線連接埠衝突" },
            { "AlertConflictBody", "其他程式正在占用連接埠 {0}。請關閉該程式，或重跑 MuseUnleashed-Setup.exe 更換連接埠。" },
            { "AlertAttentionTitle", "連續失敗後已暫停自動重啟" },
            { "AlertAttentionBody", "請開啟「檢查與修復」或點擊「重新啟動 Jupyter」重設狀態並檢查原因。" },
            { "AlertSettingsErrTitle", "設定檔異常（已安全封鎖）" },
            { "AlertSandboxElevTitle", "安全模式權限不符（已安全封鎖）" },
            { "AlertSandboxElevBody", "目前設定為安全模式（一般權限），卻以系統管理員身分啟動。為保護權限隔離已封鎖啟動 Jupyter。請重跑 MuseUnleashed-Setup.exe 選擇「修復」，或結束後以一般權限重新啟動。" },

            { "OverviewConnTitle", "連線資訊" },
            { "OverviewEnvTitle", "執行環境與權限" },
            { "OverviewQuickActions", "快速操作" },
            { "OverviewTailscaleIp", "Tailscale IPv4" },
            { "OverviewPort", "連線連接埠" },
            { "OverviewMachine", "電腦名稱" },
            { "OverviewMode", "存取模式" },
            { "OverviewPrivilege", "程序權限" },
            { "OverviewBootStart", "開機登入前啟動" },
            { "OverviewInstallFolder", "安裝資料夾" },
            { "OverviewListening", "監聽中" },
            { "OverviewNotListening", "未監聽" },
            { "OverviewCloseTip", "關閉此視窗（按 X 或 Esc）只會縮小到系統列，橋接連線會持續運作。" },

            { "ModeFullLabel", "完整模式（系統管理員）" },
            { "ModeSandboxLabel", "安全模式（一般權限）" },
            { "StatusElevated", "系統管理員（已提權）" },
            { "StatusLimited", "一般權限（非管理員）" },
            { "StatusNotConnected", "尚未連線" },
            { "BootEnabled", "已啟用（登入前自動待命）" },
            { "BootLoginOnly", "僅在登入 Windows 後啟動" },
            { "StatusYes", "是" },
            { "StatusNo", "否" },

            { "BtnRefresh", "重新整理" },
            { "BtnCopyIp", "複製 IP" },
            { "BtnCopyRepoUrl", "複製專案連結" },
            { "BtnRestartJupyter", "重新啟動 Jupyter" },
            { "BtnRestartTailscale", "重新啟動 Tailscale" },
            { "BtnOpenAdmin", "Tailscale 管理主控台" },
            { "CopiedFeedback", "已複製！" },

            // Check & Repair tab
            { "FixIntro", "一次檢查 6 項橋接健康狀態、安全修復常見問題，或複製不含密碼的診斷報告。" },
            { "FixRunning", "正在執行完整診斷（6 項檢查與無視窗稽核）..." },
            { "FixAlreadyRunning", "目前已有檢查修復程序或 MuseUnleashed 安裝精靈正在執行。" },
            { "FixUserStoppedWarn", "偵測到先前已手動停止橋接（user_stopped.flag 存在）。目前僅執行診斷，不會推翻你的停止決定。若要恢復請由開始功能表啟動「Start MuseUnleashed」或重新開機。" },
            { "FixBtnRunCheck", "重新檢查" },
            { "FixBtnRepair", "修復故障項目" },
            { "FixBtnCleanKernels", "清理閒置 Kernel..." },
            { "FixBtnCopyReport", "複製診斷報告" },
            { "FixBtnShowDetail", "展開輸出" },
            { "FixBtnHideDetail", "收合輸出" },
            { "FixDetailHeader", "診斷詳細輸出（已遮罩敏感資訊）" },
            { "FixReportCopied", "已複製報告！" },
            { "FixNotRunYet", "點擊「重新檢查」即可檢視全部 6 項橋接狀態。" },

            { "SegTailscale", "Tailscale 加密網路" },
            { "SegJupyter", "本機橋接 (Jupyter)" },
            { "SegTray", "小幫手、排程與防火牆" },
            { "SegKernels", "執行中工作階段" },
            { "SegAgy", "選配 CLI 工具" },
            { "SegHidden", "無視窗稽核" },
            { "SegStatusPass", "正常" },
            { "SegStatusFail", "異常" },
            { "SegStatusSkip", "略過" },
            { "SegStatusWait", "檢查中..." },
            { "SegStatusPending", "待檢查" },
            { "SegPendingDetail", "等待執行診斷檢查" },

            { "FixNativeFallbackTitle", "Python 環境無法使用 — 改執行內建診斷" },
            { "FixNativeFallbackHint", "隔離的 Python 環境遺失或損壞。請重跑 MuseUnleashed-Setup.exe 並選擇「修復」。" },
            { "FixSandboxAdminLimit", "安全模式以一般權限執行，無法直接修改排程、防火牆或重啟 Tailscale 服務；如需修復這些項目請重跑 MuseUnleashed-Setup.exe -> 修復。" },
            { "FixKernelConfirmTitle", "確認手動清理閒置 Kernel" },
            { "FixKernelConfirmBody", "找到 {0} 個可清理的閒置 Kernel（將保留最近 5 個閒置 Kernel，並略過 {1} 個執行中／忙碌的 Kernel）。\n\n警告：刪除 Kernel 會中止該 Kernel 內部直接執行的子程序；背景長任務透過 WMI 執行則不受影響。\n\n確定立即清理這 {0} 個閒置 Kernel 嗎？" },
            { "FixKernelNone", "目前沒有過多的閒置 Kernel 需要清理（總計：{0}，受保護／忙碌：{1}，保留最新 5 個閒置）。" },
            { "FixKernelDone", "已清理 {0} 個閒置 Kernel，正在重新檢查..." },
            { "FixRepairDone", "修復步驟已完成，正在更新檢查結果..." },
            { "FixAllPass", "全部檢查項目皆正常，電腦橋接運作良好。" },
            { "FixHasFail", "有項目需要注意，請檢視下方卡片或點擊「修復故障項目」。" },

            // Connect / Pair with Muse tab
            { "PairCardTitle", "一次性快速配對（沿用現有密碼，不重設）" },
            { "PairCardDesc", "無需更換密碼即可將新的 Muse 聊天室與這台電腦配對。啟動配對後複製不含密碼的訊息貼到 Muse，核對 6 碼後按下「核准並連線」即可。" },
            { "PairBtnStart", "開始一次性配對" },
            { "PairBtnStop", "停止配對" },
            { "PairBtnCopyTrigger", "複製配對訊息" },
            { "PairBtnRefresh", "重新產生配對碼" },
            { "PairBtnApprove", "核准並連線" },
            { "PairBtnReject", "拒絕連線" },
            { "PairTriggerIdle", "點擊「開始一次性配對」以產生 10 分鐘有效的臨時配對訊息（訊息中不含密碼）。" },
            { "PairWaiting", "正在等待 Muse 透過 Tailscale 連線（10 分鐘後自動關閉）..." },
            { "PairIdleStatus", "配對監聽目前關閉中，需要連接 Muse 時再開啟即可。" },
            { "PairCodeCaption", "6 碼核對碼" },
            { "PairIncomingMeta", "電腦名稱：{0}  |  模式：{1}  |  來源：{2} — 請確認兩邊核對碼一致再核准。" },
            { "PairApproved", "已核准！正在等待 Muse 領取一次密碼並完成連線（變成綠燈前請先保留此視窗）。若 Muse 那邊已逾時，請按「重新產生配對碼」重來。" },
            { "PairDone", "配對成功！密碼已安全傳遞一次，臨時配對埠也已自動關閉。" },
            { "PairRejected", "已取消本次配對。點擊「開始一次性配對」或「重新產生配對碼」即可立刻重試。" },
            { "PairCopied", "已複製配對訊息！" },
            { "PairRefreshed", "已產生新的配對碼！" },
            { "PairMissingPwNote", "此電腦上的本機密碼檔（jupyter-password.txt）先前已被移除，無法沿用舊密碼直接配對。若需重新配對，請執行 MuseUnleashed-Setup.exe -> 重設連線密碼。" },
            { "PairNoIpNote", "目前尚未取得 Tailscale IPv4。請先恢復 Tailscale 連線，或改用下方密碼資料夾手動上傳。" },
            { "PairSandboxHint", "安全模式提醒：一般權限無法新增 port 8887 臨時防火牆規則。若 Muse 無法直接連上，請點下方「開啟密碼檔資料夾」改以附件上傳，或執行安裝精靈 -> 連接或重新配對 Muse。" },
            { "PairStartErrFmt", "無法啟動配對監聽（{0}）。你仍可使用下方「開啟密碼檔資料夾」手動連線。" },

            { "PairFallbackTitle", "手動密碼檔備援與 Muse 常駐指示" },
            { "PairFallbackNote", "若 Tailnet 原則擋住直接配對，請開啟密碼資料夾並將 jupyter-password.txt 以檔案附件上傳給 Muse（切勿把密碼貼成文字訊息）。" },
            { "PairBtnOpenPwFolder", "開啟密碼檔資料夾" },
            { "PairPersistTitle", "Muse 跨對話常駐指示（3 行）" },
            { "PairPersistDesc", "將下方 3 行貼入 Muse Space 或個人常駐指示，未來每個新對話都會自動認識你的 Windows 電腦：" },
            { "PairBtnCopyPersist", "複製 3 行常駐指示" },
            { "PairPersistCopied", "已複製！" },

            // Logs tab
            { "LogsSelectLabel", "紀錄檔：" },
            { "LogsFilterLabel", "關鍵字篩選：" },
            { "LogsBtnRefresh", "重新整理" },
            { "LogsBtnCopy", "複製遮罩紀錄" },
            { "LogsBtnOpenFolder", "開啟紀錄資料夾" },
            { "LogsCopied", "已複製已遮罩的紀錄內容！" },
            { "LogsLineCountFmt", "顯示 {0} / {1} 行（已自動遮罩敏感資訊）" },
            { "LogsMissingFile", "（此紀錄檔尚未建立：{0}）" },
            { "LogsNoMatches", "（沒有符合「{0}」的紀錄行。）" },

            // Guide & About tab
            { "GuideCard1Title", "關閉視窗 ≠ 停止橋接" },
            { "GuideCard1Desc", "按視窗右上角 X 或 Esc 只會縮小回系統列，Muse 連線不會中斷。唯有按下下方「停止並結束」並確認，才會真正關閉 Jupyter 與 Tailscale。" },
            { "GuideCard2Title", "看懂系統列狀態燈號" },
            { "GuideCard2Desc", "綠燈＝已連線就緒；黃燈＝啟動中或 Tailscale 離線；紅燈＝需要注意（請至「檢查與修復」）；灰燈＝已手動停止，重開機或由開始功能表啟動即恢復。" },
            { "GuideCard3Title", "保持電腦長期可連線" },
            { "GuideCard3Desc", "電腦進入休眠或關機時 Muse 無法連線。請務必在 Tailscale 管理主控台關閉 180 天金鑰過期提醒，避免半年後斷線。" },
            { "GuideCard4Title", "更新、切換模式與重設密碼" },
            { "GuideCard4Desc", "隨時重新執行 MuseUnleashed-Setup.exe，即可更新、修復、在安全模式與完整模式間切換、重設高強度密碼或完整解除安裝。" },

            { "GuideBtnOpenTutorial", "開啟圖文教學 (HTML)" },
            { "GuideBtnOpenWorkspace", "開啟工作資料夾" },
            { "GuideBtnOpenInstall", "開啟安裝資料夾" },
            { "GuideTutorialMissing", "在安裝資料夾中找不到 MuseBridge-Tutorial.html。" },

            { "AboutSectionTitle", "關於 MuseUnleashed" },
            { "AboutMetaFmt", "MuseUnleashed（內部元件：MuseBridge）  |  建置：{0}  |  模式：{1}  |  MIT 授權" },
            { "AboutUnofficialBody", "非官方社群專案聲明：MuseUnleashed 為獨立開源擴充專案，與 Meta Platforms, Inc. 無任何隸屬、背書或贊助關係。零遙測回傳。" },
            { "ExitBarDesc", "需要徹底停止 Jupyter 並中斷這台電腦的 Tailscale 連線嗎？" },
            { "BtnStopAndExit", "停止並結束" },

            // Dialogs
            { "RestartActiveWarnTitle", "確認重新啟動 Jupyter" },
            { "RestartActiveWarnBody", "偵測到目前有 {0} 個正在執行中的 Kernel。\n重新啟動 Jupyter 會中斷執行中的工作（以 WMI 啟動的獨立長任務不受影響）。\n\n確定要重新啟動 Jupyter 嗎？" },

            { "ExitConfirmTitle", "確認停止並結束 - MuseUnleashed" },
            { "ExitConfirmBody", "確定要停止 Jupyter 與 Tailscale 並結束 MuseUnleashed 嗎？\n\n此操作會停止 Jupyter 並執行 \"tailscale down\"，將會：\n1. 中斷這台電腦與雲端 Muse 工作區的連線。\n2. 中斷本機上所有其他 Tailscale 連線（\"tailscale down\" 會離開整個 Tailnet）。\n\n本次開機期間，Watchdog 與檢查修復不會自動重啟橋接。\n重新開機後，開機排程會自動清除停止旗標並恢復運作。\n若想在重開機前手動啟動，請從開始功能表執行「Start MuseUnleashed」或重跑 MuseUnleashed-Setup.exe。" },

            { "AdminRequiredTitle", "MuseUnleashed - 需要系統管理員權限" },
            { "AdminRequiredSandbox", "重新啟動 Tailscale Windows 服務需要系統管理員權限。\n\nMuseUnleashed 目前以安全模式（一般權限）執行，無法直接重啟服務。請以系統管理員 PowerShell 重啟 Tailscale，或重跑 MuseUnleashed-Setup.exe 選擇修復。" },
            { "AdminRequiredFull", "重新啟動 Tailscale Windows 服務需要系統管理員權限。\n\n目前小幫手未以管理員權限執行。請以管理員 PowerShell 重啟 Tailscale，或結束後透過 MuseBridge-Login 重新啟動。" },

            { "SandboxErrTitle", "MuseUnleashed - 安全模式權限錯誤" },
            { "SettingsErrTitle", "MuseUnleashed - 設定檔錯誤" },
            { "SettingsErrBody", "MuseBridgeTray.settings.json 遺失、無法讀取、格式錯誤，或使用了不支援的 Schema 版本：\n\n{0}\n\n已拒絕啟動 Jupyter（Fail-Closed）。請重跑 MuseUnleashed-Setup.exe 並選擇「修復」。" }
        };
    }
}
