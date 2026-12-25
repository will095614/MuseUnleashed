// UiStrings.cs - All user-facing text of MuseUnleashed-Setup.exe in English, Traditional Chinese, and
// Simplified Chinese. The three versions of a sentence sit together so none can be forgotten.
// Logs, reports, and copied error details stay in English, so they can be compared across languages.
// Keep comments and identifiers in English; only the display values below carry translations.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace MuseUnleashedSetup
{
    static class UiStrings
    {
        public static readonly string[] Languages = new string[] { "en", "zh-TW", "zh-CN" };
        static readonly string[] LanguageNames = new string[] { "English", "繁體中文", "简体中文" };

        public static string CurrentLang = "en";

        static UiStrings()
        {
            SetLanguage(DetectDefaultLang());
        }

        public static string DetectDefaultLang()
        {
            try { return Normalize(CultureInfo.CurrentUICulture.Name); }
            catch { return "en"; }
        }

        static string Normalize(string name)
        {
            if (string.IsNullOrEmpty(name) || !name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "en";
            foreach (string tw in new string[] { "zh-TW", "zh-HK", "zh-MO", "zh-Hant" })
                if (name.StartsWith(tw, StringComparison.OrdinalIgnoreCase)) return "zh-TW";
            return "zh-CN";
        }

        public static void SetLanguage(string lang)
        {
            CurrentLang = Normalize(lang);
            MuseUi.UiFonts.Language = CurrentLang;
        }

        public static string NameOf(string lang)
        {
            int i = Array.IndexOf(Languages, lang);
            return i >= 0 ? LanguageNames[i] : lang;
        }

        public static ICollection<string> AllKeys { get { return Table.Keys; } }

        public static bool Has(string key) { return Table.ContainsKey(key); }

        public static string TextFor(string lang, string key)
        {
            string[] row;
            if (!Table.TryGetValue(key, out row)) return key;
            return row[Math.Max(0, Array.IndexOf(Languages, lang))];
        }

        public static string T(string key) { return TextFor(CurrentLang, key); }

        public static string F(string key, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, T(key), args);
        }

        static readonly Dictionary<string, string[]> Table = Build();

        static Dictionary<string, string[]> Build()
        {
            Dictionary<string, string[]> t = new Dictionary<string, string[]>();
            Action<string, string, string, string> add = delegate(string key, string en, string tw, string cn)
            {
                t.Add(key, new string[] { en, tw, cn });
            };

            // Window
            add("WindowTitle", "MuseUnleashed Setup", "MuseUnleashed 安裝精靈", "MuseUnleashed 安装向导");
            add("Starting", "Checking this PC...", "正在檢查你的電腦…", "正在检查你的电脑…");
            add("AlreadyRunning", "Setup or a repair is already running.", "安裝精靈或修復已經在執行中。", "安装向导或修复已经在运行中。");
            add("UnexpectedError", "Something unexpected happened:\n{0}\n\nYou can go on. If this window looks wrong, close Setup and open it again.\n\nDetails: {1}", "發生沒有預期的問題：\n{0}\n\n可以繼續操作。如果畫面不對勁，請關閉安裝精靈再重新打開。\n\n詳細記錄：{1}", "发生没有预期的问题：\n{0}\n\n可以继续操作。如果画面不对劲，请关闭安装向导再重新打开。\n\n详细记录：{1}");
            add("Crashed", "Setup has to close because of an unexpected problem:\n{0}\n\nOpen Setup again to continue.\n\nDetails: {1}", "安裝精靈遇到沒有預期的問題，必須關閉：\n{0}\n\n重新打開安裝精靈就能繼續。\n\n詳細記錄：{1}", "安装向导遇到没有预期的问题，必须关闭：\n{0}\n\n重新打开安装向导就能继续。\n\n详细记录：{1}");
            add("BtnBack", "Back", "上一步", "上一步");
            add("BtnNext", "Continue", "繼續", "继续");
            add("BtnInstall", "Install", "開始安裝", "开始安装");
            add("BtnReinstall", "Reinstall", "重新安裝", "重新安装");
            add("BtnSwitch", "Switch mode", "切換模式", "切换模式");
            add("BtnSave", "Save", "儲存", "保存");
            add("BtnUninstall", "Uninstall", "解除安裝", "卸载");
            add("BtnCancel", "Cancel", "取消", "取消");
            add("BtnClose", "Close", "關閉", "关闭");
            add("BtnRetry", "Try again", "重試", "重试");
            add("BtnLater", "Pair later", "稍後再配對", "稍后再配对");
            add("BtnCopied", "Copied", "已複製", "已复制");
            add("BtnCopyFailed", "Not copied, try again", "沒複製到，請再按一次", "没复制到，请再按一次");
            add("BtnBrowse", "Browse...", "瀏覽…", "浏览…");

            // Steps at the top
            add("StepWelcome", "Welcome", "歡迎", "欢迎");
            add("StepChoose", "Choose", "選擇動作", "选择操作");
            add("StepMode", "Access mode", "存取模式", "访问模式");
            add("StepGoogle", "Add-ons", "選配工具", "可选工具");
            add("StepUninstall", "Options", "移除項目", "移除项目");
            add("StepConnect", "Connect Muse", "連接 Muse", "连接 Muse");
            add("StepFinish", "Done", "完成", "完成");
            add("StepRun_FreshInstall", "Install", "安裝", "安装");
            add("StepRun_FreshOverwrite", "Install", "安裝", "安装");
            add("StepRun_Update", "Update", "更新", "更新");
            add("StepRun_Repair", "Repair", "修復", "修复");
            add("StepRun_SwitchMode", "Switch", "切換", "切换");
            add("StepRun_RotatePassword", "Reset", "重設", "重置");
            add("StepRun_ManageGooglePack", "Save", "儲存", "保存");
            add("StepRun_Uninstall", "Remove", "移除", "移除");

            add("ModeFull", "Full Mode", "完整模式", "完整模式");
            add("ModeStandard", "Standard Mode", "安全模式", "安全模式");

            // Welcome
            add("WelcomeTitle", "Welcome", "歡迎使用", "欢迎使用");
            add("WelcomeLead", "Lets Muse work on this PC in the background, over your own private Tailscale network.", "讓 Muse 透過你自己的 Tailscale 私人網路，在背景使用這台電腦。", "让 Muse 通过你自己的 Tailscale 私人网络，在后台使用这台电脑。");
            add("WelcomeWhat", "What Setup does", "安裝時會做這些事", "安装时会做这些事");
            add("Feat1Title", "Uses one folder", "只用一個資料夾", "只用一个文件夹");
            add("Feat1Body", "About 900 MB, all in one place.", "大約 900 MB，全部放在同一個地方。", "大约 900 MB，全部放在同一个地方。");
            add("Feat2Title", "Checks what it downloads", "下載的檔案會先驗證", "下载的文件会先验证");
            add("Feat2Body", "Gets Python and Tailscale only if they are missing, and checks the publisher's signature first.", "缺少 Python 或 Tailscale 時才下載，並先確認官方簽章。", "缺少 Python 或 Tailscale 时才下载，并先确认官方签名。");
            add("Feat3Title", "Keeps others out", "外人連不進來", "外人连不进来");
            add("Feat3Body", "Creates a strong random password and firewall rules, so only your Tailscale network can connect.", "產生高強度密碼和防火牆規則，只允許你的 Tailscale 網路。", "生成高强度密码和防火墙规则，只允许你的 Tailscale 网络。");
            add("Feat4Title", "Sends no usage data", "不回傳使用資料", "不回传使用数据");
            add("Feat4Body", "Run Setup again any time to update, repair, or remove it.", "隨時可以重新執行安裝精靈來更新、修復或移除。", "随时可以重新运行安装向导来更新、修复或移除。");
            add("CheckTitle", "This PC", "這台電腦", "这台电脑");
            add("CheckOs", "64-bit Windows", "64 位元 Windows", "64 位 Windows");
            add("CheckAdmin", "Administrator rights", "系統管理員權限", "管理员权限");
            add("CheckDisk", "{0:0} GB free", "可用空間 {0:0} GB", "可用空间 {0:0} GB");
            add("CheckMuseYes", "Official Muse app found; both work side by side", "已安裝官方 Muse App，可以同時使用", "已安装官方 Muse App，可以同时使用");
            add("CheckMuseNo", "Official Muse app not found (not required)", "沒有官方 Muse App（不一定要裝）", "没有官方 Muse App（不一定要装）");
            add("CheckExisting", "Installed at {0}", "已安裝在 {0}", "已安装在 {0}");
            add("CheckLegacy", "Older MuseForWindows found at {0}. It can be upgraded in the same folder.", "找到舊版 MuseForWindows：{0}，可以在原資料夾升級。", "找到旧版 MuseForWindows：{0}，可以在原文件夹升级。");
            add("WarnAccount", "Setup is running under a different administrator account. It installs for {0}.", "安裝精靈正以另一個系統管理員帳號執行，會安裝給 {0} 使用。", "安装向导正以另一个管理员账号运行，会安装给 {0} 使用。");
            add("WarnPolicy", "Group Policy restricts PowerShell scripts on this PC, so some steps may fail. Setup never changes company policies.", "這台電腦的群組原則限制了 PowerShell 指令碼，部分步驟可能失敗。安裝精靈不會更動公司原則。", "这台电脑的组策略限制了 PowerShell 脚本，部分步骤可能失败。安装向导不会更改公司策略。");
            add("WarnSettings", "The existing settings file is damaged. Update or Repair rebuilds it.", "現有的設定檔損壞，「更新或修復」會重建。", "现有的设置文件损坏，「更新或修复」会重建。");
            add("WarnSeed", "An older helper is still active ({0}). Stop it first, or choose another port.", "舊版的背景工具還在執行（{0}）。請先停止它，或改用其他連接埠。", "旧版的后台工具还在运行（{0}）。请先停止它，或改用其他端口。");
            add("WarnPort", "Port 8888 is used by {0}. Close it, or choose another port.", "連接埠 8888 正被 {0} 使用。請先關閉它，或改用其他連接埠。", "端口 8888 正被 {0} 使用。请先关闭它，或改用其他端口。");
            add("BlockedTitle", "Setup cannot continue yet", "目前還不能安裝", "目前还不能安装");
            add("BlockArch", "This PC uses {0}. MuseUnleashed needs a 64-bit Intel or AMD processor.", "這台電腦是 {0} 架構，MuseUnleashed 需要 64 位元的 Intel 或 AMD 處理器。", "这台电脑是 {0} 架构，MuseUnleashed 需要 64 位的 Intel 或 AMD 处理器。");
            add("BlockAdmin", "Administrator rights are needed. Right-click the Setup file and choose Run as administrator.", "需要系統管理員權限。請在安裝檔上按右鍵，選「以系統管理員身分執行」。", "需要管理员权限。请在安装文件上点击右键，选「以管理员身份运行」。");
            add("BlockDisk", "Only {0} MB is free. At least {1} MB is needed.", "只剩 {0} MB 可用空間，至少需要 {1} MB。", "只剩 {0} MB 可用空间，至少需要 {1} MB。");
            add("InterruptedTitle", "The last setup did not finish", "上次的設定還沒完成", "上次的设置还没完成");
            add("InterruptedBody", "Choose Continue to pick up where it stopped, or to start over.", "按「繼續」可以接著完成，或重新開始。", "点「继续」可以接着完成，或重新开始。");
            add("LinkTitle", "Give this link to Muse first", "先把這個連結貼給 Muse", "先把这个链接贴给 Muse");
            add("LinkBody", "Muse can read about the project while Setup runs, so pairing goes faster.", "安裝的時候 Muse 就能先讀專案說明，之後配對比較快。", "安装的时候 Muse 就能先读项目说明，之后配对比较快。");
            add("BtnCopyUrl", "Copy link", "複製連結", "复制链接");
            add("Unofficial",
                "Unofficial community project. Not affiliated with, endorsed by, or sponsored by Meta Platforms, Inc. It works next to the official Muse app and does not change Muse's own safety checks.",
                "非官方社群專案，與 Meta Platforms, Inc. 沒有隸屬、背書或贊助關係。可以和官方 Muse App 一起使用，不會更動 Muse 本身的安全檢查。",
                "非官方社区项目，与 Meta Platforms, Inc. 没有隶属、背书或赞助关系。可以和官方 Muse App 一起使用，不会更改 Muse 本身的安全检查。");

            // Choose an action
            add("ChooseTitle", "What would you like to do?", "你想做什麼？", "你想做什么？");
            add("HealthChecking", "Checking this installation...", "正在檢查目前的安裝…", "正在检查目前的安装…");
            add("HealthCurrent", "Everything works and matches this Setup version", "一切正常，版本也和這個安裝檔相同", "一切正常，版本也和这个安装程序相同");
            add("HealthUpdate", "Everything works. This Setup file has a different version you can install.", "一切正常。這個安裝檔是不同的版本，可以更新。", "一切正常。这个安装程序是不同的版本，可以更新。");
            add("HealthLegacy", "This is the older MuseForWindows. Update or Repair upgrades it in the same folder.", "這是舊版 MuseForWindows，選「更新或修復」會在原資料夾升級。", "这是旧版 MuseForWindows，选「更新或修复」会在原文件夹升级。");
            add("HealthStopped", "You stopped MuseUnleashed earlier, so it was not checked. Open Start MuseUnleashed from the Start Menu to resume.", "你先前停止了 MuseUnleashed，所以沒有檢查。要恢復，請從開始功能表執行「Start MuseUnleashed」。", "你先前停止了 MuseUnleashed，所以没有检查。要恢复，请从开始菜单运行「Start MuseUnleashed」。");
            add("HealthIssues", "Needs attention: {0}. Update or Repair fixes this and keeps your password.", "需要處理：{0}。「更新或修復」會修好，不會更動密碼。", "需要处理：{0}。「更新或修复」会修好，不会更改密码。");
            add("HealthFailed", "The check could not finish; some files may be missing. Update or Repair rebuilds them.", "無法完成檢查，可能缺少檔案。「更新或修復」會重建。", "无法完成检查，可能缺少文件。「更新或修复」会重建。");
            add("HealthSeg_Tailscale", "Tailscale", "Tailscale", "Tailscale");
            add("HealthSeg_Jupyter", "Jupyter", "Jupyter", "Jupyter");
            add("HealthSeg_Tray", "background helper", "背景小幫手", "后台小助手");
            add("HealthSeg_Kernels", "working sessions", "工作階段", "会话");
            add("HealthSeg_agy", "command-line tool", "指令列工具", "命令行工具");
            add("HealthSeg_HiddenWindow", "pop-up windows", "跳出視窗", "弹出窗口");
            add("ListSeparator", ", ", "、", "、");
            add("BtnRecheck", "Check again", "重新檢查", "重新检查");
            add("BadgeRecommended", "Recommended", "建議", "建议");
            add("ActUpdateTitle", "Update or Repair", "更新或修復", "更新或修复");
            add("ActUpdateBody", "Installs this version and fixes problems. Keeps your mode, folder, files, and password.", "裝上這個版本並修好問題，保留模式、資料夾、檔案和密碼。", "装上这个版本并修好问题，保留模式、文件夹、文件和密码。");
            add("ActConnectTitle", "Connect / Re-pair with Muse", "連接或重新配對 Muse", "连接或重新配对 Muse");
            add("ActConnectBody", "Uses your current password. Nothing is reinstalled.", "沿用目前的密碼，不會重新安裝。", "沿用目前的密码，不会重新安装。");
            add("ActSwitchTitle", "Switch Mode", "切換模式", "切换模式");
            add("ActSwitchBody", "Change between Full Mode and Standard Mode, or change the port. Keeps your files and password.", "在完整模式和安全模式之間切換，也能改連接埠。保留檔案和密碼。", "在完整模式和安全模式之间切换，也能改端口。保留文件和密码。");
            add("ActUninstallTitle", "Uninstall", "解除安裝", "卸载");
            add("ActUninstallBody", "Removes automatic startup and firewall rules. You choose which files to delete.", "移除開機啟動和防火牆規則，並由你決定要刪除哪些檔案。", "移除开机启动和防火墙规则，并由你决定要删除哪些文件。");
            add("ActRotateTitle", "Reset Connection Password", "重設連線密碼", "重置连接密码");
            add("ActRotateBody", "Creates a new password and disconnects every chat. You pair again afterwards.", "產生新密碼，已連上的聊天室都會斷線，之後要重新配對。", "生成新密码，已连上的聊天室都会断线，之后要重新配对。");
            add("ActOverwriteTitle", "Reinstall from scratch", "從頭重新安裝", "从头重新安装");
            add("ActOverwriteBody", "Choose mode, folder, and port again. Creates a new password and keeps your workspace files.", "重新選擇模式、資料夾和連接埠。會產生新密碼，保留工作資料夾裡的檔案。", "重新选择模式、文件夹和端口。会生成新密码，保留工作文件夹里的文件。");
            add("ActGoogleTitle", "Optional Google add-ons", "選配的 Google 工具", "可选的 Google 工具");
            add("ActGoogleBody", "Turn them on or off. The PC connection does not need them.", "開啟或關閉。電腦連線不需要這些工具。", "开启或关闭。电脑连接不需要这些工具。");
            add("BtnMore", "Advanced options", "進階選項", "高级选项");
            add("BtnLess", "Back to main options", "回到主要選項", "回到主要选项");

            // Continue an unfinished setup
            add("RecoveryHandoff", "This PC is ready. Only pairing with Muse is left.", "電腦已經裝好，只差和 Muse 配對。", "电脑已经装好，只差和 Muse 配对。");
            add("RecoveryInstalling", "It stopped before finishing. The finished steps were saved.", "上次在完成前停止了，已完成的步驟都有保留。", "上次在完成前停止了，已完成的步骤都有保留。");
            add("RecoveryFailed", "It stopped because of a problem. The finished steps were saved.", "上次遇到問題而停止，已完成的步驟都有保留。", "上次遇到问题而停止，已完成的步骤都有保留。");
            add("RecoveryUninstalling", "Uninstalling did not finish.", "上次解除安裝沒有做完。", "上次卸载没有做完。");
            add("ActResumeTitle", "Continue where it stopped", "接著完成", "接着完成");
            add("ResumeHandoff", "Goes straight to pairing and uses the existing password.", "直接進入配對，沿用已建立的密碼。", "直接进入配对，沿用已建立的密码。");
            add("ResumeInstalling", "Keeps the finished steps and uses the same folder, mode, and port.", "保留已完成的步驟，沿用原本的資料夾、模式和連接埠。", "保留已完成的步骤，沿用原本的文件夹、模式和端口。");
            add("ResumeUninstalling", "Removes the remaining items.", "移除剩下的項目。", "移除剩下的项目。");
            add("ActAbortTitle", "Remove it instead", "不裝了，直接移除", "不装了，直接移除");
            add("ActAbortBody", "Removes startup tasks, firewall rules, and program files.", "移除開機啟動、防火牆規則和程式檔案。", "移除开机启动、防火墙规则和程序文件。");
            add("BtnAllActions", "Show all options", "顯示所有選項", "显示所有选项");
            add("BtnBackToRecovery", "Back to the unfinished setup", "回到未完成的設定", "回到未完成的设置");

            // Access mode and folders
            add("ModeTitle", "Choose the access mode", "選擇存取模式", "选择访问模式");
            add("ModePrompt", "How much may Muse do on this PC?", "你要讓 Muse 在這台電腦做到什麼程度？", "你要让 Muse 在这台电脑做到什么程度？");
            add("ModeFullBody", "Muse works with administrator rights. It can change system settings and install software anywhere on this PC.", "Muse 以系統管理員權限工作，可以更動系統設定，並在整台電腦安裝軟體。", "Muse 以管理员权限工作，可以更改系统设置，并在整台电脑安装软件。");
            add("ModeFullCaution", "Choose this only on your own personal PC.", "只建議用在你自己的個人電腦。", "只建议用在你自己的个人电脑。");
            add("ModeStandardBody", "Muse works with your normal Windows rights and browses files only in the workspace folder. This is not full isolation: programs it runs can still reach whatever your Windows account can.", "Muse 以你平常的 Windows 權限工作，瀏覽檔案時只看得到工作資料夾。這不是完全隔離：它執行的程式仍有你這個帳號的權限。", "Muse 以你平常的 Windows 权限工作，浏览文件时只看得到工作文件夹。这不是完全隔离：它运行的程序仍有你这个账号的权限。");
            add("ModeStandardBadge", "For everyday use", "日常建議", "日常建议");
            add("ModeSettings", "Folder and connection", "資料夾與連線", "文件夹与连接");
            add("LabelInstallPath", "Install folder", "安裝資料夾", "安装文件夹");
            add("LabelWorkspace", "Workspace folder", "工作資料夾", "工作文件夹");
            add("LabelPort", "Port", "連接埠", "端口");
            add("PortNote", "Keep 8888 unless another program uses it.", "維持 8888 即可，除非已被其他程式使用。", "保持 8888 即可，除非已被其他程序使用。");
            add("LabelSkipBoot", "Start only after I sign in to Windows", "登入 Windows 後才啟動", "登录 Windows 后才启动");
            add("SkipBootNote", "If this is off, Muse can connect as soon as the PC is on, even before you sign in.", "不勾選的話，開機後還沒登入，Muse 就能連線。", "不勾选的话，开机后还没登录，Muse 就能连接。");
            add("InvalidPort", "Enter a port between 1024 and 65535.", "請輸入 1024 到 65535 之間的連接埠。", "请输入 1024 到 65535 之间的端口。");
            add("Path_InstallEmpty", "Choose an install folder.", "請選擇安裝資料夾。", "请选择安装文件夹。");
            add("Path_InstallInvalid", "The install folder is not a valid path: {0}", "安裝資料夾的路徑無效：{0}", "安装文件夹的路径无效：{0}");
            add("Path_InstallDriveRoot", "Choose a folder for the installation, not a whole drive. For example C:\\MuseUnleashed.", "請選擇資料夾來安裝，不要選整個磁碟，例如 C:\\MuseUnleashed。", "请选择文件夹来安装，不要选整个磁盘，例如 C:\\MuseUnleashed。");
            add("Path_InstallSystem", "Do not install inside {0}. Choose another folder.", "請不要安裝在 {0} 裡面，換一個資料夾。", "请不要安装在 {0} 里面，换一个文件夹。");
            add("Path_InstallProfile", "Choose a folder inside your user folder, for example {0}.", "請選擇使用者資料夾裡的子資料夾，例如 {0}。", "请选择用户文件夹里的子文件夹，例如 {0}。");
            add("Path_WorkspaceEmpty", "Choose a workspace folder.", "請選擇工作資料夾。", "请选择工作文件夹。");
            add("Path_WorkspaceInvalid", "The workspace folder is not a valid path: {0}", "工作資料夾的路徑無效：{0}", "工作文件夹的路径无效：{0}");
            add("Path_WorkspaceDriveRoot", "The workspace cannot be a whole drive.", "工作資料夾不能是整個磁碟。", "工作文件夹不能是整个磁盘。");
            add("Path_WorkspaceUnsafe", "This workspace would contain the password file. Choose another folder.", "這個工作資料夾會包含密碼檔，請換一個資料夾。", "这个工作文件夹会包含密码文件，请换一个文件夹。");

            // Questions before something happens
            add("ConfirmRotate", "Resetting the password disconnects every chat that is connected now. You pair Muse again on the next screen.\n\nContinue?", "重設密碼會讓目前連上的聊天室全部斷線，下一個畫面會重新配對 Muse。\n\n要繼續嗎？", "重置密码会让目前连上的聊天室全部断线，下一个画面会重新配对 Muse。\n\n要继续吗？");
            add("ConfirmOverwrite", "Reinstalling replaces the current settings and creates a new password, so you pair Muse again afterwards. Files in the workspace folder are kept.\n\nContinue?", "重新安裝會取代目前的設定並產生新密碼，之後要重新配對 Muse。工作資料夾裡的檔案會保留。\n\n要繼續嗎？", "重新安装会取代目前的设置并生成新密码，之后要重新配对 Muse。工作文件夹里的文件会保留。\n\n要继续吗？");
            add("ConfirmSkipPairing", "Muse is not connected yet. You can pair later from MuseUnleashed on the taskbar, without reinstalling.\n\nFinish without pairing?", "Muse 還沒連上。之後可以從工作列的 MuseUnleashed 配對，不必重新安裝。\n\n先不配對，直接完成嗎？", "Muse 还没连上。之后可以从任务栏的 MuseUnleashed 配对，不必重新安装。\n\n先不配对，直接完成吗？");
            add("ConfirmUninstall", "Remove MuseUnleashed and delete the files you selected?\n\nDeleted files cannot be restored.", "要移除 MuseUnleashed，並刪除勾選的檔案嗎？\n\n刪除的檔案無法復原。", "要移除 MuseUnleashed，并删除勾选的文件吗？\n\n删除的文件无法恢复。");
            add("ConfirmBusy", "{0} session(s) are working right now. Continuing interrupts them.\n\nContinue anyway?", "目前有 {0} 個工作階段正在工作，繼續會中斷它們。\n\n仍要繼續嗎？", "目前有 {0} 个会话正在工作，继续会中断它们。\n\n仍要继续吗？");
            add("ConfirmSeed", "An older helper is still active ({0}). Setup does not close it, and it may already use port 8888.\n\nContinue anyway?", "舊版的背景工具還在執行（{0}）。安裝精靈不會關閉它，它可能已占用連接埠 8888。\n\n仍要繼續嗎？", "旧版的后台工具还在运行（{0}）。安装向导不会关闭它，它可能已占用端口 8888。\n\n仍要继续吗？");
            add("ConfirmClose", "Setup is still working. If you close it now, you can continue next time.\n\nClose anyway?", "安裝精靈還在工作。現在關閉的話，下次可以接著完成。\n\n仍要關閉嗎？", "安装向导还在工作。现在关闭的话，下次可以接着完成。\n\n仍要关闭吗？");

            // Optional Google add-ons
            add("GoogleTitle", "Optional Google add-ons", "選配的 Google 工具", "可选的 Google 工具");
            add("GoogleIntro", "Choose what Muse may use. Leave all of them off if you do not need them. After saving, ask Muse in chat to sync the change.", "勾選 Muse 可以使用的工具，不需要就都不要勾。儲存後，請在聊天室請 Muse 同步設定。", "勾选 Muse 可以使用的工具，不需要就都不要勾。保存后，请在聊天室请 Muse 同步设置。");
            add("GpAgyTitle", "agy (Antigravity CLI)", "agy（Antigravity CLI）", "agy（Antigravity CLI）");
            add("GpAgyBody", "Coding tasks on this PC", "在這台電腦處理程式開發任務", "在这台电脑处理程序开发任务");
            add("GpGeminiTitle", "Web Gemini", "Web Gemini", "Web Gemini");
            add("GpGeminiBody", "Questions and images, in the cloud browser", "在雲端瀏覽器問答和處理圖片", "在云端浏览器问答和处理图片");
            add("GpStudioTitle", "AI Studio Playground", "AI Studio Playground", "AI Studio Playground");
            add("GpStudioBody", "Text chats, in the cloud browser", "在雲端瀏覽器進行文字對話", "在云端浏览器进行文字对话");

            // Uninstall
            add("UninstallTitle", "Uninstall MuseUnleashed", "解除安裝 MuseUnleashed", "卸载 MuseUnleashed");
            add("UninstallAlwaysTitle", "Always removed", "一定會移除", "一定会移除");
            add("UninstallAlways", "Automatic startup, the background helper, firewall rules, and the Start Menu shortcut", "開機啟動、背景小幫手、防火牆規則和開始功能表捷徑", "开机启动、后台小助手、防火墙规则和开始菜单快捷方式");
            add("UninstallChoose", "Files to delete", "要刪除的檔案", "要删除的文件");
            add("UninstallRuntime", "Program files and settings", "程式檔案與設定", "程序文件与设置");
            add("UninstallRuntimeBody", "Includes the connection password, command history, logs, and the private Python environment. The project's documents and source code stay in the install folder.", "包含連線密碼、執行紀錄、紀錄檔和專屬的 Python 環境。專案的說明文件和原始碼會留在安裝資料夾。", "包含连接密码、执行记录、日志和专属的 Python 环境。项目的说明文件和源代码会留在安装文件夹。");
            add("UninstallWorkspace", "Everything in the workspace folder", "工作資料夾裡的所有檔案", "工作文件夹里的所有文件");
            add("UninstallBackups", "Backup folders", "備份資料夾", "备份文件夹");
            add("UninstallBackupsBody", "Made by earlier updates. They contain old settings and passwords.", "先前更新時建立的，裡面有舊的設定和密碼。", "先前更新时建立的，里面有旧的设置和密码。");
            add("UninstallKeptTitle", "Not touched", "不會更動", "不会更改");
            add("UninstallKept", "Your Muse workspace in the cloud, this PC's entry in your Tailscale account, Python, Tailscale, and the official Muse app", "Muse 的雲端工作區、Tailscale 帳號裡這台電腦的紀錄、Python、Tailscale 和官方 Muse App", "Muse 的云端工作区、Tailscale 账号里这台电脑的记录、Python、Tailscale 和官方 Muse App");

            // Progress
            add("Run_FreshInstall", "Installing", "正在安裝", "正在安装");
            add("Run_FreshOverwrite", "Reinstalling", "正在重新安裝", "正在重新安装");
            add("Run_Update", "Updating", "正在更新", "正在更新");
            add("Run_Repair", "Repairing", "正在修復", "正在修复");
            add("Run_SwitchMode", "Switching mode", "正在切換模式", "正在切换模式");
            add("Run_RotatePassword", "Resetting the password", "正在重設密碼", "正在重置密码");
            add("Run_ManageGooglePack", "Saving", "正在儲存", "正在保存");
            add("Run_Uninstall", "Removing MuseUnleashed", "正在移除 MuseUnleashed", "正在移除 MuseUnleashed");
            add("ProgressStep", "Step {0} of {1}. You can keep using your PC.", "第 {0} 步，共 {1} 步。你可以繼續使用電腦。", "第 {0} 步，共 {1} 步。你可以继续使用电脑。");
            add("ProgressReadyTitle", "This PC is ready", "電腦端已經完成", "电脑端已经完成");
            add("ProgressReadyBody", "Next, connect Muse.", "接著連接 Muse。", "接着连接 Muse。");
            add("ProgressDoneTitle", "All steps are finished", "所有步驟都完成了", "所有步骤都完成了");
            add("ProgressDoneBody", "Choose Continue to see the summary.", "按「繼續」查看結果。", "点「继续」查看结果。");
            add("ProgressFailTitle", "Stopped at \"{0}\"", "停在「{0}」", "停在「{0}」");
            add("ProgressFailCount", "{0} of {1} steps are finished.", "已完成 {0} / {1} 步。", "已完成 {0} / {1} 步。");
            add("RollbackDone", "Your previous installation was restored.", "已還原成原本的安裝。", "已还原成原本的安装。");
            add("RollbackPartial", "Your previous installation could only be restored in part. Try again, or run Update or Repair.", "原本的安裝只還原了一部分。請重試，或執行「更新或修復」。", "原本的安装只还原了一部分。请重试，或运行「更新或修复」。");
            add("TechnicalMessage", "Technical message: {0}", "技術訊息：{0}", "技术信息：{0}");
            add("BtnCopyError", "Copy error details", "複製錯誤資訊", "复制错误信息");
            add("BtnShowLog", "Show technical log", "顯示技術紀錄", "显示技术日志");
            add("BtnHideLog", "Hide technical log", "收起技術紀錄", "收起技术日志");

            add("StepRun", "In progress...", "進行中…", "进行中…");
            add("StepDone", "Done", "完成", "完成");
            add("StepSkipped", "Skipped", "略過", "跳过");
            add("StepFailed", "Not finished", "沒有完成", "没有完成");
            add("StepLabel_preflight", "Check the folders", "檢查資料夾", "检查文件夹");
            add("StepLabel_payload", "Program files", "程式檔案", "程序文件");
            add("StepRun_payload", "Checking and copying...", "核對並複製中…", "核对并复制中…");
            add("StepDone_payload", "Checked and copied", "已核對並複製", "已核对并复制");
            add("StepLabel_python", "Python", "Python", "Python");
            add("StepRun_python", "Looking for version 3.11 or newer...", "尋找 3.11 以上的版本…", "寻找 3.11 以上的版本…");
            add("StepDone_python", "Ready", "已就緒", "已就绪");
            add("StepLabel_tailscale", "Tailscale connection", "Tailscale 連線", "Tailscale 连接");
            add("StepRun_tailscale", "If a browser page opens, sign in to Tailscale there.", "如果瀏覽器打開登入頁，請在那裡登入 Tailscale。", "如果浏览器打开登录页，请在那里登录 Tailscale。");
            add("StepDone_tailscale", "Connected", "已連線", "已连接");
            add("StepLabel_venv_jupyter", "Private work environment", "專屬執行環境", "专属运行环境");
            add("StepRun_venv_jupyter", "Downloading JupyterLab. This step takes the longest.", "正在下載 JupyterLab，這一步最久。", "正在下载 JupyterLab，这一步最久。");
            add("StepDone_venv_jupyter", "Ready", "已就緒", "已就绪");
            add("StepLabel_password", "Connection password", "連線密碼", "连接密码");
            add("StepDone_password", "Set", "已設定", "已设置");
            add("StepLabel_tray_and_acl", "Background helper", "背景小幫手", "后台小助手");
            add("StepDone_tray_and_acl", "Installed, and its folders are protected", "已安裝，資料夾也已加上保護", "已安装，文件夹也已加上保护");
            add("StepLabel_firewall", "Firewall", "防火牆", "防火墙");
            add("StepDone_firewall", "Only your Tailscale network can connect", "只有你的 Tailscale 網路能連線", "只有你的 Tailscale 网络能连接");
            add("StepLabel_scheduled_tasks", "Automatic startup", "開機自動啟動", "开机自动启动");
            add("StepDone_scheduled_tasks", "Turned on", "已開啟", "已开启");
            add("StepLabel_verify_bridge", "Final check", "最後檢查", "最后检查");
            add("StepRun_verify_bridge", "Starting and testing the connection. Up to two minutes.", "正在啟動並測試連線，最多兩分鐘。", "正在启动并测试连接，最多两分钟。");
            add("StepDone_verify_bridge", "The connection works", "連線正常", "连接正常");
            add("StepSkip_verify_bridge", "Left stopped, as you had it", "維持原本的停止狀態", "保持原本的停止状态");
            add("StepLabel_cloud_handoff", "Connect Muse", "連接 Muse", "连接 Muse");
            add("StepLabel_uninst_tasks", "Automatic startup", "開機自動啟動", "开机自动启动");
            add("StepLabel_uninst_procs", "Background helper", "背景小幫手", "后台小助手");
            add("StepLabel_uninst_fw", "Firewall rules", "防火牆規則", "防火墙规则");
            add("StepLabel_uninst_data", "Shortcuts and selected files", "捷徑和勾選的檔案", "快捷方式和勾选的文件");
            add("StepLabel_uninstall", "Uninstall", "解除安裝", "卸载");
            add("StepDone_uninst_tasks", "Removed", "已移除", "已移除");
            add("StepDone_uninst_procs", "Stopped", "已停止", "已停止");
            add("StepDone_uninst_fw", "Removed", "已移除", "已移除");
            add("StepDone_uninst_data", "Removed", "已移除", "已移除");
            add("StepLabel_google_pack", "Preferences", "偏好設定", "偏好设置");
            add("StepDone_google_pack", "Saved", "已儲存", "已保存");

            // Why a step stopped, and what to do
            add("Fail_download", "The download did not work. Check your internet connection, then try again.", "下載失敗。請確認網路連線後重試。", "下载失败。请确认网络连接后重试。");
            add("Fail_signature", "The downloaded file did not pass the signature check, so it was not used. Try again on another network.", "下載的檔案沒有通過簽章驗證，所以沒有使用。請換一個網路再試。", "下载的文件没有通过签名验证，所以没有使用。请换一个网络再试。");
            add("Fail_foreign_files", "This folder already contains files from another Windows account, so nothing was installed. Go back and choose another folder, or delete this one first.", "這個資料夾裡已經有其他 Windows 帳號的檔案，所以沒有安裝。請回上一步換一個資料夾，或先把它刪除。", "这个文件夹里已经有其他 Windows 账号的文件，所以没有安装。请回上一步换一个文件夹，或先把它删除。");
            add("Fail_payload", "This Setup file may be damaged. Download MuseUnleashed-Setup.exe again.", "這個安裝檔可能損壞了，請重新下載 MuseUnleashed-Setup.exe。", "这个安装文件可能损坏了，请重新下载 MuseUnleashed-Setup.exe。");
            add("Fail_python", "Python could not be installed. Install Python 3.12 from python.org, then try again.", "無法安裝 Python。請先從 python.org 安裝 Python 3.12，再重試。", "无法安装 Python。请先从 python.org 安装 Python 3.12，再重试。");
            add("Fail_tailscale", "Tailscale is not connected. Open Tailscale, sign in, then try again.", "Tailscale 沒有連線。請打開 Tailscale 並登入，再重試。", "Tailscale 没有连接。请打开 Tailscale 并登录，再重试。");
            add("Fail_venv_jupyter", "JupyterLab could not be installed, usually because of the network. Check your connection, then try again.", "無法安裝 JupyterLab，通常是網路問題。請確認連線後重試。", "无法安装 JupyterLab，通常是网络问题。请确认连接后重试。");
            add("Fail_password", "The connection password could not be set up. Try again.", "無法設定連線密碼，請重試。", "无法设置连接密码，请重试。");
            add("Fail_password_missing", "The existing password was not found. Go back, open Advanced options, and choose Reset Connection Password.", "找不到原本的密碼。請回上一步，在「進階選項」選「重設連線密碼」。", "找不到原本的密码。请回上一步，在「高级选项」选「重置连接密码」。");
            add("Fail_tray_and_acl", "The background helper could not be installed. Close programs that use the install folder, then try again.", "無法安裝背景小幫手。請關閉正在使用安裝資料夾的程式，再重試。", "无法安装后台小助手。请关闭正在使用安装文件夹的程序，再重试。");
            add("Fail_firewall", "Windows did not accept the firewall rules. PCs managed by a company or school may not allow this.", "Windows 沒有接受防火牆規則。由公司或學校管理的電腦可能不允許更動。", "Windows 没有接受防火墙规则。由公司或学校管理的电脑可能不允许更改。");
            add("Fail_scheduled_tasks", "Windows did not accept the startup tasks. PCs managed by a company or school may not allow this.", "Windows 沒有接受開機工作。由公司或學校管理的電腦可能不允許更動。", "Windows 没有接受开机任务。由公司或学校管理的电脑可能不允许更改。");
            add("Fail_verify_bridge", "Everything is installed, but the connection test did not pass. Try again. If it still fails, copy the error details and ask Muse for help.", "已經安裝好了，但連線測試沒有通過。請重試；如果還是不行，請複製錯誤資訊請 Muse 協助。", "已经安装好了，但连接测试没有通过。请重试；如果还是不行，请复制错误信息请 Muse 协助。");
            add("Fail_other", "Something unexpected happened. Try again. If it still fails, copy the error details and ask Muse for help.", "發生沒有預期的問題。請重試；如果還是不行，請複製錯誤資訊請 Muse 協助。", "发生没有预期的问题。请重试；如果还是不行，请复制错误信息请 Muse 协助。");

            // Connect Muse
            add("PairPageTitle", "Connect Your Muse", "連接你的 Muse", "连接你的 Muse");
            add("PairStep1", "Copy a message from here and paste it into Muse. It contains no password.", "從這裡複製一段訊息，貼到 Muse 聊天室。訊息裡沒有密碼。", "从这里复制一段消息，粘贴到 Muse 聊天室。消息里没有密码。");
            add("PairStep2", "The same 6-character code appears here and in the chat.", "這裡和聊天室會出現同一組 6 碼。", "这里和聊天室会出现同一组 6 位代码。");
            add("PairStep3", "If both codes match, approve it here.", "兩邊一樣，就在這裡核准。", "两边一样，就在这里批准。");
            add("PairStartingTitle", "Preparing...", "準備中…", "准备中…");
            add("PairWaitingTitle", "Paste this message into Muse", "把這段訊息貼到 Muse", "把这段消息粘贴到 Muse");
            add("PairWaitingBody", "Waiting for Muse to connect. The message is valid until {0}.", "正在等待 Muse 連線。這段訊息有效到 {0}。", "正在等待 Muse 连接。这段消息有效到 {0}。");
            add("PairIncomingTitle", "Does Muse show the same code?", "Muse 顯示的是同一組代碼嗎？", "Muse 显示的是同一组代码吗？");
            add("PairIncomingMeta", "From {0}, for {1} ({2})", "來自 {0}，要連到 {1}（{2}）", "来自 {0}，要连到 {1}（{2}）");
            add("PairApprovedTitle", "Approved. Waiting for Muse to finish...", "已核准，等待 Muse 完成連線…", "已批准，等待 Muse 完成连接…");
            add("PairApprovedBody", "This usually takes a few seconds. If Muse has given up, choose Refresh Code to start again.", "通常幾秒就好。如果 Muse 那邊已經逾時，請按「重新產生」再來一次。", "通常几秒就好。如果 Muse 那边已经超时，请按「重新生成」再来一次。");
            add("PairDoneTitle", "Muse is connected", "Muse 已連上", "Muse 已连上");
            add("PairDoneBody", "The password was delivered once, and the temporary pairing connection is closed.", "密碼只傳送了一次，臨時的配對連線也已關閉。", "密码只传送了一次，临时的配对连接也已关闭。");
            add("PairRejectedTitle", "Pairing was declined", "已拒絕這次配對", "已拒绝这次配对");
            add("PairRejectedBody", "Nothing was sent to Muse. You can start again whenever you like.", "沒有傳送任何東西給 Muse，隨時可以重新開始。", "没有传送任何东西给 Muse，随时可以重新开始。");
            add("PairExpiredTitle", "The pairing message expired", "配對訊息已過期", "配对消息已过期");
            add("PairExpiredBody", "Start again to get a new one.", "請重新開始，產生新的訊息。", "请重新开始，生成新的消息。");
            add("PairErrorTitle", "Pairing could not start", "無法開始配對", "无法开始配对");
            add("PairNoPassword", "The password file is no longer on this PC, so the old password cannot be used. Go back, open Advanced options, and choose Reset Connection Password.", "這台電腦上已經沒有密碼檔，無法用舊密碼配對。請回上一步，在「進階選項」選「重設連線密碼」。", "这台电脑上已经没有密码文件，无法用旧密码配对。请回上一步，在「高级选项」选「重置连接密码」。");
            add("PairNoIp", "Tailscale is not connected. Connect it and try again, or use the password file below.", "Tailscale 沒有連線。請先連上再重試，或改用下方的密碼檔。", "Tailscale 没有连接。请先连上再重试，或改用下方的密码文件。");
            add("PairStartError", "{0}\nTry again, or use the password file below.", "{0}\n請重試，或改用下方的密碼檔。", "{0}\n请重试，或改用下方的密码文件。");
            add("PairBtnAgain", "Try again", "重新開始", "重新开始");
            add("PairBtnCopy", "Copy Pairing Message", "複製配對訊息", "复制配对消息");
            add("PairBtnRefresh", "Refresh Code", "重新產生", "重新生成");
            add("PairBtnApprove", "Approve & Connect Once", "一樣，核准連線", "一样，批准连接");
            add("PairBtnReject", "Decline", "不一樣，拒絕", "不一样，拒绝");
            add("PairFallbackTitle", "Cannot connect directly?", "無法直接連線？", "无法直接连接？");
            add("PairFallbackBody", "Open the folder and attach jupyter-password.txt to your Muse chat as a file. Never paste the password as text.", "打開資料夾，把 jupyter-password.txt 以附件傳給 Muse。請不要把密碼貼成文字。", "打开文件夹，把 jupyter-password.txt 以附件传给 Muse。请不要把密码粘贴成文字。");
            add("PairBtnFolder", "Open Password File Folder", "開啟密碼檔資料夾", "打开密码文件夹");

            // Finish
            add("FinishTitle", "Done", "完成", "完成");
            add("FinishReadyTitle", "This PC is ready for Muse", "電腦已經準備好了", "电脑已经准备好了");
            add("FinishConnectedBody", "Muse is connected. Go back to your chat to continue.", "Muse 已經連上，回到聊天室就能繼續。", "Muse 已经连上，回到聊天室就能继续。");
            add("FinishUnpairedBody", "Muse is not connected yet. Open MuseUnleashed from the taskbar and choose Connect Muse when you are ready.", "Muse 還沒連上。準備好之後，從工作列打開 MuseUnleashed，選「配對 Muse」。", "Muse 还没连上。准备好之后，从任务栏打开 MuseUnleashed，选「配对 Muse」。");
            add("FinishPairedTitle", "Muse is connected", "Muse 已連上", "Muse 已连上");
            add("FinishNotPairedTitle", "Muse is not connected yet", "Muse 還沒連上", "Muse 还没连上");
            add("FinishUpdatedTitle", "MuseUnleashed is updated", "更新完成", "更新完成");
            add("FinishRepairedTitle", "MuseUnleashed is repaired", "修復完成", "修复完成");
            add("FinishSwitchedTitle", "The access mode is now {0}", "已切換成{0}", "已切换成{0}");
            add("FinishKeptBody", "Your password and connected chats stay the same.", "密碼和已連上的聊天室都維持不變。", "密码和已连上的聊天室都保持不变。");
            add("FinishRemovedTitle", "MuseUnleashed is removed", "已移除 MuseUnleashed", "已移除 MuseUnleashed");
            add("FinishRemovedBody", "The official Muse app was not touched.", "官方 Muse App 沒有更動。", "官方 Muse App 没有更改。");
            add("FinishGoogleTitle", "Preferences saved", "設定已儲存", "设置已保存");
            add("FinishGoogleBody", "Ask Muse in chat to sync your add-on preferences.", "請在聊天室請 Muse 同步選配工具的設定。", "请在聊天室请 Muse 同步可选工具的设置。");
            add("LeftoverTitle", "Some files could not be deleted", "有些檔案沒有刪掉", "有些文件没有删掉");
            add("LeftoverBody", "Another program may still be using them. Restart Windows, then delete these folders yourself:", "可能還有程式正在使用。請重新開機後，自行刪除這些資料夾：", "可能还有程序正在使用。请重新开机后，自行删除这些文件夹：");
            add("NextTitle", "What comes next", "接下來", "接下来");
            add("NextExpiryTitle", "Keep the connection from ending", "讓連線不會中斷", "让连接不会中断");
            add("NextExpiryBody", "Muse helps you turn off Tailscale's key expiry. Otherwise the connection ends after 180 days.", "Muse 會協助你關閉 Tailscale 的金鑰過期，否則 180 天後會斷線。", "Muse 会协助你关闭 Tailscale 的密钥过期，否则 180 天后会断线。");
            add("NextAddonsTitle", "Optional add-ons", "選配工具", "可选工具");
            add("NextAddonsBody", "Muse asks once whether you want Google add-ons. You can say no.", "Muse 會問一次要不要 Google 工具，可以說不要。", "Muse 会问一次要不要 Google 工具，可以说不要。");
            add("NextHistoryTitle", "See what Muse runs", "查看 Muse 執行過什麼", "查看 Muse 执行过什么");
            add("NextHistoryBody", "Open MuseUnleashed from the taskbar and choose Command History.", "從工作列打開 MuseUnleashed，選「執行紀錄」。", "从任务栏打开 MuseUnleashed，选「执行记录」。");
            add("NextSyncTitle", "Let Muse know", "告訴 Muse", "告诉 Muse");
            add("NextUpdateBody", "Ask Muse in chat to update its own copy of the project.", "在聊天室請 Muse 更新它那邊的專案檔案。", "在聊天室请 Muse 更新它那边的项目文件。");
            add("NextLegacyBody", "Muse still works with the old project. Paste this link and ask Muse to switch to it: https://github.com/will095614/MuseUnleashed\nOld files that are no longer used were moved into the backup folder.", "Muse 那邊用的還是舊專案。請貼上這個連結，請 Muse 改用新的：https://github.com/will095614/MuseUnleashed\n用不到的舊檔案已移到備份資料夾。", "Muse 那边用的还是旧项目。请贴上这个链接，请 Muse 改用新的：https://github.com/will095614/MuseUnleashed\n用不到的旧文件已移到备份文件夹。");
            add("NextSwitchBody", "Ask Muse in chat to read the new access mode.", "在聊天室請 Muse 重新讀取存取模式。", "在聊天室请 Muse 重新读取访问模式。");
            add("BtnPairAgain", "Pair again with Muse", "重新配對 Muse", "重新配对 Muse");
            add("BtnOpenApp", "Open MuseUnleashed", "打開 MuseUnleashed", "打开 MuseUnleashed");
            add("PasswordShortTitle", "Your password is shorter than recommended", "目前的密碼比較短", "目前的密码比较短");
            add("PasswordShortBody", "It was kept so connected chats keep working. For a stronger one, run Setup again and choose Reset Connection Password.", "為了不中斷已連上的聊天室，先保留原密碼。想換成更強的，請重新執行安裝精靈，選「重設連線密碼」。", "为了不中断已连上的聊天室，先保留原密码。想换成更强的，请重新运行安装向导，选「重置连接密码」。");
            add("PasswordNoFileTitle", "The password file is not on this PC", "這台電腦上沒有密碼檔", "这台电脑上没有密码文件");
            add("PasswordNoFileBody", "Connected chats keep working. To pair a new one, run Setup again and choose Reset Connection Password.", "已連上的聊天室不受影響。要配對新的聊天室，請重新執行安裝精靈，選「重設連線密碼」。", "已连上的聊天室不受影响。要配对新的聊天室，请重新运行安装向导，选「重置连接密码」。");
            add("LogNote", "Setup log: {0}", "安裝紀錄：{0}", "安装日志：{0}");
            add("BtnOpenLogs", "Open log folder", "開啟紀錄資料夾", "打开日志文件夹");
            return t;
        }
    }
}
