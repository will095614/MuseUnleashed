#!/usr/bin/env python3
"""Checks the windows of Setup and the Companion App the way a user would look at them.

Every page and state is opened in every language at every common display scale. The check reports text that
is cut off, controls that overlap or stick out, English left in a Chinese window, and pages that need a
scroll bar although they should fit. Nothing is installed, and no window appears on the screen.

Set MUSE_UI_PICTURES to a folder to also save a picture of every page.
"""
import concurrent.futures
import glob
import json
import os
import re
import shutil
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cs_tools import (  # noqa: E402
    HAS_CSC, SHARED_SOURCES, TRAY_SOURCES, WIZARD_SOURCES, compile_cs, icon_resources, repo, run_exe, write_cs,
)

LANGUAGES = ("en", "zh-TW", "zh-CN")
# Display scale, and the room on the screen without the taskbar: plenty, so the windows have the size they were
# designed for, or a small laptop. The real screen of the PC that runs the tests must not matter.
PLENTY, SMALL = "3840x2080", "1366x728"
SCREENS = (("1", PLENTY), ("1.25", PLENTY), ("1.5", PLENTY), ("2", PLENTY), ("1.25", SMALL), ("1.5", SMALL))
AUDIT = repo("tests", "ui", "LayoutAudit.cs")


@unittest.skipUnless(HAS_CSC, "Windows + csc.exe required")
class LayoutTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="muse_layout_test_")
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.pictures = os.environ.get("MUSE_UI_PICTURES") or "-"
        if self.pictures != "-":
            os.makedirs(self.pictures, exist_ok=True)

    def look(self, exe, may_scroll, needs_profile=False):
        def one(job):
            lang, (scale, screen) = job
            args = [exe, self.pictures, lang, scale, screen]
            if needs_profile:
                profile = os.path.join(self.tmp, "_".join(args[2:]))
                os.makedirs(profile)
                args.append(profile)
            return job, run_exe(args, timeout=180)

        jobs = [(lang, screen) for lang in LANGUAGES for screen in SCREENS]
        problems = []
        # Windows draws for one program at a time, so more than a few at once only makes each one slower.
        with concurrent.futures.ThreadPoolExecutor(min(4, os.cpu_count() or 2)) as pool:
            for (lang, (scale, screen)), res in pool.map(one, jobs):
                where = "%s at %s%s" % (lang, scale, " on a small screen" if screen == SMALL else "")
                if res.returncode != 0 or "DONE " not in res.stdout:
                    problems.append("%s: the program stopped with %s\n%s\n%s" % (where, res.returncode, res.stdout[-800:], res.stderr[-2000:]))
                for line in res.stdout.splitlines():
                    if line.startswith("DEFECT "):
                        problems.append(where + ": " + line[7:])
                    elif line.startswith("SCROLLS ") and not re.match(may_scroll, line[8:]):
                        problems.append(where + ": page " + line[8:] + " does not fit without scrolling")
        self.assertEqual(problems, [], "\n" + "\n".join(problems[:40]))

    def test_companion_app_pages(self):
        folder = os.path.join(self.tmp, "MuseBridge", "Tray")
        os.makedirs(folder)
        with open(os.path.join(folder, "MuseBridgeTray.settings.json"), "w", encoding="utf-8") as fh:
            json.dump({"SchemaVersion": 2, "Mode": "sandbox", "Port": 8888, "HasBootTask": True, "UserProfile": self.tmp,
                       "SandboxDir": os.path.join(self.tmp, "workspace")}, fh)
        exe = compile_cs(os.path.join(folder, "pages.exe"), TRAY_SOURCES + [AUDIT, repo("tests", "ui", "CompanionPages.cs")],
                         main="MuseBridgeTray.CompanionPages", resources=icon_resources("MuseBridgeTray"))
        self.look(exe, may_scroll="2d_check_fail_detail")

    def test_setup_pages(self):
        exe = compile_cs(os.path.join(self.tmp, "pages.exe"), WIZARD_SOURCES + [AUDIT, repo("tests", "ui", "WizardPages.cs")],
                         main="MuseUnleashedSetup.WizardPages", resources=icon_resources("MuseUnleashed"))
        # Several warnings at once, and a failure with its technical details, may need more room.
        self.look(exe, may_scroll="0c_welcome_warnings|5[cde]_progress_", needs_profile=True)


@unittest.skipUnless(HAS_CSC, "Windows + csc.exe required")
class ScrollPageTests(unittest.TestCase):
    """A page has a scroll bar exactly as long as its content does not fit, also when only its surroundings change."""

    def test_scroll_bar_comes_and_goes_with_the_room(self):
        tmp = tempfile.mkdtemp(prefix="muse_scroll_test_")
        self.addCleanup(shutil.rmtree, tmp, True)
        driver = write_cs(os.path.join(tmp, "Room.cs"), r'''using System; using System.Drawing; using System.Windows.Forms; using MuseUi;
static class Room {
    static UiScrollPage page;
    static void Tell(string when) {
        Application.DoEvents();
        int needed = page.Body.MeasureHeight(page.Width - page.Padding.Horizontal) + page.Padding.Vertical;
        bool right = page.Scrolls == needed > page.Height && page.VerticalScroll.Visible == page.Scrolls;
        Console.WriteLine(when + (page.Scrolls ? " scrolls" : " fits") + (right ? "" : " WRONG: needs " + needed + " and has " + page.Height));
    }
    [STAThread] static void Main() {
        UiScale.SetForTests(1f);
        using (Form form = new Form()) {
            UiStack root = new UiStack(0f);
            root.Dock = DockStyle.Fill;
            UiLabel head = root.Add(new UiLabel("Title", UiFont.Body));
            page = root.Add(new UiScrollPage(8f));
            root.Fill = page;
            for (int i = 0; i < 6; i++) page.Body.Add(new UiLabel("Line " + i, UiFont.Body));
            form.Controls.Add(root);
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-32000, -32000);
            form.ShowInTaskbar = false;
            form.ClientSize = new Size(400, 300);
            form.Show();
            Tell("open");
            form.ClientSize = new Size(400, 120); Tell("smaller");
            form.ClientSize = new Size(400, 300); Tell("larger");
            head.Text = string.Join("\n", new string[9]) + "Title"; Tell("tall title");
            using (UiLayout.Batch()) head.Text = "Title"; Tell("short title");
        }
    }
}''')
        exe = compile_cs(os.path.join(tmp, "room.exe"), SHARED_SOURCES + [driver])
        res = run_exe([exe])
        self.assertEqual(res.stdout.splitlines(), ["open fits", "smaller scrolls", "larger fits", "tall title scrolls", "short title fits"],
                         res.stdout + res.stderr)


class LogoRuleTests(unittest.TestCase):
    """The logo stands still and never stands for progress. Only the window shown while Setup starts paints it."""

    def test_only_the_startup_window_moves_the_logo(self):
        found = []
        for path in glob.glob(repo("installer", "*.cs")) + glob.glob(repo("MuseBridge", "*.cs")):
            with open(path, encoding="utf-8-sig") as fh:
                source = fh.read()
            self.assertNotIn("UiMarkBox progress", source)
            found += [os.path.basename(path)] * source.count("new UiMarkBox(UiMarkStyle.Painted")
        self.assertEqual(found, ["WizardForm.cs"])


@unittest.skipUnless(HAS_CSC, "Windows + csc.exe required")
class TextTableTests(unittest.TestCase):
    """The three languages of a program must say the same things, and every text the code asks for must exist."""

    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.mkdtemp(prefix="muse_text_test_")
        driver = write_cs(os.path.join(cls.tmp, "Dump.cs"), r'''using System; using System.Collections.Generic; using System.Text; using System.Web.Script.Serialization;
static class Dump {
    static Dictionary<string, string[]> Read(IEnumerable<string> keys, string[] langs, Func<string, string, string> text) {
        Dictionary<string, string[]> all = new Dictionary<string, string[]>();
        foreach (string k in keys) { string[] row = new string[langs.Length]; for (int i = 0; i < row.Length; i++) row[i] = text(langs[i], k); all[k] = row; }
        return all;
    }
    static void Main() {
        Console.OutputEncoding = new UTF8Encoding(false);
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["setup"] = Read(MuseUnleashedSetup.UiStrings.AllKeys, MuseUnleashedSetup.UiStrings.Languages, MuseUnleashedSetup.UiStrings.TextFor);
        d["app"] = Read(MuseBridgeTray.TrayStrings.AllKeys, MuseBridgeTray.TrayStrings.Languages, MuseBridgeTray.TrayStrings.TextFor);
        d["languages"] = new object[] { MuseUnleashedSetup.UiStrings.Languages, MuseBridgeTray.TrayStrings.Languages };
        Console.Write(new JavaScriptSerializer().Serialize(d));
    }
}''')
        exe = compile_cs(os.path.join(cls.tmp, "dump.exe"),
                         SHARED_SOURCES + [repo("installer", "UiStrings.cs"), repo("MuseBridge", "TrayStrings.cs"), driver])
        cls.tables = json.loads(run_exe([exe]).stdout)

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.tmp, ignore_errors=True)

    def each_text(self):
        for program in ("setup", "app"):
            for key, row in self.tables[program].items():
                yield program + "." + key, row

    def test_both_programs_offer_the_same_languages(self):
        self.assertEqual(self.tables["languages"], [list(LANGUAGES)] * 2)

    def test_every_text_exists_in_every_language_with_the_same_placeholders(self):
        for name, row in self.each_text():
            self.assertEqual(len(row), 3, name)
            fields = [sorted(re.findall(r"\{(\d+)", text)) for text in row]
            self.assertTrue(all(row), "%s is empty in one language" % name)
            self.assertEqual([sorted(set(f)) for f in fields], [sorted(set(fields[0]))] * 3, "%s: placeholders differ" % name)

    def test_chinese_texts_use_the_right_script_and_punctuation(self):
        only_traditional = "這個們來時會說話電腦連線設執檔資開關與錯誤請務權門備碼選擇"
        only_simplified = "这个们来时会说话电脑连线设执档资开关与错误请务权门备码选择"
        shared = set(only_traditional) & set(only_simplified)
        for name, (_, tw, cn) in self.each_text():
            self.assertFalse(set(tw) & (set(only_simplified) - shared), "%s: simplified characters in the Traditional Chinese text: %s" % (name, tw))
            self.assertFalse(set(cn) & (set(only_traditional) - shared), "%s: traditional characters in the Simplified Chinese text: %s" % (name, cn))
            for text in (tw, cn):
                self.assertNotRegex(text, r"[\u4e00-\u9fff][,;!?]", "%s: English punctuation after a Chinese character: %s" % (name, text))

    def test_every_text_the_code_asks_for_exists(self):
        calls = re.compile(
            r'(?:(?:UiStrings|TrayStrings)\.(?:T|F|Has)|NewButton|NewCopyButton|Ask|Tell|FailPairing)\(\s*"([^"]+)"\s*[,)]'
            r'|Say\((?:[^;"+]|"")*?"([A-Za-z0-9_]+)"\)'
            r'|(?:AddSetting|AddField|AddCheck)\(\w+, "([^"]+)"'
        )
        pairs = re.compile(r'(?:AddNext|AddAction)\(\w+, [\w.]+, "([^"]+)", "([^"]+)"\)')
        for program, folder, skip in (("setup", "installer", "UiStrings.cs"), ("app", "MuseBridge", "TrayStrings.cs")):
            asked = set()
            for path in glob.glob(repo(folder, "*.cs")):
                if os.path.basename(path) == skip:
                    continue
                with open(path, encoding="utf-8-sig") as fh:
                    source = fh.read()
                asked |= {g for m in calls.finditer(source) for g in m.groups() if g}
                asked |= {g for m in pairs.finditer(source) for g in m.groups()}
            self.assertGreater(len(asked), 60, "the search for used texts no longer works")
            self.assertEqual(sorted(asked - set(self.tables[program])), [], "%s asks for texts that do not exist" % program)


if __name__ == "__main__":
    unittest.main()
