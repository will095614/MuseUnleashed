#!/usr/bin/env python3
"""Core Cloud Handoff client and local pairing protocol for MuseUnleashed.

Supports the primary PC-approved one-time Tailnet handoff:
  1. The PC installer binds a temporary HTTP pairing listener ONLY on the PC's
     Tailscale IPv4 address (100.64.0.0/10) with a random 128-bit session_id
     and shows a password-free trigger sentence for the user to paste to Muse
     (from desktop, web, or phone).
  2. Muse runs:
       python jupyter/handoff.py claim --host <tailscale-ip> --port <pair-port> --session <session-id>
     This script posts an ephemeral client_nonce, receives pc_nonce + device
     metadata (PC name, mode), computes a mutual 6-character verification code
     ``SHA256(session_id:client_nonce:pc_nonce)``, and prints that code (never
     any password!) so Muse displays it to the user to match against the PC.
  3. The user clicks Approve on the PC screen. The PC releases the generated
     Jupyter password ONCE to the matching client_nonce, marks the session
     consumed (anti-replay: subsequent requests receive HTTP 410), shuts down
     the temporary listener, and removes the temporary firewall rule.
  4. This script saves the password file (0600 on POSIX), writes schema v2
     ``config.json`` and cloud ``install-state.json``, and optionally runs an
     immediate ``driver.login_session()`` verification -- without ever printing
     the password to stdout, stderr, or logs.

Also supports the fallback restricted-ACL file handoff:
  python jupyter/handoff.py import-file --host <tailscale-ip> --password-file <path> --mode <full|sandbox>
"""
import argparse
import datetime
import hashlib
import http.server
import json
import os
import secrets
import socketserver
import stat
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import driver

PAIRING_ALPHABET = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"  # unambiguous chars
DEFAULT_PAIR_TTL_SECONDS = 600


def compute_verification_code(session_id, client_nonce, pc_nonce):
    """Derive a deterministic 6-char mutual verification code (XXX-XXX)."""
    material = ("%s:%s:%s" % (session_id, client_nonce, pc_nonce)).encode("utf-8")
    digest = hashlib.sha256(material).digest()
    chars = [PAIRING_ALPHABET[digest[i] % len(PAIRING_ALPHABET)] for i in range(6)]
    return "".join(chars[:3]) + "-" + "".join(chars[3:6])


def _handoff_opener():
    handlers = [driver._SameHostRedirectHandler()]
    proxy = driver._proxy_url()
    if proxy:
        handlers.append(urllib.request.ProxyHandler({"http": proxy, "https": proxy}))
    return urllib.request.build_opener(*handlers)


def _post_json(opener, url, payload, timeout=30):
    data = json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(url, data=data, method="POST")
    req.add_header("Content-Type", "application/json")
    with opener.open(req, timeout=timeout) as r:
        raw = r.read().decode("utf-8")
        return r.status, (json.loads(raw) if raw else {})


def _write_private_file(path, text):
    parent = os.path.dirname(os.path.abspath(path))
    if parent:
        os.makedirs(parent, exist_ok=True)
    tmp = path + ".tmp"
    try:
        os.remove(tmp)
    except FileNotFoundError:
        pass
    # Private from the moment it exists, not only after a chmod.
    fd = os.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_EXCL, stat.S_IRUSR | stat.S_IWUSR)
    with open(fd, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    os.replace(tmp, path)


def write_cloud_handoff_files(
    workspace_dir,
    host,
    ports,
    password,
    mode="full",
    device_name="",
    build_commit="",
    handoff_method="tailnet-pc-approved",
):
    """Persist password file, config.json (v2), and install-state.json (v1)."""
    validated_host = driver.validate_host(host)
    if not password or len(password.strip()) < 8:
        raise ValueError("received password is empty or shorter than 8 characters")
    mode = str(mode or "full").strip().lower()
    if mode not in ("full", "sandbox"):
        raise ValueError("invalid mode %r" % (mode,))

    workspace_dir = os.path.abspath(workspace_dir)
    os.makedirs(workspace_dir, exist_ok=True)
    pw_path = os.path.join(workspace_dir, "jupyter-password.txt")
    cfg_path = os.path.join(workspace_dir, "config.json")
    state_path = os.path.join(workspace_dir, "install-state.json")

    _write_private_file(pw_path, password.strip() + "\n")

    now_utc = datetime.datetime.now(datetime.timezone.utc).isoformat().replace("+00:00", "Z")
    cfg = {
        "schema_version": 2,
        "host": validated_host,
        "password_file": pw_path,
        "ports": [int(p) for p in (ports or [8888])],
        "device_name": str(device_name or ""),
        "mode": mode,
        "updated_at_utc": now_utc,
    }
    _write_private_file(cfg_path, json.dumps(cfg, indent=2) + "\n")

    existing_state = {}
    if os.path.isfile(state_path):
        try:
            with open(state_path, "r", encoding="utf-8-sig") as f:
                loaded = json.load(f)
            if isinstance(loaded, dict):
                existing_state = loaded
        except Exception:
            existing_state = {}

    state = {
        "schema_version": 1,
        "project": "MuseUnleashed",
        "core_handoff_complete": True,
        "handoff_method": handoff_method,
        "pc_name": str(device_name or existing_state.get("pc_name") or ""),
        "mode": mode,
        "build_commit": str(build_commit or existing_state.get("build_commit") or ""),
        "google_pack_asked": bool(existing_state.get("google_pack_asked", False)),
        "google_pack_enabled": bool(existing_state.get("google_pack_enabled", False)),
        "selected_channels": list(existing_state.get("selected_channels") or []),
        "key_expiry_disabled_pc": bool(existing_state.get("key_expiry_disabled_pc", False)),
        "key_expiry_disabled_vm": bool(existing_state.get("key_expiry_disabled_vm", False)),
        "updated_at_utc": now_utc,
    }
    _write_private_file(state_path, json.dumps(state, indent=2) + "\n")
    return {"config_path": cfg_path, "state_path": state_path, "password_file": pw_path}


def claim_handoff(
    host,
    port,
    session_id,
    workspace_dir,
    muse_label="Muse Cloud VM",
    poll_timeout=300,
    poll_interval=2.0,
    on_code_ready=None,
    skip_host_validation=False,
    opener=None,
):
    """Run the two-step PC-approved pairing claim against the PC installer."""
    if not skip_host_validation:
        host = driver.validate_host(host)
    if not session_id or len(session_id) < 16:
        raise ValueError("session_id must be at least 16 characters")
    if not (1 <= int(port) <= 65535):
        raise ValueError("port must be 1-65535")

    base = "http://%s:%d/pair/%s" % (host, int(port), urllib.parse.quote(session_id, safe=""))
    opener = opener or _handoff_opener()
    client_nonce = secrets.token_hex(16)

    try:
        _, req_resp = _post_json(
            opener,
            base + "/request",
            {"client_nonce": client_nonce, "muse_label": muse_label},
        )
    except urllib.error.HTTPError as e:
        code_err = e.code
        try:
            e.close()
        except Exception:
            pass
        if code_err == 410:
            raise RuntimeError("pairing session already consumed or expired (HTTP 410)")
        if code_err == 403:
            raise RuntimeError("pairing request rejected by PC (HTTP 403)")
        raise RuntimeError("pairing request failed (HTTP %d)" % code_err)
    except OSError as e:
        raise RuntimeError(
            "cannot reach the PC at %s port %d (%s); check that pairing is still open on the PC and that "
            "the Tailscale connection is up." % (host, int(port), getattr(e, "reason", e))
        )

    pc_nonce = str(req_resp.get("pc_nonce") or "")
    if not pc_nonce:
        raise RuntimeError("PC pairing response missing pc_nonce")
    code = compute_verification_code(session_id, client_nonce, pc_nonce)
    pc_code = str(req_resp.get("verification_code") or "")
    if pc_code and pc_code != code:
        raise RuntimeError("verification code mismatch between PC and cloud client")

    meta = {
        "verification_code": code,
        "device_name": str(req_resp.get("device_name") or ""),
        "mode": str(req_resp.get("mode") or "full"),
        "build_commit": str(req_resp.get("build_commit") or ""),
        "ports": req_resp.get("ports") or [8888],
    }
    if on_code_ready:
        on_code_ready(meta)

    deadline = time.time() + poll_timeout
    unreachable = 0
    while time.time() < deadline:
        try:
            status_code, poll_resp = _post_json(
                opener,
                base + "/poll",
                {"client_nonce": client_nonce},
            )
        except urllib.error.HTTPError as e:
            code_err = e.code
            try:
                e.close()
            except Exception:
                pass
            if code_err == 410:
                raise RuntimeError("pairing session consumed or expired before approval (HTTP 410)")
            if code_err == 403:
                raise RuntimeError("pairing rejected by user on the PC (HTTP 403)")
            raise RuntimeError("pairing poll failed (HTTP %d)" % code_err)
        except OSError as e:
            # A short network hiccup must not end the pairing. The PC closes its listener when the pairing
            # ends there, so give up when it stays unreachable.
            unreachable += 1
            if unreachable >= 5:
                raise RuntimeError(
                    "the PC stopped answering while waiting for approval (%s); pairing was probably closed "
                    "there. Start it again on the PC." % getattr(e, "reason", e)
                )
            time.sleep(poll_interval)
            continue
        unreachable = 0

        state = poll_resp.get("status")
        if state == "approved":
            password = str(poll_resp.get("password") or "")
            if not password:
                raise RuntimeError("PC approved pairing but returned empty password")
            saved = write_cloud_handoff_files(
                workspace_dir=workspace_dir,
                host=poll_resp.get("host") or host,
                ports=poll_resp.get("ports") or meta["ports"],
                password=password,
                mode=poll_resp.get("mode") or meta["mode"],
                device_name=poll_resp.get("device_name") or meta["device_name"],
                build_commit=poll_resp.get("build_commit") or meta["build_commit"],
                handoff_method="tailnet-pc-approved",
            )
            return {
                "ok": True,
                "verification_code": code,
                "device_name": meta["device_name"],
                "mode": meta["mode"],
                "build_commit": meta["build_commit"],
                "config_path": saved["config_path"],
                "state_path": saved["state_path"],
            }
        if state == "rejected":
            raise RuntimeError("pairing was rejected on the PC")
        if state == "expired":
            raise RuntimeError("pairing session expired on the PC")
        if state == "consumed":
            raise RuntimeError("pairing session was already consumed (replay blocked)")
        time.sleep(poll_interval)

    raise TimeoutError("timed out waiting for approval on the PC")


class OneTimeHandoffSession:
    """In-memory single-use pairing state machine (used by fallback server and tests).

    Guarantees:
      - One active pairing request at a time
      - Mutual 6-character verification code derived from both nonces
      - Secret released AT MOST ONCE to the exact matching client_nonce
      - Replay attempts after release return status='consumed' (HTTP 410)
      - Rejection permanently closes the session (HTTP 403)
      - Automatic expiry after ttl_seconds (HTTP 410)
    """

    def __init__(
        self,
        password,
        host,
        ports=None,
        mode="full",
        device_name="",
        build_commit="",
        ttl_seconds=DEFAULT_PAIR_TTL_SECONDS,
    ):
        self.session_id = secrets.token_hex(16)
        self._password = str(password)
        self.host = str(host)
        self.ports = list(ports or [8888])
        self.mode = str(mode)
        self.device_name = str(device_name)
        self.build_commit = str(build_commit)
        self.expires_at = time.time() + ttl_seconds
        self._lock = threading.Lock()
        self._client_nonce = None
        self._pc_nonce = None
        self._verification_code = None
        self._muse_label = None
        self._status = "waiting"  # waiting -> pending_approval -> approved -> consumed | rejected | expired

    @property
    def verification_code(self):
        with self._lock:
            return self._verification_code

    @property
    def status(self):
        with self._lock:
            if self._status in ("waiting", "pending_approval", "approved") and time.time() > self.expires_at:
                self._status = "expired"
                self._password = ""
            return self._status

    def handle_request(self, client_nonce, muse_label=""):
        with self._lock:
            if time.time() > self.expires_at:
                self._status = "expired"
                self._password = ""
                return 410, {"status": "expired"}
            if self._status == "consumed":
                return 410, {"status": "consumed"}
            if self._status == "rejected":
                return 403, {"status": "rejected"}
            if self._status != "waiting":
                return 409, {"status": "busy"}
            if not client_nonce or len(str(client_nonce)) < 16:
                return 400, {"error": "invalid client_nonce"}
            self._client_nonce = str(client_nonce)
            self._pc_nonce = secrets.token_hex(16)
            self._muse_label = str(muse_label or "")
            self._verification_code = compute_verification_code(
                self.session_id, self._client_nonce, self._pc_nonce
            )
            self._status = "pending_approval"
            return 200, {
                "status": "pending_approval",
                "pc_nonce": self._pc_nonce,
                "verification_code": self._verification_code,
                "device_name": self.device_name,
                "mode": self.mode,
                "ports": self.ports,
                "build_commit": self.build_commit,
            }

    def approve(self):
        with self._lock:
            if time.time() > self.expires_at:
                self._status = "expired"
                self._password = ""
                return False
            if self._status != "pending_approval":
                return False
            self._status = "approved"
            return True

    def reject(self):
        with self._lock:
            self._status = "rejected"
            self._password = ""

    def handle_poll(self, client_nonce):
        with self._lock:
            if time.time() > self.expires_at:
                self._status = "expired"
                self._password = ""
                return 410, {"status": "expired"}
            if self._status == "consumed":
                return 410, {"status": "consumed"}
            if self._status == "rejected":
                return 403, {"status": "rejected"}
            if not self._client_nonce or str(client_nonce) != self._client_nonce:
                return 403, {"status": "nonce_mismatch"}
            if self._status == "pending_approval":
                return 200, {"status": "pending_approval"}
            if self._status == "approved":
                pw = self._password
                self._password = ""
                self._status = "consumed"
                return 200, {
                    "status": "approved",
                    "host": self.host,
                    "ports": self.ports,
                    "mode": self.mode,
                    "device_name": self.device_name,
                    "build_commit": self.build_commit,
                    "password": pw,
                }
            return 410, {"status": self._status}


class _ThreadedHTTPServer(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True
    allow_reuse_address = True


def start_handoff_http_server(bind_ip, port, session, allow_loopback=False):
    """Start a temporary one-time HTTP pairing server bound strictly to bind_ip."""
    if not allow_loopback:
        driver.validate_host(bind_ip)

    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, fmt, *args):
            # Never log pairing requests/payloads to stderr.
            return

        def _send(self, code, obj):
            raw = json.dumps(obj).encode("utf-8")
            self.send_response(code)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(raw)))
            self.send_header("Connection", "close")
            self.end_headers()
            self.wfile.write(raw)

        def do_POST(self):
            peer_ip = self.client_address[0]
            if not allow_loopback:
                try:
                    driver.validate_host(peer_ip)
                except ValueError:
                    self._send(403, {"error": "peer outside Tailscale range"})
                    return
            prefix = "/pair/" + session.session_id + "/"
            if not self.path.startswith(prefix):
                self._send(404, {"error": "unknown session"})
                return
            action = self.path[len(prefix):]
            try:
                length = int(self.headers.get("Content-Length") or "0")
                if length <= 0 or length > 16384:
                    self._send(400, {"error": "invalid body length"})
                    return
                body = json.loads(self.rfile.read(length).decode("utf-8"))
            except Exception:
                self._send(400, {"error": "invalid JSON"})
                return
            if not isinstance(body, dict):
                self._send(400, {"error": "JSON object required"})
                return

            if action == "request":
                code, resp = session.handle_request(
                    body.get("client_nonce"), body.get("muse_label", "")
                )
                self._send(code, resp)
            elif action == "poll":
                code, resp = session.handle_poll(body.get("client_nonce"))
                self._send(code, resp)
            else:
                self._send(404, {"error": "unknown action"})

    srv = _ThreadedHTTPServer((bind_ip, int(port)), Handler)
    t = threading.Thread(target=srv.serve_forever, daemon=True)
    t.start()
    return srv


def main():
    parser = argparse.ArgumentParser(
        description="MuseUnleashed Core Cloud Handoff utility (no passwords printed)."
    )
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_claim = sub.add_parser("claim", help="Claim one-time PC-approved Tailnet handoff.")
    p_claim.add_argument("--host", required=True, help="PC Tailscale IPv4 or *.ts.net host.")
    p_claim.add_argument("--port", type=int, default=8887, help="Temporary pairing port.")
    p_claim.add_argument("--session", required=True, help="One-time pairing session ID.")
    p_claim.add_argument(
        "--workspace-dir",
        default=os.path.dirname(os.path.abspath(__file__)),
        help="Target directory for config.json, install-state.json, and jupyter-password.txt.",
    )
    p_claim.add_argument("--muse-label", default="Muse Cloud VM")
    p_claim.add_argument("--timeout", type=int, default=300)
    p_claim.add_argument("--verify-login", action="store_true")

    p_imp = sub.add_parser("import-file", help="Fallback: import uploaded password file.")
    p_imp.add_argument("--host", required=True)
    p_imp.add_argument("--port", type=int, default=8888)
    p_imp.add_argument("--password-file", required=True)
    p_imp.add_argument("--mode", default="full", choices=("full", "sandbox"))
    p_imp.add_argument("--device-name", default="")
    p_imp.add_argument("--build-commit", default="")
    p_imp.add_argument(
        "--workspace-dir",
        default=os.path.dirname(os.path.abspath(__file__)),
    )
    p_imp.add_argument("--verify-login", action="store_true")

    args = parser.parse_args()

    if args.cmd == "claim":
        def _print_code(meta):
            print(json.dumps({
                "event": "awaiting_pc_approval",
                "verification_code": meta["verification_code"],
                "device_name": meta["device_name"],
                "mode": meta["mode"],
            }), flush=True)

        result = claim_handoff(
            host=args.host,
            port=args.port,
            session_id=args.session,
            workspace_dir=args.workspace_dir,
            muse_label=args.muse_label,
            poll_timeout=args.timeout,
            on_code_ready=_print_code,
        )
        if args.verify_login:
            cfg = driver.load_config(result["config_path"])
            driver.login_session(cfg)
            result["login_verified"] = True
        print(json.dumps(result, indent=2))
        return

    if args.cmd == "import-file":
        with open(args.password_file, "r", encoding="utf-8-sig") as f:
            pw = f.read().strip()
        saved = write_cloud_handoff_files(
            workspace_dir=args.workspace_dir,
            host=args.host,
            ports=[args.port],
            password=pw,
            mode=args.mode,
            device_name=args.device_name,
            build_commit=args.build_commit,
            handoff_method="restricted-acl-file-fallback",
        )
        out = {"ok": True, "config_path": saved["config_path"], "state_path": saved["state_path"]}
        if args.verify_login:
            cfg = driver.load_config(saved["config_path"])
            driver.login_session(cfg)
            out["login_verified"] = True
        print(json.dumps(out, indent=2))


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, ValueError) as exc:  # TimeoutError is an OSError.
        print(json.dumps({"ok": False, "error": str(exc)}, indent=2))
        sys.exit(1)
