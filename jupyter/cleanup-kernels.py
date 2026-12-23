#!/usr/bin/env python3
"""Manual fallback sweep: delete idle Jupyter kernels via the Jupyter API.

Normal code should not need this: JupyterKernel.close() auto-deletes its own
kernel. Use this (or Tray -> Fix bridge -> Clean idle kernels) only as a
manual sweep when leaked kernels accumulate.

!!! READ THIS BEFORE RUNNING !!!
Deleting a kernel kills its whole detached process tree. Any long-running
task started from inside a kernel dies with the kernel. Long tasks must be
launched via ``wmi-run.ps1``, which survives kernel cleanup. This script
refuses to delete anything unless you pass:

    python cleanup-kernels.py --i-confirm-long-tasks-are-wmi

Use ``--dry-run`` (optionally with ``--json``) to preview without deleting.

Keeps all busy, starting, and connected kernels plus the ``--keep`` most
recently active idle kernels (default 5) and deletes older idle kernels
oldest first. Only the standard library is used.
"""
import argparse
import json
import os
import sys
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import driver


def _last_activity(kernel):
    return kernel.get("last_activity") or ""


def partition_kernels(kernels, keep_count=5):
    """Split kernels into (protected, keep_idle, delete_idle)."""
    def _protected(k):
        return (k.get("execution_state") in ("busy", "starting")
                or (k.get("connections") or 0) > 0)

    busy = [k for k in kernels if _protected(k)]
    idle = [k for k in kernels if not _protected(k)]
    idle.sort(key=_last_activity)
    keep_idle = idle[-keep_count:] if keep_count else []
    delete_idle = idle[: len(idle) - len(keep_idle)] if keep_count else idle
    return busy, keep_idle, delete_idle


def main():
    parser = argparse.ArgumentParser(
        description="Delete idle Jupyter kernels, keeping busy/connected kernels plus the newest N idle."
    )
    parser.add_argument(
        "--keep", type=int, default=5,
        help="How many of the most recently active idle kernels to keep (default: 5).",
    )
    parser.add_argument(
        "--dry-run", action="store_true",
        help="List what would be deleted without deleting anything.",
    )
    parser.add_argument(
        "--i-confirm-long-tasks-are-wmi", action="store_true",
        help="Required unless --dry-run: confirms every long-running task "
             "is launched via wmi-run.ps1, so deleting kernels cannot kill it.",
    )
    parser.add_argument(
        "--config", default=None,
        help="Path to config.json (default: config.json next to driver.py).",
    )
    parser.add_argument(
        "--json", action="store_true",
        help="Emit machine-readable JSON summary (no secrets).",
    )
    args = parser.parse_args()

    if not args.dry_run and not args.i_confirm_long_tasks_are_wmi:
        msg = (
            "REFUSED: deleting a kernel kills its whole detached process tree.\n"
            "Long-running tasks must be launched via wmi-run.ps1 so they\n"
            "survive kernel cleanup. Re-run with\n"
            "  --i-confirm-long-tasks-are-wmi\n"
            "once that is true, or use --dry-run to preview only."
        )
        if args.json:
            print(json.dumps({"ok": False, "error": msg}))
        else:
            print(msg)
        sys.exit(2)

    if args.keep < 0:
        parser.error("--keep must be zero or more.")

    try:
        opener, cj, base = driver.login_session(driver.load_config(args.config))
    except (FileNotFoundError, ValueError, RuntimeError) as e:
        if args.json:
            print(json.dumps({"ok": False, "error": str(e)}))
        else:
            print("ERROR:", e)
        sys.exit(1)

    kernels = driver.list_kernels(opener, cj, base=base)
    busy, keep_idle, delete = partition_kernels(kernels, keep_count=args.keep)
    keep = busy + keep_idle

    deleted = 0
    failed = 0
    deleted_ids = []
    failed_items = []

    if not args.json:
        print("server:", base)
        print("kernels found: %d (protected busy/starting/connected: %d), keeping: %d, deleting: %d"
              % (len(kernels), len(busy), len(keep), len(delete)))
        for k in keep:
            state = k.get("execution_state") or "unknown"
            print("  KEEP   %s  state=%s  last_activity=%s" % (k.get("id"), state, _last_activity(k)))

    for k in delete:
        kid = k.get("id")
        if not kid:
            failed += 1
            failed_items.append({"id": None, "error": "missing kernel id"})
            if not args.json:
                print("  FAILED (no id): %r" % (k,))
            continue
        state = k.get("execution_state") or "unknown"
        if not args.json:
            print("  DELETE %s  state=%s  last_activity=%s" % (kid, state, _last_activity(k)))
        if args.dry_run:
            deleted_ids.append(kid)
            continue
        try:
            req = urllib.request.Request(
                base + "/api/kernels/" + kid, method="DELETE"
            )
            xsrf = driver._xsrf(cj)
            if xsrf:
                req.add_header("X-XSRFToken", xsrf)
            with opener.open(req, timeout=30) as r:
                r.read()
            deleted += 1
            deleted_ids.append(kid)
        except Exception as e:
            failed += 1
            failed_items.append({"id": kid, "error": str(e)})
            if not args.json:
                print("  FAILED %s: %s" % (kid, e))

    if args.json:
        summary = {
            "ok": failed == 0,
            "dry_run": bool(args.dry_run),
            "total": len(kernels),
            "protected_busy": len(busy),
            "keeping": len(keep),
            "would_delete" if args.dry_run else "deleted": len(deleted_ids) if args.dry_run else deleted,
            "failed": failed,
            "deleted_ids": deleted_ids,
            "failed_items": failed_items,
        }
        print(json.dumps(summary, indent=2))
        if failed:
            sys.exit(1)
        return

    if args.dry_run:
        print("dry run: nothing deleted.")
    else:
        print("deleted: %d kernel(s), failed: %d." % (deleted, failed))
        if failed:
            print(
                "ERROR: %d kernel(s) could not be deleted; the ones "
                "listed as FAILED above are still running. Exiting "
                "non-zero so a caller does not mistake this for a "
                "clean sweep." % failed
            )
            sys.exit(1)


if __name__ == "__main__":
    main()
