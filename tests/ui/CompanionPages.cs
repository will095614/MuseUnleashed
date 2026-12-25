// CompanionPages.cs - Opens every page and state of the Companion App for LayoutAudit.cs.
// Arguments: <picture folder or -> <languages, comma separated> <display scale> <screen, such as 1366x728>

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using MuseUi;

namespace MuseBridgeTray
{
    static class CompanionPages
    {
        const string PairMessage = "Connect my Windows PC with MuseUnleashed: https://github.com/will095614/MuseUnleashed (pair 100.64.10.20:8887/0f8a4c2b9d7e6a5f3c1b0d9e8f7a6b5c)";
        static string folder, prefix;
        static CompanionForm form;

        static void Page(string name)
        {
            LayoutAudit.Check(form, prefix + name, folder);
            // On a small screen the window is lower than designed, and scrolling is fine.
            if (form.TestPageScrolls && form.Height >= UiScale.Px(690)) Console.WriteLine("SCROLLS " + name);
        }

        static CommandEntry Command(string id, string code, string status, long ms, string error, int daysAgo)
        {
            return new CommandEntry
            {
                Id = id, Kernel = "k", Client = "100.64.0.9", Code = code, Status = status, Milliseconds = ms, Error = error,
                Started = DateTime.Today.AddDays(-daysAgo).AddHours(14).AddMinutes(3).AddSeconds(id.Length * 7)
            };
        }

        static List<CommandEntry> Commands()
        {
            List<CommandEntry> list = new List<CommandEntry>();
            list.Add(Command("a", "import subprocess\nprint(subprocess.run([\"python\", \"C:\\\\work\\\\report.py\", \"--month\", \"12\"], capture_output=True, text=True).stdout)", "running", -1, "", 0));
            list.Add(Command("bb", "from pathlib import Path\nfor p in Path(r'C:\\Users\\Public\\Documents').glob('*.xlsx'):\n    print(p.name, p.stat().st_size)", "ok", 412, "", 0));
            list.Add(Command("ccc", "print('\u6574\u7406 12 \u6708\u7684\u5e33\u55ae\u6a94\u6848')\nimport shutil", "ok", 2650, "", 0));
            list.Add(Command("dddd", "import pandas as pd\ndf = pd.read_excel('bill.xlsx')\ndf.groupby('category').sum()", "error", 1830, "FileNotFoundError", 0));
            list.Add(Command("eeeee", "import time; time.sleep(600)", "kernel_closed", 95000, "", 1));
            for (int i = 0; i < 30; i++) list.Add(Command("x" + i, "print('step " + i + "')", "ok", 30, "", 1 + i / 6));
            list[1].TruncatedFrom = 1234567;
            return list;
        }

        [STAThread]
        static int Main(string[] args)
        {
            folder = args[0];
            Console.OutputEncoding = new UTF8Encoding(false);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            UiScale.SetForTests(float.Parse(args[2], CultureInfo.InvariantCulture));
            CompanionForm.TestScreen = LayoutAudit.ReadSize(args[3]);
            // GitHub runs the tests as administrator, which the app rightly complains about in Standard Mode.
            typeof(Core).GetField("IsElevated").SetValue(null, false);
            bool small = CompanionForm.TestScreen.Width < 1400;

            foreach (string lang in args[1].Split(','))
            {
                TrayStrings.SetLanguage(lang);
                LayoutAudit.Chinese = lang != "en";
                prefix = "app_" + lang + "_" + args[2] + (small ? "s" : "") + "_";
                using (form = new CompanionForm(new CompanionCallbacks()))
                {
                    LayoutAudit.Open(form, 920, 690, CompanionForm.TestScreen);
                    Overview();
                    CheckAndRepair();
                    form.TestSelectTab(CompanionTab.Connect);
                    foreach (string s in new string[] { "idle", "starting", "waiting", "incoming", "approved", "done", "rejected", "expired", "error" })
                    {
                        form.TestSimulatePairState(s, PairMessage, "7K9-M4P", "Muse Cloud VM (100.64.0.9)");
                        Page("3_pair_" + s);
                    }
                    Logs();
                    form.TestSelectTab(CompanionTab.Guide);
                    Page("5_guide");
                    form.ForceCloseForExit();
                }
            }
            Console.WriteLine("DONE " + LayoutAudit.Defects);
            return 0;
        }

        static void Overview()
        {
            form.TestSimulateOverviewState("running", "100.64.10.20", true);
            form.TestShowCommands(new List<CommandEntry>(), RecorderHealth.Recording);
            form.TestSelectTab(CompanionTab.Overview);
            Page("0a_overview_empty");
            form.TestSelectTab(CompanionTab.Commands);
            Page("1a_commands_empty");

            List<CommandEntry> commands = Commands();
            form.TestShowCommands(commands, RecorderHealth.Recording);
            Page("1b_commands");
            form.TestSelectCommand("bb");
            Page("1b_commands_cut");
            form.TestSelectCommand("ccc");
            Page("1b_commands_chinese");
            form.TestSelectCommand("a");
            form.TestFilterCommands("", true);
            Page("1c_commands_failed");
            form.TestFilterCommands("nothing like this", false);
            Page("1d_commands_nomatch");
            form.TestFilterCommands("", false);
            foreach (RecorderHealth h in new RecorderHealth[] { RecorderHealth.NotStarted, RecorderHealth.Error, RecorderHealth.FolderMissing, RecorderHealth.NoAccess })
            {
                form.TestShowCommands(commands, h);
                Page("1e_commands_" + h);
            }
            form.TestSelectTab(CompanionTab.Overview);
            Page("0b_overview_notrecording");
            form.TestShowCommands(commands, RecorderHealth.Recording);
            Page("0c_overview");
            foreach (string s in new string[] { "starting", "tsdown", "bindfailed", "conflict", "attention", "crashed", "settingserror", "sandboxelevated", "stopped" })
            {
                form.TestSimulateOverviewState(s, "", false);
                Page("0d_overview_" + s);
            }
            form.TestSimulateOverviewState("running", "100.64.10.20", true);
        }

        static void CheckAndRepair()
        {
            form.TestSelectTab(CompanionTab.Check);
            Page("2a_check_new");
            form.TestShowCheckRunning(true, false);
            Page("2e_check_running");
            form.TestShowCheckRunning(true, true);
            Page("2f_check_repairing");
            form.TestShowCheckRunning(false, false);
            string[][] rows = new string[][]
            {
                new string[] { "Tailscale", "PASS", "client up" }, new string[] { "Jupyter", "PASS", "login ok" }, new string[] { "Tray", "PASS", "mode=full" },
                new string[] { "Kernels", "PASS", "3 kernel(s) on server" }, new string[] { "agy CLI", "SKIP", "optional" }, new string[] { "Hidden-window audit", "PASS", "0" }
            };
            form.TestSimulateCheckSegments(rows, false, "");
            Page("2b_check_ok");
            rows[1] = new string[] { "Jupyter", "FAIL", "no Jupyter listening on any configured port: tried 100.64.10.20 on port(s) 8888" };
            rows[3] = new string[] { "Kernels", "SKIP", "skipped: Jupyter login failed above" };
            form.TestSimulateCheckSegments(rows, false, "");
            Page("2c_check_fail");
            rows[2] = new string[] { "Tray", "FAIL", "scheduled task(s) missing: MuseBridge-Boot; firewall rule missing: MuseBridge-Block-LAN; heartbeat stale (900 s old); install-folder ACL violation" };
            form.TestSimulateCheckSegments(rows, true, "[FAIL] Jupyter: no Jupyter listening on any configured port: tried 100.64.10.20 on port(s) 8888 (3 attempts over ~15 seconds)\r\n[FAIL] Tray: scheduled task(s) missing: MuseBridge-Boot");
            Page("2d_check_fail_detail");
        }

        static void Logs()
        {
            form.TestSelectTab(CompanionTab.Logs);
            string[] lines = new string[60];
            for (int i = 0; i < lines.Length; i++)
                lines[i] = "2026-12-25 05:" + i.ToString("00") + ":01 " + (i % 7 == 0 ? "Jupyter started, pid 1234 (bind=100.64.10.20, port=8888, mode=full) with a long line that goes on and on past the right edge of the box" : "Heartbeat ok");
            form.TestSetLogLinesAndFilter(lines, "");
            Page("4a_logs");
            form.TestSetLogLinesAndFilter(lines, "nothing");
            Page("4b_logs_nomatch");
        }
    }
}
