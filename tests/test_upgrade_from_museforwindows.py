#!/usr/bin/env python3
"""Upgrades both supported states of MuseForWindows with the real install engine.

  2026-12-23  password hash in the user's own .jupyter folder
  2026-12-25  own Jupyter settings, own command recorder, pairing script

Everything happens in a temporary folder. The parts that change Windows itself (tasks, firewall, Tailscale,
running programs) are replaced, so a real installation on this PC is never touched.
"""
import hashlib
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest
import unittest.mock
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cs_tools import ENGINE_SOURCES, HAS_CSC, REPO_ROOT, compile_cs, repo, run_exe, write_cs  # noqa: E402

DRIVER = r'''using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using MuseUi;
namespace MuseUnleashedSetup {
    class OfflineEngine : InstallEngine {
        public bool RealEnvironment;
        public string FailAt = "";
        public readonly List<string> Did = new List<string>();
        void Do(string what) {
            Did.Add(what);
            if (what == FailAt) { FailAt = ""; throw new InvalidOperationException("test: " + what + " failed"); }
        }
        internal override string EnsureTailscaleReady() { return "100.64.10.20"; }
        internal override void EnsureVenvAndJupyter(string python, string venv) { if (RealEnvironment) base.EnsureVenvAndJupyter(python, venv); }
        internal override void ConfigureAndVerifyFirewallRules(int port) { Do("firewall " + port); }
        internal override void ConfigureAndVerifyScheduledTasks(string tray, InstallOptions o) { Do("tasks " + o.Mode + (o.HasBootTask ? "" : " without boot")); }
        internal override void StopRunningBridgeForUpdate(string root) { Do("stop"); }
        internal override void StartBridgeAndVerify(string root, string venv, string ip, int port) { Do("start " + ip + ":" + port); }
    }
    static class UpgradeDriver {
        static void Main(string[] a) {
            string root = a[0], profile = a[1];
            Console.OutputEncoding = new UTF8Encoding(false);
            InstallEngine.TestLogFolder = SetupCheckpointStore.TestAppDataRootOverride = Path.Combine(profile, "appdata");
            Directory.CreateDirectory(InstallEngine.TestLogFolder);
            Dictionary<string, object> settings = new Dictionary<string, object>();
            string file = Path.Combine(root, @"MuseBridge\Tray\MuseBridgeTray.settings.json");
            settings = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(file).TrimStart('\uFEFF'));
            bool old = Preflight.IsOldVersion(root);
            // As the wizard fills them in after it found an installation.
            InstallOptions o = InstallEngine.BuildRestoredOptionsFromSettings(file, new InstallOptions { InstallRoot = root, InteractiveUserProfile = profile });
            using (WindowsIdentity me = WindowsIdentity.GetCurrent()) o.InteractiveUserSid = me.User.Value;
            o.InteractiveUser = "test";
            o.Action = SetupAction.Update;
            o.IsLegacyMigration = old;
            OfflineEngine engine = new OfflineEngine { RealEnvironment = Array.IndexOf(a, "real") > 0 };
            foreach (string s in a) if (s.StartsWith("fail=")) engine.FailAt = s.Substring(5);
            InstallOutcome r = engine.Execute(o);
            Console.WriteLine(new JavaScriptSerializer().Serialize(new Dictionary<string, object> {
                { "was_old", old }, { "is_old", Preflight.IsOldVersion(root) }, { "success", r.Success }, { "error", r.ErrorMessage }, { "rollback", r.Rollback },
                { "backup", r.BackupDir }, { "did", engine.Did }, { "password", r.GeneratedOrCurrentPassword }, { "without_file", r.PasswordPreservedWithoutPlaintext } }));
        }
    }
}
'''

HOOK = "# Written by MuseForWindows (muse_command_log.py --install).\n"
OLD_FILES = {
    "2026-12-23": """README.md SECURITY.md LICENSE MuseBridge/MuseBridgeTray.cs jupyter/driver.py jupyter/kernel.py scripts/check-all.py
        docs/install-steps.md docs/call-agy.md docs/call-gemini-web.md docs/desktop-automation.md docs/quota-routing.md
        docs/images/how-it-works.png skills/fix-bridge/SKILL.md skills/fix-bridge/skill.yaml skills/call-init/SKILL.md""",
    "2026-12-25": """README.md SECURITY.md LICENSE MuseBridge/MuseBridgeTray.cs jupyter/driver.py jupyter/kernel.py scripts/check-all.py
        docs/install-steps.md docs/bridge-changes.md docs/design.md docs/local-work.md docs/google/accounts.md docs/google/routing.md
        docs/google/optional-skills.md docs/google/desktop-automation.md docs/images/how-it-works.png jupyter/muse_command_log.py
        scripts/pair.ps1 scripts/bridge-gate.py skills/fix-bridge/SKILL.md skills/fix-bridge/skill.yaml skills/call-init/SKILL.md""",
}


def hashed(password):
    return "sha256:abcdef123456:" + hashlib.sha256((password + "abcdef123456").encode()).hexdigest()


def write(root, rel, text, encoding="utf-8"):
    path = os.path.join(root, *rel.split("/"))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding=encoding, newline="\n") as fh:
        fh.write(text)
    return path


def make_payload(path):
    """The files that build-installer.ps1 puts into Setup."""
    names = subprocess.run(["git", "ls-files", "-co", "--exclude-standard"], cwd=REPO_ROOT, capture_output=True, text=True, check=True).stdout.split("\n")
    hashes = {}
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        for name in names:
            if not name or name.startswith((".github/", "tests/", "installer/")) or not os.path.isfile(repo(name)):
                continue
            with open(repo(name), "rb") as fh:
                data = fh.read()
            hashes[name] = hashlib.sha256(data).hexdigest()
            z.writestr(name, data)
        z.writestr("payload-manifest.json", json.dumps({"files": hashes}))
    return path


@unittest.skipUnless(HAS_CSC, "Windows + csc.exe required")
class UpgradeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.mkdtemp(prefix="muse_upgrade_")
        cls.exe = compile_cs(os.path.join(cls.tmp, "upgrade.exe"), ENGINE_SOURCES + [write_cs(os.path.join(cls.tmp, "Driver.cs"), DRIVER)],
                             resources=[(make_payload(os.path.join(cls.tmp, "payload.zip")), "MuseUnleashed.payload.zip")])

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.tmp, ignore_errors=True)

    def old_install(self, version, password, own_jupyter_password=None, password_file="tray", folder="MuseForWindows"):
        home = tempfile.mkdtemp(dir=self.tmp)
        root, profile = os.path.join(home, folder), os.path.join(home, "alice")
        os.makedirs(os.path.join(profile, "Desktop"))
        for name in OLD_FILES[version].split():
            write(root, name, "old\n")
        write(root, ".git/config", '[remote "origin"]\n\turl = https://github.com/will095614/MuseForWindows.git\n')
        write(root, "RunLocalMuse.bat", "@echo off\n")
        write(root, "my-notes.txt", "mine\n")
        write(root, "docs/my-own.md", "mine\n")
        write(root, "workspace/report.txt", "work\n")
        # Set-Content -Encoding utf8 of Windows PowerShell writes a BOM.
        write(root, "MuseBridge/Tray/MuseBridgeTray.settings.json", json.dumps(
            {"UserProfile": profile, "Mode": "sandbox", "SandboxDir": os.path.join(root, "workspace"), "Port": 8899, "HasBootTask": False, "MyKey": "kept",
             "JupyterExe": r"C:\jupyter-env\Scripts\jupyter.exe"}), "utf-8-sig")
        write(root, "MuseBridge/Tray/failure_budget.json", '{"needsAttention":true}')
        write(root, "wmi-task-status.json", "{}")
        write(root, "MuseBridge/Tray/MuseBridgeTray.exe", "old program")
        write(root, "MuseBridge/Tray/tray.log", "old log\n")
        kept = {"tray": os.path.join(root, "MuseBridge", "Tray", "jupyter-password.txt"), "elsewhere": os.path.join(profile, "Private", "muse.txt")}.get(password_file)
        if kept:
            write(os.path.dirname(kept), os.path.basename(kept), password + "\n")
        write(root, "jupyter/config.json", json.dumps({"host": "100.64.10.20", "ports": [8899], "password_file": kept or os.path.join(root, "gone.txt")}), "utf-8-sig")
        settings = {"IdentityProvider": {"hashed_password": hashed(password)}}
        if version == "2026-12-25":
            write(root, "MuseBridge/Tray/jupyter-home/config/jupyter_server_config.json", json.dumps(settings))
            write(root, "MuseBridge/Tray/command-log/muse-commands.log", "{}\n")
            write(root, "MuseBridge/Tray/muse-pairing-password.json", json.dumps({"password": password}))
            write(root, "jupyter-env/etc/ipython/ipython_kernel_config.py", HOOK)
            settings = {"IdentityProvider": {"hashed_password": hashed(own_jupyter_password)}} if own_jupyter_password else None
        if settings:
            write(profile, ".jupyter/jupyter_server_config.json", json.dumps(settings))
        subprocess.run([sys.executable, "-m", "venv", "--without-pip", os.path.join(root, "jupyter-env")], check=True,
                       creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        return root, profile

    def upgrade(self, root, profile, *more):
        res = run_exe([self.exe, root, profile] + list(more), timeout=150)
        self.assertEqual(res.returncode, 0, res.stdout + res.stderr)
        return json.loads(res.stdout.strip().splitlines()[-1])

    def read(self, root, rel):
        with open(os.path.join(root, *rel.split("/")), encoding="utf-8-sig") as fh:
            return fh.read()

    def password_works(self, root, password):
        stored = json.loads(self.read(root, "MuseBridge/JupyterConfig/jupyter_server_config.json"))
        return stored["IdentityProvider"]["hashed_password"] == hashed(password) == stored["PasswordIdentityProvider"]["hashed_password"]

    def check_clean(self, root, profile, result):
        with open(repo("specs", "install-manifest.json"), encoding="utf-8") as fh:
            self.assertIn("PairingServer.cs", json.load(fh)["tray_sources"])
        here = {os.path.relpath(os.path.join(d, f), root).replace("\\", "/") for d, _, fs in os.walk(root) for f in fs}
        here = {f for f in here if not f.startswith("jupyter-env/")}
        expected = {f for f in self.payload_names()} | {
            "MuseBridge/build-commit.txt", "MuseBridge/JupyterConfig/jupyter_server_config.json", "MuseBridge/JupyterConfig/jupyter_server_config.py",
            "jupyter/config.json", "my-notes.txt", "docs/my-own.md", "workspace/report.txt"}
        extra = {f for f in here - expected if not f.startswith("MuseBridge/Tray/")}
        self.assertEqual(extra, set(), "left over from the old version")
        self.assertEqual({f for f in here if f.startswith("MuseBridge/Tray/")} - {"MuseBridge/Tray/" + n for n in (
            "MuseBridgeTray.exe", "MuseBridgeTray.settings.json", "jupyter-password.txt", "tray.log", "install.log", "install-report.json")}, set())
        self.assertFalse(os.path.exists(os.path.join(root, ".git")))
        self.assertFalse(os.path.exists(os.path.join(root, "skills", "fix-bridge")))
        self.assertFalse(os.path.exists(os.path.join(root, "jupyter-env", "etc", "ipython", "ipython_kernel_config.py")), "the old recorder still runs")
        self.assertEqual(self.read(root, "my-notes.txt") + self.read(root, "docs/my-own.md") + self.read(root, "workspace/report.txt"), "mine\nmine\nwork\n")
        self.assertTrue(os.path.isfile(os.path.join(result["backup"], "old-version", "RunLocalMuse.bat")))
        self.assertTrue(os.path.isdir(os.path.join(result["backup"], "old-version", ".git")))

    def payload_names(self):
        with zipfile.ZipFile(os.path.join(self.tmp, "payload.zip")) as z:
            return set(z.namelist()) - {"payload-manifest.json"}

    def test_both_versions_keep_password_and_settings_and_leave_nothing_behind(self):
        for version in OLD_FILES:
            with self.subTest(version):
                root, profile = self.old_install(version, "short-old-pw", own_jupyter_password="for-my-own-notebooks")
                r = self.upgrade(root, profile)
                self.assertTrue(r["success"], r["error"])
                self.assertTrue(r["was_old"])
                self.assertFalse(r["is_old"], "an upgraded folder must not be taken for the old version again")
                self.assertEqual(r["password"], "short-old-pw")
                self.assertTrue(self.password_works(root, "short-old-pw"), "Muse would be locked out")
                self.assertEqual(r["did"], ["stop", "firewall 8899", "tasks sandbox without boot", "start 100.64.10.20:8899"])
                settings = json.loads(self.read(root, "MuseBridge/Tray/MuseBridgeTray.settings.json"))
                self.assertEqual((settings["Mode"], settings["Port"], settings["HasBootTask"], settings["MyKey"], settings["SchemaVersion"]), ("sandbox", 8899, False, "kept", 2))
                self.assertNotIn("JupyterExe", settings, "the old Python environment would still be used")
                self.check_clean(root, profile, r)
                own = json.loads(self.read(profile, ".jupyter/jupyter_server_config.json"))
                self.assertTrue(own["IdentityProvider"]["hashed_password"].startswith("sha256:"), "the user's own Jupyter settings must stay")

    def test_the_password_is_found_wherever_the_old_version_had_it(self):
        for version in OLD_FILES:
            with self.subTest(version + ", no password file"):
                root, profile = self.old_install(version, "known-to-muse", own_jupyter_password="another one", password_file=None)
                r = self.upgrade(root, profile)
                self.assertTrue(r["success"], r["error"])
                self.assertTrue(self.password_works(root, "known-to-muse"), "Muse would be locked out")
                self.assertTrue(r["without_file"])
            with self.subTest(version + ", password file in another place"):
                root, profile = self.old_install(version, "known-to-muse", password_file="elsewhere", folder="bridge")
                r = self.upgrade(root, profile)
                self.assertTrue(r["success"] and r["was_old"], r["error"])
                self.assertEqual((r["password"], r["without_file"]), ("known-to-muse", False))
                self.assertEqual(self.read(profile, "Private/muse.txt"), "known-to-muse\n", "the user's own file must stay")
            with self.subTest(version + ", outdated password file"):
                root, profile = self.old_install(version, "known-to-muse")
                write(root, "MuseBridge/Tray/jupyter-password.txt", "an earlier password\n")
                r = self.upgrade(root, profile)
                self.assertTrue(r["success"], r["error"])
                self.assertTrue(self.password_works(root, "known-to-muse"), "Muse would be locked out")
                self.assertTrue(r["without_file"])

    def test_a_failed_upgrade_leaves_the_old_version_working(self):
        for version in OLD_FILES:
            with self.subTest(version):
                root, profile = self.old_install(version, "known-to-muse", password_file="elsewhere")
                before = self.read(root, "MuseBridge/Tray/MuseBridgeTray.settings.json"), self.read(root, "jupyter/config.json")
                r = self.upgrade(root, profile, "fail=start 100.64.10.20:8899")
                self.assertEqual((r["success"], r["rollback"], r["is_old"]), (False, "done", True), r["error"])
                self.assertEqual((self.read(root, "MuseBridge/Tray/MuseBridgeTray.settings.json"), self.read(root, "jupyter/config.json")), before)
                self.assertEqual(self.read(root, "MuseBridge/Tray/MuseBridgeTray.exe"), "old program")
                self.assertTrue(os.path.isfile(os.path.join(root, "RunLocalMuse.bat")))
                self.assertFalse(os.path.exists(os.path.join(root, "MuseBridge", "Tray", "jupyter-password.txt")))
                if version == "2026-12-25":
                    # The user changes the password in the old version, then tries the upgrade again.
                    write(root, "MuseBridge/Tray/jupyter-home/config/jupyter_server_config.json", json.dumps({"IdentityProvider": {"hashed_password": hashed("changed since")}}))
                    write(profile, "Private/muse.txt", "changed since\n")
                    r = self.upgrade(root, profile)
                    self.assertTrue(r["success"], r["error"])
                    self.assertTrue(self.password_works(root, "changed since"))
                    self.check_clean(root, profile, r)


_spec = importlib.util.spec_from_file_location("retire_old_version", repo("scripts", "retire-old-version.py"))
retire = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(retire)


class SharedJupyterFolderTests(unittest.TestCase):
    """2026-12-23 kept the bridge's password in the user's own .jupyter folder. Only that one entry may go, and
    only when it cannot belong to a Jupyter of the user."""

    def setUp(self):
        self.tmp = os.path.realpath(tempfile.mkdtemp(prefix="muse_retire_"))
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.root, self.profile, self.backup = (os.path.join(self.tmp, n) for n in ("MuseForWindows", "alice", "backup"))
        os.makedirs(self.backup)
        os.makedirs(self.profile)
        self.said = []
        patcher = unittest.mock.patch.object(retire, "registered_pythons", lambda sid: [])
        patcher.start()
        self.addCleanup(patcher.stop)
        everybody = unittest.mock.patch.dict(os.environ, {"ProgramData": os.path.join(self.tmp, "ProgramData")})
        everybody.start()
        self.addCleanup(everybody.stop)

    def env(self):
        write(self.root, "jupyter-env/pyvenv.cfg", "home = x\n")
        time.sleep(0.05)  # So the order of creation is certain.

    def shared(self, settings, password="bridge"):
        write(self.root, "MuseBridge/JupyterConfig/jupyter_server_config.json", json.dumps({"IdentityProvider": {"hashed_password": hashed("bridge"), "token": ""}}))
        write(self.profile, ".jupyter/jupyter_server_config.json", json.dumps(dict(settings, IdentityProvider={"hashed_password": hashed(password)}), indent=2))
        write(self.profile, ".jupyter/migrated", "2026-12-23")
        write(self.profile, ".jupyter/lab/workspaces/default.jupyterlab-workspace", "{}")

    def run_it(self):
        retire.Retirement(self.root, self.backup, self.profile, "S-1-5-21-1", self.said.append).run()
        try:
            with open(os.path.join(self.profile, ".jupyter", "jupyter_server_config.json"), encoding="utf-8") as fh:
                return json.load(fh)
        except FileNotFoundError:
            return None

    def test_the_password_of_the_bridge_goes_and_the_folder_stays(self):
        self.env()
        self.shared({})
        self.assertIsNone(self.run_it())
        self.assertEqual(sorted(os.listdir(os.path.join(self.profile, ".jupyter"))), ["lab", "migrated"])
        self.assertTrue(os.path.isfile(os.path.join(self.profile, ".jupyter", "lab", "workspaces", "default.jupyterlab-workspace")))
        with open(os.path.join(self.backup, "old-version", "user-jupyter", "jupyter_server_config.json"), encoding="utf-8") as fh:
            self.assertEqual(json.load(fh)["IdentityProvider"]["hashed_password"], hashed("bridge"))

    def test_other_settings_in_the_same_file_stay(self):
        self.env()
        self.shared({"ServerApp": {"root_dir": "D:\\筆記", "password": hashed("bridge")}, "LabApp": {"collaborative": True}})
        self.assertEqual(self.run_it(), {"ServerApp": {"root_dir": "D:\\筆記"}, "LabApp": {"collaborative": True}})

    def test_when_in_doubt_nothing_is_touched(self):
        def own_program(rel):
            return lambda: write(self.profile, rel, "x")

        def conda():
            write(self.tmp, "conda/envs/work/Scripts/jupyter-lab.exe", "x")
            write(self.profile, ".conda/environments.txt", os.path.join(self.tmp, "conda", "envs", "work") + "\n")

        for why, doubt in (
            ("another password", None),
            ("older than this installation", None),
            ("conda", conda),
            ("pip --user", own_program("AppData/Roaming/Python/Python313/Scripts/jupyter.exe")),
            ("Python of the user", own_program("AppData/Local/Programs/Python/Python313/Scripts/jupyter-notebook.exe")),
            ("pipx", own_program("pipx/venvs/jupyterlab/Scripts/jupyter-lab.exe")),
            ("uv", own_program("AppData/Roaming/uv/tools/jupyterlab/Scripts/jupyter-lab.exe")),
            ("JupyterLab Desktop", own_program("AppData/Roaming/jupyterlab-desktop/app-data.json")),
            ("own kernels", own_program("AppData/Roaming/jupyter/kernels/r/kernel.json")),
            ("own Python settings", own_program(".jupyter/jupyter_notebook_config.py")),
        ):
            with self.subTest(why):
                for folder in (self.root, self.profile, os.path.join(self.tmp, "conda")):
                    shutil.rmtree(folder, True)
                self.said.clear()
                if why.startswith("older"):
                    self.shared({"LabApp": {"x": 1}})
                    time.sleep(0.05)
                    self.env()
                else:
                    self.env()
                    self.shared({"LabApp": {"x": 1}}, "mine" if why == "another password" else "bridge")
                if doubt:
                    doubt()
                path = os.path.join(self.profile, ".jupyter", "jupyter_server_config.json")
                with open(path, "rb") as fh:
                    before = fh.read()
                self.run_it()
                with open(path, "rb") as fh:
                    self.assertEqual(fh.read(), before)
                self.assertEqual(any("left the password" in s for s in self.said), why != "another password", self.said)

    def test_only_notes_about_our_own_servers_go(self):
        self.env()
        self.shared({})
        write(self.backup, "jupyter/config.json", json.dumps({"host": "100.64.1.2"}), "utf-8-sig")
        write(self.backup, "MuseBridge/Tray/MuseBridgeTray.settings.json", json.dumps({"SandboxDir": self.root + "\\workspace"}), "utf-8-sig")
        runtime = "AppData/Roaming/jupyter/runtime/"
        for name, note in (("jpserver-1", {"root_dir": self.root + "\\workspace"}), ("jpserver-2", {"root_dir": "C:\\", "hostname": "100.64.1.2"}),
                           ("jpserver-3", {"root_dir": "D:\\notes", "hostname": "localhost"})):
            write(self.profile, runtime + name + ".json", json.dumps(note))
            write(self.profile, runtime + name + "-open.html", "x")
        write(self.profile, runtime + "kernel-abc.json", "{}")
        self.run_it()
        self.assertEqual(sorted(os.listdir(os.path.join(self.profile, *runtime.strip("/").split("/")))), ["jpserver-3-open.html", "jpserver-3.json", "kernel-abc.json"])

    def test_a_password_file_elsewhere_in_our_folder_goes_too(self):
        self.env()
        self.shared({}, "mine")
        inside, outside = write(self.root, "jupyter/my-password.txt", "x"), write(self.profile, "Private/pw.txt", "x")
        for path, stays in ((inside, False), (outside, True)):
            write(self.backup, "jupyter/config.json", json.dumps({"password_file": path}))
            self.run_it()
            self.assertEqual(os.path.exists(path), stays, path)
        self.assertTrue(os.path.isfile(os.path.join(self.backup, "old-version", "jupyter", "my-password.txt")))

    def test_it_refuses_to_run_too_early_or_into_the_same_folder(self):
        for backup, ready in ((self.backup, False), (os.path.join(self.root, "backup"), True)):
            os.makedirs(backup, exist_ok=True)
            write(self.root, "RunLocalMuse.bat", "x")
            if ready:
                self.shared({})
            res = subprocess.run([sys.executable, repo("scripts", "retire-old-version.py"), "--install-root", self.root, "--backup", backup],
                                 capture_output=True, text=True, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            self.assertEqual(res.returncode, 2, res.stdout + res.stderr)
            self.assertTrue(os.path.isfile(os.path.join(self.root, "RunLocalMuse.bat")))


if __name__ == "__main__":
    unittest.main()
