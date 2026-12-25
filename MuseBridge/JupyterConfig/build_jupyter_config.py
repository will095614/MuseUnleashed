#!/usr/bin/env python3
"""Generate isolated Jupyter Server configuration inside <InstallRoot>\\MuseBridge\\JupyterConfig.

Keeping MuseUnleashed's Jupyter configuration inside its own JUPYTER_CONFIG_DIR
prevents polluting the user's personal %USERPROFILE%\\.jupyter directory and
guarantees consistent security settings:
  - Terminals disabled (ServerApp.terminals_enabled = False)
  - Token authentication disabled (IdentityProvider.token = "") so only the
    locked password is accepted
  - XSRF checks kept enabled (ServerApp.disable_check_xsrf = False)
  - Cross-origin wildcard disabled (allow_origin = "", allow_origin_pat = "")
  - Sandbox mode wires SandboxContentsManager to block symlink/junction escapes
  - Command history wired through command_log.py (fails open: Jupyter still starts)

Password input is read ONLY via stdin (--password-stdin) or an existing hash
preserved from jupyter_server_config.json -- never via command-line arguments
or environment variables.
"""
import argparse
import hashlib
import hmac
import json
import os
import secrets
import sys


VALID_HASH_PREFIXES = ("argon2:", "sha1:", "sha256:", "sha512:")


def is_valid_jupyter_hash(value):
    """Return True if value looks like a valid Jupyter password hash string."""
    if not isinstance(value, str):
        return False
    v = value.strip()
    if not v or any(ch.isspace() for ch in v):
        return False
    if not any(v.startswith(p) for p in VALID_HASH_PREFIXES):
        return False
    if v.startswith("argon2:"):
        return len(v) > len("argon2:")
    parts = v.split(":")
    return len(parts) == 3 and bool(parts[1]) and bool(parts[2])


def extract_hash_from_json(json_path):
    """Extract and validate a Jupyter password hash from a server config JSON.

    Supports modern IdentityProvider.hashed_password,
    PasswordIdentityProvider.hashed_password, and legacy ServerApp.password.
    """
    if not json_path or not os.path.isfile(json_path):
        return None
    try:
        with open(json_path, "r", encoding="utf-8-sig") as f:
            data = json.load(f)
    except Exception:
        return None
    if not isinstance(data, dict):
        return None
    candidates = []
    for section, key in (
        ("IdentityProvider", "hashed_password"),
        ("PasswordIdentityProvider", "hashed_password"),
        ("ServerApp", "password"),
        ("NotebookApp", "password"),
    ):
        sec = data.get(section)
        if isinstance(sec, dict):
            candidates.append(sec.get(key))
    for cand in candidates:
        if is_valid_jupyter_hash(cand):
            return cand.strip()
    return None


def hash_jupyter_password(plaintext):
    """Hash password compatible with jupyter_server (uses jupyter_server.auth if available)."""
    try:
        from jupyter_server.auth import passwd
        return passwd(plaintext)
    except ImportError:
        # Pure-stdlib sha256 format accepted by jupyter_server.auth.passwd_check
        # when invoked outside the venv (e.g. unit tests).
        salt = secrets.token_hex(6)
        h = hashlib.sha256((plaintext + salt).encode("utf-8")).hexdigest()
        return "sha256:%s:%s" % (salt, h)


def verify_jupyter_password(hashed_password, plaintext):
    """Verify plaintext matches a jupyter_server hashed_password string."""
    if not hashed_password or not plaintext:
        return False
    try:
        from jupyter_server.auth import passwd_check
        return bool(passwd_check(hashed_password, plaintext))
    except ImportError:
        parts = str(hashed_password).split(":")
        if len(parts) == 3 and parts[0] in ("sha1", "sha256", "sha512"):
            algo, salt, digest = parts
            h = hashlib.new(algo, (plaintext + salt).encode("utf-8")).hexdigest()
            return hmac.compare_digest(h, digest)
        return False


def build_config(
    config_dir,
    mode="full",
    hashed_password=None,
    preserve_existing_hash=True,
    import_hash_from=None,
):
    """Write jupyter_server_config.json and jupyter_server_config.py into config_dir."""
    mode = str(mode or "").strip().lower()
    if mode not in ("full", "sandbox"):
        raise ValueError("mode must be 'full' or 'sandbox', got %r" % (mode,))

    os.makedirs(config_dir, exist_ok=True)
    json_path = os.path.join(config_dir, "jupyter_server_config.json")
    py_path = os.path.join(config_dir, "jupyter_server_config.py")

    final_hash = None
    if hashed_password is not None:
        if not is_valid_jupyter_hash(hashed_password):
            raise ValueError("hashed_password must have a valid Jupyter hash prefix (%s)" % ", ".join(VALID_HASH_PREFIXES))
        final_hash = hashed_password.strip()
    else:
        if preserve_existing_hash and os.path.isfile(json_path):
            final_hash = extract_hash_from_json(json_path)
        if not final_hash and import_hash_from:
            final_hash = extract_hash_from_json(import_hash_from)

    if not final_hash:
        raise ValueError(
            "hashed_password is required when no valid existing or imported hash is present"
        )

    # Note on allow_remote_access: Jupyter binds strictly to the Tailscale IPv4
    # address (--ip=<tailscale-ipv4>, never 0.0.0.0) and Windows Firewall allows
    # inbound port 8888 only from 100.64.0.0/10 and 127.0.0.1. Because the cloud
    # Muse VM connects from another Tailscale IP with Host: <tailscale-ip>:8888,
    # ServerApp.allow_remote_access must be True while XSRF, origin restrictions,
    # disabled terminals, and password-only auth remain enforced.
    cfg = {
        "IdentityProvider": {
            "hashed_password": final_hash,
            "token": "",
        },
        "PasswordIdentityProvider": {
            "hashed_password": final_hash,
            "token": "",
            "password_required": True,
        },
        "ServerApp": {
            "terminals_enabled": False,
            "disable_check_xsrf": False,
            "allow_origin": "",
            "allow_origin_pat": "",
            "allow_remote_access": True,
            "open_browser": False,
            "port_retries": 0,
        },
    }

    tmp_json = json_path + ".tmp"
    with open(tmp_json, "w", encoding="utf-8", newline="\n") as f:
        json.dump(cfg, f, indent=2)
        f.write("\n")
    os.replace(tmp_json, json_path)

    py_lines = [
        "# Auto-generated by MuseUnleashed build_jupyter_config.py",
        "# Isolated Jupyter configuration (JUPYTER_CONFIG_DIR). Do not share.",
        "import os",
        "import sys",
        "",
        "c = get_config()  # noqa: F821",
        "c.IdentityProvider.token = ''",
        "c.PasswordIdentityProvider.token = ''",
        "c.PasswordIdentityProvider.password_required = True",
        "c.ServerApp.terminals_enabled = False",
        "c.ServerApp.disable_check_xsrf = False",
        "c.ServerApp.allow_origin = ''",
        "c.ServerApp.allow_origin_pat = ''",
        "c.ServerApp.allow_remote_access = True",
        "c.ServerApp.open_browser = False",
        "c.ServerApp.port_retries = 0",
        "",
        "_cfg_dir = os.path.dirname(os.path.abspath(__file__))",
        "if _cfg_dir not in sys.path:",
        "    sys.path.insert(0, _cfg_dir)",
        "",
        "# Command history: lets the PC owner read what Muse ran in the Companion App.",
        "# It must never stop Muse, so a failure here is reported and Jupyter starts anyway.",
        "try:",
        "    import command_log",
        "    c.ServerApp.kernel_websocket_connection_class = command_log.install(_cfg_dir)",
        "except Exception as _exc:",
        "    print('MuseUnleashed: command history is off: %s' % _exc, file=sys.stderr)",
    ]
    if mode == "sandbox":
        py_lines.extend([
            "",
            "# Sandbox mode: block symlink and NTFS junction escapes out of SandboxDir",
            "from sandbox_contents import SandboxContentsManager",
            "if SandboxContentsManager is None:",
            "    raise RuntimeError('SandboxContentsManager could not load jupyter_server')",
            "c.ServerApp.contents_manager_class = SandboxContentsManager",
        ])

    tmp_py = py_path + ".tmp"
    with open(tmp_py, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(py_lines) + "\n")
    os.replace(tmp_py, py_path)
    return json_path, py_path


def main():
    parser = argparse.ArgumentParser(
        description="Write isolated MuseUnleashed Jupyter config."
    )
    parser.add_argument("--config-dir", required=True, help="Target JupyterConfig directory.")
    parser.add_argument("--mode", required=True, choices=("full", "sandbox"))
    parser.add_argument(
        "--password-stdin", action="store_true",
        help="Read plaintext password from stdin (never pass password via CLI args).",
    )
    parser.add_argument(
        "--allow-legacy-short", action="store_true",
        help="Allow preserving an existing legacy plaintext password shorter than 8 chars during migration/repair.",
    )
    parser.add_argument(
        "--verify-password-file", default=None,
        help="Verify that jupyter_server_config.json hash matches the given password file.",
    )
    parser.add_argument(
        "--preserve-hash", action="store_true",
        help="Keep existing hashed_password in jupyter_server_config.json (falls back to --import-hash-from if missing).",
    )
    parser.add_argument(
        "--import-hash-from", default=None,
        help="Import existing IdentityProvider.hashed_password or legacy ServerApp.password from a JSON file.",
    )
    args = parser.parse_args()

    if args.verify_password_file:
        json_path = os.path.join(args.config_dir, "jupyter_server_config.json")
        if not os.path.isfile(json_path):
            print("ERROR: jupyter_server_config.json not found", file=sys.stderr)
            sys.exit(1)
        stored = extract_hash_from_json(json_path) or ""
        with open(args.verify_password_file, "r", encoding="utf-8-sig") as f:
            pw = f.read().strip()
        if not verify_jupyter_password(stored, pw):
            print("ERROR: stored Jupyter password hash does not match password file", file=sys.stderr)
            sys.exit(1)
        print("OK: password hash matches password file")
        return

    hashed = None
    if args.password_stdin:
        pw = sys.stdin.read().strip()
        min_len = 1 if args.allow_legacy_short else 8
        if len(pw) < min_len:
            print("ERROR: password read from stdin is too short", file=sys.stderr)
            sys.exit(1)
        hashed = hash_jupyter_password(pw)
    elif not args.preserve_hash and not args.import_hash_from:
        print("ERROR: specify --password-stdin, --preserve-hash, or --import-hash-from", file=sys.stderr)
        sys.exit(1)

    try:
        build_config(
            args.config_dir,
            mode=args.mode,
            hashed_password=hashed,
            preserve_existing_hash=args.preserve_hash,
            import_hash_from=args.import_hash_from,
        )
    except ValueError as e:
        print("ERROR: %s" % e, file=sys.stderr)
        sys.exit(1)
    print("OK: wrote isolated Jupyter config in %s (mode=%s)" % (args.config_dir, args.mode))


if __name__ == "__main__":
    main()
