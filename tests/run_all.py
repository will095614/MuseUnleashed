#!/usr/bin/env python3
"""Runs the whole test suite, several parts at a time, and prints one line per part.

    python tests/run_all.py [--workers N] [word ...]

Words limit the run to tests whose name contains one of them. Every part is a process of its own, so tests
cannot disturb each other. A failed part is shown with its full output.
"""
import argparse
import concurrent.futures
import os
import subprocess
import sys
import time
import unittest

TESTS = os.path.dirname(os.path.abspath(__file__))
# Slow tests that do not share any setup run one by one; everything else runs class by class.
ONE_BY_ONE = ("test_build_and_csharp.", "test_check_docs_negative.", "test_tutorial_page.", "test_ui_layout.LayoutTests.",
              "test_command_history.LiveJupyterTests.")
SLOWEST_FIRST = ("test_setup_pages", "LayoutTests", "checkpoint_persistence", "LiveJupyterTests", "test_build_and_csharp")
# Windows draws for one program at a time. Tests that open many windows therefore run two at a time, because
# more of them would only wait for each other.
WITH_WINDOWS = ("LayoutTests", "checkpoint_persistence", "tray_companion_app", "test_wizard_")


def _all_tests(suite):
    for item in suite:
        if isinstance(item, unittest.TestSuite):
            yield from _all_tests(item)
        elif isinstance(item, unittest.loader._FailedTest):
            sys.exit("cannot load the tests:\n%s" % item._exception)
        else:
            yield item.id()


def _run_part(name):
    started = time.monotonic()
    res = subprocess.run(
        [sys.executable, "-W", "default", "-m", "unittest", name], cwd=TESTS, stdin=subprocess.DEVNULL,
        stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8", errors="replace",
        env=dict(os.environ, PYTHONIOENCODING="utf-8"), creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
    )
    lines = res.stdout.strip().splitlines()
    return name, res.returncode == 0, time.monotonic() - started, lines[-1] if lines else "no output", res.stdout


def main():
    parser = argparse.ArgumentParser(description="Run all tests in parallel.")
    parser.add_argument("--workers", type=int, default=max(2, min(6, (os.cpu_count() or 2) // 2)),
                        help="how many parts without windows run at the same time")
    parser.add_argument("words", nargs="*")
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.path.insert(0, TESTS)
    names = [n for n in _all_tests(unittest.defaultTestLoader.discover(TESTS, pattern="test_*.py"))
             if not args.words or any(w in n for w in args.words)]
    parts = list(dict.fromkeys(n if args.words or n.startswith(ONE_BY_ONE) else n.rsplit(".", 1)[0] for n in names))
    parts.sort(key=lambda n: next((i for i, w in enumerate(SLOWEST_FIRST) if w in n), len(SLOWEST_FIRST)))
    if not parts:
        sys.exit("no test matches")

    started, failed = time.monotonic(), []
    with concurrent.futures.ThreadPoolExecutor(2) as windows, concurrent.futures.ThreadPoolExecutor(args.workers) as others:
        jobs = [(windows if any(w in p for w in WITH_WINDOWS) else others).submit(_run_part, p) for p in parts]
        for done in concurrent.futures.as_completed(jobs):
            name, ok, seconds, last, output = done.result()
            print("%-4s %6.1f s  %s  %s" % ("ok" if ok else "FAIL", seconds, name, last), flush=True)
            if not ok:
                failed.append(name)
                print(output, flush=True)
    print("%d tests in %d parts, %d failed, %.0f s" % (len(names), len(parts), len(failed), time.monotonic() - started))
    if failed:
        print("Failed: " + ", ".join(failed))
        sys.exit(1)


if __name__ == "__main__":
    main()
