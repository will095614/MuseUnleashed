#!/usr/bin/env python3
"""Isolated unit and negative tests for SandboxContentsManager, isolated
JupyterConfig builder, scripts/check-all.py, and google-pack/call_init_runner.py."""
import contextlib
import http.server
import importlib.util
import io
import json
import os
import platform
import shutil
import socketserver
import subprocess
import sys
import tempfile
import threading
import unittest
from unittest import mock

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(REPO_ROOT, "MuseBridge", "JupyterConfig"))
sys.path.insert(0, os.path.join(REPO_ROOT, "google-pack"))

import sandbox_contents  # noqa: E402
import build_jupyter_config  # noqa: E402
import call_init_runner  # noqa: E402
import call_init_pc  # noqa: E402

_ca_spec = importlib.util.spec_from_file_location(
    "check_all", os.path.join(REPO_ROOT, "scripts", "check-all.py")
)
check_all = importlib.util.module_from_spec(_ca_spec)
_ca_spec.loader.exec_module(check_all)


class SandboxContentsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="muse_sb_test_")
        self.sb = os.path.join(self.tmp, "sandbox")
        self.outside = os.path.join(self.tmp, "outside_secret")
        os.makedirs(self.sb)
        os.makedirs(self.outside)
        with open(os.path.join(self.sb, "ok.txt"), "w", encoding="utf-8") as fh:
            fh.write("inside")
        with open(os.path.join(self.outside, "secret.txt"), "w", encoding="utf-8") as fh:
            fh.write("outside")

    def tearDown(self):
        # Remove junction safely before rmtree so outside dir isn't affected
        junc = os.path.join(self.sb, "escape_junction")
        if os.path.exists(junc) and platform.system() == "Windows":
            subprocess.run(
                ["cmd.exe", "/c", "rmdir", junc],
                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
                capture_output=True,
            )
        shutil.rmtree(self.tmp, ignore_errors=True)

    def test_allows_normal_paths_inside_sandbox(self):
        ok, reason = sandbox_contents.is_path_within_root(self.sb, os.path.join(self.sb, "ok.txt"))
        self.assertTrue(ok, reason)
        sandbox_contents.assert_path_within_root(self.sb, os.path.join(self.sb, "sub", "new.txt"))

    def test_blocks_dotdot_traversal(self):
        ok, _ = sandbox_contents.is_path_within_root(
            self.sb, os.path.join(self.sb, "..", "outside_secret", "secret.txt")
        )
        self.assertFalse(ok)
        with self.assertRaises(PermissionError):
            sandbox_contents.assert_path_within_root(
                self.sb, os.path.join(self.sb, "..", "outside_secret", "secret.txt")
            )

    @unittest.skipUnless(platform.system() == "Windows", "NTFS junction test requires Windows")
    def test_blocks_real_windows_ntfs_junction_escape(self):
        junc = os.path.join(self.sb, "escape_junction")
        res = subprocess.run(
            ["cmd.exe", "/c", "mklink", "/J", junc, self.outside],
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
            capture_output=True,
        )
        self.assertEqual(
            res.returncode, 0,
            "mklink /J failed: %r %r" % (res.stdout, res.stderr),
        )

        # Both reading an existing file and writing a new file through the junction must fail
        ok_read, _ = sandbox_contents.is_path_within_root(self.sb, os.path.join(junc, "secret.txt"))
        self.assertFalse(ok_read)
        ok_new, _ = sandbox_contents.is_path_within_root(self.sb, os.path.join(junc, "new_file.txt"))
        self.assertFalse(ok_new)


class IsolatedJupyterConfigTests(unittest.TestCase):
    def test_build_full_and_sandbox_isolated_config(self):
        tmp = tempfile.mkdtemp(prefix="muse_jcfg_")
        try:
            pw = "AbCdEfGh1234567890!@#$%^&*()-_=+XyZ"
            h = build_jupyter_config.hash_jupyter_password(pw)
            self.assertTrue(build_jupyter_config.verify_jupyter_password(h, pw))
            self.assertFalse(build_jupyter_config.verify_jupyter_password(h, "wrong-password"))

            # Full mode
            full_dir = os.path.join(tmp, "full_cfg")
            build_jupyter_config.build_config(full_dir, mode="full", hashed_password=h)
            self.assertEqual(check_all._evaluate_isolated_jupyter_config(full_dir, "full"), [])

            # Sandbox mode wires SandboxContentsManager
            sb_dir = os.path.join(tmp, "sb_cfg")
            build_jupyter_config.build_config(sb_dir, mode="sandbox", hashed_password=h)
            self.assertEqual(check_all._evaluate_isolated_jupyter_config(sb_dir, "sandbox"), [])

            # Negative: enabling terminals or setting token fails check-all
            jp = os.path.join(sb_dir, "jupyter_server_config.json")
            with open(jp, "r", encoding="utf-8") as fh:
                data = json.load(fh)
            data["ServerApp"]["terminals_enabled"] = True
            data["IdentityProvider"]["token"] = "backdoor-token"
            with open(jp, "w", encoding="utf-8") as fh:
                json.dump(data, fh)
            probs = check_all._evaluate_isolated_jupyter_config(sb_dir, "sandbox")
            self.assertGreaterEqual(len(probs), 2)
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_import_legacy_serverapp_and_identity_provider_hash_without_plaintext(self):
        tmp = tempfile.mkdtemp(prefix="muse_jcfg_imp_")
        try:
            pw = "LegacyShortPw99!"
            h = build_jupyter_config.hash_jupyter_password(pw)

            # 1. Legacy ServerApp.password imported via CLI --import-hash-from without plaintext
            legacy_sa = os.path.join(tmp, "legacy_serverapp.json")
            with open(legacy_sa, "w", encoding="utf-8") as fh:
                json.dump({"ServerApp": {"password": h}}, fh)
            iso_dir1 = os.path.join(tmp, "iso_sa")
            builder_py = os.path.join(REPO_ROOT, "MuseBridge", "JupyterConfig", "build_jupyter_config.py")
            res1 = subprocess.run(
                [sys.executable, builder_py, "--config-dir", iso_dir1, "--mode", "full", "--import-hash-from", legacy_sa],
                capture_output=True, text=True,
                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0) if os.name == "nt" else 0,
                timeout=30,
            )
            self.assertEqual(res1.returncode, 0, res1.stderr)
            with open(os.path.join(iso_dir1, "jupyter_server_config.json"), "r", encoding="utf-8") as fh:
                out1 = json.load(fh)
            stored1 = out1["IdentityProvider"]["hashed_password"]
            self.assertEqual(stored1, h)
            self.assertTrue(build_jupyter_config.verify_jupyter_password(stored1, pw))
            self.assertEqual(check_all._evaluate_isolated_jupyter_config(iso_dir1, "full"), [])

            # 2. Modern IdentityProvider.hashed_password imported via --preserve-hash fallback to --import-hash-from
            legacy_idp = os.path.join(tmp, "legacy_idp.json")
            with open(legacy_idp, "w", encoding="utf-8") as fh:
                json.dump({"IdentityProvider": {"hashed_password": h}}, fh)
            iso_dir2 = os.path.join(tmp, "iso_idp")
            res2 = subprocess.run(
                [
                    sys.executable, builder_py, "--config-dir", iso_dir2, "--mode", "sandbox",
                    "--preserve-hash", "--import-hash-from", legacy_idp,
                ],
                capture_output=True, text=True,
                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0) if os.name == "nt" else 0,
                timeout=30,
            )
            self.assertEqual(res2.returncode, 0, res2.stderr)
            with open(os.path.join(iso_dir2, "jupyter_server_config.json"), "r", encoding="utf-8") as fh:
                out2 = json.load(fh)
            stored2 = out2["IdentityProvider"]["hashed_password"]
            self.assertEqual(stored2, h)
            self.assertTrue(build_jupyter_config.verify_jupyter_password(stored2, pw))
            self.assertEqual(check_all._evaluate_isolated_jupyter_config(iso_dir2, "sandbox"), [])

            # 3. Legacy NotebookApp.password fallback + --allow-legacy-short vs strict default
            legacy_nb = os.path.join(tmp, "legacy_nb.json")
            with open(legacy_nb, "w", encoding="utf-8") as fh:
                json.dump({"NotebookApp": {"password": h}}, fh)
            self.assertEqual(build_jupyter_config.extract_hash_from_json(legacy_nb), h)

            iso_short_reject = os.path.join(tmp, "iso_short_reject")
            res_short_fail = subprocess.run(
                [sys.executable, builder_py, "--config-dir", iso_short_reject, "--mode", "full", "--password-stdin"],
                input="abc123", capture_output=True, text=True,
                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0) if os.name == "nt" else 0,
                timeout=30,
            )
            self.assertNotEqual(res_short_fail.returncode, 0)

            iso_short_ok = os.path.join(tmp, "iso_short_ok")
            res_short_ok = subprocess.run(
                [
                    sys.executable, builder_py, "--config-dir", iso_short_ok, "--mode", "full",
                    "--password-stdin", "--allow-legacy-short",
                ],
                input="abc123", capture_output=True, text=True,
                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0) if os.name == "nt" else 0,
                timeout=30,
            )
            self.assertEqual(res_short_ok.returncode, 0, res_short_ok.stderr)
            self.assertTrue(
                build_jupyter_config.verify_jupyter_password(
                    build_jupyter_config.extract_hash_from_json(os.path.join(iso_short_ok, "jupyter_server_config.json")),
                    "abc123",
                )
            )

            # 4. Negative: invalid hash prefix or empty JSON MUST fail
            bad_json = os.path.join(tmp, "bad_hash.json")
            with open(bad_json, "w", encoding="utf-8") as fh:
                json.dump({"ServerApp": {"password": "plaintext:not-a-valid-hash"}}, fh)
            with self.assertRaises(ValueError):
                build_jupyter_config.build_config(
                    os.path.join(tmp, "iso_bad"), mode="full",
                    preserve_existing_hash=False, import_hash_from=bad_json,
                )
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


class CheckAllEvaluatorNegativeTests(unittest.TestCase):
    def test_strict_full_vs_sandbox_acl(self):
        user_sid = "S-1-5-21-111111-222222-333333-1001"
        base_entries = [
            {"path": r"C:\MuseUnleashed", "sid": "S-1-5-18", "account": "SYSTEM", "rights_mask": 0x1F01FF, "access_type": "Allow", "inherit_only": False},
            {"path": r"C:\MuseUnleashed", "sid": "S-1-5-32-544", "account": "Administrators", "rights_mask": 0x1F01FF, "access_type": "Allow", "inherit_only": False},
            {"path": r"C:\MuseUnleashed", "sid": user_sid, "account": "PC\\user", "rights_mask": 0x1301BF, "access_type": "Allow", "inherit_only": False},
        ]
        # Full mode MUST reject regular user write (only SYSTEM + Administrators + TrustedInstaller allowed)
        full_findings = check_all._evaluate_install_folder_acl(base_entries, allowed_user_sids=[user_sid], mode="full")
        self.assertEqual(len(full_findings), 1)
        # Sandbox mode ALLOWS installing user write
        sb_findings = check_all._evaluate_install_folder_acl(base_entries, allowed_user_sids=[user_sid], mode="sandbox")
        self.assertEqual(sb_findings, [])
        # Both modes reject Everyone write
        broad = base_entries + [{"path": r"C:\MuseUnleashed", "sid": "S-1-1-0", "account": "Everyone", "rights_mask": 0x1301BF, "access_type": "Allow", "inherit_only": False}]
        self.assertGreaterEqual(len(check_all._evaluate_install_folder_acl(broad, allowed_user_sids=[user_sid], mode="sandbox")), 1)

    def test_password_file_acl_and_sandbox_separation(self):
        user_sid = "S-1-5-21-111111-222222-333333-1001"
        # Password file inside SandboxDir MUST FAIL
        findings = check_all._evaluate_password_file_acl(
            [], r"C:\MuseUnleashed\workspace\jupyter-password.txt",
            sandbox_dir=r"C:\MuseUnleashed\workspace",
            allowed_user_sids=[user_sid],
        )
        self.assertEqual(len(findings), 1)
        # World-readable password file MUST FAIL
        entries = [
            {"path": r"C:\MuseUnleashed\MuseBridge\Tray\jupyter-password.txt", "sid": "S-1-5-32-545", "account": "BUILTIN\\Users", "rights_mask": 0x1200A9, "access_type": "Allow", "inherit_only": False}
        ]
        findings2 = check_all._evaluate_password_file_acl(
            entries, r"C:\MuseUnleashed\MuseBridge\Tray\jupyter-password.txt",
            sandbox_dir=r"C:\MuseUnleashed\workspace",
            allowed_user_sids=[user_sid],
        )
        self.assertEqual(len(findings2), 1)

    def test_jupyter_config_acl_blocks_broad_group_read(self):
        user_sid = "S-1-5-21-111111-222222-333333-1001"
        other_sid = "S-1-5-21-111111-222222-333333-1002"
        jcfg_path = r"C:\MuseUnleashed\MuseBridge\JupyterConfig"
        # Full mode valid ACL: SYSTEM(F), Administrators(F), installing user(R) only
        good_entries = [
            {"path": jcfg_path, "sid": "S-1-5-18", "account": "SYSTEM", "rights_mask": 0x1F01FF, "access_type": "Allow", "inherit_only": False},
            {"path": jcfg_path, "sid": "S-1-5-32-544", "account": "Administrators", "rights_mask": 0x1F01FF, "access_type": "Allow", "inherit_only": False},
            {"path": jcfg_path, "sid": user_sid, "account": "PC\\user", "rights_mask": 0x120089, "access_type": "Allow", "inherit_only": False},
        ]
        # Must PASS both full-mode install-folder write check (no write bits on user_sid) and JupyterConfig read check
        self.assertEqual(check_all._evaluate_install_folder_acl(good_entries, allowed_user_sids=[user_sid], mode="full"), [])
        self.assertEqual(check_all._evaluate_jupyter_config_acl(good_entries, allowed_user_sids=[user_sid]), [])

        # Granting BUILTIN\Users (RX), Everyone (R), Authenticated Users (R), or another local user (R) MUST FAIL
        for bad_sid, bad_acct, mask in (
            ("S-1-5-32-545", "BUILTIN\\Users", 0x1200A9),
            ("S-1-1-0", "Everyone", 0x120089),
            ("S-1-5-11", "NT AUTHORITY\\Authenticated Users", 0x120089),
            (other_sid, "PC\\otheruser", 0x120089),
        ):
            bad_entries = good_entries + [{
                "path": jcfg_path + r"\jupyter_server_config.json",
                "sid": bad_sid,
                "account": bad_acct,
                "rights_mask": mask,
                "access_type": "Allow",
                "inherit_only": False,
            }]
            findings = check_all._evaluate_jupyter_config_acl(bad_entries, allowed_user_sids=[user_sid])
            self.assertEqual(len(findings), 1, "Expected JupyterConfig ACL violation for %s" % bad_acct)

        # The owner can change the permissions, so a folder that belongs to another account is not closed.
        owned = [dict(good_entries[0], sid=other_sid, account="PC\\otheruser", rights_mask=0xC0000, rights_text="owner")]
        self.assertEqual(len(check_all._evaluate_jupyter_config_acl(owned, allowed_user_sids=[user_sid])), 1)
        for mode in ("full", "sandbox"):
            self.assertEqual(len(check_all._evaluate_install_folder_acl(owned, allowed_user_sids=[user_sid], mode=mode)), 1, mode)

        log_finding = check_all._evaluate_jupyter_config_acl(
            [dict(good_entries[0], path="C:\\MuseUnleashed\\MuseBridge\\CommandLog", sid="S-1-5-32-545", account="BUILTIN\\Users")],
            allowed_user_sids=[user_sid])
        self.assertEqual(len(log_finding), 1)
        self.assertIn("CommandLog ACL violation", log_finding[0])
        self.assertIn("command history exposure", log_finding[0])

    def test_command_history_state_is_reported_but_never_fails(self):
        tmp = tempfile.mkdtemp(prefix="muse_history_state_")
        self.addCleanup(shutil.rmtree, tmp, True)
        config_dir = os.path.join(tmp, "MuseBridge", "JupyterConfig")
        log_dir = os.path.join(tmp, "MuseBridge", "CommandLog")
        os.makedirs(config_dir)
        self.assertEqual(check_all._command_history_state(config_dir)[0], "off")
        os.makedirs(log_dir)
        self.assertEqual(check_all._command_history_state(config_dir)[0], "not_started")

        def status(text):
            with open(os.path.join(log_dir, "recorder-status.json"), "w", encoding="utf-8") as fh:
                fh.write(text)
            return check_all._command_history_state(config_dir)

        self.assertEqual(status(json.dumps({"state": "recording", "pid": os.getpid()})), ("recording", ""))
        self.assertEqual(status(json.dumps({"state": "error", "error": "disk full"})), ("error", "disk full"))
        for broken in ("", "{", "[]", '{"state": "recording", "pid": "x"}'):
            self.assertEqual(status(broken)[0], "error", broken)
        if sys.platform == "win32":
            self.assertEqual(status(json.dumps({"state": "recording", "pid": 4}))[0], "not_started")

    def test_steps_are_reported_for_a_progress_bar_only_when_asked(self):
        checks = ("check_tailscale", "check_jupyter", "check_tray", "check_kernels", "check_agy", "check_hidden_window_audit")
        runner = check_all.HealthRunner(install_root=tempfile.gettempdir(), config_path="missing.json", json_mode=True)
        for asked, expected in (("1", ["PROGRESS %d/6" % n for n in range(1, 7)]), ("", [])):
            out, err = io.StringIO(), io.StringIO()
            with contextlib.ExitStack() as stack:
                for name in checks:
                    stack.enter_context(mock.patch.object(runner, name, return_value=None))
                stack.enter_context(mock.patch.object(check_all, "_load_config_allow_missing_pc_password", return_value=({}, False, None)))
                stack.enter_context(mock.patch.dict(os.environ, {"MUSE_CHECK_PROGRESS": asked}))
                stack.enter_context(contextlib.redirect_stdout(out))
                stack.enter_context(contextlib.redirect_stderr(err))
                self.assertEqual(runner.run(), 0)
            self.assertEqual(err.getvalue().split("\n")[:-1], expected)
            self.assertEqual(json.loads(out.getvalue())["overall"], "PASS")

    def test_deleted_pc_password_file_windows_vs_non_windows_and_negative_cases(self):
        tmp = tempfile.mkdtemp(prefix="muse_delpw_")
        cfg_dir = os.path.join(tmp, "MuseBridge", "JupyterConfig")
        jup_dir = os.path.join(tmp, "jupyter")
        os.makedirs(cfg_dir, exist_ok=True)
        os.makedirs(jup_dir, exist_ok=True)

        # Real local HTTP server serving /login -> 200 (or 500 when toggled)
        login_status = [200]

        class _LoginHandler(http.server.BaseHTTPRequestHandler):
            def log_message(self, *args):
                return

            def do_GET(self):
                if self.path == "/login":
                    self.send_response(login_status[0])
                    self.send_header("Content-Length", "2")
                    self.send_header("Connection", "close")
                    self.end_headers()
                    self.wfile.write(b"ok")
                else:
                    self.send_response(404)
                    self.end_headers()

        class _Srv(socketserver.ThreadingMixIn, http.server.HTTPServer):
            daemon_threads = True

        srv = _Srv(("127.0.0.1", 0), _LoginHandler)
        srv_port = srv.server_address[1]
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()

        orig_platform_system = check_all.platform.system
        orig_run_headless = check_all._run_headless
        orig_probe = check_all._probe_login_http_200
        try:
            pw_hash = build_jupyter_config.hash_jupyter_password("ValidRandomPasswordAtLeast32Chars!!")
            build_jupyter_config.build_config(cfg_dir, mode="full", hashed_password=pw_hash)

            missing_pw = os.path.join(tmp, "MuseBridge", "Tray", "jupyter-password.txt")
            cfg_path = os.path.join(jup_dir, "config.json")
            with open(cfg_path, "w", encoding="utf-8") as fh:
                json.dump({
                    "schema_version": 2,
                    "host": "100.64.5.6",
                    "password_file": missing_pw,
                    "ports": [srv_port],
                }, fh)

            cfg, missing_flag, err = check_all._load_config_allow_missing_pc_password(cfg_path)
            self.assertIsNone(err)
            self.assertTrue(missing_flag)
            self.assertEqual(cfg["_resolved_host"], "100.64.5.6")

            # Use real local HTTP server to test HTTP 200 vs HTTP 500 probe
            def _local_probe(c, timeout=5):
                c_local = dict(c)
                c_local["_resolved_host"] = "127.0.0.1"
                orig_val = check_all.driver.validate_host
                check_all.driver.validate_host = lambda h, source=None: h
                try:
                    return orig_probe(c_local, timeout=timeout)
                finally:
                    check_all.driver.validate_host = orig_val

            check_all._probe_login_http_200 = _local_probe

            class _FakeProc:
                def __init__(self, stdout):
                    self.returncode = 0
                    self.stdout = stdout
                    self.stderr = ""

            netstat_out = ["  TCP    100.64.5.6:%d      0.0.0.0:0              LISTENING       4321\n" % srv_port]
            check_all._run_headless = lambda *a, **kw: _FakeProc(netstat_out[0])
            check_all.platform.system = lambda: "Windows"

            # 1. Windows PC happy path: deleted password_file + valid hash + Tailnet bind + HTTP 200 /login -> Jupyter PASS, Kernels SKIP
            r_ok = check_all.HealthRunner(install_root=tmp, config_path=cfg_path, json_mode=True)
            sess = r_ok.check_jupyter(cfg)
            self.assertIsNone(sess)
            self.assertEqual(r_ok.results[0]["state"], "PASS")
            self.assertIn("removed", r_ok.results[0]["detail"].lower())
            r_ok.check_kernels(sess)
            self.assertEqual(r_ok.results[1]["state"], "SKIP")
            self.assertIn("no pc plaintext password", r_ok.results[1]["detail"].lower())

            # 2. Windows PC negative: /login returns HTTP 500 -> Jupyter FAIL
            login_status[0] = 500
            r_500 = check_all.HealthRunner(install_root=tmp, config_path=cfg_path, json_mode=True)
            r_500.check_jupyter(cfg)
            self.assertEqual(r_500.results[0]["state"], "FAIL")
            login_status[0] = 200

            # 3. Windows PC negative: listener bound to 0.0.0.0 -> Jupyter FAIL
            netstat_out[0] = "  TCP    0.0.0.0:%d         0.0.0.0:0              LISTENING       4321\n" % srv_port
            r_bind = check_all.HealthRunner(install_root=tmp, config_path=cfg_path, json_mode=True)
            r_bind.check_jupyter(cfg)
            self.assertEqual(r_bind.results[0]["state"], "FAIL")
            netstat_out[0] = "  TCP    100.64.5.6:%d      0.0.0.0:0              LISTENING       4321\n" % srv_port

            # 4. Non-Windows (cloud VM) negative: missing password_file MUST FAIL even when everything else is valid
            check_all.platform.system = lambda: "Linux"
            r_lin = check_all.HealthRunner(install_root=tmp, config_path=cfg_path, json_mode=True)
            r_lin.check_jupyter(cfg)
            self.assertEqual(r_lin.results[0]["state"], "FAIL")
            check_all.platform.system = lambda: "Windows"

            # 5. Windows PC negative: isolated config missing hashed_password -> Jupyter FAIL
            iso_json = os.path.join(cfg_dir, "jupyter_server_config.json")
            with open(iso_json, "r", encoding="utf-8") as fh:
                jdata = json.load(fh)
            jdata["IdentityProvider"]["hashed_password"] = ""
            with open(iso_json, "w", encoding="utf-8") as fh:
                json.dump(jdata, fh)
            r_nohash = check_all.HealthRunner(install_root=tmp, config_path=cfg_path, json_mode=True)
            r_nohash.check_jupyter(cfg)
            self.assertEqual(r_nohash.results[0]["state"], "FAIL")

            # 6. Malformed non-dict isolated jupyter_server_config.json returns clean FAIL (never crashes)
            with open(iso_json, "w", encoding="utf-8") as fh:
                json.dump(["not-a-dict"], fh)
            self.assertGreaterEqual(len(check_all._evaluate_isolated_jupyter_config(cfg_dir, "full")), 1)
            with open(iso_json, "w", encoding="utf-8") as fh:
                json.dump({"IdentityProvider": "bad", "ServerApp": 123}, fh)
            self.assertGreaterEqual(len(check_all._evaluate_isolated_jupyter_config(cfg_dir, "full")), 1)

            # 7. Invalid config.json (non-Tailscale host) with missing password_file MUST still fail load
            bad_cfg_path = os.path.join(jup_dir, "bad_config.json")
            with open(bad_cfg_path, "w", encoding="utf-8") as fh:
                json.dump({"schema_version": 2, "host": "192.168.1.9", "password_file": missing_pw, "ports": [8888]}, fh)
            bad_cfg, bad_miss, bad_err = check_all._load_config_allow_missing_pc_password(bad_cfg_path)
            self.assertIsNone(bad_cfg)
            self.assertFalse(bad_miss)
            self.assertIsNotNone(bad_err)
        finally:
            check_all.platform.system = orig_platform_system
            check_all._run_headless = orig_run_headless
            check_all._probe_login_http_200 = orig_probe
            srv.shutdown()
            srv.server_close()
            shutil.rmtree(tmp, ignore_errors=True)

    def test_hidden_window_audit_ignores_ide_interactive_and_catches_muse_defects(self):
        # 1. Antigravity UTF-8 wrapper mentioning MuseBridge -> ignored
        defects, notes = check_all._evaluate_hidden_window_events([
            {"app": r"C:\WINDOWS\System32\WindowsPowerShell\v1.0\powershell.exe -Command try { $OutputEncoding = [System.Text.UTF8Encoding]::new($false); Get-ScheduledTask MuseBridge* }"},
            {"app": r'powershell.exe -Command "Get-ScheduledTask MuseBridge*"'},
            {"app": r"powershell.exe -NoProfile -WindowStyle Hidden -File C:\MuseUnleashed\jupyter\wmi-run.ps1"},
            {"app": r"powershell.exe -NoProfile -File C:\MuseUnleashed\scripts\build-installer.ps1"},
        ])
        self.assertEqual(defects, [])
        self.assertEqual(notes, 4)

        # 2. Real automated Muse background script without -WindowStyle Hidden -> caught
        defects2, _ = check_all._evaluate_hidden_window_events([
            {"app": r"powershell.exe -NoProfile -File C:\MuseUnleashed\jupyter\wmi-run.ps1"},
        ])
        self.assertEqual(len(defects2), 1)

        # 3. Real automated -NonInteractive command referencing MuseBridge -> caught
        defects3, _ = check_all._evaluate_hidden_window_events([
            {"app": r'powershell.exe -NoProfile -NonInteractive -Command "Get-ScheduledTask MuseBridge-Login"'},
        ])
        self.assertEqual(len(defects3), 1)

    def test_settings_schema_fail_closed(self):
        # Schema v2 missing Mode fails closed
        _, _, _, _, _, probs = check_all._evaluate_settings_dict({"SchemaVersion": 2, "UserProfile": "C:\\Users\\x"})
        self.assertTrue(any("missing required Mode" in p for p in probs))
        # Legacy v1 missing Mode defaults to full
        mode, _, _, _, _, probs_v1 = check_all._evaluate_settings_dict({"UserProfile": "C:\\Users\\x"})
        self.assertEqual(mode, "full")
        self.assertEqual(probs_v1, [])
        # Future SchemaVersion 99 fails
        _, _, _, _, _, probs_99 = check_all._evaluate_settings_dict({"SchemaVersion": 99, "Mode": "full"})
        self.assertTrue(any("unsupported" in p for p in probs_99))

    def test_sandbox_process_elevation_fail_closed(self):
        probs_e, _ = check_all._evaluate_process_privileges("sandbox", [(100, "MuseBridgeTray", "elevated")])
        self.assertEqual(len(probs_e), 1)
        probs_ad, _ = check_all._evaluate_process_privileges("sandbox", [(100, "MuseBridgeTray", "access_denied")])
        self.assertEqual(len(probs_ad), 1)
        probs_ok, _ = check_all._evaluate_process_privileges("sandbox", [(100, "MuseBridgeTray", "limited")])
        self.assertEqual(probs_ok, [])

    def test_ipv6_and_all_interface_listeners_blocked(self):
        good_ns = "  TCP    100.64.10.20:8888      0.0.0.0:0              LISTENING       1234\n"
        self.assertEqual(check_all._evaluate_listeners_for_ports(good_ns, [8888])[0], [])

        bad_ns = (
            "  TCP    0.0.0.0:8888           0.0.0.0:0              LISTENING       1234\n"
            "  TCP    [::]:8888              [::]:0                 LISTENING       1234\n"
            "  TCP    192.168.1.5:8888       0.0.0.0:0              LISTENING       1234\n"
        )
        probs, _ = check_all._evaluate_listeners_for_ports(bad_ns, [8888])
        self.assertEqual(len(probs), 3)
        self.assertEqual(check_all._find_listener_pids_for_port(good_ns, 8888), [1234])

        # Windows translates the state, for example into two words. Established connections are no listeners.
        translated = (
            "  TCP    0.0.0.0:8888           0.0.0.0:0              ABH\u00d6REN         77\n"
            "  TCP    100.64.10.20:8888      0.0.0.0:0              EN ESCUCHA      78\n"
            "  TCP    100.64.10.20:8888      100.64.10.21:50000     HERGESTELLT     79\n"
            "  UDP    0.0.0.0:8888           *:*                                    80\n"
        )
        self.assertEqual(len(check_all._evaluate_listeners_for_ports(translated, [8888])[0]), 1)
        self.assertEqual(check_all._find_listener_pids_for_port(translated, 8888), [77, 78])

    def test_firewall_port_and_missing_rule_checks(self):
        good = [
            {"name": "MuseBridge-Allow-Tailnet", "enabled": "True", "local_port": "8888"},
            {"name": "MuseBridge-Block-LAN", "enabled": "True", "local_port": "8888"},
            {"name": "MuseBridge-Block-Public", "enabled": "True", "local_port": "8888"},
        ]
        self.assertEqual(check_all._evaluate_firewall_rules(good, expected_port=8888), [])
        # Changing configured port to 8889 while rules stay on 8888 MUST fail all 3 rules
        self.assertEqual(len(check_all._evaluate_firewall_rules(good, expected_port=8889)), 3)
        # Disabling one rule MUST fail
        disabled = [dict(x) for x in good]
        disabled[1]["enabled"] = "False"
        self.assertEqual(len(check_all._evaluate_firewall_rules(disabled, expected_port=8888)), 1)

    def test_firewall_rules_as_windows_stores_them(self):
        rule = "v2.33|Action=%s|Active=TRUE|Dir=In|Protocol=6|LPort=8888|%sName=%s|"
        tailnet = "RA4=100.64.0.0/255.192.0.0|RA4=127.0.0.1|"
        stored = [("Allow", tailnet, "MuseBridge-Allow-Tailnet"), ("Block", "RA4=10.0.0.0/255.0.0.0|", "MuseBridge-Block-LAN"),
                  ("Block", "", "MuseBridge-Block-Public")]

        def problems(rows):
            return check_all._evaluate_firewall_rules([check_all._parse_firewall_rule(rule % r) for r in rows])

        self.assertEqual(problems(stored), [])
        self.assertIn("missing", problems(stored[1:])[0])
        for remote in ("", tailnet + "RA4=192.168.0.0/255.255.0.0|", "RA6=2001:db8::/32|"):
            self.assertIn("more than the Tailscale network", problems([("Allow", remote, stored[0][2])] + stored[1:])[0], remote)
        self.assertIn("does not block", problems(stored[:2] + [("Allow", "", "MuseBridge-Block-Public")])[0])

    def test_scheduled_task_settings(self):
        xml = ('<?xml version="1.0" encoding="UTF-16"?>\r\n<Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">'
               "<RegistrationInfo><Author>\xa4\xa4\xa4\xe5</Author></RegistrationInfo><Principals><Principal><LogonType>%s</LogonType>%s"
               "</Principal></Principals><Settings>%s<ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings></Task>")
        highest, battery = "<RunLevel>HighestAvailable</RunLevel>", (
            "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>")

        def check(name, text, level):
            return check_all._evaluate_task_xml(name, text, level)

        self.assertEqual(check("MuseBridge-Boot", xml % ("S4U", highest, battery), "Highest"), "")
        self.assertEqual(check("MuseBridge-Login", xml % ("InteractiveToken", highest, battery), "Highest"), "")
        self.assertEqual(check("MuseBridge-Boot", xml % ("S4U", "", battery), "Limited"), "")
        # Windows leaves out default values, and those are the wrong ones here.
        self.assertIn("RunLevel=LeastPrivilege", check("MuseBridge-Boot", xml % ("S4U", "", battery), "Highest"))
        self.assertIn("DisallowStartIfOnBatteries=true", check("MuseBridge-Boot", xml % ("S4U", highest, ""), "Highest"))
        self.assertIn("LogonType=InteractiveToken", check("MuseBridge-Watchdog", xml % ("InteractiveToken", highest, battery), "Highest"))
        self.assertIn("disabled", check("MuseBridge-Login", xml % ("InteractiveToken", highest, battery + "<Enabled>false</Enabled>"), "Highest"))
        self.assertIn("unreadable", check("MuseBridge-Login", "ERROR", "Highest"))

    def test_slow_questions_are_asked_once_and_at_the_same_time(self):
        runner = check_all.HealthRunner(install_root=tempfile.gettempdir(), config_path="missing.json", json_mode=True)
        asked, both_running = [], threading.Barrier(2, timeout=10)

        def _ask_one():
            both_running.wait()
            asked.append(1)
            return "one"

        def _ask_two():
            both_running.wait()
            raise OSError("no such program")

        with check_all.concurrent.futures.ThreadPoolExecutor(2) as pool:
            runner._ask_ahead(pool, _ask_one, _ask_two)
            self.assertEqual([runner._answer(_ask_one), runner._answer(_ask_one)], ["one", "one"])
            with self.assertRaises(OSError):
                runner._answer(_ask_two)
        self.assertEqual(asked, [1])

    def test_missing_isolated_jupyter_config_fails_closed(self):
        tmp = tempfile.mkdtemp(prefix="muse_miss_jcfg_")
        try:
            probs = check_all._evaluate_isolated_jupyter_config(os.path.join(tmp, "nonexistent"), "sandbox")
            self.assertEqual(len(probs), 1)
            self.assertIn("missing", probs[0])
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_pack_aware_agy_skip_vs_fail(self):
        tmp = tempfile.mkdtemp(prefix="muse_agy_pack_")
        orig_which = check_all.shutil.which
        orig_local = os.environ.get("LOCALAPPDATA")
        try:
            state_p = os.path.join(tmp, "install-state.json")
            # 1. Google pack disabled -> SKIP
            with open(state_p, "w", encoding="utf-8") as fh:
                json.dump({"schema_version": 1, "google_pack_enabled": False, "selected_channels": []}, fh)
            r1 = check_all.HealthRunner(install_root=tmp, install_state_path=state_p, json_mode=True)
            r1.check_agy()
            self.assertEqual(r1.results[0]["state"], "SKIP")

            # 2. agy selected in install-state.json but missing on PC -> FAIL
            with open(state_p, "w", encoding="utf-8") as fh:
                json.dump({"schema_version": 1, "google_pack_enabled": True, "selected_channels": ["agy"]}, fh)
            check_all.shutil.which = lambda name: None
            os.environ["LOCALAPPDATA"] = os.path.join(tmp, "empty_localappdata")
            r2 = check_all.HealthRunner(install_root=tmp, install_state_path=state_p, json_mode=True)
            r2.check_agy()
            if platform.system() == "Windows":
                self.assertEqual(r2.results[0]["state"], "FAIL")
        finally:
            check_all.shutil.which = orig_which
            if orig_local is None:
                os.environ.pop("LOCALAPPDATA", None)
            else:
                os.environ["LOCALAPPDATA"] = orig_local
            shutil.rmtree(tmp, ignore_errors=True)


class CallInitProgramTests(unittest.TestCase):
    def test_unselected_google_pack_skips_cleanly(self):
        tmp = tempfile.mkdtemp(prefix="muse_ci_")
        try:
            st = os.path.join(tmp, "install-state.json")
            md = os.path.join(tmp, "models.md")
            call_init_runner.save_install_state(st, {
                "google_pack_asked": True,
                "google_pack_enabled": False,
                "selected_channels": [],
            })
            inv = call_init_runner.run_call_init(st, md)
            self.assertFalse(inv["google_pack_enabled"])
            self.assertFalse(os.path.exists(md))
            for ch in ("agy", "gemini-web", "ai-studio"):
                self.assertEqual(inv["channels"][ch]["status"], "not_selected")
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_partial_selection_and_single_channel_block_isolation(self):
        tmp = tempfile.mkdtemp(prefix="muse_ci2_")
        try:
            st = os.path.join(tmp, "install-state.json")
            md = os.path.join(tmp, "models.md")
            call_init_runner.save_install_state(st, {
                "google_pack_asked": True,
                "google_pack_enabled": True,
                "selected_channels": ["agy", "gemini-web"],
            })
            # agy blocked, gemini-web succeeds, ai-studio unselected
            inv = call_init_runner.run_call_init(
                st,
                md,
                observations={
                    "gemini-web": {
                        "status": "enabled",
                        "account_labels": ["personal-label"],
                        "models": ["Neon (High)", "Helium (Medium)"],
                        "billing_mode": "subscription_quota",
                        "billing_provenance": "observed",
                        "test_model": "Neon",
                        "test_result": "OK",
                    }
                },
                pc_probe_fn=lambda: {"status": "not_installed", "error": "agy not found"},
            )
            self.assertEqual(inv["channels"]["agy"]["status"], "blocked")
            self.assertEqual(inv["channels"]["gemini-web"]["status"], "enabled")
            self.assertEqual(inv["channels"]["ai-studio"]["status"], "not_selected")
            self.assertTrue(os.path.isfile(md))
            with open(md, "r", encoding="utf-8") as fh:
                content = fh.read()
            self.assertIn("museunleashed-models-schema: 2", content)
            self.assertIn("subscription_quota (observed)", content)

            # Flash model in minimal test MUST raise ValueError
            with self.assertRaises(ValueError):
                call_init_runner.validate_channel_record("gemini-web", {
                    "status": "enabled",
                    "billing_mode": "subscription_quota",
                    "billing_provenance": "observed",
                    "test_model": "Gemini Flash",
                })
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_parse_agy_models_output(self):
        sample = "Available models:\n  gemini-4-neon-xhigh  (tier xhigh)\n  gemini-pro-orchestrator-neon\n"
        self.assertEqual(
            call_init_pc.parse_agy_models_output(sample),
            ["gemini-4-neon-xhigh", "gemini-pro-orchestrator-neon"],
        )

    def test_probe_agy_handles_empty_version_output(self):
        from unittest import mock

        def fake_run(cmd, **kwargs):
            m = mock.MagicMock()
            m.returncode = 0
            m.stdout = "\n"
            m.stderr = ""
            return m

        with mock.patch.object(call_init_pc, "resolve_agy_exe", return_value=r"C:\Tools\agy.cmd"):
            with mock.patch.object(call_init_pc.subprocess, "run", side_effect=fake_run):
                res = call_init_pc.probe_agy()
        self.assertTrue(res["installed"])
        self.assertEqual(res["version"], "unknown")
        self.assertEqual(res["status"], "needs_login")

    def test_run_pc_agy_stage_handles_empty_and_malformed_stdout(self):
        from unittest import mock
        jupyter_dir = os.path.join(REPO_ROOT, "jupyter")
        if jupyter_dir not in sys.path:
            sys.path.insert(0, jupyter_dir)
        import driver as jupyter_driver
        import kernel as jupyter_kernel

        class FakeKernel:
            def __init__(self, out_val, err_val=""):
                self._out = out_val
                self._err = err_val

            def __enter__(self):
                return self

            def __exit__(self, exc_type, exc, tb):
                return False

            def execute(self, code, timeout=60):
                return self._out, self._err, False

        for bad_out, expected_sub in (("", "empty stdout"), ("not-json", "invalid JSON"), ("[1, 2]", "non-object JSON")):
            with mock.patch.object(jupyter_driver, "load_config", return_value={}):
                with mock.patch.object(jupyter_kernel, "JupyterKernel", return_value=FakeKernel(bad_out)):
                    res = call_init_runner.run_pc_agy_stage(REPO_ROOT, config_path="fake.json")
            self.assertEqual(res["status"], "blocked")
            self.assertIn(expected_sub, res["error"])


if __name__ == "__main__":
    unittest.main()
