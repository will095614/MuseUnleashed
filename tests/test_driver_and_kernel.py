#!/usr/bin/env python3
"""Isolated unit and local-mock integration tests for driver.py, kernel.py,
cleanup-kernels.py, and handoff.py."""
import base64
import hashlib
import http.cookiejar
import http.server
import json
import os
import shutil
import socketserver
import subprocess
import sys
import tempfile
import threading
import time
import unittest
import urllib.error
import urllib.parse
import urllib.request
from unittest import mock

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(REPO_ROOT, "jupyter"))
import driver  # noqa: E402
import kernel  # noqa: E402
import handoff  # noqa: E402
import importlib.util  # noqa: E402

_ck_spec = importlib.util.spec_from_file_location(
    "cleanup_kernels", os.path.join(REPO_ROOT, "jupyter", "cleanup-kernels.py")
)
cleanup_kernels = importlib.util.module_from_spec(_ck_spec)
_ck_spec.loader.exec_module(cleanup_kernels)


class DriverValidationTests(unittest.TestCase):
    def test_tailscale_host_allowlist(self):
        self.assertEqual(driver.validate_host("100.64.0.1"), "100.64.0.1")
        self.assertEqual(driver.validate_host("100.127.255.254"), "100.127.255.254")
        self.assertEqual(driver.validate_host("my-pc.tailnet123.ts.net"), "my-pc.tailnet123.ts.net")

        for bad in (
            "", "<tailscale-ip>", "127.0.0.1", "localhost", "192.168.1.5",
            "10.0.0.1", "100.63.255.255", "100.128.0.0", "example.com",
            "http://100.64.0.1", "100.64.0.1:8888", "evil.ts.net.attacker.com",
        ):
            with self.assertRaises(ValueError, msg="Expected reject for %r" % (bad,)):
                driver.validate_host(bad)

    def test_config_schema_version_and_update_host(self):
        tmp = tempfile.mkdtemp(prefix="muse_drv_cfg_")
        try:
            pw = os.path.join(tmp, "pw.txt")
            with open(pw, "w", encoding="utf-8") as fh:
                fh.write("SuperSecretRandomPasswordOfAtLeast32Chars!\n")
            cfg_p = os.path.join(tmp, "config.json")

            # Legacy v1 (no schema_version) passes
            with open(cfg_p, "w", encoding="utf-8") as fh:
                json.dump({"host": "100.64.1.2", "password_file": pw, "ports": [8888]}, fh)
            loaded = driver.load_config(cfg_p)
            self.assertEqual(loaded["_resolved_schema_version"], 1)

            # Schema v2 passes
            with open(cfg_p, "w", encoding="utf-8") as fh:
                json.dump({"schema_version": 2, "host": "100.64.1.2", "password_file": pw, "ports": [8888]}, fh)
            loaded = driver.load_config(cfg_p)
            self.assertEqual(loaded["_resolved_schema_version"], 2)

            # Future schema v99 fails cleanly
            with open(cfg_p, "w", encoding="utf-8") as fh:
                json.dump({"schema_version": 99, "host": "100.64.1.2", "password_file": pw, "ports": [8888]}, fh)
            with self.assertRaises(ValueError):
                driver.load_config(cfg_p)

            # update_config_host rejects LAN IP, accepts valid Tailscale IP
            with open(cfg_p, "w", encoding="utf-8") as fh:
                json.dump({"schema_version": 2, "host": "100.64.1.2", "password_file": pw, "ports": [8888], "mode": "sandbox"}, fh)
            with self.assertRaises(ValueError):
                driver.update_config_host("192.168.1.99", path=cfg_p)
            updated = driver.update_config_host("100.64.9.10", path=cfg_p, device_name="PC-TEST")
            self.assertEqual(updated["host"], "100.64.9.10")
            self.assertEqual(updated["mode"], "sandbox")
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_same_host_redirect_handler_blocks_cross_host(self):
        h = driver._SameHostRedirectHandler()
        req = urllib.request.Request("http://100.64.1.2:8888/login")
        with self.assertRaises(RuntimeError):
            h.redirect_request(req, None, 302, "Found", {}, "http://192.168.1.1:8888/steal")
        with self.assertRaises(RuntimeError):
            h.redirect_request(req, None, 302, "Found", {}, "http://100.64.1.2:9999/other-port")

    def test_optimistic_edit_conflict_and_file_transfer_integrity(self):
        store = {
            "notes.txt": {"content": "hello v1", "format": "text", "last_modified": "2026-12-22T01:00:00Z", "size": 8},
            "big.bin": {"content": base64.b64encode(b"A" * 2048).decode("ascii"), "format": "base64", "last_modified": "2026-12-22T01:00:00Z", "size": 2048},
        }

        class MockHandler(http.server.BaseHTTPRequestHandler):
            def log_message(self, *args):
                return

            def do_GET(self):
                name = self.path.split("/api/contents/", 1)[1].split("?", 1)[0]
                item = store.get(name)
                if not item:
                    self.send_response(404)
                    self.end_headers()
                    return
                raw = json.dumps(item).encode("utf-8")
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(raw)))
                self.send_header("Connection", "close")
                self.end_headers()
                self.wfile.write(raw)

            def do_PUT(self):
                name = self.path.split("/api/contents/", 1)[1].split("?", 1)[0]
                ln = int(self.headers.get("Content-Length", "0"))
                body = json.loads(self.rfile.read(ln).decode("utf-8"))
                store[name] = {
                    "content": body["content"],
                    "format": body["format"],
                    "last_modified": "2026-12-22T02:00:00Z",
                    "size": len(body["content"]),
                }
                raw = json.dumps(store[name]).encode("utf-8")
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(raw)))
                self.send_header("Connection", "close")
                self.end_headers()
                self.wfile.write(raw)

        class Srv(socketserver.ThreadingMixIn, http.server.HTTPServer):
            daemon_threads = True

        srv = Srv(("127.0.0.1", 0), MockHandler)
        port = srv.server_address[1]
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()
        orig_validate = driver._validate_base_url
        driver._validate_base_url = lambda b: b
        tmp = tempfile.mkdtemp(prefix="muse_xfer_")
        try:
            opener = urllib.request.build_opener()
            cj = http.cookiejar.CookieJar()
            base = "http://127.0.0.1:%d" % port

            text, lm, sha = driver.api_get_with_meta(opener, cj, "notes.txt", base=base)
            self.assertEqual(text, "hello v1")

            # Simulate concurrent user edit on PC before Muse writes!
            store["notes.txt"]["content"] = "user edited concurrently"
            store["notes.txt"]["last_modified"] = "2026-12-22T01:30:00Z"
            with self.assertRaises(driver.ConflictError):
                driver.api_put_text_checked(opener, cj, "notes.txt", "muse overwrite", expected_last_modified=lm, base=base)
            with self.assertRaises(driver.ConflictError):
                driver.api_put_text_checked(opener, cj, "notes.txt", "muse overwrite", expected_sha256=sha, base=base)

            # Re-read fresh snapshot -> write succeeds
            _, lm2, sha2 = driver.api_get_with_meta(opener, cj, "notes.txt", base=base)
            driver.api_put_text_checked(opener, cj, "notes.txt", "safe update", expected_last_modified=lm2, expected_sha256=sha2, base=base)
            self.assertEqual(store["notes.txt"]["content"], "safe update")

            # Large file cap enforced
            dest = os.path.join(tmp, "out.bin")
            with self.assertRaises(driver.TransferLimitError):
                driver.api_download_file(opener, cj, "big.bin", dest, base=base, max_bytes=1024)

            # SHA-256 mismatch rejected
            with self.assertRaises(driver.IntegrityError):
                driver.api_download_file(opener, cj, "big.bin", dest, base=base, expected_sha256="0" * 64)

            # Valid download + upload roundtrip verified
            good_sha = hashlib.sha256(b"A" * 2048).hexdigest()
            dl = driver.api_download_file(opener, cj, "big.bin", dest, base=base, expected_sha256=good_sha)
            self.assertEqual(dl["bytes"], 2048)
            ul = driver.api_upload_file(opener, cj, dest, "uploaded.bin", base=base, verify_roundtrip=True)
            self.assertEqual(ul["sha256"], good_sha)
        finally:
            driver._validate_base_url = orig_validate
            srv.shutdown()
            srv.server_close()
            shutil.rmtree(tmp, ignore_errors=True)


    def test_file_names_with_spaces_and_chinese_are_encoded_exactly_once(self):
        """Jupyter decodes a path once. Encoded twice, every file with such a name looks deleted."""
        files, wrong = {}, []

        class Handler(http.server.BaseHTTPRequestHandler):
            def log_message(self, *args):
                return

            def _reply(self, code, obj):
                raw = json.dumps(obj).encode("utf-8")
                self.send_response(code)
                self.send_header("Content-Length", str(len(raw)))
                self.end_headers()
                self.wfile.write(raw)

            def _name(self):
                name = urllib.parse.unquote(self.path.split("/api/contents/", 1)[1].split("?", 1)[0])
                if "%2" in name or "%E" in name:
                    wrong.append(self.path)
                return name

            def do_GET(self):
                item = files.get(self._name())
                self._reply(200 if item else 404, item or {})

            def do_PUT(self):
                body = json.loads(self.rfile.read(int(self.headers["Content-Length"])).decode("utf-8"))
                files[self._name()] = {"content": body["content"], "format": body["format"], "last_modified": "t"}
                self._reply(200, {"name": "x"})

        srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        tmp = tempfile.mkdtemp(prefix="muse_names_")
        self.addCleanup(shutil.rmtree, tmp, True)
        local = os.path.join(tmp, "local.bin")
        with open(local, "wb") as fh:
            fh.write(b"\x00data")
        base = "http://127.0.0.1:%d" % srv.server_address[1]
        opener, cj = urllib.request.build_opener(), http.cookiejar.CookieJar()
        with mock.patch.object(driver, "_validate_base_url", lambda b: b):
            for name in ("my file.txt", "\u684c\u9762/\u5831\u544a 100%.txt", "a+b&c#d.txt"):
                driver.api_upload_file(opener, cj, local, name, base=base)  # Reads it back as well.
                self.assertEqual(driver.api_download_file(opener, cj, name, os.path.join(tmp, "back"), base=base)["bytes"], 5)
                driver.api_put_text(opener, cj, name, "one", base=base)
                text, _, sha = driver.api_get_with_meta(opener, cj, name, base=base)
                self.assertEqual(text, "one")
                driver.api_put_text_checked(opener, cj, name, "two", expected_sha256=sha, base=base)
                self.assertEqual(files[name]["content"], "two")
                self.assertEqual(driver.api_get(opener, cj, "/api/contents/" + name, base=base)["content"], "two")
        self.assertEqual(wrong, [])


class KernelAndCleanupTests(unittest.TestCase):
    def test_protocol_version_mismatch_fails_fast(self):
        orig = driver.DRIVER_PROTOCOL_VERSION
        try:
            driver.DRIVER_PROTOCOL_VERSION = 999
            with self.assertRaises(RuntimeError):
                kernel.check_protocol_compatibility()
        finally:
            driver.DRIVER_PROTOCOL_VERSION = orig

    def test_connection_lost_raises_uncertain_error_without_resending(self):
        # Verify execute() sends request exactly once and raises ConnectionLostUncertainError
        # if websocket drops mid-run while kernel still reports alive.
        import types

        class _FakeWsClosed(Exception):
            pass

        fake_ws_mod = types.ModuleType("websocket")
        fake_ws_mod.WebSocketTimeoutException = TimeoutError
        fake_ws_mod.WebSocketConnectionClosedException = _FakeWsClosed

        class _FakeWs:
            def __init__(self):
                self.sent = []

            def send(self, data):
                self.sent.append(data)

            def settimeout(self, t):
                pass

            def recv(self):
                raise _FakeWsClosed("socket dropped")

            def close(self):
                pass

        k = kernel.JupyterKernel.__new__(kernel.JupyterKernel)
        k.ws = _FakeWs()
        k._ws_box = [k.ws]
        k.kernel_id = "k-123"
        k.session = "s-123"
        k._closed = False
        k._finalizer = None
        k.last_timeout_idle_confirmed = None
        k._query_kernel_status = lambda: (True, "busy")

        orig_ws = sys.modules.get("websocket")
        sys.modules["websocket"] = fake_ws_mod
        try:
            with self.assertRaises(kernel.ConnectionLostUncertainError):
                k.execute("print('side-effect')", timeout=5)
            self.assertEqual(len(k.ws.sent), 1, "Command must NEVER be auto-resent on disconnect!")
        finally:
            if orig_ws is None:
                sys.modules.pop("websocket", None)
            else:
                sys.modules["websocket"] = orig_ws

    def test_cleanup_kernels_keeps_newest_5_and_protects_busy(self):
        kernels = [
            {"id": "busy1", "execution_state": "busy", "connections": 0, "last_activity": "2026-01-01T00:00:00Z"},
            {"id": "start1", "execution_state": "starting", "connections": 0, "last_activity": "2026-01-01T00:00:01Z"},
            {"id": "conn1", "execution_state": "idle", "connections": 1, "last_activity": "2026-01-01T00:00:02Z"},
        ]
        for i in range(8):
            kernels.append({
                "id": "idle%d" % i,
                "execution_state": "idle",
                "connections": 0,
                "last_activity": "2026-01-01T00:01:%02dZ" % i,
            })
        busy, keep_idle, delete_idle = cleanup_kernels.partition_kernels(kernels, keep_count=5)
        self.assertEqual({k["id"] for k in busy}, {"busy1", "start1", "conn1"})
        self.assertEqual([k["id"] for k in keep_idle], ["idle3", "idle4", "idle5", "idle6", "idle7"])
        self.assertEqual([k["id"] for k in delete_idle], ["idle0", "idle1", "idle2"])


class HandoffProtocolTests(unittest.TestCase):
    def test_one_time_pc_approved_handoff_and_anti_replay(self):
        secret_pw = "XyZ987654321!@#AbCdEfGhIjKlMnOpQrSt"
        sess = handoff.OneTimeHandoffSession(
            password=secret_pw,
            host="100.64.5.6",
            ports=[8888],
            mode="sandbox",
            device_name="TEST-PC",
            build_commit="abc123456789",
            ttl_seconds=60,
        )
        srv = handoff.start_handoff_http_server("127.0.0.1", 0, sess, allow_loopback=True)
        port = srv.server_address[1]
        tmp = tempfile.mkdtemp(prefix="muse_handoff_")
        seen_code = []
        try:
            def _approve_when_ready(meta):
                seen_code.append(meta["verification_code"])
                # Verify cloud client and PC computed the EXACT same 6-char code
                self.assertEqual(meta["verification_code"], sess.verification_code)
                self.assertTrue(sess.approve())

            result = handoff.claim_handoff(
                host="127.0.0.1",
                port=port,
                session_id=sess.session_id,
                workspace_dir=tmp,
                poll_timeout=10,
                poll_interval=0.1,
                on_code_ready=_approve_when_ready,
                skip_host_validation=True,
                opener=urllib.request.build_opener(),
            )
            self.assertTrue(result["ok"])
            self.assertEqual(len(seen_code), 1)
            # Password never included in return summary
            self.assertNotIn(secret_pw, json.dumps(result))

            # Saved files are valid schema v2 / v1 and contain exact password
            with open(result["config_path"], "r", encoding="utf-8") as fh:
                cfg = json.load(fh)
            self.assertEqual(cfg["schema_version"], 2)
            self.assertEqual(cfg["host"], "100.64.5.6")
            self.assertEqual(cfg["mode"], "sandbox")
            with open(cfg["password_file"], "r", encoding="utf-8") as fh:
                self.assertEqual(fh.read().strip(), secret_pw)

            with open(result["state_path"], "r", encoding="utf-8") as fh:
                state = json.load(fh)
            self.assertEqual(state["schema_version"], 1)
            self.assertTrue(state["core_handoff_complete"])
            self.assertFalse(state["google_pack_asked"])
            self.assertFalse(state["google_pack_enabled"])

            # Anti-replay: second claim attempt fails with consumed (HTTP 410)
            with self.assertRaises(RuntimeError) as ctx:
                handoff.claim_handoff(
                    host="127.0.0.1",
                    port=port,
                    session_id=sess.session_id,
                    workspace_dir=tmp,
                    poll_timeout=5,
                    poll_interval=0.1,
                    skip_host_validation=True,
                    opener=urllib.request.build_opener(),
                )
            self.assertIn("410", str(ctx.exception))
        finally:
            srv.shutdown()
            srv.server_close()
            shutil.rmtree(tmp, ignore_errors=True)

    def test_handoff_reject_and_expiry_wipe_secret(self):
        sess = handoff.OneTimeHandoffSession("SecretPassphraseOfAtLeast32Chars!!", "100.64.5.6", ttl_seconds=60)
        code, _ = sess.handle_request("a" * 32, "Muse")
        self.assertEqual(code, 200)
        sess.reject()
        pcode, presp = sess.handle_poll("a" * 32)
        self.assertEqual(pcode, 403)
        self.assertEqual(presp["status"], "rejected")

        exp_sess = handoff.OneTimeHandoffSession("SecretPassphraseOfAtLeast32Chars!!", "100.64.5.6", ttl_seconds=-1)
        ecode, eresp = exp_sess.handle_request("b" * 32, "Muse")
        self.assertEqual(ecode, 410)
        self.assertEqual(eresp["status"], "expired")

    def test_a_short_network_problem_does_not_end_the_pairing(self):
        sess = handoff.OneTimeHandoffSession("SecretPassphraseOfAtLeast32Chars!!", "100.64.5.6", ttl_seconds=60)
        srv = handoff.start_handoff_http_server("127.0.0.1", 0, sess, allow_loopback=True)
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        tmp = tempfile.mkdtemp(prefix="muse_hiccup_")
        self.addCleanup(shutil.rmtree, tmp, True)
        real, polls = handoff._post_json, []

        def claim(failing):
            def flaky(opener, url, payload, timeout=30):
                if url.endswith("/poll"):
                    polls.append(url)
                    if failing(len(polls)):
                        raise urllib.error.URLError("network is unreachable")
                return real(opener, url, payload, timeout)

            with mock.patch.object(handoff, "_post_json", flaky):
                return handoff.claim_handoff(
                    "127.0.0.1", srv.server_address[1], sess.session_id, tmp, poll_timeout=20, poll_interval=0.01,
                    on_code_ready=lambda meta: sess.approve(), skip_host_validation=True, opener=urllib.request.build_opener())

        self.assertTrue(claim(lambda n: n <= 3)["ok"])
        self.assertEqual(len(polls), 4)
        if os.name != "nt":
            self.assertEqual(os.stat(os.path.join(tmp, "jupyter-password.txt")).st_mode & 0o777, 0o600)

        # A PC that stays away gets a clear answer instead of an endless wait.
        sess._status, sess._password = "waiting", "x" * 32
        polls.clear()
        with self.assertRaisesRegex(RuntimeError, "stopped answering"):
            claim(lambda n: True)
        self.assertEqual(len(polls), 5)

    def test_handoff_tool_reports_problems_as_json(self):
        r = subprocess.run([sys.executable, os.path.join(REPO_ROOT, "jupyter", "handoff.py"), "claim", "--host", "192.168.1.5", "--session", "a" * 32],
                           capture_output=True, text=True, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0), timeout=60)
        self.assertEqual(r.returncode, 1)
        self.assertFalse(json.loads(r.stdout)["ok"])
        self.assertNotIn("Traceback", r.stderr)

    def test_handoff_non_dict_json_returns_400(self):
        sess = handoff.OneTimeHandoffSession("SecretPassphraseOfAtLeast32Chars!!", "100.64.5.6", ttl_seconds=60)
        srv = handoff.start_handoff_http_server("127.0.0.1", 0, sess, allow_loopback=True)
        port = srv.server_address[1]
        try:
            opener = urllib.request.build_opener()
            req = urllib.request.Request(
                "http://127.0.0.1:%d/pair/%s/request" % (port, sess.session_id),
                data=b"[]",
                headers={"Content-Type": "application/json"},
                method="POST",
            )
            with self.assertRaises(urllib.error.HTTPError) as ctx:
                opener.open(req, timeout=5)
            self.assertEqual(ctx.exception.code, 400)
            body = json.loads(ctx.exception.read().decode("utf-8"))
            self.assertIn("JSON object required", body.get("error", ""))
            ctx.exception.close()
        finally:
            srv.shutdown()
            srv.server_close()

    def test_upload_file_roundtrip_requests_base64_for_ipynb(self):
        raw_nb = b'{"cells": [], "metadata": {}, "nbformat": 4, "nbformat_minor": 5}'
        seen_paths = []

        class NbMockHandler(http.server.BaseHTTPRequestHandler):
            def log_message(self, *args):
                return

            def do_PUT(self):
                ln = int(self.headers.get("Content-Length", "0"))
                _ = self.rfile.read(ln)
                resp = json.dumps({"name": "demo.ipynb", "type": "file"}).encode("utf-8")
                self.send_response(201)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(resp)))
                self.send_header("Connection", "close")
                self.end_headers()
                self.wfile.write(resp)

            def do_GET(self):
                seen_paths.append(self.path)
                # Real Jupyter returns format="json" with dict content unless format=base64 is requested
                if "format=base64" in self.path:
                    payload = {"format": "base64", "content": base64.b64encode(raw_nb).decode("ascii")}
                else:
                    payload = {"format": "json", "content": json.loads(raw_nb.decode("utf-8"))}
                resp = json.dumps(payload).encode("utf-8")
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(resp)))
                self.send_header("Connection", "close")
                self.end_headers()
                self.wfile.write(resp)

        class Srv(socketserver.ThreadingMixIn, http.server.HTTPServer):
            daemon_threads = True

        srv = Srv(("127.0.0.1", 0), NbMockHandler)
        port = srv.server_address[1]
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()
        orig_validate = driver._validate_base_url
        driver._validate_base_url = lambda b: b
        tmp = tempfile.mkdtemp(prefix="muse_nb_up_")
        try:
            local_nb = os.path.join(tmp, "demo.ipynb")
            with open(local_nb, "wb") as fh:
                fh.write(raw_nb)
            base_url = "http://127.0.0.1:%d" % port
            opener = urllib.request.build_opener()
            cj = http.cookiejar.CookieJar()
            res = driver.api_upload_file(opener, cj, local_nb, "demo.ipynb", base=base_url, verify_roundtrip=True)
            self.assertEqual(res["sha256"], hashlib.sha256(raw_nb).hexdigest())
            self.assertEqual(res["bytes"], len(raw_nb))
            self.assertTrue(any("format=base64" in p for p in seen_paths), "Expected format=base64 in roundtrip GET: %r" % (seen_paths,))

            # Download and metadata read of .ipynb must also succeed cleanly
            seen_paths.clear()
            dl_dest = os.path.join(tmp, "downloaded.ipynb")
            dl_res = driver.api_download_file(
                opener, cj, "demo.ipynb", dl_dest, base=base_url, expected_sha256=hashlib.sha256(raw_nb).hexdigest()
            )
            self.assertEqual(dl_res["bytes"], len(raw_nb))
            with open(dl_dest, "rb") as fh:
                self.assertEqual(fh.read(), raw_nb)
            self.assertTrue(any("format=base64" in p for p in seen_paths), "Expected format=base64 in download GET: %r" % (seen_paths,))

            nb_text, _, nb_sha = driver.api_get_with_meta(opener, cj, "demo.ipynb", base=base_url)
            self.assertIn('"nbformat"', nb_text)
            self.assertEqual(len(nb_sha), 64)
        finally:
            driver._validate_base_url = orig_validate
            srv.shutdown()
            srv.server_close()
            t.join(timeout=5)
            shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    unittest.main()
