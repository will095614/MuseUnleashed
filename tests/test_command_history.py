#!/usr/bin/env python3
"""Tests for the command history: masking rules (Python and C#), the log writer, the C# reader,
and an end-to-end run against a real JupyterLab server when one is available."""
import http.cookiejar
import json
import os
import shutil
import socket
import subprocess
import sys
import tempfile
import time
import unittest
import urllib.request
import uuid
from unittest import mock

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CONFIG_SRC = os.path.join(REPO_ROOT, "MuseBridge", "JupyterConfig")
sys.path.insert(0, CONFIG_SRC)
import build_jupyter_config  # noqa: E402
import command_log  # noqa: E402
import text_mask  # noqa: E402

sys.path.insert(0, os.path.join(REPO_ROOT, "jupyter"))
import driver  # noqa: E402

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cs_tools import HAS_CSC, NO_WIN, compile_cs, repo, write_cs  # noqa: E402


S = "Zq7-Secret_Value.99"  # must never survive masking
PEM = "-----BEGIN RSA " + "PRIVATE KEY-----\nMIIE" + "A" * 40 + "\n-----END RSA " + "PRIVATE KEY-----"

# (text, what must still be readable)
MUST_HIDE = [
    ('password = "%s"' % S, "password"),
    ("password='%s'" % S, "password"),
    ("DB_PASSWORD=%s python run.py" % S, "python run.py"),
    ("$env:API_KEY = '%s'; Get-Date" % S, "Get-Date"),
    ("[string]$Password = \"%s\"" % S, "$Password"),
    ("if ($Password -eq '%s') { exit }" % S, "exit"),
    ("if token == '%s': pass" % S, "pass"),
    ('token: str = "%s"' % S, "token"),
    ('{"client_secret": "%s", "id": 7}' % S, '"id": 7'),
    ("client-secret: %s\nuser: bob" % S, "user: bob"),
    ("tool --password %s --verbose" % S, "--verbose"),
    ("tool --access-token '%s'" % S, "tool"),
    ("tool.exe /password %s /quiet" % S, "/quiet"),
    ("Connect-Thing -Token %s -Name x" % S, "-Name x"),
    ('subprocess.run(["tool", "--password", "%s", "-v"])' % S, '"-v"'),
    ("curl -H 'Authorization: Bearer %s' https://x.test/a" % S, "https://x.test/a"),
    ('headers = {"Authorization": "Basic %s"}' % S.replace(".", ""), "headers"),
    ("curl -u bob:%s https://x.test" % S, "https://x.test"),
    ("git clone https://bob:%s@x.test/r.git" % S, "x.test/r.git"),
    ("git clone https://%s@x.test/r.git" % ("a1" * 14), "x.test/r.git"),
    ("ConvertTo-SecureString '%s' -AsPlainText -Force" % S, "-AsPlainText"),
    ("ConvertTo-SecureString -String \"%s\" -Force" % S, "-Force"),
    ("setx MY_API_KEY %s" % S, "setx MY_API_KEY"),
    ("net user bob %s /add" % S, "/add"),
    ("schtasks /create /ru bob /rp %s /tn t" % S, "/tn t"),
    ("tailscale up --auth-key=tskey-auth-" + "kAbCdEf12345-XyZ", "tailscale up"),
    ("echo ghp_" + "A1b2C3d4" * 5, "echo"),
    ("x = 'github_pat_" + "A1b2C3d4_" * 4 + "'", "x ="),
    ("key sk-" + "ant-api03-" + "A1b2" * 8, "key"),
    ("AKIA" + "ABCDEFGH12345678 here", "here"),
    ("jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0." + "dBjftJeZ4CVPmB92K27uhbUJU1p1r_wW1", "jwt"),
    ("argon2:$argon2id$v=19$m=10240,t=10,p=8$c2FsdA$" + "aGFzaGhhc2g done", "done"),
    (PEM + "\nafter", "after"),
    (PEM.split("-----END")[0], ""),
]

# Ordinary code that has to stay exactly as it was.
MUST_KEEP = [
    "print('hello 中文')",
    "password = getpass.getpass()",
    'token = os.environ["MY_TOKEN"]',
    "tokenizer = AutoTokenizer.from_pretrained('x')",
    "max_tokens: 4096",
    'parser.add_argument("--password-stdin", action="store_true")',
    "Get-ChildItem C:\\Users -Recurse | Where-Object { $_.Length -gt 1MB }",
    "git clone https://github.com/will095614/MuseUnleashed.git",
    "ssh git@github.com",
    "type docs/password notes.txt",
    'token = ""',
    "for i in range(10):\n    print(i)\n",
    "python -u script.py --user bob",
]


class MaskingTests(unittest.TestCase):
    def test_python_hides_secrets_and_keeps_the_rest(self):
        for text, keep in MUST_HIDE:
            out = text_mask.mask_secrets(text)
            self.assertNotEqual(out, text, "nothing was masked in %r" % text)
            self.assertNotIn(S, out, "secret survived in %r" % out)
            self.assertIn(keep, out, "useful text was lost: %r" % out)
            self.assertEqual(text_mask.mask_secrets(out), out, "masking twice must change nothing: %r" % out)
        for prefix in ("A1b2C3d4", "a1a1a1a1", "MIIE", "kAbCdEf", "ABCDEFGH12", "dBjftJeZ", "aGFzaGhh"):
            for text, _ in MUST_HIDE:
                self.assertNotIn(prefix, text_mask.mask_secrets(text))

    def test_python_keeps_ordinary_code(self):
        for text in MUST_KEEP:
            self.assertEqual(text_mask.mask_secrets(text), text)

    def test_masking_stays_fast_on_hostile_input(self):
        n = 256 * 1024
        for unit in ("a-", "://", "password", "token=", "\"\\", "-token ", "eyJaaaaaaaaa.", "$argon2id$", " -u x:", "--a-"):
            text = (unit * (n // len(unit) + 1))[:n]
            t = time.perf_counter()
            text_mask.mask_secrets(text)
            self.assertLess(time.perf_counter() - t, 3.0, "masking is too slow for %r" % unit)

    @unittest.skipUnless(HAS_CSC, "Windows + csc.exe required")
    def test_csharp_masks_exactly_like_python(self):
        tmp = tempfile.mkdtemp(prefix="muse_mask_test_")
        self.addCleanup(shutil.rmtree, tmp, True)
        src = write_cs(os.path.join(tmp, "MaskDriver.cs"), r'''using System; using System.Collections; using System.IO; using System.Text; using System.Web.Script.Serialization;
static class MaskDriver { static void Main(string[] a) {
  JavaScriptSerializer ser = new JavaScriptSerializer(); ser.MaxJsonLength = int.MaxValue;
  ArrayList list = ser.Deserialize<ArrayList>(File.ReadAllText(a[0], Encoding.UTF8)); ArrayList done = new ArrayList();
  foreach (object o in list) done.Add(MuseUi.TextMask.Mask((string)o));
  File.WriteAllText(a[1], ser.Serialize(done), new UTF8Encoding(false)); } }''')
        exe = compile_cs(os.path.join(tmp, "MaskDriver.exe"), [repo("MuseBridge", "TextMask.cs"), src])
        samples = [t for t, _ in MUST_HIDE] + MUST_KEEP
        with open(os.path.join(tmp, "in.json"), "w", encoding="utf-8") as f:
            json.dump(samples, f, ensure_ascii=False)
        r = subprocess.run([exe, os.path.join(tmp, "in.json"), os.path.join(tmp, "out.json")],
                           capture_output=True, text=True, creationflags=NO_WIN, timeout=60)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        with open(os.path.join(tmp, "out.json"), "r", encoding="utf-8") as f:
            got = json.load(f)
        for text, cs in zip(samples, got):
            self.assertEqual(cs, text_mask.mask_secrets(text), "C# and Python disagree on %r" % text)


class WriterTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="muse_cmdlog_test_")
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.dir = os.path.join(self.tmp, "CommandLog")
        os.makedirs(self.dir)

    def _records(self, name=command_log.LOG_NAME):
        with open(os.path.join(self.dir, name), "r", encoding="utf-8") as f:
            return [json.loads(line) for line in f]

    def _status(self):
        with open(os.path.join(self.dir, command_log.STATUS_NAME), "r", encoding="utf-8") as f:
            return json.load(f)

    def test_records_code_exactly_and_masks_before_writing(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        code = 'print("一行")\n\tif x:\r\n  pass\u2028 "引號" \\ end'
        w.command_started("m1", "k1", "100.64.0.9", code, {})
        w.command_started("m2", "k1", "100.64.0.9", "login(password='%s')" % S, {"a": "token='%s'" % S})
        w.command_finished("m1", "ok", None, 1.25)
        recs = self._records()
        self.assertEqual(recs[0]["code"], code)
        self.assertEqual(recs[0]["client"], "100.64.0.9")
        self.assertNotIn("expressions", recs[0])
        self.assertEqual(recs[2], {"v": 1, "event": "end", "id": "m1", "time": recs[2]["time"], "status": "ok", "ms": 1250})
        with open(w.path, "rb") as f:
            self.assertNotIn(S.encode(), f.read(), "a secret reached the disk")
        self.assertEqual(self._status()["state"], "recording")
        self.assertEqual(self._status()["pid"], os.getpid())

    def test_long_code_is_cut_and_marked_without_leaking_a_split_secret(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        head = "x" * (command_log.MAX_CODE_CHARS - 20)
        code = head + "\npassword = '" + S * 400 + "'\n" + "y" * 5000
        w.command_started("m1", "k1", "", code)
        rec = self._records()[0]
        self.assertEqual(rec["truncated_from"], len(code))
        self.assertLessEqual(len(rec["code"]), command_log.MAX_CODE_CHARS)
        self.assertNotIn(S[:8], rec["code"])

    def test_rotation_keeps_the_newest_three_files(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        original = command_log.MAX_FILE_BYTES
        command_log.MAX_FILE_BYTES = 2000
        try:
            for i in range(60):
                w.command_started("m%d" % i, "k", "", "print(%d)" % i)
        finally:
            command_log.MAX_FILE_BYTES = original
        names = sorted(n for n in os.listdir(self.dir) if n.endswith(".jsonl"))
        self.assertEqual(names, ["commands.1.jsonl", "commands.2.jsonl", "commands.jsonl"])
        for n in names:
            self.assertLessEqual(os.path.getsize(os.path.join(self.dir, n)), 2000)
        self.assertEqual(self._records()[-1]["id"], "m59")
        ids = [r["id"] for n in ("commands.2.jsonl", "commands.1.jsonl", "commands.jsonl") for r in self._records(n)]
        self.assertEqual(ids, ["m%d" % i for i in range(60 - len(ids), 60)], "order or continuity broken")

    def test_problems_are_reported_and_recovery_is_noticed(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        w.problem(OSError("disk full, password=%s" % S))
        self.assertEqual(self._status()["state"], "error")
        self.assertIn("disk full", self._status()["error"])
        self.assertNotIn(S, self._status()["error"])
        w.command_started("m1", "k", "", "1")
        self.assertEqual(self._status()["state"], "recording")

    def test_a_full_disk_never_leaves_a_healthy_looking_status(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        full = OSError(28, "No space left on device")
        with mock.patch.object(w, "_write_status", side_effect=full):
            w.problem(full)
        self.assertFalse(os.path.exists(os.path.join(self.dir, command_log.STATUS_NAME)))
        w.command_started("m1", "k", "", "1")
        self.assertEqual(self._status()["state"], "recording")

    def test_missing_folder_is_an_error_and_is_never_created(self):
        shutil.rmtree(self.dir)
        w = command_log.CommandLogWriter(self.dir)
        with self.assertRaises(FileNotFoundError):
            w.begin()
        w.problem(FileNotFoundError("x"))
        self.assertFalse(os.path.exists(self.dir), "the recorder must not create a folder without the strict ACL")

    def test_generated_config_wires_the_recorder_and_fails_open(self):
        cfg = os.path.join(self.tmp, "JupyterConfig")
        h = build_jupyter_config.hash_jupyter_password("ValidRandomPasswordAtLeast32Chars!!")
        for mode in ("full", "sandbox"):
            build_jupyter_config.build_config(cfg, mode=mode, hashed_password=h)
            with open(os.path.join(cfg, "jupyter_server_config.py"), "r", encoding="utf-8") as f:
                text = f.read()
            compile(text, "jupyter_server_config.py", "exec")
            self.assertIn("command_log.install(_cfg_dir)", text)
            self.assertLess(text.index("try:"), text.index("import command_log"))
            self.assertIn("except Exception as _exc", text)


@unittest.skipUnless(HAS_CSC, "Windows + csc.exe required")
class ReaderTests(unittest.TestCase):
    """The Companion App's reader (C#) against files written by the real writer (Python)."""

    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.mkdtemp(prefix="muse_cmdread_test_")
        src = write_cs(os.path.join(cls.tmp, "ReadDriver.cs"), r'''using System; using System.Collections.Generic; using System.IO; using System.Text; using System.Web.Script.Serialization;
namespace MuseBridgeTray { static class ReadDriver { static int Main(string[] a) {
  Console.OutputEncoding = new UTF8Encoding(false);
  if (a[0] == "clear") { CommandHistory.Clear(a[1]); return 0; }
  RecorderState st = CommandHistory.GetState(a[1], a[2] == "up");
  List<object> rows = new List<object>();
  if (st.Health != RecorderHealth.FolderMissing) foreach (CommandEntry e in CommandHistory.Load(a[1], st))
    rows.Add(new Dictionary<string, object> { { "id", e.Id }, { "code", e.Code }, { "status", e.Status }, { "ms", e.Milliseconds },
      { "summary", e.Summary }, { "cut", e.TruncatedFrom }, { "failed", e.Failed }, { "client", e.Client } });
  JavaScriptSerializer ser = new JavaScriptSerializer(); ser.MaxJsonLength = int.MaxValue;
  Console.WriteLine(ser.Serialize(new Dictionary<string, object> { { "health", st.Health.ToString() }, { "detail", st.Detail }, { "rows", rows } }));
  return 0; } } }''')
        cls.exe = compile_cs(os.path.join(cls.tmp, "ReadDriver.exe"), [repo("MuseBridge", "CommandHistory.cs"), src])

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.tmp, ignore_errors=True)

    def setUp(self):
        self.dir = os.path.join(self.tmp, uuid.uuid4().hex)
        os.makedirs(self.dir)

    def _run(self, *args):
        r = subprocess.run([self.exe] + list(args), capture_output=True, text=True, encoding="utf-8",
                           creationflags=NO_WIN, timeout=60)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        return json.loads(r.stdout) if r.stdout.strip() else None

    def test_reads_newest_first_with_results_and_survives_damage(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        w.command_started("a", "k", "100.64.0.9", "import os\n# note\nprint('中文')")
        w.command_finished("a", "ok", None, 0.5)
        w.command_started("b", "k", "", "1/0")
        w.command_finished("b", "error", "ZeroDivisionError", 0.01)
        with open(w.path, "ab") as f:
            f.write(b'{"event":"start","id":"broken\n\nnot json at all\n[]\n"x"\n')
        w.command_started("c", "k", "", "time.sleep(99)")
        got = self._run("read", self.dir, "down")
        self.assertEqual(got["health"], "Recording")
        self.assertEqual([r["id"] for r in got["rows"]], ["c", "b", "a"])
        self.assertEqual([r["status"] for r in got["rows"]], ["running", "error", "ok"])
        self.assertEqual([r["failed"] for r in got["rows"]], [False, True, False])
        self.assertEqual(got["rows"][2]["summary"], "print('中文')")
        self.assertEqual(got["rows"][2]["ms"], 500)

    def test_result_is_found_across_a_rotation_and_old_runs_are_not_shown_as_running(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        w.command_started("old", "k", "", "forever()")
        w.command_started("cross", "k", "", "print(1)")
        w._rotate()
        w.command_finished("cross", "ok", None, 2)
        time.sleep(0.02)
        again = command_log.CommandLogWriter(self.dir)
        again.begin()
        again.command_started("new", "k", "", "print(2)")
        got = {r["id"]: r["status"] for r in self._run("read", self.dir, "down")["rows"]}
        self.assertEqual(got, {"new": "running", "cross": "ok", "old": "unknown"})

    def test_health_states_and_clear(self):
        self.assertEqual(self._run("read", self.dir + "-none", "up")["health"], "FolderMissing")
        self.assertEqual(self._run("read", self.dir, "up")["health"], "NotStarted")
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        w.command_started("a", "k", "", "1")
        w._rotate()
        w.command_started("b", "k", "", "2")
        self.assertEqual(self._run("read", self.dir, "up")["health"], "Recording")
        w.problem(OSError("disk full"))
        got = self._run("read", self.dir, "up")
        self.assertEqual(got["health"], "Error")
        self.assertIn("disk full", got["detail"])
        self._run("clear", self.dir)
        self.assertEqual([n for n in os.listdir(self.dir) if n.endswith(".jsonl")], [])
        # A status file left behind by a server that is gone must not look healthy, not even when another
        # Python program (here: this test) got the same process number later.
        for pid in (4, os.getpid()):
            with open(os.path.join(self.dir, command_log.STATUS_NAME), "w", encoding="utf-8") as f:
                json.dump({"state": "recording", "pid": pid, "started_at": "2026-01-01T00:00:00Z", "error": ""}, f)
            self.assertEqual(self._run("read", self.dir, "up")["health"], "NotStarted", pid)

    def test_long_commands_do_not_push_older_ones_off_the_list(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        for i in range(12):
            w.command_started("id%d" % i, "k", "", "# number %d\n" % i + "x = 1\n" * 16000)
            w.command_finished("id%d" % i, "ok", None, 0.1)
        self.assertGreater(os.path.getsize(w.path), 1024 * 1024)
        rows = self._run("read", self.dir, "down")["rows"]
        self.assertEqual([r["id"] for r in rows], ["id%d" % i for i in range(11, -1, -1)])
        self.assertEqual({r["status"] for r in rows}, {"ok"})

    def test_shows_at_most_500_and_stays_quick_with_a_full_log(self):
        w = command_log.CommandLogWriter(self.dir)
        w.begin()
        line = (json.dumps({"v": 1, "event": "start", "id": "x", "time": "2026-12-25T00:00:00.000Z", "kernel": "k",
                            "client": "", "code": "print('" + "z" * 900 + "')"}) + "\n").encode()
        with open(w.path, "ab") as f:
            f.write(line * (command_log.MAX_FILE_BYTES // len(line)))
        t = time.perf_counter()
        got = self._run("read", self.dir, "down")
        self.assertEqual(len(got["rows"]), 500)
        self.assertLess(time.perf_counter() - t, 5.0)


def _jupyter_python():
    """A Python that has JupyterLab: this one, or the one named in MUSE_TEST_JUPYTER_PYTHON."""
    for exe in (os.environ.get("MUSE_TEST_JUPYTER_PYTHON"), sys.executable):
        if not exe or not os.path.isfile(exe):
            continue
        r = subprocess.run([exe, "-c", "import jupyterlab, ipykernel, websocket"], capture_output=True, creationflags=NO_WIN)
        if r.returncode == 0:
            return exe
    return None


JUPYTER_PY = _jupyter_python()

CLIENT = r'''
import json, struct, sys, time, urllib.request, uuid, websocket
base, token = sys.argv[1], sys.argv[2]
def api(method, path, body=None):
    req = urllib.request.Request("http://%s%s?token=%s" % (base, path, token), method=method,
        data=json.dumps(body).encode() if body is not None else None)
    raw = urllib.request.urlopen(req, timeout=30).read()
    return json.loads(raw) if raw else None
V1 = "v1.kernel.websocket.jupyter.org"
kid = api("POST", "/api/kernels", {"name": "python3"})["id"]
def run(code, channel="shell", v1=False, wait=True, kind="execute_request", content=None, **extra):
    ws = websocket.create_connection("ws://%s/api/kernels/%s/channels?token=%s" % (base, kid, token), timeout=40,
        subprotocols=[V1] if v1 else None)
    mid = uuid.uuid4().hex
    header = {"msg_id": mid, "msg_type": kind, "username": "t", "session": uuid.uuid4().hex,
              "date": "2026-12-25T00:00:00Z", "version": "5.3"}
    body = content or dict({"code": code, "silent": False, "store_history": False, "user_expressions": {},
                            "allow_stdin": False}, **extra)
    if v1:
        parts = [channel.encode()] + [json.dumps(x).encode() for x in (header, {}, {}, body)]
        offsets = [8 * (len(parts) + 2)]
        for p in parts: offsets.append(offsets[-1] + len(p))
        ws.send_binary(struct.pack("<%dQ" % (len(offsets) + 1), len(offsets), *offsets) + b"".join(parts))
    else:
        ws.send(json.dumps({"header": header, "parent_header": {}, "metadata": {}, "content": body, "channel": channel}))
    out = ""
    while wait:
        raw = ws.recv()
        text = raw.decode("utf-8", "replace") if isinstance(raw, bytes) else raw
        out += text
        if "execute_reply" in text or "debug_reply" in text: break
    if not wait: time.sleep(0.6)
    ws.close()
    return mid, out
ids = {}
ids["plain"], out = run("print('中文 ok', 6*7)")
assert "42" in out, out
ids["error"], _ = run("1/0")
ids["v1"], _ = run("print('v1')", v1=True)
ids["control"], _ = run("x = 1", channel="control")
ids["silent"], _ = run("y = 2", silent=True)
ids["expr"], _ = run("z = 3", user_expressions={"q": "z + 1"})
ids["secret"], _ = run("password = 'Zq7-Secret_Value.99'")
ids["cut"], _ = run("import time; time.sleep(20)", wait=False)
api("DELETE", "/api/kernels/" + kid)
print(json.dumps(ids))
'''


@unittest.skipUnless(JUPYTER_PY, "JupyterLab, ipykernel, and websocket-client required")
class LiveJupyterTests(unittest.TestCase):
    """Runs the generated config in a real server, so a Jupyter update that breaks recording is caught."""

    def _serve(self, make_log_dir):
        tmp = tempfile.mkdtemp(prefix="muse_live_test_")
        self.addCleanup(shutil.rmtree, tmp, True)
        cfg = os.path.join(tmp, "MuseBridge", "JupyterConfig")
        shutil.copytree(CONFIG_SRC, cfg, ignore=shutil.ignore_patterns("__pycache__", "jupyter_server_config.*", "migrated"))
        build_jupyter_config.build_config(
            cfg, mode="full", hashed_password=build_jupyter_config.hash_jupyter_password("LiveTestPasswordAtLeast32Characters"))
        logs = os.path.join(tmp, "MuseBridge", "CommandLog")
        if make_log_dir:
            os.makedirs(logs)
        root = os.path.join(tmp, "root")
        os.makedirs(root)
        with socket.socket() as s:
            s.bind(("127.0.0.1", 0))
            port = s.getsockname()[1]
        env = dict(os.environ, JUPYTER_CONFIG_DIR=cfg, JUPYTER_CONFIG_PATH=cfg, JUPYTER_RUNTIME_DIR=os.path.join(tmp, "rt"),
                   JUPYTER_DATA_DIR=os.path.join(tmp, "data"), IPYTHONDIR=os.path.join(tmp, "ipy"), PYTHONUTF8="1")
        token = uuid.uuid4().hex
        out = open(os.path.join(tmp, "server.log"), "wb")
        proc = subprocess.Popen([JUPYTER_PY, "-m", "jupyter", "lab", "--ip=127.0.0.1", "--port=%d" % port, "--no-browser",
                                 "--PasswordIdentityProvider.token=" + token, "--ServerApp.root_dir=" + root],
                                env=env, stdout=out, stderr=subprocess.STDOUT, creationflags=NO_WIN)

        def stop():
            try:
                req = urllib.request.Request("http://127.0.0.1:%d/api/shutdown?token=%s" % (port, token), method="POST", data=b"")
                urllib.request.urlopen(req, timeout=10).read()
                proc.wait(20)
            except Exception:
                proc.kill()
                proc.wait(10)
            out.close()

        self.addCleanup(stop)
        base = "127.0.0.1:%d" % port
        for _ in range(120):
            try:
                urllib.request.urlopen("http://%s/api?token=%s" % (base, token), timeout=2).read()
                break
            except Exception:
                self.assertIsNone(proc.poll(), "Jupyter exited early; see %s" % out.name)
                time.sleep(0.25)
        else:
            self.fail("Jupyter did not start")
        client = os.path.join(tmp, "client.py")
        with open(client, "w", encoding="utf-8") as f:
            f.write(CLIENT)
        r = subprocess.run([JUPYTER_PY, client, base, token], capture_output=True, text=True, encoding="utf-8",
                           env=env, creationflags=NO_WIN, timeout=120)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.address, self.token = "http://" + base, token
        return logs, json.loads(r.stdout.strip().splitlines()[-1])

    def _use_files(self):
        """The file functions that Muse uses, with names as they are common on a Chinese PC."""
        opener, cj = urllib.request.build_opener(), http.cookiejar.CookieJar()
        opener.addheaders = [("Authorization", "token " + self.token)]
        with mock.patch.object(driver, "_validate_base_url", lambda b: b):
            for name in ("my file.txt", "\u5831\u544a 100%.txt"):
                driver.api_put_text(opener, cj, name, "one", base=self.address)
                text, _, sha = driver.api_get_with_meta(opener, cj, name, base=self.address)
                self.assertEqual(text, "one")
                driver.api_put_text_checked(opener, cj, name, "two", expected_sha256=sha, base=self.address)
                local = os.path.join(tempfile.gettempdir(), "muse_%s.txt" % uuid.uuid4().hex)
                self.addCleanup(os.remove, local)
                self.assertEqual(driver.api_download_file(opener, cj, name, local, base=self.address)["bytes"], 3)
                driver.api_upload_file(opener, cj, local, "copy of " + name, base=self.address)

    def test_every_way_of_running_code_is_recorded(self):
        logs, ids = self._serve(True)
        time.sleep(0.5)
        with open(os.path.join(logs, command_log.LOG_NAME), "r", encoding="utf-8") as f:
            text = f.read()
        self.assertNotIn(S, text)
        recs = [json.loads(line) for line in text.splitlines()]
        starts = {r["id"]: r for r in recs if r["event"] == "start"}
        ends = {r["id"]: r for r in recs if r["event"] == "end"}
        self.assertEqual(set(starts), set(ids.values()), "a command was missed or recorded twice")
        self.assertEqual(starts[ids["plain"]]["code"], "print('中文 ok', 6*7)")
        self.assertEqual(starts[ids["plain"]]["client"], "127.0.0.1")
        self.assertIn("z + 1", starts[ids["expr"]]["expressions"])
        self.assertEqual(ends[ids["error"]]["error"], "ZeroDivisionError")
        for name in ("plain", "v1", "control", "silent", "expr", "secret"):
            self.assertEqual(ends[ids[name]]["status"], "ok", name)
        self.assertIn(ends[ids["cut"]]["status"], ("disconnected", "kernel_closed"))
        self._use_files()

    def test_muse_keeps_working_when_recording_cannot_start(self):
        logs, ids = self._serve(False)
        self.assertEqual(len(ids), 8, "commands must run even though nothing can be recorded")
        self.assertFalse(os.path.exists(logs))


if __name__ == "__main__":
    unittest.main()
