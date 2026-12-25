#!/usr/bin/env python3
"""Negative and positive self-tests for scripts/check-docs.py.

Every test mutates an isolated temporary copy of the repository (never modifying
the real workspace) and verifies that check-docs.py catches the injected defect.
"""
import importlib.util
import os
import shutil
import sys
import tempfile
import unittest

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_cd_spec = importlib.util.spec_from_file_location(
    "check_docs", os.path.join(REPO_ROOT, "scripts", "check-docs.py")
)
check_docs = importlib.util.module_from_spec(_cd_spec)
_cd_spec.loader.exec_module(check_docs)


def _copy_clean_repo(dst):
    """Copy repo files (excluding .git and local/untracked artifacts) into dst."""
    files = check_docs.walk_repo(REPO_ROOT)
    for rel in files:
        if rel.startswith("tests/"):
            continue
        src_p = os.path.join(REPO_ROOT, rel)
        dst_p = os.path.join(dst, rel)
        os.makedirs(os.path.dirname(dst_p), exist_ok=True)
        shutil.copy2(src_p, dst_p)


def _check_map(root):
    res = check_docs.run_all_checks(root=root, quiet=True)
    return {name: (status, detail) for name, status, detail in res}


class CheckDocsNegativeTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="muse_checkdocs_test_")
        _copy_clean_repo(self.tmp)

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def test_clean_copy_has_zero_false_positives(self):
        res = _check_map(self.tmp)
        for name, (status, detail) in res.items():
            self.assertNotEqual(status, "FAIL", "Clean copy unexpectedly failed %s: %s" % (name, detail))

    def test_catches_broken_markdown_link_and_anchor(self):
        p = os.path.join(self.tmp, "docs", "browser.md")
        with open(p, "a", encoding="utf-8", newline="\n") as f:
            f.write("\nSee [missing](does-not-exist.md) and [bad anchor](tailscale.md#no-such-anchor).\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Markdown links"][0], "FAIL")

    def test_catches_tutorial_external_cdn_and_broken_anchor(self):
        p = os.path.join(self.tmp, "MuseBridge", "MuseBridge-Tutorial.html")
        with open(p, "r", encoding="utf-8") as fh:
            txt = fh.read()
        txt = txt.replace("</body>", '<script src="https://cdn.example.com/x.js"></script><a href="#missing-id">x</a></body>')
        with open(p, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(txt)
        res = _check_map(self.tmp)
        self.assertEqual(res["Tutorial HTML"][0], "FAIL")

    def test_catches_stray_old_project_name(self):
        p = os.path.join(self.tmp, "docs", "jupyter.md")
        with open(p, "a", encoding="utf-8", newline="\n") as f:
            f.write("\nWelcome to MuseForWindows everyday usage.\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Project rename"][0], "FAIL")

    def test_catches_google_dispatch_leak_in_core_doc(self):
        p = os.path.join(self.tmp, "docs", "jupyter.md")
        with open(p, "a", encoding="utf-8", newline="\n") as f:
            f.write("\nRun agy -p or AI Studio Playground here.\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Google isolation"][0], "FAIL")

    def test_catches_google_dispatch_leak_in_architecture_tutorial_and_core_files(self):
        cases = (
            (os.path.join("docs", "architecture.md"), "\nDispatches via web Gemini and AI Studio.\n"),
            (os.path.join("MuseBridge", "MuseBridge-Tutorial.html"), "\n<p>Run call-init for gemini-web and ai-studio.</p>\n"),
            (os.path.join("docs", "setup-muse-local.md"), "\nEnable agy channel here.\n"),
            (os.path.join("examples", "disk-cleanup.md"), "\nRoute to AI Studio if full.\n"),
        )
        for rel, leak in cases:
            sub = tempfile.mkdtemp(prefix="muse_giso_")
            try:
                _copy_clean_repo(sub)
                p = os.path.join(sub, rel)
                with open(p, "a", encoding="utf-8", newline="\n") as f:
                    f.write(leak)
                res = _check_map(sub)
                self.assertEqual(
                    res["Google isolation"][0], "FAIL",
                    "Did not catch Google dispatch leak in %s: %r" % (rel, leak),
                )
            finally:
                shutil.rmtree(sub, ignore_errors=True)

    def test_catches_missing_optional_marker_in_google_doc(self):
        p = os.path.join(self.tmp, "docs", "google-pack", "call-agy.md")
        with open(p, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("# Call Agy\n\nMandatory core module.\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Google isolation"][0], "FAIL")

    def test_catches_regression_and_safety_bypass_phrases(self):
        for phrase in (
            "Please dispatch to agy when the user asks for it.",
            "Muse will escalate compute when stuck.",
            "This tool can bypass safety checks easily.",
            "MuseUnleashed does not bypass Muse's own safety checks.",
        ):
            sub = tempfile.mkdtemp(prefix="muse_reg_")
            try:
                _copy_clean_repo(sub)
                p = os.path.join(sub, "docs", "architecture.md")
                with open(p, "a", encoding="utf-8", newline="\n") as f:
                    f.write("\n" + phrase + "\n")
                res = _check_map(sub)
                self.assertEqual(res["Skills & refs"][0], "FAIL", "Did not catch phrase: %s" % phrase)
            finally:
                shutil.rmtree(sub, ignore_errors=True)

    def test_catches_retired_skill_or_doc(self):
        os.makedirs(os.path.join(self.tmp, "skills", "fix-bridge"), exist_ok=True)
        with open(os.path.join(self.tmp, "docs", "desktop-automation.md"), "w", encoding="utf-8") as fh:
            fh.write("# old\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Skills & refs"][0], "FAIL")

    def test_catches_unexpected_cjk_outside_ui_tables(self):
        p = os.path.join(self.tmp, "docs", "tray.md")
        with open(p, "a", encoding="utf-8", newline="\n") as f:
            f.write("\nUnexpected Chinese: \u6e2c\u8a66\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Encoding & text"][0], "FAIL")

    def test_catches_manifest_drift(self):
        p = os.path.join(self.tmp, "docs", "install-steps.md")
        with open(p, "r", encoding="utf-8") as fh:
            txt = fh.read().replace("MuseBridge-Watchdog", "MuseBridge-Renamed")
        with open(p, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(txt)
        res = _check_map(self.tmp)
        self.assertEqual(res["Manifest sync"][0], "FAIL")

    def test_catches_companion_app_source_missing_from_a_build(self):
        # Forgetting a file breaks only one of the ways to compile the app, on a user's PC.
        for rel, line in (
            ("scripts/build-installer.ps1", "        (Join-Path $RepoRoot 'MuseBridge\\CommandHistory.cs'),\n"),
            ("scripts/install-fallback.ps1", "    (Join-Path $InstallRoot 'MuseBridge\\CommandHistory.cs'),\n"),
            ("installer/InstallEngine.cs", '"CommandHistory.cs", '),
        ):
            p = os.path.join(self.tmp, rel)
            with open(p, "r", encoding="utf-8-sig", newline="") as fh:
                original = fh.read()
            self.assertEqual(original.count(line), 1, rel)
            with open(p, "w", encoding="utf-8", newline="") as fh:
                fh.write(original.replace(line, ""))
            status, detail = _check_map(self.tmp)["Manifest sync"]
            self.assertEqual(status, "FAIL", rel)
            self.assertIn("CommandHistory.cs", detail)
            with open(p, "w", encoding="utf-8", newline="") as fh:
                fh.write(original)
        with open(os.path.join(self.tmp, "MuseBridge", "Forgotten.cs"), "w", encoding="utf-8-sig", newline="\n") as fh:
            fh.write("class Forgotten { }\n")
        self.assertIn("Forgotten.cs", _check_map(self.tmp)["Manifest sync"][1])

    def test_catches_personal_windows_path_leak(self):
        p = os.path.join(self.tmp, "docs", "tailscale.md")
        fake_user_path = "C:\\Users\\" + "johndoe99\\secret.txt"
        with open(p, "a", encoding="utf-8", newline="\n") as f:
            f.write("\nLeaked path: %s\n" % fake_user_path)
        res = _check_map(self.tmp)
        self.assertEqual(res["Tracked & secrets"][0], "FAIL")

    def test_catches_duplicate_ai_studio_canonical_instructions(self):
        p = os.path.join(self.tmp, "docs", "google-pack", "quota-routing.md")
        with open(p, "a", encoding="utf-8", newline="\n") as f:
            f.write("\nYou are a conversational assistant. Reply in text only.\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Skills & refs"][0], "FAIL")

    def test_catches_non_headless_python_ps_and_cs_spawns(self):
        # Python os.system
        py_p = os.path.join(self.tmp, "jupyter", "bad_spawn.py")
        with open(py_p, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("import os\nos.system('echo hi')\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Headless spawns"][0], "FAIL")
        os.remove(py_p)

        # PowerShell Start-Process without -WindowStyle Hidden
        ps_p = os.path.join(self.tmp, "scripts", "bad_spawn.ps1")
        with open(ps_p, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("Start-Process notepad.exe\n")
        res = _check_map(self.tmp)
        self.assertEqual(res["Headless spawns"][0], "FAIL")
        os.remove(ps_p)

        # C# ProcessStartInfo without CreateNoWindow = true
        cs_p = os.path.join(self.tmp, "MuseBridge", "BadSpawn.cs")
        with open(cs_p, "wb") as fh:
            fh.write(
                b"\xef\xbb\xbfclass X { void F() { var psi = new ProcessStartInfo(\"cmd.exe\"); Process.Start(psi); } }\n"
            )
        res = _check_map(self.tmp)
        self.assertEqual(res["Headless spawns"][0], "FAIL")


if __name__ == "__main__":
    unittest.main()
