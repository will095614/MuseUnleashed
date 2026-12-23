// UiStrings.cs - Dedicated bilingual UI localization table (English / Traditional Chinese)
// for MuseUnleashed-Setup.exe. Keep all copy warm, clear, and user-facing (non-developer).
// Keep all code comments and identifiers in English.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace MuseUnleashedSetup
{
    static class UiStrings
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
                        return "zh-TW";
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
                CurrentLang = "zh-TW";
            else
                CurrentLang = "en";
        }

        public static string T(string key)
        {
            Dictionary<string, string> dict = (CurrentLang == "zh-TW") ? ZhTw : En;
            string v;
            if (dict.TryGetValue(key, out v)) return v;
            if (En.TryGetValue(key, out v)) return v;
            return key;
        }

        public static string F(string key, params object[] args)
        {
            try { return string.Format(T(key), args); }
            catch { return T(key); }
        }

        static readonly Dictionary<string, string> En = new Dictionary<string, string>
        {
            { "WindowTitle", "MuseUnleashed Setup" },
            { "BrandName", "MuseUnleashed" },
            { "LangToggle", "繁體中文" },
            { "BtnBack", "Back" },
            { "BtnNext", "Continue" },
            { "BtnStart", "Install" },
            { "BtnSave", "Save Settings" },
            { "BtnUninstall", "Uninstall" },
            { "BtnCancel", "Cancel" },
            { "BtnClose", "Close" },
            { "BtnApprove", "Approve & Connect Once" },
            { "BtnReject", "Decline Pairing" },
            { "BtnCopyTrigger", "Copy Pairing Message" },
            { "BtnFallbackFile", "Open Password File Folder" },
            { "BtnOpenLogFolder", "Open Log Folder" },
            { "BtnBrowse", "Browse..." },
            { "BtnShowLog", "Show Technical Log" },
            { "BtnHideLog", "Hide Technical Log" },
            { "LogSectionTitle", "Technical Log" },

            { "StepWelcome", "Welcome" },
            { "StepConfigure", "Setup" },
            { "StepInstall", "Install" },
            { "StepHandoff", "Connect" },
            { "StepFinish", "Done" },
            { "BadgeFull", "ADMIN" },
            { "BadgeSandbox", "RECOMMENDED" },
            { "StatusPcPassPill", "PC Ready" },
            { "StatusCloudWaitPill", "Waiting for Muse" },
            { "StatusCloudIncomingPill", "Pairing Requested" },
            { "StatusCloudDonePill", "Connected to Muse" },
            { "StatusCloudRejectedPill", "Pairing Declined" },
            { "StatusCloudUnavailablePill", "Direct Pairing Unavailable" },

            { "ConsentTitle", "Welcome to MuseUnleashed" },
            { "ConsentLead", "Connect your Windows PC securely to your own Muse workspace so Muse can help you with local files and background tasks over your private encrypted network." },
            { "ConsentRepoTitle", "Tip: Share this link with Muse first" },
            { "ConsentRepoDesc", "Paste this link into your Muse chat so Muse is ready to guide you and complete pairing smoothly once setup finishes." },
            { "BtnCopyUrl", "Copy URL" },
            { "RepoUrlCopied", "URL copied!" },
            { "ConsentNoticeTitle", "Independent Community Add-on" },
            { "ConsentNoticeBody", "MuseUnleashed is an independent community add-on and is not affiliated with, endorsed by, or sponsored by Meta Platforms, Inc. It works alongside the official Meta Muse Windows app without replacing it, and it does not weaken, override, or disable Muse's own safety checks." },
            { "ConsentWhatTitle", "What this setup will do" },
            { "ConsentFeat1Title", "One dedicated folder (~900 MB)" },
            { "ConsentFeat1Desc", "Keeps all bridge files neatly inside a single folder without modifying your personal settings." },
            { "ConsentFeat2Title", "Signature-verified official tools" },
            { "ConsentFeat2Desc", "Downloads official Python or Tailscale only if missing, verifying publisher digital signatures first." },
            { "ConsentFeat3Title", "Private encrypted protection" },
            { "ConsentFeat3Desc", "Creates a strong random password and firewall rules so only your encrypted connection can reach this PC." },
            { "ConsentFeat4Title", "Zero telemetry & easy uninstall" },
            { "ConsentFeat4Desc", "Sends zero telemetry. Re-run Setup anytime to update, repair, switch mode, or cleanly uninstall." },
            { "ConsentCheckTitle", "System readiness check" },
            { "ConsentBody",
                "Connect your Windows PC securely to your own Muse workspace so Muse can help you with local files and tasks in the background.\r\n\r\n" +
                "Important note: MuseUnleashed is an independent community add-on and is not affiliated with, endorsed by, or sponsored by Meta Platforms, Inc. It works alongside the official Meta Muse Windows app without replacing it, and it does not weaken, override, or disable Muse's own safety checks.\r\n\r\n" +
                "What this setup will do:\r\n" +
                "  - Place everything inside one dedicated folder on your PC (~900 MB disk space).\r\n" +
                "  - Download official Python or Tailscale only if missing, verifying publisher digital signatures before installing.\r\n" +
                "  - Create a strong random password and set up private firewall protection so only your encrypted connection can reach this PC.\r\n" +
                "  - Keep your personal settings untouched and send zero telemetry. You can uninstall anytime by running Setup again.\r\n\r\n" +
                "System readiness check:" },
            { "PreflightOsOk", "Windows 64-bit PC supported." },
            { "PreflightAdminOk", "Administrator permission ready for one-time setup." },
            { "PreflightDiskOk", "Enough free disk space ({0:0.0} GB available)." },
            { "PreflightOfficialYes", "Official Meta Muse app detected — works side by side." },
            { "PreflightOfficialNo", "Official Meta Muse desktop app not found (optional — web and mobile Muse work too)." },
            { "PreflightExisting", "Existing setup found at {0}." },
            { "PreflightExistingLegacy", "Previous setup found at {0} (will upgrade in place without moving your files)." },
            { "PreflightBlocked", "Please resolve the following before continuing:" },
            { "PreflightReady", "Everything looks good. Click Continue to get started." },
            { "AlreadyRunning", "MuseUnleashed Setup or the repair window is already open." },

            { "ActionTitle", "Manage Your Setup" },
            { "ActionIntro", "An existing setup was found at: {0}\r\nCurrent mode: {1}   |   Legacy upgrade: {2}\r\nChoose what you would like to do (your settings, files, and password are kept by default):" },
            { "ActionLocationLabel", "Location: {0}" },
            { "ActionModeLabel", "Mode: {0}" },
            { "ActionLegacyBadge", "In-place Upgrade" },
            { "ActionPrompt", "Choose what you would like to do (your files, preferences, and password are kept by default):" },
            { "ModeNameFull", "Full Mode" },
            { "ModeNameSandbox", "Standard Mode" },
            { "ActUpdate", "Update — upgrade to the latest version (keeps your mode, folder, and password)" },
            { "ActRepair", "Repair — check and fix any issues without changing your preferences" },
            { "ActSwitchMode", "Switch Mode — change between Full Mode and Standard Mode (keeps your files and password)" },
            { "ActRotatePassword", "Reset Connection Password — create a new strong password and disconnect old sessions" },
            { "ActGooglePack", "Optional Google Add-ons — turn optional channels on or off" },
            { "ActUninstall", "Uninstall — remove background startup, firewall rules, and optionally local files" },
            { "ActUpdateTitle", "Update to latest version" },
            { "ActUpdateDesc", "Upgrades bridge components while keeping your current mode, folder, and password." },
            { "ActRepairTitle", "Repair existing setup" },
            { "ActRepairDesc", "Checks and repairs background services, firewall rules, and environment without changing preferences." },
            { "ActConnectMuseTitle", "Connect / Re-pair with Muse" },
            { "ActConnectMuseDesc", "Pair Muse with this PC using your existing password — no password reset or reinstall needed." },
            { "ActSwitchModeTitle", "Switch access mode" },
            { "ActSwitchModeDesc", "Change between Full Mode and Standard Mode while keeping your files and password." },
            { "ActRotatePasswordTitle", "Reset connection password" },
            { "ActRotatePasswordDesc", "Creates a new strong random password and immediately disconnects older cloud sessions." },
            { "ActGooglePackTitle", "Optional Google add-ons" },
            { "ActGooglePackDesc", "Turn optional channels on or off without affecting your core PC connection." },
            { "ActUninstallTitle", "Uninstall MuseUnleashed" },
            { "ActUninstallDesc", "Removes background startup, firewall rules, shortcuts, and optionally local files." },
            { "LegacyYes", "Yes" },
            { "LegacyNo", "No" },

            { "ModeTitle", "Choose Access Mode & Folder" },
            { "ModePrompt", "Pick how much access you want Muse to have on this PC:" },
            { "ModeSettingsTitle", "Folder & connection settings" },
            { "ModeFullTitle", "Full Mode (Administrator Access)" },
            { "ModeFullDesc", "Gives Muse administrator access across your PC so it can manage system tools and install software for you. Recommended only on your own personal computer." },
            { "ModeSandboxTitle", "Standard Mode (Recommended for Everyday Use)" },
            { "ModeSandboxDesc", "Runs with standard non-administrator permissions and locks remote file browsing to your chosen workspace folder. Note: this is not a full system lock — tasks still run under your signed-in Windows account." },
            { "LabelInstallPath", "Install location:" },
            { "LabelSandboxPath", "Workspace folder:" },
            { "LabelPort", "Connection port:" },
            { "LabelSkipBoot", "Start only after I sign in to Windows (do not run before login)" },
            { "ModeMustChoose", "Please select either Full Mode or Standard Mode before continuing." },
            { "InvalidPort", "Please enter a port number between 1024 and 65535." },
            { "ConfirmRotatePw", "Resetting the connection password will immediately disconnect any existing cloud sessions.\r\nRight after this, you will pair Muse again on the next screen.\r\n\r\nContinue?" },
            { "ConfirmUninstall", "Remove MuseUnleashed background startup, firewall protection, and the selected local files?" },
            { "ConfirmBusyKernels", "There are {0} active task(s) running right now.\r\nContinuing will briefly pause the connection and interrupt those tasks.\r\n\r\nContinue anyway?" },
            { "ConfirmLegacySeed", "An older background helper appears to be active ({0}).\r\nSetup will not force-close it, and port 8888 may be busy unless you stop it or choose another port.\r\n\r\nContinue anyway?" },
            { "ConfirmCloseRunning", "Setup is still updating your PC. Closing now may leave things half-finished.\r\n\r\nAre you sure you want to close?" },

            { "ProgressTitle", "Setting Up Your PC" },
            { "ProgressRunning", "Installing and checking your connection..." },
            { "ProgressPcPass", "Your PC is ready! Click Continue to connect Muse." },
            { "ProgressPcPassDone", "All steps completed cleanly! Click Continue to view the summary." },
            { "ProgressPcFail", "Setup stopped because a step could not finish." },
            { "ProgressStepFmt", "Step {0} of {1} ({2}%)" },
            { "ProgressDoneFmt", "All done (100%)" },
            { "ProgressFailFmt", "Stopped ({0} of {1} done)" },
            { "BtnCopyError", "Copy Error Message" },
            { "ErrorCopied", "Copied error details to clipboard." },

            { "ColStatus", "Status" },
            { "ColStep", "Item" },
            { "ColDetail", "Detail" },
            { "StatusRun", "Running" },
            { "StatusPass", "Done" },
            { "StatusFail", "Failed" },
            { "StatusSkip", "Skipped" },

            { "StepLabel_preflight", "Verify install folders" },
            { "StepLabel_payload", "Prepare setup files" },
            { "StepLabel_python", "Prepare Python runtime" },
            { "StepLabel_tailscale", "Check encrypted connection" },
            { "StepLabel_venv_jupyter", "Build isolated workspace" },
            { "StepLabel_password", "Create strong connection password" },
            { "StepLabel_tray_and_acl", "Install tray helper & permissions" },
            { "StepLabel_firewall", "Configure firewall protection" },
            { "StepLabel_scheduled_tasks", "Set up automatic startup" },
            { "StepLabel_verify_bridge", "Start and verify PC connection" },
            { "StepLabel_uninst_tasks", "Remove automatic startup" },
            { "StepLabel_uninst_procs", "Stop background helper" },
            { "StepLabel_uninst_fw", "Remove firewall rules" },
            { "StepLabel_uninst_data", "Clean up local files" },
            { "StepLabel_uninstall", "Uninstall" },
            { "StepLabel_google_pack", "Save optional add-on preferences" },

            { "HandoffTitle", "Connect Your Muse" },
            { "HandoffIntro", "Your PC is ready and waiting securely.\r\n\r\n1. Copy the pairing message below (it does NOT contain your password) and paste it into Muse on desktop, web, or mobile.\r\n2. When Muse connects, a 6-character code will appear here and in your chat.\r\n3. Make sure both codes match, then click Approve to finish pairing once." },
            { "HandoffStep1", "Copy the pairing message below (no password inside) and paste it into Muse on desktop, web, or mobile." },
            { "HandoffStep2", "When Muse connects, a 6-character code appears both here and in your chat." },
            { "HandoffStep3", "Confirm both codes match, then click Approve to finish pairing once." },
            { "HandoffWaiting", "Waiting for Muse to connect over your encrypted network..." },
            { "HandoffCodeLabel", "Verification Code" },
            { "HandoffIncoming", "Pairing request received\r\nVerification code: {0}\r\nPC: {1}   |   Mode: {2}\r\nCheck that this code matches Muse before clicking Approve." },
            { "HandoffIncomingMeta", "PC: {0}   |   Mode: {1}   |   From: {2}\r\nMake sure this code matches Muse before clicking Approve." },
            { "HandoffDone", "Connected! Your password was delivered once and the temporary pairing port is now closed." },
            { "HandoffRejected", "Pairing declined and closed. You can also connect manually using the password file." },
            { "HandoffUnavailable", "Direct pairing is not active right now. Use 'Open Password File Folder' above, or go back to choose Reset Connection Password." },
            { "HandoffFallbackNote", "If pairing cannot connect directly, click 'Open Password File Folder' and attach jupyter-password.txt in Muse chat (never paste the password as text)." },
            { "HandoffNoIpFallback", "Direct pairing is unavailable right now — use 'Open Password File Folder' below." },
            { "HandoffMissingPasswordFile", "The local password file was removed from this PC, so direct pairing with the old password is unavailable. Go back and choose Reset Connection Password if you need to pair again." },
            { "HandoffStartErrFallback", "Could not start direct pairing ({0}) — use 'Open Password File Folder' below." },
            { "HandoffCopied", "Pairing message copied to clipboard." },

            { "FinishTitle", "All Set" },
            { "FinishHeadingSuccess", "Your PC is ready for Muse" },
            { "FinishHeadingUpdated", "MuseUnleashed has been updated" },
            { "FinishHeadingRepaired", "Your setup has been repaired" },
            { "FinishHeadingSwitched", "Access mode has been updated" },
            { "FinishHeadingPaired", "Connected to Muse" },
            { "FinishHeadingUninst", "MuseUnleashed has been removed" },
            { "FinishHeadingGoogle", "Optional add-on preferences saved" },
            { "FinishHeadingFail", "Setup did not finish" },
            { "FinishPcLabel", "PC Setup" },
            { "FinishCloudLabel", "Muse Connection" },
            { "FinishPcPillFmt", "PC Setup: {0}" },
            { "FinishCloudPillFmt", "Muse Connection: {0}" },
            { "FinishPcReady", "Ready" },
            { "FinishPcFailed", "Needs Attention" },
            { "FinishCloudConnected", "Connected" },
            { "FinishCloudPreserved", "Existing Connection Kept" },
            { "FinishCloudPending", "Finish in Muse Chat" },
            { "FinishCloudNa", "Not Needed" },
            { "FinishNextTitle", "What happens next in Muse" },
            { "FinishNextStep1", "Muse will test the connection and help you turn off Tailscale's 180-day key expiry so your PC stays reachable." },
            { "FinishNextStep2", "After connecting, Muse will ask once whether you want any optional Google add-ons. You can say No anytime." },
            { "FinishNextUpdate1", "Your PC is updated and your existing Muse connection and password were kept intact. Ask Muse in chat to update its cloud files to match whenever you are ready." },
            { "FinishNextRepair1", "Your PC connection has been repaired while keeping your existing Muse connection and password intact — you can continue using Muse right away." },
            { "FinishNextSwitch1", "Your access mode has been switched while keeping your workspace files and existing password. Open Muse chat so Muse uses the updated mode." },
            { "FinishNextPreserved2", "Need to connect a new Muse workspace or re-pair this PC? Click 'Connect / Re-pair with Muse' below without resetting your password." },
            { "BtnRepairWithMuse", "Connect / Re-pair with Muse" },
            { "FinishNextUninst", "Automatic startup, background helper, firewall rules, and shortcuts have been removed. Your official Meta Muse app was not touched." },
            { "FinishNextGoogle", "Open Muse chat and ask Muse to sync your updated optional add-on preferences." },
            { "FinishLogsTitle", "Diagnostic files (for support only)" },
            { "FinishLogLabel", "Log:" },
            { "FinishReportLabel", "Report:" },
            { "FinishPasswordNoteLabel", "Password note" },
            { "FinishPasswordNoteLegacyShort", "Kept your existing shorter password so your current Muse connection stays active. Re-run Setup and choose Reset Connection Password anytime to upgrade to a stronger 36-character password." },
            { "FinishPasswordNoteNoPlaintext", "Kept your existing password configuration while the local password file is absent, so your current Muse connection stays active. Re-run Setup and choose Reset Connection Password anytime to create a new password." },
            { "FinishBody",
                "PC setup: {0}\r\nCloud connection: {1}\r\n\r\nWhat happens next in Muse:\r\n" +
                "1. Muse will test the connection and help you turn off Tailscale's 180-day key expiry so your PC stays reachable.\r\n" +
                "2. After connecting, Muse will ask once whether you want any optional Google add-ons. You can say No anytime.\r\n\r\n" +
                "Saved logs (for support only):\r\n  Log file: {2}\r\n  Report file: {3}" },

            { "GooglePackTitle", "Optional Google Add-ons" },
            { "GooglePackIntro", "Choose which optional Google add-ons to enable. Your PC connection works completely without them. After saving, ask Muse in chat to sync your updated preference." },
            { "GooglePackEnable", "Enable optional Google add-ons" },
            { "GooglePackSaved", "Saved your preferences cleanly." },
            { "GpAgyDesc", "Run coding tasks through the local Antigravity CLI on this PC" },
            { "GpGeminiWebDesc", "Use Web Gemini in your cloud browser for Q&A and image tasks" },
            { "GpAiStudioDesc", "Use AI Studio Playground in your cloud browser for text conversations" },

            { "UninstallTitle", "Uninstall MuseUnleashed" },
            { "UninstallIntro", "Uninstalling removes automatic startup, stops the background helper, clears firewall rules, and removes the Start Menu shortcut." },
            { "UninstallCleanupTitle", "Optional local cleanup" },
            { "UninstallKeptTitle", "Kept intact unless you remove them separately" },
            { "UninstallRemoveRuntime", "Remove installed program files and private workspace environment" },
            { "UninstallRemoveWorkspace", "Delete files inside my workspace folder (off by default)" },
            { "UninstallRemoveBackups", "Delete backup folders (off by default)" },
            { "UninstallKept1", "Files inside your cloud Muse workspace" },
            { "UninstallKept2", "Your PC entry in Tailscale" },
            { "UninstallKept3", "System Python, Tailscale app, and any optional external sign-ins" },
            { "UninstallKept4", "Official Meta Muse Windows app (completely unaffected)" },
            { "UninstallExternalNote", "Kept intact unless you remove them separately:\r\n  - Files inside your cloud Muse workspace\r\n  - Your PC entry in Tailscale\r\n  - System Python, Tailscale app, and any optional external sign-ins\r\n  - Official Meta Muse Windows app (completely unaffected)" }
        };

        static readonly Dictionary<string, string> ZhTw = new Dictionary<string, string>
        {
            { "WindowTitle", "MuseUnleashed 安裝精靈" },
            { "BrandName", "MuseUnleashed" },
            { "LangToggle", "English" },
            { "BtnBack", "上一步" },
            { "BtnNext", "繼續" },
            { "BtnStart", "開始安裝" },
            { "BtnSave", "儲存設定" },
            { "BtnUninstall", "解除安裝" },
            { "BtnCancel", "取消" },
            { "BtnClose", "關閉" },
            { "BtnApprove", "核准並連線" },
            { "BtnReject", "拒絕連線" },
            { "BtnCopyTrigger", "複製配對訊息" },
            { "BtnFallbackFile", "開啟密碼檔資料夾" },
            { "BtnOpenLogFolder", "開啟紀錄檔資料夾" },
            { "BtnBrowse", "瀏覽..." },
            { "BtnShowLog", "顯示技術紀錄" },
            { "BtnHideLog", "隱藏技術紀錄" },
            { "LogSectionTitle", "技術紀錄" },

            { "StepWelcome", "歡迎" },
            { "StepConfigure", "設定" },
            { "StepInstall", "安裝" },
            { "StepHandoff", "連線" },
            { "StepFinish", "完成" },
            { "BadgeFull", "管理員" },
            { "BadgeSandbox", "日常推薦" },
            { "StatusPcPassPill", "電腦已就緒" },
            { "StatusCloudWaitPill", "等待 Muse 連線" },
            { "StatusCloudIncomingPill", "收到配對請求" },
            { "StatusCloudDonePill", "已連線至 Muse" },
            { "StatusCloudRejectedPill", "已拒絕配對" },
            { "StatusCloudUnavailablePill", "無法直接配對" },

            { "ConsentTitle", "歡迎使用 MuseUnleashed" },
            { "ConsentLead", "透過你專屬的加密連線，將 Windows 電腦安全連接到 Muse 工作區，讓 Muse 在背景協助處理本機檔案與日常任務。" },
            { "ConsentRepoTitle", "小提醒：先將此連結貼給 Muse" },
            { "ConsentRepoDesc", "建議先將下方連結貼到 Muse 聊天室，讓 Muse 預先準備好，等本機設定完成後即可順暢完成配對。" },
            { "BtnCopyUrl", "複製連結" },
            { "RepoUrlCopied", "已複製連結！" },
            { "ConsentNoticeTitle", "獨立社群擴充專案說明" },
            { "ConsentNoticeBody", "MuseUnleashed 是獨立的社群擴充專案，與 Meta Platforms, Inc. 無任何隸屬、背書或贊助關係。它與官方 Meta Muse Windows 應用程式和平共存、不會取代官方版本，也不會減弱、覆寫或關閉 Muse 自身的安全檢查。" },
            { "ConsentWhatTitle", "本次安裝會為你完成" },
            { "ConsentFeat1Title", "單一專屬資料夾（約 900 MB）" },
            { "ConsentFeat1Desc", "所有橋接檔案集中於一個資料夾，不改動你的個人既有設定。" },
            { "ConsentFeat2Title", "驗證數位簽章的官方元件" },
            { "ConsentFeat2Desc", "僅在缺少時下載官方 Python 或 Tailscale，安裝前皆先驗證發布者簽章。" },
            { "ConsentFeat3Title", "專屬加密與防火牆防護" },
            { "ConsentFeat3Desc", "自動產生高強度隨機密碼與防火牆規則，僅允許你的加密連線存取。" },
            { "ConsentFeat4Title", "零遙測且可隨時完整移除" },
            { "ConsentFeat4Desc", "不回傳任何遙測資料；隨時重跑安裝精靈即可更新、修復、切換模式或移除。" },
            { "ConsentCheckTitle", "電腦環境檢查" },
            { "ConsentBody",
                "讓你的 Windows 電腦透過專屬加密連線安全連接到 Muse，在背景協助處理本機檔案與日常任務。\r\n\r\n" +
                "重要說明：MuseUnleashed 是獨立的社群擴充專案，與 Meta Platforms, Inc. 無任何隸屬、背書或贊助關係。它與官方 Meta Muse Windows 應用程式和平共存、不會取代官方版本，也不會減弱、覆寫或關閉 Muse 自身的安全檢查。\r\n\r\n" +
                "本次安裝會進行的設定：\r\n" +
                "  - 所有檔案集中放在單一專屬資料夾內（約需 900 MB 磁碟空間）。\r\n" +
                "  - 僅在缺少時下載官方 Python 或 Tailscale，安裝前會驗證發布者數位簽章。\r\n" +
                "  - 自動建立高強度隨機密碼與本機防火牆保護，只允許你的加密連線存取。\r\n" +
                "  - 不影響個人既有設定、零遙測回傳；隨時重跑安裝精靈即可完整移除。\r\n\r\n" +
                "電腦環境檢查：" },
            { "PreflightOsOk", "符合 Windows 64 位元系統需求。" },
            { "PreflightAdminOk", "已取得安裝所需的一次性系統管理員權限。" },
            { "PreflightDiskOk", "磁碟空間充足（目前可用 {0:0.0} GB）。" },
            { "PreflightOfficialYes", "已偵測到官方 Meta Muse 應用程式（可和平共存）。" },
            { "PreflightOfficialNo", "未偵測到官方 Meta Muse 桌面版（選填，網頁版與手機版一樣能完成配對）。" },
            { "PreflightExisting", "偵測到先前已安裝於 {0}。" },
            { "PreflightExistingLegacy", "偵測到舊版安裝於 {0}（將就地升級，不會搬動你的檔案）。" },
            { "PreflightBlocked", "繼續之前請先排除以下問題：" },
            { "PreflightReady", "一切準備就緒，點擊「繼續」即可開始。" },
            { "AlreadyRunning", "MuseUnleashed 安裝精靈或修復視窗已經在執行中。" },

            { "ActionTitle", "管理既有安裝" },
            { "ActionIntro", "偵測到現有安裝位置：{0}\r\n目前模式：{1}   |   舊版升級：{2}\r\n請選擇要執行的操作（預設保留原有設定、檔案與密碼）：" },
            { "ActionLocationLabel", "安裝位置：{0}" },
            { "ActionModeLabel", "目前模式：{0}" },
            { "ActionLegacyBadge", "可就地升級" },
            { "ActionPrompt", "請選擇要執行的操作（預設保留你的檔案、偏好設定與密碼）：" },
            { "ModeNameFull", "完整模式" },
            { "ModeNameSandbox", "安全模式" },
            { "ActUpdate", "更新 — 升級至最新版本（保留目前模式、資料夾與密碼）" },
            { "ActRepair", "修復 — 檢查並修復問題，不改變你的偏好設定" },
            { "ActSwitchMode", "切換模式 — 在完整模式與安全模式間切換（保留檔案與密碼）" },
            { "ActRotatePassword", "重設連線密碼 — 建立新的高強度密碼並讓舊連線立即失效" },
            { "ActGooglePack", "選配 Google 工具 — 開關或調整選配頻道" },
            { "ActUninstall", "解除安裝 — 移除開機自啟、防火牆保護，並可選擇清除本機檔案" },
            { "ActUpdateTitle", "更新至最新版本" },
            { "ActUpdateDesc", "升級核心元件，同時保留目前的存取模式、安裝資料夾與密碼。" },
            { "ActRepairTitle", "修復既有安裝" },
            { "ActRepairDesc", "重新檢查並修復背景服務、防火牆與執行環境，不更動個人偏好。" },
            { "ActConnectMuseTitle", "連接或重新配對 Muse" },
            { "ActConnectMuseDesc", "沿用目前的連線密碼直接與 Muse 配對，無需重設密碼或重新安裝。" },
            { "ActSwitchModeTitle", "切換存取模式" },
            { "ActSwitchModeDesc", "在完整模式與安全模式之間切換，保留既有檔案與連線密碼。" },
            { "ActRotatePasswordTitle", "重設連線密碼" },
            { "ActRotatePasswordDesc", "重新產生高強度隨機密碼，並立即讓先前的雲端連線失效。" },
            { "ActGooglePackTitle", "管理選配 Google 工具" },
            { "ActGooglePackDesc", "開啟或關閉選配頻道，完全不影響核心電腦連線功能。" },
            { "ActUninstallTitle", "解除安裝 MuseUnleashed" },
            { "ActUninstallDesc", "移除開機自啟、防火牆規則與捷徑，並可選擇清除本機檔案。" },
            { "LegacyYes", "是" },
            { "LegacyNo", "否" },

            { "ModeTitle", "選擇存取模式與資料夾" },
            { "ModePrompt", "請選擇要授權給 Muse 的電腦存取權限：" },
            { "ModeSettingsTitle", "資料夾與連線設定" },
            { "ModeFullTitle", "完整模式（系統管理員權限）" },
            { "ModeFullDesc", "允許 Muse 以系統管理員權限協助管理電腦工具與安裝軟體。僅建議在你自己的個人電腦上使用。" },
            { "ModeSandboxTitle", "安全模式（一般權限，日常推薦）" },
            { "ModeSandboxDesc", "以一般非管理員權限執行，並將遠端檔案瀏覽限制在你指定的工作資料夾。提醒：這不是完全隔離，執行的程式仍使用你目前登入的 Windows 帳號權限。" },
            { "LabelInstallPath", "安裝位置：" },
            { "LabelSandboxPath", "工作資料夾：" },
            { "LabelPort", "連線連接埠：" },
            { "LabelSkipBoot", "登入 Windows 後才啟動（不要在登入畫面背景待命）" },
            { "ModeMustChoose", "請先選擇「完整模式」或「安全模式」後再繼續。" },
            { "InvalidPort", "請輸入 1024 到 65535 之間的連接埠號碼。" },
            { "ConfirmRotatePw", "重設連線密碼會讓現有雲端連線立即失效。\r\n完成後，下一個畫面會引導你重新與 Muse 配對。\r\n\r\n確定繼續嗎？" },
            { "ConfirmUninstall", "確定要移除 MuseUnleashed 的開機自啟、防火牆保護與所勾選的本機檔案嗎？" },
            { "ConfirmBusyKernels", "目前偵測到有 {0} 個工作正在執行中。\r\n繼續執行會短暫中斷連線並停止這些工作。\r\n\r\n仍要繼續嗎？" },
            { "ConfirmLegacySeed", "偵測到先前留下的背景工具仍在執行（{0}）。\r\n安裝精靈不會強制關閉它，若不先停止或更換連接埠，可能會與連接埠 8888 衝突。\r\n\r\n仍要繼續嗎？" },
            { "ConfirmCloseRunning", "安裝精靈仍在設定你的電腦，現在關閉可能會讓步驟停在半路。\r\n\r\n確定要關閉嗎？" },

            { "ProgressTitle", "正在設定你的電腦" },
            { "ProgressRunning", "正在逐項安裝並檢查連線狀態..." },
            { "ProgressPcPass", "電腦已準備就緒！點擊「繼續」連接到 Muse。" },
            { "ProgressPcPassDone", "所有步驟皆已完成！點擊「繼續」檢視摘要。" },
            { "ProgressPcFail", "安裝過程中遇到問題並已停止。" },
            { "ProgressStepFmt", "步驟 {0} / {1}（{2}%）" },
            { "ProgressDoneFmt", "全部完成（100%）" },
            { "ProgressFailFmt", "已停止（完成 {0} / {1}）" },
            { "BtnCopyError", "複製錯誤訊息" },
            { "ErrorCopied", "已複製錯誤訊息與紀錄到剪貼簿。" },

            { "ColStatus", "狀態" },
            { "ColStep", "項目" },
            { "ColDetail", "說明" },
            { "StatusRun", "進行中" },
            { "StatusPass", "完成" },
            { "StatusFail", "失敗" },
            { "StatusSkip", "略過" },

            { "StepLabel_preflight", "檢查安裝資料夾" },
            { "StepLabel_payload", "準備安裝檔案" },
            { "StepLabel_python", "準備 Python 環境" },
            { "StepLabel_tailscale", "檢查加密連線" },
            { "StepLabel_venv_jupyter", "建立獨立執行環境" },
            { "StepLabel_password", "建立高強度連線密碼" },
            { "StepLabel_tray_and_acl", "安裝常駐小幫手與權限" },
            { "StepLabel_firewall", "設定本機防火牆保護" },
            { "StepLabel_scheduled_tasks", "設定開機自動啟動" },
            { "StepLabel_verify_bridge", "啟動並驗證電腦連線" },
            { "StepLabel_uninst_tasks", "移除開機自動啟動" },
            { "StepLabel_uninst_procs", "停止背景小幫手" },
            { "StepLabel_uninst_fw", "移除防火牆規則" },
            { "StepLabel_uninst_data", "清理本機檔案" },
            { "StepLabel_uninstall", "解除安裝" },
            { "StepLabel_google_pack", "儲存選配工具設定" },

            { "HandoffTitle", "連接你的 Muse" },
            { "HandoffIntro", "你的電腦已安全就緒，等待配對中。\r\n\r\n1. 複製下方配對訊息（不含密碼），貼到 Muse 聊天室（桌面版、網頁版或手機版皆可）。\r\n2. Muse 連上後，這裡與聊天室會出現同一組 6 碼核對碼。\r\n3. 確認兩邊完全一致，按下「核准並連線」即可一次性完成配對。" },
            { "HandoffStep1", "複製下方配對訊息（不含密碼），貼到 Muse 聊天室（桌面版、網頁版或手機版皆可）。" },
            { "HandoffStep2", "Muse 連上後，這裡與聊天室會出現同一組 6 碼核對碼。" },
            { "HandoffStep3", "確認兩邊核對碼完全一致，按下「核准並連線」即可一次性完成配對。" },
            { "HandoffWaiting", "正在等待 Muse 透過你的加密網路連線..." },
            { "HandoffCodeLabel", "6 碼核對碼" },
            { "HandoffIncoming", "收到配對請求\r\n核對碼：{0}\r\n電腦名稱：{1}   |   模式：{2}\r\n請先確認兩邊核對碼相同，再按下「核准並連線」。" },
            { "HandoffIncomingMeta", "電腦名稱：{0}   |   模式：{1}   |   來源：{2}\r\n請先確認兩邊核對碼完全一致，再按下「核准並連線」。" },
            { "HandoffDone", "連線完成！密碼已安全傳遞一次，暫時配對埠也已自動關閉。" },
            { "HandoffRejected", "已拒絕本次配對並關閉連線。你也可以改用密碼檔手動連接。" },
            { "HandoffUnavailable", "目前無法啟用直接配對。請使用上方「開啟密碼檔資料夾」手動連線，或返回選擇「重設連線密碼」。" },
            { "HandoffFallbackNote", "若無法直接配對，請點「開啟密碼檔資料夾」，直接將 jupyter-password.txt 以附件上傳給 Muse（切勿把密碼貼成文字訊息）。" },
            { "HandoffNoIpFallback", "目前無法啟用直接配對，請改用下方「開啟密碼檔資料夾」手動連線。" },
            { "HandoffMissingPasswordFile", "這台電腦的本機密碼檔先前已被移除，無法沿用舊密碼直接配對。若需要重新配對，請返回選擇「重設連線密碼」。" },
            { "HandoffStartErrFallback", "無法啟動直接配對（{0}），請改用下方「開啟密碼檔資料夾」手動連線。" },
            { "HandoffCopied", "已複製配對訊息到剪貼簿。" },

            { "FinishTitle", "設定完成" },
            { "FinishHeadingSuccess", "你的電腦已準備好連接 Muse" },
            { "FinishHeadingUpdated", "MuseUnleashed 已更新完成" },
            { "FinishHeadingRepaired", "安裝與連線已修復完成" },
            { "FinishHeadingSwitched", "存取模式已切換完成" },
            { "FinishHeadingPaired", "已連接至 Muse" },
            { "FinishHeadingUninst", "已解除安裝 MuseUnleashed" },
            { "FinishHeadingGoogle", "選配工具偏好已儲存" },
            { "FinishHeadingFail", "設定未能完成" },
            { "FinishPcLabel", "本機電腦" },
            { "FinishCloudLabel", "雲端連線" },
            { "FinishPcPillFmt", "本機電腦：{0}" },
            { "FinishCloudPillFmt", "雲端連線：{0}" },
            { "FinishPcReady", "已就緒" },
            { "FinishPcFailed", "需要處理" },
            { "FinishCloudConnected", "已連線" },
            { "FinishCloudPreserved", "已保留既有連線" },
            { "FinishCloudPending", "請於 Muse 聊天室完成" },
            { "FinishCloudNa", "無需變更" },
            { "FinishNextTitle", "接下來在 Muse 聊天室中" },
            { "FinishNextStep1", "Muse 會確認連線正常，並協助關閉 Tailscale 的 180 天金鑰過期提醒，讓電腦保持隨時可連。" },
            { "FinishNextStep2", "配對成功後，Muse 會問一次是否要啟用選配的 Google 工具；不需要可直接略過。" },
            { "FinishNextUpdate1", "電腦端已完成更新，並保留原本的 Muse 連線與密碼。若也想同步更新雲端檔案，請在 Muse 聊天室請 Muse 進行更新。" },
            { "FinishNextRepair1", "電腦端橋接已修復完成，並保留原本的 Muse 連線與密碼，現在就能繼續使用 Muse。" },
            { "FinishNextSwitch1", "存取模式已切換完成，並保留你的工作資料夾與既有密碼。回到 Muse 聊天室即可套用更新後的模式。" },
            { "FinishNextPreserved2", "如果需要連接新的 Muse 工作區或重新配對這台電腦，可點下方「連接或重新配對 Muse」，無需重設密碼。" },
            { "BtnRepairWithMuse", "連接或重新配對 Muse" },
            { "FinishNextUninst", "開機自啟、背景小幫手、防火牆規則與開始功能表捷徑皆已移除。官方 Meta Muse 應用程式完全不受影響。" },
            { "FinishNextGoogle", "回到 Muse 聊天室告訴 Muse 同步你的選配工具設定即可生效。" },
            { "FinishLogsTitle", "安裝紀錄檔（需要協助排查時使用）" },
            { "FinishLogLabel", "紀錄檔：" },
            { "FinishReportLabel", "報告檔：" },
            { "FinishPasswordNoteLabel", "密碼提醒" },
            { "FinishPasswordNoteLegacyShort", "已保留你先前的舊版密碼（未滿 32 字元），現有雲端連線不受影響。隨時可重跑安裝精靈並選擇「重設連線密碼」升級為 36 字元高強度密碼。" },
            { "FinishPasswordNoteNoPlaintext", "已保留你先前的密碼雜湊設定（本機明文密碼檔已移除），現有雲端連線不受影響。隨時可重跑安裝精靈並選擇「重設連線密碼」產生新密碼。" },
            { "FinishBody",
                "本機電腦設定：{0}\r\n雲端 Muse 連線：{1}\r\n\r\n接下來在 Muse 聊天室中：\r\n" +
                "1. Muse 會確認連線正常，並協助關閉 Tailscale 的 180 天金鑰過期提醒，讓電腦保持隨時可連。\r\n" +
                "2. 配對成功後，Muse 會問一次是否要啟用選配的 Google 工具；不需要可直接略過。\r\n\r\n" +
                "安裝紀錄檔（需要協助排查時使用）：\r\n  紀錄檔：{2}\r\n  報告檔：{3}" },

            { "GooglePackTitle", "選配 Google 工具" },
            { "GooglePackIntro", "勾選想啟用的選配 Google 工具。不啟用完全不影響核心電腦連線功能。儲存後，請在聊天室告訴 Muse 同步你的設定。" },
            { "GooglePackEnable", "啟用選配 Google 工具" },
            { "GooglePackSaved", "已儲存你的偏好設定。" },
            { "GpAgyDesc", "在本機電腦透過 Antigravity CLI 執行程式碼協助任務" },
            { "GpGeminiWebDesc", "在雲端瀏覽器使用 Web Gemini 處理問答與圖片理解" },
            { "GpAiStudioDesc", "在雲端瀏覽器使用 AI Studio Playground 進行純文字對話" },

            { "UninstallTitle", "解除安裝 MuseUnleashed" },
            { "UninstallIntro", "解除安裝會移除開機自啟、停止背景小幫手、清除防火牆規則並刪除開始功能表捷徑。" },
            { "UninstallCleanupTitle", "可選擇額外移除的本機資料" },
            { "UninstallKeptTitle", "以下項目不會自動刪除（需要時可自行管理）" },
            { "UninstallRemoveRuntime", "移除程式檔案與專屬執行環境" },
            { "UninstallRemoveWorkspace", "刪除工作資料夾內的個人檔案（預設不勾選）" },
            { "UninstallRemoveBackups", "刪除備份資料夾（預設不勾選）" },
            { "UninstallKept1", "雲端 Muse 工作區內的檔案" },
            { "UninstallKept2", "Tailscale 帳號中的這台電腦紀錄" },
            { "UninstallKept3", "系統 Python、Tailscale 應用程式與其他外部服務登入狀態" },
            { "UninstallKept4", "官方 Meta Muse Windows 應用程式（完全不受影響）" },
            { "UninstallExternalNote", "以下項目不會自動刪除（需要時可自行管理）：\r\n  - 雲端 Muse 工作區內的檔案\r\n  - Tailscale 帳號中的這台電腦紀錄\r\n  - 系統 Python、Tailscale 應用程式與其他外部服務登入狀態\r\n  - 官方 Meta Muse Windows 應用程式（完全不受影響）" }
        };
    }
}
