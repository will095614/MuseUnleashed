#!/usr/bin/env python3
"""Health check for the MuseUnleashed local Jupyter bridge, segment by segment.

Checks six segments in order:
  1. Tailscale            - client running and backend up (PC only; SKIP remotely)
  2. Jupyter              - login succeeds (config.json), IPv4-only bind (no 0.0.0.0
                            or IPv6), isolated JupyterConfig hardened (terminals
                            disabled, token disabled, SandboxContentsManager in sandbox)
  3. Tray                 - MuseBridgeTray process, actual running Tray/Jupyter
                            process privilege levels (elevated in sandbox = FAIL),
                            settings schema v2 fail-closed check, scheduled tasks &
                            RunLevel/Settings, firewall rules, venv & native kernelspec,
                            strict mode-aware install-folder ACL, password-file ACL and
                            SandboxDir isolation, watchdog heartbeat & failure budget
  4. Kernels              - kernel count on the server (FAIL when above threshold)
  5. agy CLI              - pack-aware optional Google channel: SKIP when not selected
                            in install-state.json (or before Google Pack is chosen);
                            FAIL when selected in install-state.json but missing/broken
  6. Hidden-window audit  - scans Windows PowerShell event log (ID 400, last 24h)
                            headlessly for Muse-caused launches lacking -WindowStyle Hidden

Supports ``--json`` for machine-readable output (strictly zero secrets) consumed
by MuseUnleashed-Setup.exe and Tray Fix bridge. Only the standard library plus
``jupyter/driver.py`` are required.
"""
import argparse
import csv
import ctypes
import datetime
import io
import json
import os
import platform
import re
import shutil
import subprocess
import sys
import time

_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0) if sys.platform == "win32" else 0
SUPPORTED_SETTINGS_SCHEMAS = (1, 2)


def _run_headless(*args, **kwargs):
    if _NO_WINDOW:
        kwargs["creationflags"] = (kwargs.get("creationflags") or 0) | _NO_WINDOW
    if "input" not in kwargs:
        kwargs.setdefault("stdin", subprocess.DEVNULL)
    return subprocess.run(*args, **kwargs)


DEFAULT_REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))

sys.path.insert(0, os.path.join(DEFAULT_REPO_ROOT, "jupyter"))
import driver


# Locale-independent Windows SIDs and access masks
_ACL_WRITE_MASK = 0x500D0156
_ACL_READ_MASK = 0x80120089  # ReadData | ReadEA | ReadAttrs | ReadPermissions | GENERIC_READ
_ACL_FULL_ALLOWED_SIDS = frozenset((
    "S-1-5-18",  # NT AUTHORITY\SYSTEM
    "S-1-5-32-544",  # BUILTIN\Administrators
    "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464",  # TrustedInstaller
))
_ACL_CREATOR_OWNER_SID = "S-1-3-0"
_ACL_BROAD_GROUP_SIDS = frozenset((
    "S-1-1-0",       # Everyone
    "S-1-5-11",      # Authenticated Users
    "S-1-5-32-545",  # BUILTIN\Users
    "S-1-5-32-546",  # BUILTIN\Guests
))
_VALID_JUPYTER_HASH_PREFIXES = ("argon2:", "sha1:", "sha256:", "sha512:")


def _is_valid_jupyter_hash(value):
    if not isinstance(value, str):
        return False
    v = value.strip()
    if not v or any(ch.isspace() for ch in v):
        return False
    if not any(v.startswith(p) for p in _VALID_JUPYTER_HASH_PREFIXES):
        return False
    if v.startswith("argon2:"):
        return len(v) > len("argon2:")
    parts = v.split(":")
    return len(parts) == 3 and bool(parts[1]) and bool(parts[2])


def _win_query_process_image(pid):
    if sys.platform != "win32":
        return None
    import ctypes.wintypes as wt
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    k32.OpenProcess.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
    k32.OpenProcess.restype = wt.HANDLE
    k32.CloseHandle.argtypes = [wt.HANDLE]
    k32.CloseHandle.restype = wt.BOOL
    k32.QueryFullProcessImageNameW.argtypes = [
        wt.HANDLE, wt.DWORD, wt.LPWSTR, ctypes.POINTER(wt.DWORD),
    ]
    k32.QueryFullProcessImageNameW.restype = wt.BOOL
    h = k32.OpenProcess(0x1000, False, int(pid))
    if not h:
        return None
    try:
        buf = ctypes.create_unicode_buffer(1024)
        sz = wt.DWORD(1024)
        if k32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(sz)):
            return buf.value
        return None
    finally:
        k32.CloseHandle(h)


def _win_check_process_elevation(pid):
    if sys.platform != "win32":
        return "error:non-windows"
    import ctypes.wintypes as wt
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    adv = ctypes.WinDLL("advapi32", use_last_error=True)
    k32.OpenProcess.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
    k32.OpenProcess.restype = wt.HANDLE
    k32.CloseHandle.argtypes = [wt.HANDLE]
    k32.CloseHandle.restype = wt.BOOL
    adv.OpenProcessToken.argtypes = [wt.HANDLE, wt.DWORD, ctypes.POINTER(wt.HANDLE)]
    adv.OpenProcessToken.restype = wt.BOOL
    adv.GetTokenInformation.argtypes = [
        wt.HANDLE, wt.DWORD, ctypes.c_void_p, wt.DWORD, ctypes.POINTER(wt.DWORD),
    ]
    adv.GetTokenInformation.restype = wt.BOOL

    h_proc = k32.OpenProcess(0x1000, False, int(pid))
    if not h_proc:
        err = ctypes.get_last_error()
        if err == 87:
            return "exited"
        if err == 5:
            return "access_denied"
        return "error:%d" % err
    h_tok = wt.HANDLE()
    try:
        if not adv.OpenProcessToken(h_proc, 0x0008, ctypes.byref(h_tok)):
            err = ctypes.get_last_error()
            return "access_denied" if err == 5 else "error:%d" % err
        elev = wt.DWORD(0)
        ret_len = wt.DWORD(0)
        if not adv.GetTokenInformation(
            h_tok, 20, ctypes.byref(elev), ctypes.sizeof(elev), ctypes.byref(ret_len)
        ):
            err = ctypes.get_last_error()
            return "access_denied" if err == 5 else "error:%d" % err
        return "elevated" if elev.value != 0 else "limited"
    finally:
        if h_tok.value:
            k32.CloseHandle(h_tok)
        k32.CloseHandle(h_proc)


def _evaluate_process_privileges(mode, proc_records):
    problems = []
    observed = []
    for pid, label, state in proc_records:
        if state == "exited":
            continue
        if state not in observed:
            observed.append(state)
        if mode == "sandbox":
            if state == "elevated":
                problems.append(
                    "sandbox mode violation: running %s (PID %d) is elevated "
                    "(expected Limited) - re-run MuseUnleashed-Setup.exe (Repair)"
                    % (label, pid)
                )
            elif state == "access_denied":
                problems.append(
                    "sandbox mode violation/unverified: cannot inspect token of "
                    "running %s (PID %d) (access denied - fail-closed)"
                    % (label, pid)
                )
            elif state != "limited":
                problems.append(
                    "sandbox mode: could not verify privilege level of %s (PID %d) (%s)"
                    % (label, pid, state)
                )
    summary = ("process privilege: %s" % "/".join(observed)) if observed else ""
    return problems, summary


def _evaluate_install_folder_acl(entries, allowed_user_sids=None, mode="full"):
    """Evaluate install-folder ACL rules strictly by mode.

    - full mode: ONLY SYSTEM (S-1-5-18), Administrators (S-1-5-32-544), and
      inherited TrustedInstaller (S-1-5-80-...) may have write/control bits.
      Regular users and broad groups fail so elevated tasks cannot be tampered with.
    - sandbox mode: installing user SID(s) + SYSTEM + Administrators +
      TrustedInstaller may write; broad groups (Everyone/Users/Authenticated Users/
      Guests) and other accounts fail.
    """
    allowed = set(_ACL_FULL_ALLOWED_SIDS)
    if str(mode or "full").strip().lower() == "sandbox":
        for s in allowed_user_sids or ():
            if s:
                allowed.add(str(s))

    findings = []
    seen = set()
    for item in entries:
        if str(item.get("access_type", "")).lower() != "allow":
            continue
        mask = int(item.get("rights_mask", 0)) & 0xFFFFFFFF
        if (mask & _ACL_WRITE_MASK) == 0:
            continue
        sid = str(item.get("sid", ""))
        if sid in allowed:
            continue
        if sid == _ACL_CREATOR_OWNER_SID and bool(item.get("inherit_only")):
            continue
        path = str(item.get("path", ""))
        key = (path.lower(), sid)
        if key in seen:
            continue
        seen.add(key)
        account = str(item.get("account") or "")
        principal = ("%s (%s)" % (account, sid)) if (account and account != sid) else sid
        rights_text = str(item.get("rights_text") or "")
        if not rights_text or re.match(r"^-?\d+$", rights_text):
            rights_text = "0x%08X" % mask
        findings.append("%s grants write (%s) to %s" % (path, rights_text, principal))
    return findings


def _evaluate_password_file_acl(entries, password_file, sandbox_dir=None, allowed_user_sids=None):
    """Verify password_file is outside SandboxDir and not readable/writable by broad groups."""
    findings = []
    if password_file and sandbox_dir:
        try:
            real_pw = os.path.normcase(os.path.realpath(os.path.abspath(password_file)))
            real_sb = os.path.normcase(os.path.realpath(os.path.abspath(sandbox_dir)))
            if os.path.commonpath([real_pw, real_sb]) == real_sb:
                findings.append(
                    "password_file %s is inside SandboxDir %s (forbidden)"
                    % (password_file, sandbox_dir)
                )
        except ValueError:
            pass

    allowed = set(_ACL_FULL_ALLOWED_SIDS)
    for s in allowed_user_sids or ():
        if s:
            allowed.add(str(s))

    for item in entries or ():
        if str(item.get("access_type", "")).lower() != "allow":
            continue
        sid = str(item.get("sid", ""))
        if sid in allowed:
            continue
        if sid == _ACL_CREATOR_OWNER_SID and bool(item.get("inherit_only")):
            continue
        mask = int(item.get("rights_mask", 0)) & 0xFFFFFFFF
        if (mask & (_ACL_WRITE_MASK | _ACL_READ_MASK)) != 0:
            account = str(item.get("account") or sid)
            findings.append("password_file grants access to unexpected principal %s (%s)" % (account, sid))
    return findings


def _command_history_state(config_dir):
    """Return (state, detail) of the command history: recording, off, not_started, or error.

    This is information, never a failure: Muse works without the history, and the Companion App
    shows the owner a warning when nothing is recorded.
    """
    log_dir = os.path.join(os.path.dirname(os.path.abspath(config_dir)), "CommandLog")
    if not os.path.isdir(log_dir):
        return "off", "MuseBridge\\CommandLog is missing (Setup -> Update or Repair creates it)"
    try:
        with open(os.path.join(log_dir, "recorder-status.json"), "r", encoding="utf-8") as f:
            status = json.load(f)
        pid = int(status.get("pid") or 0)
    except FileNotFoundError:
        return "not_started", "recording starts the next time Jupyter starts"
    except (OSError, ValueError, AttributeError, TypeError) as e:
        return "error", "recorder-status.json is unreadable: %s" % e
    if status.get("state") != "recording":
        return "error", str(status.get("error") or "unknown recorder problem")
    if sys.platform == "win32":
        image = os.path.basename(_win_query_process_image(pid) or "").lower()
        if not image.startswith(("python", "jupyter")):
            return "not_started", "the Jupyter that last recorded is gone"
    return "recording", ""


def _evaluate_jupyter_config_acl(entries, allowed_user_sids=None):
    """Verify MuseBridge\\JupyterConfig, jupyter_server_config.json, and MuseBridge\\CommandLog deny
    read/write to broad groups (Users, Everyone, Authenticated Users, Guests) and other local accounts."""
    allowed = set(_ACL_FULL_ALLOWED_SIDS)
    for s in allowed_user_sids or ():
        if s:
            allowed.add(str(s))

    findings = []
    seen = set()
    for item in entries or ():
        if str(item.get("access_type", "")).lower() != "allow":
            continue
        sid = str(item.get("sid", ""))
        if sid in allowed:
            continue
        if sid == _ACL_CREATOR_OWNER_SID and bool(item.get("inherit_only")):
            continue
        mask = int(item.get("rights_mask", 0)) & 0xFFFFFFFF
        if (mask & (_ACL_WRITE_MASK | _ACL_READ_MASK)) == 0:
            continue
        path = str(item.get("path", "JupyterConfig"))
        key = (path.lower(), sid)
        if key in seen:
            continue
        seen.add(key)
        account = str(item.get("account") or sid)
        principal = ("%s (%s)" % (account, sid)) if (account and account != sid) else sid
        is_log = path.replace("/", "\\").rstrip("\\").lower().endswith("\\commandlog")
        findings.append(
            "%s ACL violation: %s grants read/write access to %s (%s exposure)"
            % ("CommandLog" if is_log else "JupyterConfig", path, principal,
               "command history" if is_log else "password hash")
        )
    return findings


def _evaluate_settings_dict(settings_obj):
    """Validate MuseBridgeTray.settings.json dict.

    Returns (mode, has_boot, tray_port, sandbox_dir, user_profile, problems).
    Schema v2+ fails closed if Mode is missing; legacy v1 (no SchemaVersion)
    without Mode defaults to 'full'.
    """
    problems = []
    if not isinstance(settings_obj, dict):
        return "full", True, 8888, None, None, ["MuseBridgeTray.settings.json top level must be a JSON object"]

    sv = settings_obj.get("SchemaVersion", 1)
    if isinstance(sv, bool) or not isinstance(sv, int) or sv not in SUPPORTED_SETTINGS_SCHEMAS:
        problems.append("unsupported settings SchemaVersion: %r" % (sv,))
        sv = 2

    raw_mode = settings_obj.get("Mode")
    if raw_mode is None or (isinstance(raw_mode, str) and not raw_mode.strip()):
        if sv >= 2:
            problems.append("settings SchemaVersion %d missing required Mode ('full' or 'sandbox') - fail-closed" % sv)
            mode = "full"
        else:
            mode = "full"
    elif isinstance(raw_mode, str) and raw_mode.strip().lower() in ("full", "sandbox"):
        mode = raw_mode.strip().lower()
    else:
        problems.append("settings Mode must be 'full' or 'sandbox': %r" % (raw_mode,))
        mode = "full"

    has_boot = settings_obj.get("HasBootTask") is not False
    tray_port = 8888
    raw_port = settings_obj.get("Port")
    if raw_port is not None:
        if isinstance(raw_port, bool) or not isinstance(raw_port, int) or not (1 <= raw_port <= 65535):
            problems.append("settings Port is not a valid port: %r" % (raw_port,))
        else:
            tray_port = raw_port

    sandbox_dir = settings_obj.get("SandboxDir")
    if isinstance(sandbox_dir, str):
        sandbox_dir = sandbox_dir.strip() or None
    user_profile = settings_obj.get("UserProfile")
    if isinstance(user_profile, str):
        user_profile = user_profile.strip() or None
    return mode, has_boot, tray_port, sandbox_dir, user_profile, problems


def _evaluate_listeners_for_ports(netstat_output, ports):
    """Inspect netstat -ano lines and flag 0.0.0.0, IPv6, or non-Tailscale bindings."""
    problems = []
    bound_addrs = []
    port_set = {int(p) for p in ports}
    for ln in (netstat_output or "").splitlines():
        parts = ln.strip().split()
        if len(parts) < 5 or parts[0].upper() != "TCP" or parts[3].upper() != "LISTENING":
            continue
        local_ep = parts[1]
        # Handle IPv6 [::]:8888 or IPv4 100.64.1.2:8888
        if local_ep.startswith("["):
            m = re.match(r"^\[([^\]]+)\]:(\d+)$", local_ep)
            if not m:
                continue
            addr, port_s = m.group(1), m.group(2)
            is_v6 = True
        else:
            if ":" not in local_ep:
                continue
            addr, port_s = local_ep.rsplit(":", 1)
            is_v6 = False
        try:
            port_n = int(port_s)
        except ValueError:
            continue
        if port_n not in port_set:
            continue
        bound_addrs.append(local_ep)
        if is_v6:
            problems.append("port %d is listening on IPv6 (%s) - Jupyter must bind IPv4 Tailscale address only" % (port_n, local_ep))
        elif addr == "0.0.0.0":
            problems.append("port %d is listening on 0.0.0.0 - unsafe all-interface binding" % port_n)
        else:
            try:
                driver.validate_host(addr)
            except ValueError:
                problems.append("port %d is listening on non-Tailscale IP %s" % (port_n, addr))
    return problems, bound_addrs


def _find_listener_pids_for_port(netstat_output, port):
    """Return distinct listening PIDs bound to the given TCP port from netstat -ano."""
    pids = []
    target = int(port)
    for ln in (netstat_output or "").splitlines():
        parts = ln.strip().split()
        if len(parts) < 5 or parts[0].upper() != "TCP" or parts[3].upper() != "LISTENING":
            continue
        local_ep = parts[1]
        if ":" not in local_ep:
            continue
        try:
            port_n = int(local_ep.rsplit(":", 1)[1])
            pid = int(parts[4])
        except ValueError:
            continue
        if port_n == target and pid > 0 and pid not in pids:
            pids.append(pid)
    return pids


def _evaluate_firewall_rules(rule_records, expected_port=8888):
    """Verify the 3 required MuseBridge firewall rules exist, are enabled, and cover expected_port."""
    required = ("MuseBridge-Allow-Tailnet", "MuseBridge-Block-LAN", "MuseBridge-Block-Public")
    by_name = {}
    for rec in rule_records or ():
        name = str(rec.get("name") or "").strip()
        if not name:
            continue
        by_name.setdefault(name, []).append(rec)

    problems = []
    port_str = str(int(expected_port))
    for r in required:
        matches = by_name.get(r) or []
        if not matches:
            problems.append("firewall rule missing: %s" % r)
            continue
        enabled_matches = [m for m in matches if str(m.get("enabled", "")).strip().lower() == "true"]
        if not enabled_matches:
            problems.append("firewall rule disabled: %s" % r)
            continue
        port_ok = False
        for m in enabled_matches:
            lp = m.get("local_port")
            if lp is None or lp == "":
                port_ok = True
                break
            ports = lp if isinstance(lp, list) else [str(lp)]
            if any(str(p).strip() == port_str for p in ports):
                port_ok = True
                break
        if not port_ok:
            problems.append("firewall rule %s does not match configured port %s" % (r, port_str))
    return problems


def _evaluate_isolated_jupyter_config(config_dir, mode):
    """Verify <InstallRoot>\\MuseBridge\\JupyterConfig hardening settings."""
    problems = []
    json_path = os.path.join(config_dir, "jupyter_server_config.json")
    py_path = os.path.join(config_dir, "jupyter_server_config.py")
    if not os.path.isfile(json_path):
        return ["isolated Jupyter config missing: %s" % json_path]
    try:
        with open(json_path, "r", encoding="utf-8-sig") as f:
            cfg = json.load(f)
    except Exception as e:
        return ["isolated jupyter_server_config.json invalid JSON: %s" % e]

    if not isinstance(cfg, dict):
        return ["isolated jupyter_server_config.json top level must be a JSON object"]

    idp = cfg.get("IdentityProvider")
    if not isinstance(idp, dict):
        idp = {}
    sa = cfg.get("ServerApp")
    if not isinstance(sa, dict):
        sa = {}
    if not _is_valid_jupyter_hash(idp.get("hashed_password")):
        problems.append("isolated jupyter_server_config.json missing valid IdentityProvider.hashed_password")
    if idp.get("token") != "":
        problems.append("isolated jupyter_server_config.json must disable token auth (IdentityProvider.token == '')")
    if sa.get("terminals_enabled") is not False:
        problems.append("isolated jupyter_server_config.json must set ServerApp.terminals_enabled = false")
    if sa.get("disable_check_xsrf") is True:
        problems.append("isolated jupyter_server_config.json must not disable XSRF protection")
    if sa.get("allow_origin") not in (None, ""):
        problems.append("isolated jupyter_server_config.json must not widen ServerApp.allow_origin")

    if mode == "sandbox":
        if not os.path.isfile(py_path):
            problems.append("sandbox mode missing isolated jupyter_server_config.py")
        else:
            with open(py_path, "r", encoding="utf-8-sig") as fh:
                py_txt = fh.read()
            if "SandboxContentsManager" not in py_txt:
                problems.append("sandbox jupyter_server_config.py does not wire SandboxContentsManager")
    return problems


def _load_config_allow_missing_pc_password(config_path):
    """Load config.json; if the ONLY missing item is password_file, still validate
    schema_version, host, and ports and return (cfg, True, None) so Windows PC checks
    can validate Tailnet IPv4 binding, isolated JupyterConfig hash, and /login HTTP 200."""
    try:
        return driver.load_config(config_path), False, None
    except (FileNotFoundError, ValueError) as orig_err:
        if not os.path.isfile(config_path):
            return None, False, str(orig_err)
        try:
            with open(config_path, "r", encoding="utf-8-sig") as f:
                cfg = json.load(f)
            if not isinstance(cfg, dict):
                return None, False, str(orig_err)
            schema_ver = cfg.get("schema_version", 1)
            if (
                isinstance(schema_ver, bool)
                or not isinstance(schema_ver, int)
                or schema_ver not in driver.SUPPORTED_CONFIG_SCHEMA_VERSIONS
            ):
                return None, False, str(orig_err)
            host = driver.validate_host(cfg.get("host", ""), source=config_path)
            ports = cfg.get("ports") or [8888]
            if not isinstance(ports, list) or not ports or any(isinstance(p, bool) for p in ports):
                return None, False, str(orig_err)
            port_ints = [int(p) for p in ports]
            if any(p < 1 or p > 65535 for p in port_ints):
                return None, False, str(orig_err)
            pw_file = os.path.expandvars(
                os.path.expanduser(str(cfg.get("password_file", "")).strip())
            )
            if not pw_file or pw_file.startswith("<"):
                return None, False, str(orig_err)
            if not os.path.isabs(pw_file):
                pw_file = os.path.normpath(
                    os.path.join(os.path.dirname(os.path.abspath(config_path)), pw_file)
                )
            # Only treat as user-deleted plaintext when password_file literally does not exist.
            # Existing empty/directory/unreadable files remain hard errors.
            if os.path.exists(pw_file):
                return None, False, str(orig_err)
            cfg["_resolved_host"] = host
            cfg["_resolved_ports"] = port_ints
            cfg["_resolved_password_file"] = pw_file
            cfg["_resolved_schema_version"] = schema_ver
            cfg["_pc_password_missing"] = True
            return cfg, True, None
        except Exception:
            return None, False, str(orig_err)


def _probe_login_http_200(config, timeout=5):
    """Verify http://<host>:<port>/login returns HTTP 200 without requiring plaintext password."""
    host = driver.validate_host(config["_resolved_host"])
    ports = config.get("_resolved_ports") or [8888]
    last_err = None
    for port in ports:
        url = "http://%s:%d/login" % (host, int(port))
        cj = driver.http.cookiejar.CookieJar()
        opener = driver._opener(cj)
        req = driver.urllib.request.Request(url)
        try:
            with opener.open(req, timeout=timeout) as r:
                if r.status == 200:
                    return "http://%s:%d" % (host, int(port)), None
                last_err = "%s returned HTTP %d" % (url, r.status)
        except driver.urllib.error.HTTPError as e:
            code = e.code
            try:
                e.close()
            except Exception:
                pass
            last_err = "%s returned HTTP %d" % (url, code)
        except Exception as e:
            last_err = "%s unreachable (%s)" % (url, e)
    return None, last_err or "no configured port answered HTTP 200 on /login"


def _ps51_env(base_env=None):
    """Ensure Windows PowerShell 5.1 loads its native modules even when called from pwsh."""
    env = dict(os.environ if base_env is None else base_env)
    sys_root = env.get("SystemRoot") or r"C:\Windows"
    prog_files = env.get("ProgramFiles") or r"C:\Program Files"
    defaults = [
        os.path.join(sys_root, "System32", "WindowsPowerShell", "v1.0", "Modules"),
        os.path.join(prog_files, "WindowsPowerShell", "Modules"),
    ]
    raw = env.get("PSModulePath") or ""
    kept = [p for p in raw.split(";") if p and not re.search(r"(?i)\\PowerShell\\\d+\\", p)]
    seen = set()
    ordered = []
    for p in defaults + kept:
        norm = p.rstrip("\\").lower()
        if norm not in seen:
            seen.add(norm)
            ordered.append(p)
    env["PSModulePath"] = ";".join(ordered)
    return env


def _collect_windows_acls(paths, settings_user_profile=None):
    ps_script = (
        "$ErrorActionPreference = 'Stop'; "
        "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; "
        "$paths = ConvertFrom-Json $env:MUSE_ACL_PATHS; "
        "$allowedUsers = @(); "
        "try { $u = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value; if ($u) { $allowedUsers += $u } } catch {}; "
        "$up = $env:MUSE_USER_PROFILE; "
        "if ($up) { "
        "  $upNorm = $up.TrimEnd('\\'); "
        "  try { $upNorm = [System.IO.Path]::GetFullPath($up).TrimEnd('\\') } catch {}; "
        "  try { "
        "    Get-ChildItem 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\ProfileList' -ErrorAction SilentlyContinue | ForEach-Object { "
        "      $sn = $_.PSChildName; "
        "      if ($sn -match '^S-1-5-21-.*-\\d+$') { "
        "        $rp = (Get-ItemProperty -LiteralPath $_.PSPath -Name ProfileImagePath -ErrorAction SilentlyContinue).ProfileImagePath; "
        "        if ($rp) { "
        "          $ep = [System.Environment]::ExpandEnvironmentVariables([string]$rp).TrimEnd('\\'); "
        "          try { $ep = [System.IO.Path]::GetFullPath($ep).TrimEnd('\\') } catch {}; "
        "          if ($ep.Equals($upNorm, [System.StringComparison]::OrdinalIgnoreCase) -and $allowedUsers -notcontains $sn) { $allowedUsers += $sn } "
        "        } "
        "      } "
        "    } "
        "  } catch {}; "
        "  if (Test-Path -LiteralPath $up) { "
        "    try { $os = (Get-Acl -LiteralPath $up).GetOwner([System.Security.Principal.SecurityIdentifier]).Value; "
        "      if ($os -and $os -match '^S-1-5-21-.*-\\d+$' -and $allowedUsers -notcontains $os) { $allowedUsers += $os } "
        "    } catch {} "
        "  } "
        "}; "
        "$entries = @(); "
        "foreach ($d in @($paths)) { "
        "  if (-not (Test-Path -LiteralPath $d)) { continue }; "
        "  $acl = Get-Acl -LiteralPath $d -ErrorAction Stop; "
        "  foreach ($r in $acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier])) { "
        "    $sid = $r.IdentityReference.Value; "
        "    $acct = ''; "
        "    try { $acct = $r.IdentityReference.Translate([System.Security.Principal.NTAccount]).Value } catch {}; "
        "    $mask = [uint32]($r.FileSystemRights.value__ -band 0xFFFFFFFFL); "
        "    $inhOnly = (($r.PropagationFlags -band [System.Security.AccessControl.PropagationFlags]::InheritOnly) -ne 0); "
        "    $entries += [ordered]@{ path=$d; sid=$sid; account=$acct; rights_mask=$mask; rights_text=\"$($r.FileSystemRights)\"; access_type=\"$($r.AccessControlType)\"; is_inherited=[bool]$r.IsInherited; inherit_only=[bool]$inhOnly }; "
        "  } "
        # An owner may change the permissions at any time, so the owner counts as someone with write access.
        "  $own = $acl.GetOwner([System.Security.Principal.SecurityIdentifier]).Value; "
        "  $entries += [ordered]@{ path=$d; sid=$own; account=$acl.Owner; rights_mask=[uint32]0xC0000; rights_text='owner'; access_type='Allow'; is_inherited=$false; inherit_only=$false }; "
        "}; "
        "ConvertTo-Json -Depth 4 -Compress @{ allowed_user_sids=$allowedUsers; entries=$entries }"
    )
    env = dict(os.environ)
    env["MUSE_ACL_PATHS"] = json.dumps(list(paths))
    env["MUSE_USER_PROFILE"] = str(settings_user_profile or "")
    res = _run_headless(
        ["powershell", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", ps_script],
        capture_output=True, text=True, encoding="utf-8", errors="replace",
        timeout=30, env=_ps51_env(env),
    )
    if res.returncode != 0:
        raise RuntimeError((res.stderr or res.stdout or "Get-Acl failed").strip())
    data = json.loads((res.stdout or "{}").strip() or "{}")
    return data.get("entries") or [], data.get("allowed_user_sids") or []


def _load_install_state(install_root, config_path=None, explicit_state_path=None):
    candidates = []
    if explicit_state_path:
        candidates.append(explicit_state_path)
    candidates.append(os.path.join(install_root, "MuseBridge", "Tray", "install-state.json"))
    if config_path:
        candidates.append(os.path.join(os.path.dirname(os.path.abspath(config_path)), "install-state.json"))
    for p in candidates:
        if p and os.path.isfile(p):
            try:
                with open(p, "r", encoding="utf-8-sig") as f:
                    data = json.load(f)
                if isinstance(data, dict):
                    return data, p
            except Exception:
                return None, p
    return None, None


def _evaluate_hidden_window_events(items):
    """Classify Windows PowerShell Event ID 400 HostApplication entries.

    Returns (muse_defects, interactive_notes). Ignores launches already marked
    hidden, manual/interactive user or IDE shells (e.g. Antigravity UTF-8 wrapper),
    and interactive installer/build scripts. Flags real Muse-automated launches
    lacking -WindowStyle Hidden.
    """
    hidden_re = re.compile(r"(?i)(?:-windowstyle\s+(?:hidden|1)|-w\s+(?:hidden|1))\b")
    bg_scripts = ("wmi-run.ps1", "_agy_wrapper.ps1", "musebridge-fix.ps1")
    manual_scripts = ("install-fallback.ps1", "build-installer.ps1", "runlocalmuse.bat")
    muse_markers = ("museunleashed", "musebridge", "wmi-run.ps1", "_agy_wrapper.ps1", "check-all.ps1")
    muse_defects = []
    interactive_notes = 0
    for item in items or []:
        app = str((item or {}).get("app") or "")
        low = app.lower()
        if hidden_re.search(app):
            interactive_notes += 1
            continue
        if any(ms in low for ms in manual_scripts):
            interactive_notes += 1
            continue
        if "try { $outputencoding = [system.text.utf8encoding]::new($false)" in low:
            interactive_notes += 1
            continue
        is_bg_script = any(bs in low for bs in bg_scripts)
        is_auto_ps = (
            "-noninteractive" in low
            or "-encodedcommand" in low
            or "-enc " in low
            or ("-noprofile" in low and "-file" in low)
        )
        mentions_muse = any(k in low for k in muse_markers)
        if is_bg_script or (is_auto_ps and mentions_muse):
            muse_defects.append(app[:140])
        else:
            interactive_notes += 1
    return muse_defects, interactive_notes


class HealthRunner:
    def __init__(self, install_root, config_path=None, install_state_path=None,
                 kernel_warn_above=10, skip_hidden_audit=False, json_mode=False):
        self.install_root = os.path.abspath(install_root)
        self.tray_dir = os.path.join(self.install_root, "MuseBridge", "Tray")
        self.config_dir = os.path.join(self.install_root, "MuseBridge", "JupyterConfig")
        self.command_log_dir = os.path.join(self.install_root, "MuseBridge", "CommandLog")
        self.venv_dir = os.path.join(self.install_root, "jupyter-env")
        self.venv_python = os.path.join(self.venv_dir, "Scripts", "python.exe")
        self.venv_jupyter = os.path.join(self.venv_dir, "Scripts", "jupyter.exe")
        self.tray_exe = os.path.join(self.tray_dir, "MuseBridgeTray.exe")
        self.tray_settings = os.path.join(self.tray_dir, "MuseBridgeTray.settings.json")
        self.config_path = config_path or os.path.join(self.install_root, "jupyter", "config.json")
        self.install_state_path = install_state_path
        self.kernel_warn_above = kernel_warn_above
        self.skip_hidden_audit = skip_hidden_audit
        self.json_mode = json_mode
        self.results = []
        self.detected_mode = "full"
        self.settings_schema_version = 1
        self.pc_password_missing = False

    def segment(self, name, state, detail):
        self.results.append({"name": name, "state": state, "detail": detail})
        if not self.json_mode:
            print("[%s] %s - %s" % (state, name, detail))

    def step_done(self, finished):
        # The Companion App and Setup show this in a progress bar. Off unless asked for.
        if os.environ.get("MUSE_CHECK_PROGRESS") == "1":
            print("PROGRESS %d/6" % finished, file=sys.stderr, flush=True)

    def check_tailscale(self):
        if platform.system() != "Windows":
            self.segment("Tailscale", "SKIP", "not on the PC; Jupyter login proves tunnel")
            return
        exe = shutil.which("tailscale")
        if not exe:
            fallback = r"C:\Program Files\Tailscale\tailscale.exe"
            if os.path.exists(fallback):
                exe = fallback
        if not exe:
            self.segment("Tailscale", "FAIL", "tailscale command not found")
            return
        try:
            proc = _run_headless(
                [exe, "status", "--json"], capture_output=True, text=True,
                encoding="utf-8", errors="replace", timeout=30,
            )
            if proc.returncode != 0:
                self.segment("Tailscale", "FAIL", "tailscale status --json exited %d" % proc.returncode)
                return
            data = json.loads(proc.stdout)
            state = data.get("BackendState")
            online = (data.get("Self") or {}).get("Online") is True
            if state == "Running" and online:
                self.segment("Tailscale", "PASS", "client up (BackendState=Running, Self.Online=true)")
            else:
                self.segment("Tailscale", "FAIL", "tailscale not online (BackendState=%s, Self.Online=%s)" % (state, online))
        except Exception as e:
            self.segment("Tailscale", "FAIL", "tailscale check failed: %s" % e)

    def check_jupyter(self, config):
        session = None
        problems = []
        base = None
        pc_pw_missing = bool((config or {}).get("_pc_password_missing"))

        if pc_pw_missing:
            if platform.system() != "Windows":
                self.segment(
                    "Jupyter", "FAIL",
                    "config %s: password_file not found: %s"
                    % (self.config_path, config.get("_resolved_password_file")),
                )
                return None
            # Windows PC where user intentionally removed PC-side jupyter-password.txt after
            # Cloud Handoff: still enforce isolated JupyterConfig + valid hash, IPv4-only
            # Tailnet listener binding, and live HTTP 200 on /login.
            problems.extend(_evaluate_isolated_jupyter_config(self.config_dir, self.detected_mode))
            try:
                ns = _run_headless(["netstat", "-ano"], capture_output=True, text=True, errors="replace", timeout=20)
                bind_probs, bound_addrs = _evaluate_listeners_for_ports(
                    ns.stdout or "", config.get("_resolved_ports") or [8888]
                )
                problems.extend(bind_probs)
                if not bound_addrs and not bind_probs:
                    problems.append("no listening TCP socket found on configured port(s)")
            except Exception as e:
                problems.append("could not inspect TCP listeners: %s" % e)

            base, probe_err = _probe_login_http_200(config)
            if probe_err:
                problems.append("HTTP 200 /login check failed: %s" % probe_err)

            if problems:
                self.segment("Jupyter", "FAIL", "; ".join(problems))
                return None
            self.pc_password_missing = True
            self.segment(
                "Jupyter", "PASS",
                "HTTP 200 on %s/login; IPv4-only Tailnet bind; isolated JupyterConfig & hash verified "
                "(PC plaintext password file intentionally removed by user; cloud login unaffected)"
                % base,
            )
            return None

        try:
            opener, cj, base = driver.login_session(config)
            session = (opener, cj, base)
        except Exception as e:
            problems.append(str(e))

        if platform.system() == "Windows":
            try:
                ns = _run_headless(["netstat", "-ano"], capture_output=True, text=True, errors="replace", timeout=20)
                bind_probs, _ = _evaluate_listeners_for_ports(ns.stdout or "", config.get("_resolved_ports") or [8888])
                problems.extend(bind_probs)
            except Exception as e:
                problems.append("could not inspect TCP listeners: %s" % e)

            if os.path.isdir(self.config_dir) or self.detected_mode == "sandbox" or self.settings_schema_version >= 2:
                problems.extend(_evaluate_isolated_jupyter_config(self.config_dir, self.detected_mode))

        if problems:
            self.segment("Jupyter", "FAIL", "; ".join(problems))
            return session
        self.segment("Jupyter", "PASS", "login ok on %s; IPv4-only Tailnet bind; isolated JupyterConfig verified" % base)
        return session

    def check_tray(self, config):
        if platform.system() != "Windows":
            self.segment("Tray", "SKIP", "not on the PC")
            return

        problems = []
        mode = "full"
        has_boot = True
        tray_port = 8888
        sandbox_dir = None
        settings_user_profile = None

        if not os.path.isfile(self.tray_settings):
            problems.append("MuseBridgeTray.settings.json missing (fail-closed)")
        else:
            try:
                with open(self.tray_settings, "r", encoding="utf-8-sig") as f:
                    s_obj = json.load(f)
                mode, has_boot, tray_port, sandbox_dir, settings_user_profile, s_probs = _evaluate_settings_dict(s_obj)
                self.detected_mode = mode
                problems.extend(s_probs)
                if mode == "sandbox":
                    eff_sb = sandbox_dir or os.path.join(self.install_root, "workspace")
                    sandbox_dir = eff_sb
                    if not os.path.isdir(eff_sb):
                        problems.append("SandboxDir does not exist: %s" % eff_sb)
            except Exception as e:
                problems.append("MuseBridgeTray.settings.json invalid JSON (%s) - fail-closed" % e)

        try:
            proc = _run_headless(
                ["tasklist", "/FO", "CSV", "/NH", "/FI", "IMAGENAME eq MuseBridgeTray.exe"],
                capture_output=True, text=True, errors="replace", timeout=30,
            )
            tray_pids = []
            for row in csv.reader(io.StringIO(proc.stdout or "")):
                if len(row) >= 2 and row[0].strip().lower() == "musebridgetray.exe":
                    try:
                        pid = int(row[1].strip())
                    except ValueError:
                        continue
                    img = _win_query_process_image(pid)
                    if img and os.path.normcase(os.path.normpath(img)) != os.path.normcase(os.path.normpath(self.tray_exe)):
                        continue
                    tray_pids.append(pid)
            if not tray_pids:
                problems.append("MuseBridgeTray process not running")

            required = ("MuseBridge-Login", "MuseBridge-Boot", "MuseBridge-Watchdog") if has_boot else ("MuseBridge-Login", "MuseBridge-Watchdog")
            found = []
            for name in required:
                t = _run_headless(["schtasks", "/query", "/tn", name], capture_output=True, text=True, errors="replace", timeout=20)
                if t.returncode == 0:
                    found.append(name)
            missing_tasks = [n for n in required if n not in found]
            if missing_tasks:
                problems.append("scheduled task(s) missing: %s" % ", ".join(missing_tasks))
            else:
                task_names = ",".join("'%s'" % n for n in required)
                ps = (
                    "Get-ScheduledTask -TaskName " + task_names + " -ErrorAction Stop | "
                    "ForEach-Object { $_.TaskName + ':' + $_.Settings.DisallowStartIfOnBatteries + ',' + "
                    "$_.Settings.StopIfGoingOnBatteries + ',' + $_.Settings.ExecutionTimeLimit + ',' + "
                    "$_.Principal.LogonType + ',' + $_.Principal.RunLevel }"
                )
                sp = _run_headless(
                    ["powershell", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", ps],
                    capture_output=True, text=True, errors="replace", timeout=30, env=_ps51_env(),
                )
                lines = [ln.strip() for ln in (sp.stdout or "").splitlines() if ln.strip()]
                expected_rl = "Limited" if mode == "sandbox" else "Highest"
                bad = []
                for ln in lines:
                    tname = ln.split(":", 1)[0]
                    if tname in ("MuseBridge-Watchdog", "MuseBridge-Boot"):
                        if not ln.endswith(":False,False,PT0S,S4U," + expected_rl):
                            bad.append(ln)
                    elif ":False,False,PT0S," not in ln or not ln.endswith("," + expected_rl):
                        bad.append(ln)
                if sp.returncode != 0 or len(lines) != len(required) or bad:
                    problems.append("task settings/RunLevel mismatch (expected %s): %s" % (expected_rl, "; ".join(bad) or "unreadable"))

            fw_rules = ("MuseBridge-Allow-Tailnet", "MuseBridge-Block-LAN", "MuseBridge-Block-Public")
            fw_ps = (
                "$out = @(); "
                "Get-NetFirewallRule -DisplayName " + ",".join("'%s'" % r for r in fw_rules) +
                " -ErrorAction SilentlyContinue | ForEach-Object { "
                "$pf = $_ | Get-NetFirewallPortFilter -ErrorAction SilentlyContinue; "
                "$out += [ordered]@{ name=$_.DisplayName; enabled=\"$($_.Enabled)\"; local_port=$pf.LocalPort } }; "
                "ConvertTo-Json -Depth 3 -Compress $out"
            )
            fw_res = _run_headless(
                ["powershell", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", fw_ps],
                capture_output=True, text=True, errors="replace", timeout=30, env=_ps51_env(),
            )
            fw_raw = (fw_res.stdout or "").strip()
            fw_records = json.loads(fw_raw) if fw_raw else []
            if isinstance(fw_records, dict):
                fw_records = [fw_records]
            problems.extend(_evaluate_firewall_rules(fw_records, expected_port=tray_port))

            if not (os.path.isfile(self.venv_python) and os.path.isfile(self.venv_jupyter)):
                problems.append("venv incomplete: python.exe or jupyter.exe missing")
            else:
                ks = _run_headless([self.venv_jupyter, "kernelspec", "list", "--json"], capture_output=True, text=True, errors="replace", timeout=30)
                if ks.returncode != 0:
                    problems.append("jupyter kernelspec list failed (exit %d)" % ks.returncode)
                else:
                    spec = (json.loads(ks.stdout or "{}").get("kernelspecs", {}).get("python3", {}))
                    rdir = (spec.get("resource_dir") or "").replace("/", "\\").lower()
                    vpref = (os.path.normcase(os.path.normpath(self.venv_dir)).replace("/", "\\").rstrip("\\") + "\\").lower()
                    if not rdir.startswith(vpref):
                        problems.append("python3 kernelspec points outside venv: %s" % (rdir or "missing"))
                    bp = _run_headless([self.venv_python, "-c", "import sys; print(sys.base_prefix)"], capture_output=True, text=True, errors="replace", timeout=20)
                    if "anaconda" in (bp.stdout or "").lower() or "miniconda" in (bp.stdout or "").lower():
                        problems.append("venv base is Anaconda/Miniconda")

            if not os.path.isfile(self.tray_exe):
                problems.append("MuseBridgeTray.exe missing")

            # Heartbeat
            hb_age = None
            for hb in (os.path.join(self.tray_dir, "heartbeat-ui.txt"), os.path.join(self.tray_dir, "heartbeat-headless.txt")):
                if os.path.exists(hb):
                    age = time.time() - os.path.getmtime(hb)
                    if hb_age is None or age < hb_age:
                        hb_age = age
            if hb_age is None:
                problems.append("no heartbeat file")
            elif hb_age < -60:
                problems.append("heartbeat timestamp in future")
            elif hb_age > 300:
                problems.append("heartbeat stale (%d s old)" % int(hb_age))

            # Process privilege check (both MuseBridgeTray and listening Jupyter server PID)
            targets = {pid: "MuseBridgeTray" for pid in tray_pids}
            try:
                ns = _run_headless(["netstat", "-ano"], capture_output=True, text=True, errors="replace", timeout=20)
                for jpid in _find_listener_pids_for_port(ns.stdout or "", tray_port):
                    if jpid not in targets:
                        targets[jpid] = "Jupyter"
            except Exception:
                pass
            proc_records = [(pid, lbl, _win_check_process_elevation(pid)) for pid, lbl in targets.items()]
            pp_probs, priv_sum = _evaluate_process_privileges(mode, proc_records)
            problems.extend(pp_probs)

            # Strict mode-aware install-folder ACL + JupyterConfig read ACL + password-file ACL
            acl_dirs = [d for d in (self.install_root, self.tray_dir, self.config_dir, self.command_log_dir, self.venv_dir) if os.path.isdir(d)]
            entries, allowed_users = _collect_windows_acls(acl_dirs, settings_user_profile=settings_user_profile)
            acl_findings = _evaluate_install_folder_acl(entries, allowed_user_sids=allowed_users, mode=mode)
            if acl_findings:
                problems.append("install-folder ACL violation (%s mode): %s" % (mode, "; ".join(acl_findings)))

            jcfg_paths = [
                p for p in (self.config_dir, os.path.join(self.config_dir, "jupyter_server_config.json"), self.command_log_dir)
                if os.path.exists(p)
            ]
            if jcfg_paths:
                jcfg_entries, jcfg_allowed = _collect_windows_acls(jcfg_paths, settings_user_profile=settings_user_profile)
                problems.extend(_evaluate_jupyter_config_acl(jcfg_entries, allowed_user_sids=jcfg_allowed))

            pw_file = (config or {}).get("_resolved_password_file")
            if pw_file and os.path.isfile(pw_file):
                pw_entries, pw_allowed = _collect_windows_acls([pw_file], settings_user_profile=settings_user_profile)
                pw_findings = _evaluate_password_file_acl(pw_entries, pw_file, sandbox_dir=sandbox_dir, allowed_user_sids=pw_allowed)
                problems.extend(pw_findings)

            notes = []
            if os.path.exists(os.path.join(self.tray_dir, "watchdog_pause_until.txt")):
                notes.append("watchdog paused")
            if os.path.exists(os.path.join(self.tray_dir, "user_stopped.flag")):
                notes.append("user_stopped.flag present")
            note_str = ("; " + "; ".join(notes)) if notes else ""

            if problems:
                self.segment("Tray", "FAIL", "; ".join(problems) + note_str)
            else:
                self.segment("Tray", "PASS",
                             "mode=%s (%s); tasks=%s; firewall=3/3; venv/kernelspec ok; strict ACL ok; heartbeat=%ds%s"
                             % (mode, priv_sum or "checked", ",".join(found), int(hb_age or 0), note_str))
        except Exception as e:
            self.segment("Tray", "FAIL", "tray check error: %s" % e)

    def check_kernels(self, session):
        if session is None:
            if self.pc_password_missing:
                self.segment("Kernels", "SKIP", "skipped: PC plaintext password file removed by user (no PC plaintext password)")
            else:
                self.segment("Kernels", "SKIP", "skipped: Jupyter login failed above")
            return
        opener, cj, base = session
        try:
            kernels = driver.list_kernels(opener, cj, base=base)
        except Exception as e:
            self.segment("Kernels", "FAIL", "could not list kernels: %s" % e)
            return
        count = len(kernels)
        if count > self.kernel_warn_above:
            self.segment("Kernels", "FAIL",
                         "%d kernels on server (above %d); clean manually via Tray Fix -> Clean Idle Kernels or cleanup-kernels.py"
                         % (count, self.kernel_warn_above))
        else:
            self.segment("Kernels", "PASS", "%d kernel(s) on server" % count)

    def check_agy(self):
        if platform.system() != "Windows":
            self.segment("agy CLI", "SKIP", "not on the PC")
            return

        state, _ = _load_install_state(self.install_root, self.config_path, self.install_state_path)
        agy_selected = False
        if state is not None:
            if not state.get("google_pack_enabled") or "agy" not in (state.get("selected_channels") or []):
                self.segment("agy CLI", "SKIP", "optional Google Pack / agy channel not selected in install-state.json")
                return
            agy_selected = True

        exe = shutil.which("agy")
        if not exe and os.environ.get("LOCALAPPDATA"):
            cand = os.path.join(os.environ["LOCALAPPDATA"], "agy", "bin", "agy.exe")
            if os.path.isfile(cand):
                exe = cand
        if not exe and os.path.isfile(self.tray_settings):
            try:
                with open(self.tray_settings, "r", encoding="utf-8-sig") as sf:
                    up = (json.load(sf) or {}).get("UserProfile")
                if up:
                    cand = os.path.join(str(up), "AppData", "Local", "agy", "bin", "agy.exe")
                    if os.path.isfile(cand):
                        exe = cand
            except Exception:
                pass

        if not exe:
            if agy_selected:
                self.segment("agy CLI", "FAIL", "agy channel is selected in install-state.json but agy.exe was not found")
            else:
                self.segment("agy CLI", "SKIP", "optional Google Pack not yet selected and agy not installed")
            return

        try:
            proc = _run_headless([exe, "--help"], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30)
            if proc.returncode == 0 and (proc.stdout or proc.stderr):
                self.segment("agy CLI", "PASS", "agy found at %s and answers --help" % exe)
            elif not agy_selected:
                self.segment("agy CLI", "SKIP", "optional Google Pack not selected (agy --help exited %d)" % proc.returncode)
            else:
                self.segment("agy CLI", "FAIL", "agy found but --help exited %d" % proc.returncode)
        except Exception as e:
            if not agy_selected:
                self.segment("agy CLI", "SKIP", "optional Google Pack not selected (agy probe skipped: %s)" % e)
            else:
                self.segment("agy CLI", "FAIL", "agy --help failed: %s" % e)

    def check_hidden_window_audit(self):
        if self.skip_hidden_audit or platform.system() != "Windows":
            self.segment("Hidden-window audit", "SKIP", "non-Windows host or --skip-hidden-audit")
            return
        ps = (
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; "
            "$since = (Get-Date).AddHours(-24); "
            "$evts = Get-WinEvent -FilterHashtable @{ LogName='Windows PowerShell'; Id=400; StartTime=$since } -ErrorAction SilentlyContinue; "
            "$out = @(); "
            "foreach ($e in @($evts)) { "
            "  $msg = $e.Message; "
            "  if ($msg -match 'HostApplication=([^\\r\\n]+)') { "
            "    $app = $Matches[1].Trim(); "
            "    if ($app -notmatch '(?i)-WindowStyle\\s+Hidden') { "
            "      $out += [ordered]@{ time=$e.TimeCreated.ToUniversalTime().ToString('o'); app=$app } "
            "    } "
            "  } "
            "}; "
            "ConvertTo-Json -Depth 3 -Compress $out"
        )
        try:
            res = _run_headless(
                ["powershell", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", ps],
                capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30, env=_ps51_env(),
            )
            if res.returncode != 0:
                self.segment("Hidden-window audit", "SKIP", "could not query Windows PowerShell event log (ID 400)")
                return
            raw = (res.stdout or "").strip()
            items = json.loads(raw) if raw else []
            if isinstance(items, dict):
                items = [items]
            muse_defects, interactive_notes = _evaluate_hidden_window_events(items)
            if muse_defects:
                self.segment("Hidden-window audit", "FAIL",
                             "%d Muse-related PowerShell launch(es) lacked -WindowStyle Hidden: %s"
                             % (len(muse_defects), "; ".join(muse_defects[:3])))
            else:
                self.segment("Hidden-window audit", "PASS",
                             "0 Muse-caused visible PowerShell launches in last 24h (%d unrelated/interactive entries ignored)"
                             % interactive_notes)
        except Exception as e:
            self.segment("Hidden-window audit", "SKIP", "event log query error: %s" % e)

    def run(self):
        cfg, pc_pw_missing, cfg_err = _load_config_allow_missing_pc_password(self.config_path)
        if pc_pw_missing and platform.system() != "Windows":
            cfg_err = "config %s: password_file not found: %s" % (
                self.config_path, cfg.get("_resolved_password_file")
            )
            cfg = None

        # Read mode and schema version from settings first so check_jupyter knows whether sandbox/v2 rules apply.
        if os.path.isfile(self.tray_settings):
            try:
                with open(self.tray_settings, "r", encoding="utf-8-sig") as sf:
                    s_raw = json.load(sf)
                m, _, _, _, _, _ = _evaluate_settings_dict(s_raw)
                self.detected_mode = m
                if isinstance(s_raw, dict) and isinstance(s_raw.get("SchemaVersion"), int):
                    self.settings_schema_version = s_raw["SchemaVersion"]
            except Exception:
                pass

        self.check_tailscale()
        self.step_done(1)
        if cfg_err:
            self.segment("Jupyter", "FAIL", cfg_err)
            session = None
        else:
            session = self.check_jupyter(cfg)
        self.step_done(2)
        self.check_tray(cfg)
        self.step_done(3)
        self.check_kernels(session)
        self.step_done(4)
        self.check_agy()
        self.step_done(5)
        self.check_hidden_window_audit()
        self.step_done(6)

        failed = [r["name"] for r in self.results if r["state"] == "FAIL"]
        skipped = [r["name"] for r in self.results if r["state"] == "SKIP"]
        overall = "FAIL" if failed else "PASS"

        payload = {
            "schema_version": 1,
            "overall": overall,
            "mode": self.detected_mode,
            "failed": failed,
            "skipped": skipped,
            "segments": self.results,
        }
        if platform.system() == "Windows":
            state, detail = _command_history_state(self.config_dir)
            payload["command_history"] = {"state": state, "detail": detail}
        if self.json_mode:
            print(json.dumps(payload, indent=2))
        else:
            print()
            print("Summary:")
            for r in self.results:
                print("  %s: %s" % (r["name"], r["state"]))
            if "command_history" in payload:
                history = payload["command_history"]
                print("  Command history: %s%s" % (history["state"], (" - " + history["detail"]) if history["detail"] else ""))
            if failed:
                if skipped:
                    print("Skipped segment(s): %s" % ", ".join(skipped))
                print("Result: FAIL - fix the failing segment(s) above.")
            elif skipped:
                print("Result: PASS (with skipped segment(s): %s) - not every segment ran." % ", ".join(skipped))
            else:
                print("Result: PASS - all segments ok.")
        return 1 if failed else 0


def main():
    parser = argparse.ArgumentParser(
        description="MuseUnleashed bridge health check (5 segments + Hidden-window audit)."
    )
    parser.add_argument("--install-root", default=DEFAULT_REPO_ROOT)
    parser.add_argument("--config", default=None)
    parser.add_argument("--install-state", default=None)
    parser.add_argument("--kernel-warn-above", type=int, default=10)
    parser.add_argument("--json", action="store_true", help="Emit secret-free JSON output.")
    parser.add_argument("--skip-hidden-audit", action="store_true")
    args = parser.parse_args()
    if args.kernel_warn_above < 0:
        parser.error("--kernel-warn-above must be zero or more.")

    runner = HealthRunner(
        install_root=args.install_root,
        config_path=args.config,
        install_state_path=args.install_state,
        kernel_warn_above=args.kernel_warn_above,
        skip_hidden_audit=args.skip_hidden_audit,
        json_mode=args.json,
    )
    sys.exit(runner.run())


if __name__ == "__main__":
    main()
