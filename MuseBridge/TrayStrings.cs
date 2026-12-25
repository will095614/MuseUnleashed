// TrayStrings.cs - All user-facing text of MuseBridgeTray in English, Traditional Chinese, and
// Simplified Chinese. The three versions of a sentence sit together so none can be forgotten.
// Keep comments and identifiers in English; only the display values below carry translations.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace MuseBridgeTray
{
    static class TrayStrings
    {
        public static readonly string[] Languages = new string[] { "en", "zh-TW", "zh-CN" };
        static readonly string[] LanguageNames = new string[] { "English", "繁體中文", "简体中文" };

        public static string CurrentLang = "en";

        static TrayStrings()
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

            add("AppName", "MuseUnleashed", "MuseUnleashed", "MuseUnleashed");

            // Tray menu
            add("MenuStatusPrefix", "Status: ", "狀態：", "状态：");
            add("MenuOpenApp", "Open MuseUnleashed", "開啟 MuseUnleashed", "打开 MuseUnleashed");
            add("MenuCommands", "Command History", "執行紀錄", "执行记录");
            add("MenuCheck", "Check & Repair", "檢查與修復", "检查与修复");
            add("MenuConnect", "Connect / Pair with Muse", "配對 Muse", "配对 Muse");
            add("MenuLogs", "View Logs", "檢視紀錄檔", "查看日志");
            add("MenuRestartJupyter", "Restart Jupyter", "重新啟動 Jupyter", "重新启动 Jupyter");
            add("MenuRestartTailscale", "Restart Tailscale service", "重新啟動 Tailscale 服務", "重新启动 Tailscale 服务");
            add("MenuOpenAdmin", "Open Tailscale admin console", "開啟 Tailscale 管理主控台", "打开 Tailscale 管理控制台");
            add("MenuLanguage", "Language", "語言 (Language)", "语言 (Language)");
            add("MenuAbout", "About MuseUnleashed", "關於 MuseUnleashed", "关于 MuseUnleashed");
            add("MenuExit", "Exit (stop Jupyter & Tailscale)", "結束（停止 Jupyter 與 Tailscale）", "退出（停止 Jupyter 与 Tailscale）");

            add("TrayMinimizedTipTitle", "MuseUnleashed is still running", "MuseUnleashed 仍在背景執行", "MuseUnleashed 仍在后台运行");
            add("TrayMinimizedTipBody",
                "Closing the window only hides it here. Muse stays connected. Click this icon to open it again.",
                "關閉視窗只會縮到這裡，Muse 的連線不會中斷。點這個圖示就能再打開。",
                "关闭窗口只会缩到这里，Muse 的连接不会中断。点击此图标即可重新打开。");

            // Tabs
            add("TabOverview", "Overview", "總覽", "总览");
            add("TabCommands", "Command History", "執行紀錄", "执行记录");
            add("TabCheck", "Check & Repair", "檢查與修復", "检查与修复");
            add("TabConnect", "Connect Muse", "配對 Muse", "配对 Muse");
            add("TabLogs", "Logs", "紀錄檔", "日志");
            add("TabAbout", "Guide & About", "說明與關於", "说明与关于");

            // Header status
            add("PillConnected", "Connected", "已連線", "已连接");
            add("PillStarting", "Starting", "啟動中", "启动中");
            add("PillTsOffline", "Tailscale offline", "Tailscale 未連線", "Tailscale 未连接");
            add("PillAttention", "Needs attention", "需要處理", "需要处理");
            add("PillStopped", "Stopped", "已停止", "已停止");

            // One-line states for the tray tooltip and menu
            add("StateStarting", "Starting up...", "啟動中…", "启动中…");
            add("StateStartingTs", "Starting: checking Tailscale", "啟動中：正在檢查 Tailscale", "启动中：正在检查 Tailscale");
            add("StateRunning", "Connected and ready", "已連線，可以使用", "已连接，可以使用");
            add("StateTsDown", "Tailscale is disconnected", "Tailscale 沒有連線", "Tailscale 没有连接");
            add("StateStopped", "Stopped (resumes after a reboot)", "已停止（重新開機後恢復）", "已停止（重新开机后恢复）");
            add("StateBindFailed", "Waiting for a Tailscale address", "等待取得 Tailscale 位址", "等待取得 Tailscale 地址");
            add("StateAttention", "Repeated failures; automatic restart is paused", "多次失敗，已暫停自動重啟", "多次失败，已暂停自动重启");
            add("StateCrashed", "Jupyter stopped; trying again in 10 minutes", "Jupyter 停止了，10 分鐘後再試", "Jupyter 停止了，10 分钟后再试");
            add("StateConflict", "Port {0} is used by another program", "連接埠 {0} 被其他程式占用", "端口 {0} 被其他程序占用");
            add("StateSandboxElevated", "Blocked: Standard Mode was started as administrator", "已封鎖：安全模式不能用系統管理員身分執行", "已阻止：安全模式不能以管理员身份运行");
            add("StateSettingsError", "Blocked: settings file missing or invalid", "已封鎖：設定檔遺失或有錯", "已阻止：设置文件丢失或有错");
            add("StateRestartingTs", "Restarting Tailscale...", "正在重新啟動 Tailscale…", "正在重新启动 Tailscale…");
            add("StateUnresponsive", "Jupyter is not responding; restarting...", "Jupyter 沒有回應，正在重新啟動…", "Jupyter 没有响应，正在重新启动…");
            add("TsNotOnline", "Tailscale is not online yet. Check that you are signed in.", "Tailscale 還沒連上，請確認已經登入。", "Tailscale 还没连上，请确认已经登录。");

            // Overview
            add("OvRunningTitle", "Connected. Muse can use this PC.", "已連線，Muse 可以使用這台電腦", "已连接，Muse 可以使用这台电脑");
            add("OvRunningBody", "Work runs quietly in the background without opening windows.", "工作會在背景安靜執行，不會跳出視窗。", "工作会在后台安静运行，不会弹出窗口。");
            add("OvStartingTitle", "Starting...", "正在啟動…", "正在启动…");
            add("OvStartingBody", "Checking Tailscale and starting Jupyter. This usually takes less than a minute.", "正在檢查 Tailscale 並啟動 Jupyter，通常不到一分鐘。", "正在检查 Tailscale 并启动 Jupyter，通常不到一分钟。");
            add("OvTsDownTitle", "Tailscale is disconnected", "Tailscale 沒有連線", "Tailscale 没有连接");
            add("OvTsDownBody", "Muse reaches this PC through Tailscale. Check that you are signed in to Tailscale.", "Muse 透過 Tailscale 連到這台電腦。請先確認 Tailscale 已經登入。", "Muse 通过 Tailscale 连接这台电脑。请先确认 Tailscale 已经登录。");
            add("OvBindTitle", "Waiting for Tailscale", "等待 Tailscale 連線", "等待 Tailscale 连接");
            add("OvBindBody", "This PC has no Tailscale address yet, so Jupyter has not started. It continues by itself once Tailscale connects.", "還沒拿到 Tailscale 位址，所以 Jupyter 還沒啟動。連上後會自動繼續。", "还没拿到 Tailscale 地址，所以 Jupyter 还没启动。连上后会自动继续。");
            add("OvStoppedTitle", "Stopped", "已停止", "已停止");
            add("OvStoppedBody", "You chose Stop & Exit earlier. To resume, open Start MuseUnleashed from the Start Menu, or restart Windows.", "你先前選了「停止並結束」。要恢復，請從開始功能表執行「Start MuseUnleashed」，或重新開機。", "你先前选了「停止并退出」。要恢复，请从开始菜单运行「Start MuseUnleashed」，或重新开机。");
            add("OvConflictTitle", "Another program is using port {0}", "連接埠 {0} 被其他程式占用", "端口 {0} 被其他程序占用");
            add("OvConflictBody", "Close that program, or run MuseUnleashed-Setup.exe again to choose another port.", "請關閉占用的程式，或重新執行 MuseUnleashed-Setup.exe 改用其他連接埠。", "请关闭占用的程序，或重新运行 MuseUnleashed-Setup.exe 改用其他端口。");
            add("OvAttentionTitle", "Repeated failures, so automatic restart is paused", "多次啟動失敗，已暫停自動重試", "多次启动失败，已暂停自动重试");
            add("OvAttentionBody", "Run a check to find the cause.", "請執行檢查，找出原因。", "请运行检查，找出原因。");
            add("OvCrashedTitle", "Jupyter did not start properly", "Jupyter 沒有正常啟動", "Jupyter 没有正常启动");
            add("OvCrashedBody", "It tries again in 10 minutes. You can also run a check now.", "10 分鐘後會自動再試，也可以現在就檢查。", "10 分钟后会自动再试，也可以现在就检查。");
            add("OvSettingsTitle", "The settings file has a problem, so nothing was started", "設定檔有問題，為了安全沒有啟動", "设置文件有问题，为了安全没有启动");
            add("OvSettingsBody", "Run MuseUnleashed-Setup.exe again and choose Update or Repair.\n{0}", "請重新執行 MuseUnleashed-Setup.exe，選「更新或修復」。\n{0}", "请重新运行 MuseUnleashed-Setup.exe，选「更新或修复」。\n{0}");
            add("OvSandboxTitle", "Standard Mode cannot run as administrator", "安全模式不能用系統管理員身分執行", "安全模式不能以管理员身份运行");
            add("OvSandboxBody",
                "Jupyter was not started, to keep the limited permissions you chose. Run MuseUnleashed-Setup.exe and choose Update or Repair, or exit and open MuseUnleashed normally.",
                "為了維持你選的一般權限，沒有啟動 Jupyter。請重新執行 MuseUnleashed-Setup.exe 選「更新或修復」，或結束後用一般方式開啟。",
                "为了维持你选的普通权限，没有启动 Jupyter。请重新运行 MuseUnleashed-Setup.exe 选「更新或修复」，或退出后以普通方式打开。");

            add("RecentTitle", "Latest commands", "最近執行的指令", "最近执行的指令");
            add("RecentAll", "Show all", "全部顯示", "全部显示");
            add("RecentEmpty", "Muse has not run anything yet. What it does on this PC will show up here.", "Muse 還沒有執行過指令。它在這台電腦上做的事會顯示在這裡。", "Muse 还没有执行过指令。它在这台电脑上做的事会显示在这里。");
            add("RecentOff", "Commands are not being recorded right now.", "目前沒有在記錄指令。", "目前没有在记录指令。");

            add("FieldIp", "Tailscale address", "Tailscale 位址", "Tailscale 地址");
            add("FieldPort", "Port", "連接埠", "端口");
            add("FieldPc", "PC name", "電腦名稱", "电脑名称");
            add("FieldMode", "Access mode", "存取模式", "访问模式");
            add("FieldPrivilege", "Running as", "執行權限", "运行权限");
            add("FieldBoot", "Startup", "開機啟動", "开机启动");
            add("FieldFolder", "Install folder", "安裝資料夾", "安装文件夹");
            add("ValueNotConnected", "Not connected", "尚未連線", "尚未连接");
            add("PortUp", "{0} (in use by Jupyter)", "{0}（運作中）", "{0}（运行中）");
            add("PortDown", "{0} (not started)", "{0}（未啟動）", "{0}（未启动）");
            add("ModeFull", "Full Mode", "完整模式", "完整模式");
            add("ModeStandard", "Standard Mode", "安全模式", "安全模式");
            add("PrivAdmin", "Administrator", "系統管理員", "系统管理员");
            add("PrivLimited", "Standard user", "一般權限", "普通权限");
            add("BootEnabled", "Ready before you sign in", "登入 Windows 前就待命", "登录 Windows 前就待命");
            add("BootLoginOnly", "After you sign in", "登入 Windows 後啟動", "登录 Windows 后启动");

            add("BtnCopied", "Copied", "已複製", "已复制");
            add("BtnCopyFailed", "Not copied, try again", "沒複製到，請再按一次", "没复制到，请再按一次");
            add("BtnCopy", "Copy", "複製", "复制");
            add("BtnRestartJupyter", "Restart Jupyter", "重新啟動 Jupyter", "重新启动 Jupyter");
            add("BtnRestartTailscale", "Restart Tailscale", "重新啟動 Tailscale", "重新启动 Tailscale");
            add("BtnOpenAdmin", "Tailscale Admin Console", "Tailscale 管理主控台", "Tailscale 管理控制台");
            add("BtnOpenFolder", "Open folder", "開啟資料夾", "打开文件夹");
            add("BtnGoCheck", "Check & Repair", "檢查與修復", "检查与修复");
            add("BtnCopyRepoUrl", "Copy project link", "複製專案連結", "复制项目链接");

            // Command history
            add("CmdSearch", "Search commands", "搜尋指令內容", "搜索指令内容");
            add("CmdOnlyFailed", "Failed only", "只看失敗的", "只看失败的");
            add("CmdClear", "Clear history...", "清除紀錄…", "清除记录…");
            add("CmdClearTitle", "Clear command history", "清除執行紀錄", "清除执行记录");
            add("CmdClearBody", "Delete every recorded command on this PC?\n\nThis cannot be undone. Recording continues with an empty list.", "要刪除這台電腦上的所有指令紀錄嗎？\n\n刪除後無法復原。之後的指令仍會繼續記錄。", "要删除这台电脑上的所有指令记录吗？\n\n删除后无法恢复。之后的指令仍会继续记录。");
            add("CmdClearFailed", "Could not clear the history: {0}", "無法清除紀錄：{0}", "无法清除记录：{0}");
            add("CmdEmptyTitle", "No commands yet", "還沒有指令", "还没有指令");
            add("CmdEmptyBody", "When Muse runs something on this PC, the exact command appears here.", "Muse 在這台電腦執行的每一道指令，都會原樣顯示在這裡。", "Muse 在这台电脑执行的每一条指令，都会原样显示在这里。");
            add("CmdNoMatch", "No command matches your search.", "沒有符合搜尋條件的指令。", "没有符合搜索条件的指令。");
            add("CmdCount", "{0} commands", "{0} 筆指令", "{0} 条指令");
            add("CmdPrivacy", "Stored only on this PC. Recognizable passwords and keys are masked. Output is not recorded. Oldest entries are removed at about 30 MB.", "只存在這台電腦。認得出的密碼和金鑰會遮罩，不記錄輸出內容。超過約 30 MB 會刪掉最舊的。", "只存在这台电脑。认得出的密码和密钥会遮盖，不记录输出内容。超过约 30 MB 会删掉最旧的。");
            add("CmdTook", "Took {0}", "耗時 {0}", "耗时 {0}");
            add("CmdTookShort", "Took less than 1 second", "耗時不到 1 秒", "耗时不到 1 秒");
            add("CmdFrom", "Sent from", "來源位址", "来源地址");
            add("CmdTruncated", "This command is very long. Only the first {0:N0} of {1:N0} characters are kept.", "這筆指令很長，只保留前 {0:N0} 個字元（原本 {1:N0} 個）。", "这条指令很长，只保留前 {0:N0} 个字符（原本 {1:N0} 个）。");
            add("CmdStatus_running", "Running", "執行中", "执行中");
            add("CmdStatus_ok", "Finished", "完成", "完成");
            add("CmdStatus_error", "Failed", "失敗", "失败");
            add("CmdStatus_errorFmt", "Failed: {0}", "失敗：{0}", "失败：{0}");
            add("CmdStatus_aborted", "Canceled", "已取消", "已取消");
            add("CmdStatus_disconnected", "No result: the connection closed first", "沒有收到結果：連線先中斷了", "没有收到结果：连接先中断了");
            add("CmdStatus_kernel_closed", "Did not finish: the session was closed", "沒有做完：工作階段被關閉", "没有做完：会话被关闭");
            add("CmdStatus_kernel_restarted", "Did not finish: the session restarted", "沒有做完：工作階段重新啟動", "没有做完：会话重新启动");
            add("CmdStatus_unknown", "No result was recorded", "沒有記錄到結果", "没有记录到结果");
            add("DurationSeconds", "{0:0.0} seconds", "{0:0.0} 秒", "{0:0.0} 秒");
            add("DurationMinutes", "{0} min {1} s", "{0} 分 {1} 秒", "{0} 分 {1} 秒");
            add("DayToday", "Today {0}", "今天 {0}", "今天 {0}");

            add("CmdOffTitle", "Commands are not being recorded", "目前沒有在記錄指令", "目前没有在记录指令");
            add("CmdOff_FolderMissing", "The history folder is missing. Run MuseUnleashed-Setup.exe and choose Update or Repair. Muse keeps working meanwhile.", "紀錄資料夾不見了。請重新執行 MuseUnleashed-Setup.exe 選「更新或修復」。這段期間 Muse 仍可正常使用。", "记录文件夹不见了。请重新运行 MuseUnleashed-Setup.exe 选「更新或修复」。这段时间 Muse 仍可正常使用。");
            add("CmdOff_NotStarted", "Recording starts the next time Jupyter starts. Restart Jupyter to turn it on now.", "Jupyter 下次啟動時才會開始記錄。想馬上開始，請重新啟動 Jupyter。", "Jupyter 下次启动时才会开始记录。想马上开始，请重新启动 Jupyter。");
            add("CmdOff_Error", "Muse keeps working, but new commands may be missing here. Restart Jupyter; if that does not help, choose Update or Repair in Setup.\n{0}", "Muse 仍可正常使用，但新的指令可能沒有記到。請重新啟動 Jupyter；如果沒用，請在安裝精靈選「更新或修復」。\n{0}", "Muse 仍可正常使用，但新的指令可能没有记到。请重新启动 Jupyter；如果没用，请在安装向导选「更新或修复」。\n{0}");
            add("CmdOff_NoAccess", "Your Windows account may not read the history folder. Open MuseUnleashed from the Start Menu.", "你的 Windows 帳號無法讀取紀錄資料夾。請從開始功能表開啟 MuseUnleashed。", "你的 Windows 账号无法读取记录文件夹。请从开始菜单打开 MuseUnleashed。");

            // Check & Repair
            add("FixNotRunTitle", "Not checked yet", "還沒檢查", "还没检查");
            add("FixNotRunBody", "Looks at six things and changes nothing.", "會檢查 6 個項目，不會更動任何設定。", "会检查 6 个项目，不会更改任何设置。");
            add("FixRunningTitle", "Checking...", "檢查中…", "检查中…");
            add("FixRepairingTitle", "Repairing...", "修復中…", "修复中…");
            add("FixRunningBody", "This can take up to a minute.", "最多需要一分鐘。", "最多需要一分钟。");
            add("FixAllPassTitle", "Everything works", "全部正常", "全部正常");
            add("FixHasFailOne", "1 item needs attention", "有 1 個項目需要處理", "有 1 个项目需要处理");
            add("FixHasFailMany", "{0} items need attention", "有 {0} 個項目需要處理", "有 {0} 个项目需要处理");
            add("FixHasFailBody", "Repair reconnects Tailscale and restarts Jupyter. Your password and files stay the same.", "「修復」會重新連上 Tailscale 並重新啟動 Jupyter，不會更動密碼和檔案。", "「修复」会重新连上 Tailscale 并重新启动 Jupyter，不会更改密码和文件。");
            add("FixNeedsSetupBody", "This has to be fixed by Setup: run MuseUnleashed-Setup.exe and choose Update or Repair.", "這要由安裝精靈處理：請重新執行 MuseUnleashed-Setup.exe，選「更新或修復」。", "这要由安装向导处理：请重新运行 MuseUnleashed-Setup.exe，选「更新或修复」。");
            add("FixCheckedAt", "Last checked at {0}", "上次檢查：{0}", "上次检查：{0}");
            add("FixStoppedTitle", "Stopped by you", "你已手動停止", "你已手动停止");
            add("FixStoppedBody", "Checks still run, but nothing is repaired while stopped. Open Start MuseUnleashed from the Start Menu to resume.", "停止期間只能檢查，不會修復。要恢復，請從開始功能表執行「Start MuseUnleashed」。", "停止期间只能检查，不会修复。要恢复，请从开始菜单运行「Start MuseUnleashed」。");
            add("FixAlreadyRunning", "Another check, a repair, or Setup is already running.", "已經有另一個檢查、修復或安裝精靈在執行。", "已经有另一个检查、修复或安装向导在运行。");
            add("FixBtnRun", "Check now", "開始檢查", "开始检查");
            add("FixBtnRerun", "Check again", "重新檢查", "重新检查");
            add("FixBtnRepair", "Repair", "修復", "修复");
            add("FixBtnCleanKernels", "Clean Idle Kernels...", "清理閒置工作階段…", "清理闲置会话…");
            add("FixBtnCopyReport", "Copy report", "複製診斷報告", "复制诊断报告");
            add("FixBtnShowDetail", "Show details", "顯示詳細輸出", "显示详细输出");
            add("FixBtnHideDetail", "Hide details", "收起詳細輸出", "收起详细输出");

            add("SegTailscale", "Tailscale connection", "Tailscale 連線", "Tailscale 连接");
            add("SegJupyter", "Local bridge (Jupyter)", "本機橋接（Jupyter）", "本机桥接（Jupyter）");
            add("SegTray", "Helper, startup, and firewall", "小幫手、開機啟動與防火牆", "小助手、开机启动与防火墙");
            add("SegKernels", "Working sessions", "工作階段數量", "会话数量");
            add("SegAgy", "Optional command-line tool", "選配的指令列工具", "可选的命令行工具");
            add("SegHidden", "No pop-up windows", "沒有跳出視窗", "没有弹出窗口");
            add("SegPending", "Not checked yet", "還沒檢查", "还没检查");
            add("SegWait", "Checking...", "檢查中…", "检查中…");

            add("SegOk_Tailscale", "Connected", "已連線", "已连接");
            add("SegOk_Jupyter", "Muse can sign in, and only through Tailscale", "Muse 可以登入，而且只能透過 Tailscale", "Muse 可以登录，而且只能通过 Tailscale");
            add("SegOk_JupyterNoFile", "Running. You removed the password file from this PC, which is fine once Muse is paired.", "運作中。你已從這台電腦移除密碼檔，配對完成後這樣沒問題。", "运行中。你已从这台电脑移除密码文件，配对完成后这样没问题。");
            add("SegOk_Tray", "Running, starts with Windows, and is protected by the firewall", "運作中，會隨 Windows 啟動，也有防火牆保護", "运行中，会随 Windows 启动，也有防火墙保护");
            add("SegOk_Kernels", "{0} open, which is normal", "目前 {0} 個，數量正常", "目前 {0} 个，数量正常");
            add("SegOk_Agy", "Installed and working", "已安裝，可以使用", "已安装，可以使用");
            add("SegOk_Hidden", "Nothing popped up in the last 24 hours", "過去 24 小時沒有跳出視窗", "过去 24 小时没有弹出窗口");
            add("SegSkip_Agy", "Not selected, so not checked", "沒有啟用，不需要檢查", "没有启用，不需要检查");
            add("SegSkip_Other", "Skipped this time", "這次略過", "这次跳过");
            add("SegBad_Tailscale", "Not connected. Repair tries to reconnect. If you are signed out, sign in to Tailscale first.", "沒有連線。按「修復」會嘗試重新連線；如果已經登出，請先登入 Tailscale。", "没有连接。按「修复」会尝试重新连接；如果已经登出，请先登录 Tailscale。");
            add("SegBad_Jupyter", "Not answering. Repair restarts it.", "沒有回應。按「修復」會重新啟動。", "没有响应。按「修复」会重新启动。");
            add("SegBad_JupyterConfig", "Its settings are damaged or unsafe. Setup has to rebuild them.", "設定損壞或不安全，要由安裝精靈重建。", "设置损坏或不安全，要由安装向导重建。");
            add("SegBad_Tray_python", "The private Python environment is missing or broken.", "專屬的 Python 環境遺失或損壞。", "专属的 Python 环境丢失或损坏。");
            add("SegBad_Tray_tasks", "Automatic startup is missing or changed.", "開機自動啟動遺失或被改過。", "开机自动启动丢失或被改过。");
            add("SegBad_Tray_firewall", "A firewall rule is missing or turned off.", "防火牆規則遺失或被關閉。", "防火墙规则丢失或被关闭。");
            add("SegBad_Tray_acl", "Folder permissions are not as strict as they should be.", "資料夾權限不夠嚴格。", "文件夹权限不够严格。");
            add("SegBad_Tray_privilege", "It runs with different permissions than the mode you chose.", "執行權限和你選的模式不一致。", "运行权限和你选的模式不一致。");
            add("SegBad_Tray_settings", "The settings file is missing or damaged.", "設定檔遺失或損壞。", "设置文件丢失或损坏。");
            add("SegBad_Tray_heartbeat", "The background helper stopped reporting.", "背景小幫手沒有回報狀態。", "后台小助手没有回报状态。");
            add("SegBad_Tray_other", "Something is wrong. The details below say what.", "有項目異常，詳細輸出裡有原因。", "有项目异常，详细输出里有原因。");
            add("SegBad_Kernels", "{0} open, which is too many. Use Clean Idle Kernels below.", "目前 {0} 個，太多了。請用下方的「清理閒置工作階段」。", "目前 {0} 个，太多了。请用下方的「清理闲置会话」。");
            add("SegBad_KernelsUnknown", "Could not be counted because the check did not finish.", "檢查沒有完成，無法計算數量。", "检查没有完成，无法计算数量。");
            add("SegBad_Agy", "You selected this tool, but it is missing or does not start.", "你啟用了這個工具，但找不到或無法執行。", "你启用了这个工具，但找不到或无法运行。");
            add("SegBad_Hidden", "Some background work may have opened a window. The details below say which.", "有背景工作可能跳出了視窗，詳細輸出裡有是哪一個。", "有后台工作可能弹出了窗口，详细输出里有是哪一个。");

            add("FixNativeFallback", "The Python environment could not be used, so a simpler built-in check ran instead.", "Python 環境無法使用，改用較簡單的內建檢查。", "Python 环境无法使用，改用较简单的内建检查。");
            add("FixSetupHint", "Run MuseUnleashed-Setup.exe again and choose Update or Repair.", "請重新執行 MuseUnleashed-Setup.exe，選「更新或修復」。", "请重新运行 MuseUnleashed-Setup.exe，选「更新或修复」。");
            add("FixKernelTitle", "Clean idle sessions", "清理閒置工作階段", "清理闲置会话");
            add("FixKernelConfirm", "Close {0} idle session(s)?\n\nThe 5 newest idle sessions and {1} working session(s) are kept. Anything started directly inside a closed session stops with it. Long background tasks are not affected.", "要關閉 {0} 個閒置的工作階段嗎？\n\n會保留最近的 5 個閒置工作階段，以及 {1} 個正在工作的。直接在被關閉的工作階段裡啟動的程式會一起停止，背景長任務不受影響。", "要关闭 {0} 个闲置的会话吗？\n\n会保留最近的 5 个闲置会话，以及 {1} 个正在工作的。直接在被关闭的会话里启动的程序会一起停止，后台长任务不受影响。");
            add("FixKernelNone", "Nothing to clean: {0} session(s) open, {1} of them working.", "不需要清理：目前 {0} 個工作階段，其中 {1} 個正在工作。", "不需要清理：目前 {0} 个会话，其中 {1} 个正在工作。");

            // Connect Muse
            add("PairIdleTitle", "Connect a Muse chat to this PC", "把 Muse 聊天室連到這台電腦", "把 Muse 聊天室连到这台电脑");
            add("PairIdleBody", "Your current password stays the same, and chats that are already connected keep working.", "會沿用目前的密碼，已經連上的聊天室不受影響。", "会沿用目前的密码，已经连上的聊天室不受影响。");
            add("PairStep1", "Copy a message from here and paste it into Muse. It contains no password.", "從這裡複製一段訊息，貼到 Muse 聊天室。訊息裡沒有密碼。", "从这里复制一段消息，粘贴到 Muse 聊天室。消息里没有密码。");
            add("PairStep2", "The same 6-character code appears here and in the chat.", "這裡和聊天室會出現同一組 6 碼。", "这里和聊天室会出现同一组 6 位代码。");
            add("PairStep3", "If both codes match, approve it here.", "兩邊一樣，就在這裡核准。", "两边一样，就在这里批准。");
            add("PairWaitingTitle", "Paste this message into Muse", "把這段訊息貼到 Muse", "把这段消息粘贴到 Muse");
            add("PairWaitingBody", "Waiting for Muse to connect. The message is valid until {0}.", "正在等待 Muse 連線。這段訊息有效到 {0}。", "正在等待 Muse 连接。这段消息有效到 {0}。");
            add("PairIncomingTitle", "Does Muse show the same code?", "Muse 顯示的是同一組代碼嗎？", "Muse 显示的是同一组代码吗？");
            add("PairIncomingMeta", "From {0}, for {1} ({2})", "來自 {0}，要連到 {1}（{2}）", "来自 {0}，要连到 {1}（{2}）");
            add("PairApprovedTitle", "Approved. Waiting for Muse to finish...", "已核准，等待 Muse 完成連線…", "已批准，等待 Muse 完成连接…");
            add("PairApprovedBody", "This usually takes a few seconds. If Muse has given up, choose Refresh Code to start again.", "通常幾秒就好。如果 Muse 那邊已經逾時，請按「重新產生」再來一次。", "通常几秒就好。如果 Muse 那边已经超时，请按「重新生成」再来一次。");
            add("PairDoneTitle", "Connected", "連線完成", "连接完成");
            add("PairDoneBody", "The password was delivered once, and the temporary pairing connection is closed.", "密碼只傳送了一次，臨時的配對連線也已關閉。", "密码只传送了一次，临时的配对连接也已关闭。");
            add("PairRejectedTitle", "Pairing was declined", "已拒絕這次配對", "已拒绝这次配对");
            add("PairRejectedBody", "Nothing was sent to Muse. You can start again whenever you like.", "沒有傳送任何東西給 Muse，隨時可以重新開始。", "没有传送任何东西给 Muse，随时可以重新开始。");
            add("PairExpiredTitle", "The pairing message expired", "配對訊息已過期", "配对消息已过期");
            add("PairExpiredBody", "Start again to get a new one.", "請重新開始，產生新的訊息。", "请重新开始，生成新的消息。");
            add("PairErrorTitle", "Pairing could not start", "無法開始配對", "无法开始配对");
            add("PairNoPassword", "The password file is no longer on this PC. Run MuseUnleashed-Setup.exe and choose Reset Connection Password.", "這台電腦上已經沒有密碼檔。請重新執行 MuseUnleashed-Setup.exe，選「重設連線密碼」。", "这台电脑上已经没有密码文件。请重新运行 MuseUnleashed-Setup.exe，选「重置连接密码」。");
            add("PairNoIp", "Tailscale is not connected. Connect it first, or use the password file below.", "Tailscale 沒有連線。請先連上，或改用下方的密碼檔。", "Tailscale 没有连接。请先连上，或改用下方的密码文件。");
            add("PairStartError", "{0}\nYou can use the password file below instead.", "{0}\n可以改用下方的密碼檔。", "{0}\n可以改用下方的密码文件。");
            add("PairFirewallHint", "If Muse cannot connect, Windows Firewall may be blocking it. Use the password file below instead.", "如果 Muse 連不上，可能是 Windows 防火牆擋住了，請改用下方的密碼檔。", "如果 Muse 连不上，可能是 Windows 防火墙挡住了，请改用下方的密码文件。");
            add("PairBtnStart", "Start pairing", "開始配對", "开始配对");
            add("PairBtnAgain", "Pair again", "重新配對", "重新配对");
            add("PairBtnStop", "Cancel", "取消", "取消");
            add("PairBtnCopyTrigger", "Copy Pairing Message", "複製配對訊息", "复制配对消息");
            add("PairBtnRefresh", "Refresh Code", "重新產生", "重新生成");
            add("PairBtnApprove", "Approve & Connect Once", "一樣，核准連線", "一样，批准连接");
            add("PairBtnReject", "Decline", "不一樣，拒絕", "不一样，拒绝");
            add("PairFallbackTitle", "Cannot connect directly?", "無法直接連線？", "无法直接连接？");
            add("PairFallbackBody", "Open the folder and attach jupyter-password.txt to your Muse chat as a file. Never paste the password as text.", "打開資料夾，把 jupyter-password.txt 以附件傳給 Muse。請不要把密碼貼成文字。", "打开文件夹，把 jupyter-password.txt 以附件传给 Muse。请不要把密码粘贴成文字。");
            add("PairBtnOpenPwFolder", "Open Password File Folder", "開啟密碼檔資料夾", "打开密码文件夹");
            add("PairPersistTitle", "Let every new chat know this PC", "讓每個新對話都認得這台電腦", "让每个新对话都认得这台电脑");
            add("PairPersistBody", "Paste these lines into your Muse Space or personal instructions.", "把這幾行貼到 Muse Space 或個人常駐指示。", "把这几行粘贴到 Muse Space 或个人常驻指令。");
            add("PairBtnCopyPersist", "Copy instructions", "複製指示", "复制指令");

            // Logs
            add("LogsSearch", "Search in this log", "在這份紀錄中搜尋", "在这份日志中搜索");
            add("LogsRefresh", "Refresh", "重新整理", "刷新");
            add("LogsCopy", "Copy text", "複製內容", "复制内容");
            add("LogsCount", "{0} of the last {1} lines. Recognizable passwords and keys are masked.", "最近 {1} 行中的 {0} 行。認得出的密碼和金鑰已遮罩。", "最近 {1} 行中的 {0} 行。认得出的密码和密钥已遮盖。");
            add("LogsMissing", "This log does not exist yet.", "這份紀錄還沒有內容。", "这份日志还没有内容。");
            add("LogsNoMatch", "No line contains \"{0}\".", "沒有任何一行包含「{0}」。", "没有任何一行包含「{0}」。");
            add("LogsReadError", "Could not read this log: {0}", "無法讀取這份紀錄：{0}", "无法读取这份日志：{0}");
            add("Log_tray", "Companion App", "Companion App", "Companion App");
            add("Log_jupyter", "Jupyter server", "Jupyter 伺服器", "Jupyter 服务器");
            add("Log_watchdog", "Automatic recovery", "自動恢復", "自动恢复");
            add("Log_headless", "Before sign-in", "登入前待命", "登录前待命");
            add("Log_fix", "Check & Repair", "檢查與修復", "检查与修复");
            add("Log_install", "Setup", "安裝精靈", "安装向导");

            // Guide & About
            add("GuideCloseTitle", "Closing is not stopping", "關閉視窗不等於停止", "关闭窗口不等于停止");
            add("GuideCloseBody", "X and Esc only hide this window. To really disconnect, use Stop & Exit below.", "按 X 或 Esc 只會隱藏視窗。要真的中斷連線，請用最下方的「停止並結束」。", "按 X 或 Esc 只会隐藏窗口。要真的断开连接，请用最下方的「停止并退出」。");
            add("GuideDotsTitle", "Dot on the taskbar icon", "工作列圖示上的圓點", "任务栏图标上的圆点");
            add("GuideDotGreen", "Connected", "已連線", "已连接");
            add("GuideDotYellow", "Starting, or Tailscale offline", "啟動中，或 Tailscale 離線", "启动中，或 Tailscale 离线");
            add("GuideDotRed", "Needs attention", "需要處理", "需要处理");
            add("GuideDotGray", "Stopped", "已停止", "已停止");
            add("GuideReachTitle", "Keep this PC reachable", "讓電腦隨時連得上", "让电脑随时连得上");
            add("GuideReachBody", "Muse cannot connect while the PC sleeps. Turn off key expiry in the Tailscale Admin Console, or the connection ends after 180 days.", "電腦睡眠時 Muse 連不上。請在 Tailscale 管理主控台關閉金鑰過期，否則 180 天後會斷線。", "电脑睡眠时 Muse 连不上。请在 Tailscale 管理控制台关闭密钥过期，否则 180 天后会断线。");
            add("GuideSetupTitle", "Update, change mode, or reset the password", "更新、切換模式、重設密碼", "更新、切换模式、重置密码");
            add("GuideSetupBody", "Run MuseUnleashed-Setup.exe again. It finds this installation and shows the options.", "重新執行 MuseUnleashed-Setup.exe，它會找到現有安裝並列出選項。", "重新运行 MuseUnleashed-Setup.exe，它会找到现有安装并列出选项。");
            add("GuideBtnTutorial", "Open visual guide", "開啟圖文教學", "打开图文教程");
            add("GuideBtnWorkspace", "Workspace folder", "工作資料夾", "工作文件夹");
            add("GuideBtnInstall", "Install folder", "安裝資料夾", "安装文件夹");
            add("GuideTutorialMissing", "MuseBridge-Tutorial.html is not in the install folder.", "安裝資料夾裡找不到 MuseBridge-Tutorial.html。", "安装文件夹里找不到 MuseBridge-Tutorial.html。");
            add("AboutLine", "MuseUnleashed (internal name: MuseBridge)  ·  Build {0}  ·  MIT License", "MuseUnleashed（內部名稱：MuseBridge）  ·  版本 {0}  ·  MIT 授權", "MuseUnleashed（内部名称：MuseBridge）  ·  版本 {0}  ·  MIT 许可");
            add("AboutUnofficial", "Unofficial community project. Not affiliated with, endorsed by, or sponsored by Meta Platforms, Inc. No telemetry.", "非官方社群專案，與 Meta Platforms, Inc. 沒有隸屬、背書或贊助關係。不回傳任何使用資料。", "非官方社区项目，与 Meta Platforms, Inc. 没有隶属、背书或赞助关系。不回传任何使用数据。");
            add("ExitTitle", "Stop Muse from reaching this PC", "讓 Muse 不能再連到這台電腦", "让 Muse 不能再连到这台电脑");
            add("ExitBody", "Stops Jupyter and disconnects Tailscale until you restart Windows or open MuseUnleashed again.", "會停止 Jupyter 並中斷 Tailscale，直到重新開機或再次開啟 MuseUnleashed。", "会停止 Jupyter 并断开 Tailscale，直到重新开机或再次打开 MuseUnleashed。");
            add("BtnStopAndExit", "Stop & Exit", "停止並結束", "停止并退出");

            // Dialogs
            add("RestartActiveTitle", "Restart Jupyter", "重新啟動 Jupyter", "重新启动 Jupyter");
            add("RestartActiveBody", "{0} session(s) are working right now. Restarting interrupts them. Long background tasks keep running.\n\nRestart anyway?", "目前有 {0} 個工作階段正在工作，重新啟動會中斷它們。背景長任務會繼續執行。\n\n仍要重新啟動嗎？", "目前有 {0} 个会话正在工作，重新启动会中断它们。后台长任务会继续运行。\n\n仍要重新启动吗？");
            add("ExitConfirmTitle", "Stop & Exit", "停止並結束", "停止并退出");
            add("ExitConfirmBody",
                "Stop Jupyter, disconnect Tailscale, and exit?\n\nMuse can no longer reach this PC, and every other Tailscale connection on this PC drops too.\n\nIt starts again after you restart Windows. To start it sooner, open Start MuseUnleashed from the Start Menu.",
                "要停止 Jupyter、中斷 Tailscale 並結束嗎？\n\nMuse 將無法連到這台電腦，這台電腦上其他的 Tailscale 連線也會一起中斷。\n\n重新開機後會自動恢復。想提早恢復，請從開始功能表執行「Start MuseUnleashed」。",
                "要停止 Jupyter、断开 Tailscale 并退出吗？\n\nMuse 将无法连到这台电脑，这台电脑上其他的 Tailscale 连接也会一起中断。\n\n重新开机后会自动恢复。想提早恢复，请从开始菜单运行「Start MuseUnleashed」。");
            add("AdminRequiredTitle", "Administrator rights needed", "需要系統管理員權限", "需要管理员权限");
            add("AdminRequiredSandbox", "Restarting the Tailscale service needs administrator rights, which Standard Mode does not have.\n\nRun MuseUnleashed-Setup.exe and choose Update or Repair, or restart Windows.", "重新啟動 Tailscale 服務需要系統管理員權限，安全模式沒有這個權限。\n\n請重新執行 MuseUnleashed-Setup.exe 選「更新或修復」，或重新開機。", "重新启动 Tailscale 服务需要管理员权限，安全模式没有这个权限。\n\n请重新运行 MuseUnleashed-Setup.exe 选「更新或修复」，或重新开机。");
            add("AdminRequiredFull", "Restarting the Tailscale service needs administrator rights, and MuseUnleashed is not running with them right now.\n\nExit, then open Start MuseUnleashed from the Start Menu.", "重新啟動 Tailscale 服務需要系統管理員權限，但 MuseUnleashed 目前沒有以該權限執行。\n\n請先結束，再從開始功能表執行「Start MuseUnleashed」。", "重新启动 Tailscale 服务需要管理员权限，但 MuseUnleashed 目前没有以该权限运行。\n\n请先退出，再从开始菜单运行「Start MuseUnleashed」。");
            return t;
        }
    }
}
