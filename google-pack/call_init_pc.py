#!/usr/bin/env python3
"""Optional Google Pack - Stage 1 (PC-side) channel probe for call-init.

Runs strictly headless on the Windows PC (either locally or invoked by
``google-pack/call_init_runner.py`` over a Jupyter kernel). Probes only the
PC-local ``agy`` CLI channel without consuming task quota or exposing
credentials:
  - Locates agy.exe (PATH -> %LOCALAPPDATA%\\agy\\bin\\agy.exe ->
    UserProfile from MuseBridgeTray.settings.json)
  - Runs ``agy --version``, ``agy login --status``, and ``agy models``
    headlessly (CREATE_NO_WINDOW)
  - Emits structured JSON to stdout (account label only; never tokens/secrets)
"""
import argparse
import datetime
import json
import os
import platform
import shutil
import subprocess
import sys

_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0) if sys.platform == "win32" else 0


def _run_headless(*args, **kwargs):
    if _NO_WINDOW:
        kwargs["creationflags"] = (kwargs.get("creationflags") or 0) | _NO_WINDOW
    if "input" not in kwargs:
        kwargs.setdefault("stdin", subprocess.DEVNULL)
    return subprocess.run(*args, **kwargs)


def resolve_agy_exe(settings_path=None):
    """Locate agy.exe across PATH, LOCALAPPDATA, and Tray settings UserProfile."""
    exe = shutil.which("agy")
    if exe and os.path.isfile(exe):
        return exe
    local_app = os.environ.get("LOCALAPPDATA", "")
    if local_app:
        cand = os.path.join(local_app, "agy", "bin", "agy.exe")
        if os.path.isfile(cand):
            return cand
    if settings_path and os.path.isfile(settings_path):
        try:
            with open(settings_path, "r", encoding="utf-8-sig") as f:
                up = (json.load(f) or {}).get("UserProfile")
            if up:
                cand = os.path.join(str(up), "AppData", "Local", "agy", "bin", "agy.exe")
                if os.path.isfile(cand):
                    return cand
        except Exception:
            pass
    return None


def parse_agy_models_output(raw_text):
    """Extract non-empty candidate model IDs from `agy models` output."""
    models = []
    seen = set()
    for line in (raw_text or "").splitlines():
        s = line.strip()
        if not s or s.startswith("#") or s.lower().startswith("available") or s.startswith("-"):
            continue
        token = s.split()[0].strip(",:")
        if token and ("gemini" in token.lower() or "orchestrator" in token.lower() or "-" in token):
            if token not in seen:
                seen.add(token)
                models.append(token)
    return models


def probe_agy(settings_path=None, timeout=30):
    """Probe PC-local agy CLI state without consuming task quota."""
    checked_at = datetime.datetime.now(datetime.timezone.utc).isoformat().replace("+00:00", "Z")
    result = {
        "schema_version": 1,
        "provider": "google",
        "channel": "agy",
        "checked_at_utc": checked_at,
        "platform": platform.system(),
        "installed": False,
        "exe_path": None,
        "version": None,
        "signed_in": False,
        "active_account_label": None,
        "models": [],
        "status": "not_installed",
        "error": None,
    }

    exe = resolve_agy_exe(settings_path=settings_path)
    if not exe:
        result["error"] = "agy executable not found on PATH or %LOCALAPPDATA%\\agy\\bin"
        return result

    result["installed"] = True
    result["exe_path"] = exe

    try:
        v = _run_headless(
            [exe, "--version"], capture_output=True, text=True,
            encoding="utf-8", errors="replace", timeout=timeout,
        )
        if v.returncode == 0:
            v_lines = (v.stdout or v.stderr or "").strip().splitlines()
            result["version"] = v_lines[0].strip() if v_lines else "unknown"
        else:
            result["status"] = "error"
            result["error"] = "agy --version exited %d" % v.returncode
            return result
    except Exception as e:
        result["status"] = "error"
        result["error"] = "agy --version failed: %s" % e
        return result

    try:
        st = _run_headless(
            [exe, "login", "--status"], capture_output=True, text=True,
            encoding="utf-8", errors="replace", timeout=timeout,
        )
        out = (st.stdout or st.stderr or "").strip()
        if st.returncode == 0 and out:
            result["signed_in"] = True
            # Keep only a sanitized first-line label (never raw tokens).
            first_line = out.splitlines()[0].strip()
            result["active_account_label"] = first_line[:120]
        else:
            result["signed_in"] = False
            result["status"] = "needs_login"
            result["error"] = "agy is signed out (login --status exited %d)" % st.returncode
            return result
    except Exception as e:
        result["status"] = "error"
        result["error"] = "agy login --status failed: %s" % e
        return result

    try:
        m = _run_headless(
            [exe, "models"], capture_output=True, text=True,
            encoding="utf-8", errors="replace", timeout=timeout,
        )
        if m.returncode != 0:
            result["status"] = "needs_login"
            result["error"] = "agy models exited %d (credentials may have expired)" % m.returncode
            return result
        models = parse_agy_models_output(m.stdout or "")
        result["models"] = models
        result["status"] = "enabled" if models else "empty_models"
        if not models:
            result["error"] = "agy models returned no parseable model entries"
    except Exception as e:
        result["status"] = "error"
        result["error"] = "agy models failed: %s" % e

    return result


def main():
    parser = argparse.ArgumentParser(
        description="Stage 1 (PC-side) headless agy probe for MuseUnleashed call-init."
    )
    parser.add_argument(
        "--settings",
        default=None,
        help="Optional path to MuseBridgeTray.settings.json for UserProfile fallback.",
    )
    parser.add_argument("--timeout", type=int, default=30)
    args = parser.parse_args()

    res = probe_agy(settings_path=args.settings, timeout=args.timeout)
    print(json.dumps(res, indent=2))
    sys.exit(0 if res["status"] in ("enabled", "not_installed", "needs_login") else 1)


if __name__ == "__main__":
    main()
