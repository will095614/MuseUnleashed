#!/usr/bin/env python3
"""Isolated build, SHA-256 verification, embedded payload, and fallback preflight tests.

All artifacts are written strictly inside a temporary directory outside the
repository and deleted in tearDown. Never modifies live tasks, firewall rules,
or C:\\MuseUnleashed.
"""
import ctypes
import hashlib
import json
import os
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import time
import unittest
import urllib.request
import zipfile

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(REPO_ROOT, "jupyter"))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import handoff  # noqa: E402
from cs_tools import (  # noqa: E402
    ENGINE_SOURCES, HAS_CSC, NO_WIN, TRAY_SOURCES, WIZARD_SOURCES, compile_cs, icon_resources, write_cs,
)


@unittest.skipUnless(HAS_CSC, "Windows + csc.exe required")
class BuildAndCSharpTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="muse_build_test_")

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def test_build_installer_artifacts_and_embedded_payload(self):
        script = os.path.join(REPO_ROOT, "scripts", "build-installer.ps1")
        res = subprocess.run(
            [
                "powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden",
                "-ExecutionPolicy", "Bypass", "-File", script,
                "-OutDir", self.tmp, "-CommitSha", "unitsha12345",
            ],
            cwd=REPO_ROOT,
            capture_output=True, text=True,
            creationflags=NO_WIN,
            timeout=120,
        )
        self.assertEqual(res.returncode, 0, "build-installer.ps1 failed:\n%s\n%s" % (res.stdout, res.stderr))

        exe_path = os.path.join(self.tmp, "MuseUnleashed-Setup.exe")
        sums_path = os.path.join(self.tmp, "SHA256SUMS.txt")
        info_path = os.path.join(self.tmp, "build-info.json")
        self.assertTrue(os.path.isfile(exe_path))
        self.assertTrue(os.path.isfile(sums_path))
        self.assertTrue(os.path.isfile(info_path))

        # Verify SHA256SUMS.txt and build-info.json match actual binary
        with open(exe_path, "rb") as fh:
            actual_sha = hashlib.sha256(fh.read()).hexdigest()
        with open(sums_path, "r", encoding="utf-8") as fh:
            sums_txt = fh.read().strip()
        self.assertTrue(sums_txt.startswith(actual_sha + "  MuseUnleashed-Setup.exe"))

        with open(info_path, "r", encoding="utf-8") as fh:
            info = json.load(fh)
        self.assertEqual(info["commit"], "unitsha12345")
        self.assertEqual(info["repo_url"], "https://github.com/will095614/MuseUnleashed")
        self.assertEqual(info["artifacts"][0]["sha256"], actual_sha)

        # Extract the exact embedded .NET manifest resource stream MuseUnleashed.payload.zip
        # and verify embedded icon manifest resources via ReflectionOnlyLoadFrom in a child PowerShell process.
        extracted_zip = os.path.join(self.tmp, "extracted_payload.zip")
        extract_ps = (
            "$asm = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom('%s'); "
            "$resNames = $asm.GetManifestResourceNames(); "
            "foreach ($req in @('MuseUnleashed.payload.zip', 'MuseUnleashed.app-icon.ico', 'MuseUnleashed.app-icon.png')) { "
            "  if ($resNames -notcontains $req) { throw ('Missing embedded resource: ' + $req) } "
            "}; "
            "$st = $asm.GetManifestResourceStream('MuseUnleashed.payload.zip'); "
            "if ($null -eq $st) { throw 'Missing MuseUnleashed.payload.zip resource' }; "
            "$fs = [System.IO.File]::Create('%s'); "
            "try { $st.CopyTo($fs) } finally { $fs.Dispose(); $st.Dispose() }"
            % (exe_path.replace("'", "''"), extracted_zip.replace("'", "''"))
        )
        eres = subprocess.run(
            ["powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", extract_ps],
            capture_output=True, text=True, creationflags=NO_WIN, timeout=90,
        )
        self.assertEqual(eres.returncode, 0, "Resource extraction failed:\n%s\n%s" % (eres.stdout, eres.stderr))
        self.assertTrue(os.path.isfile(extracted_zip))

        with zipfile.ZipFile(extracted_zip, "r") as zf:
            names = set(zf.namelist())
            self.assertIn("payload-manifest.json", names)
            self.assertIn("_embedded/MuseBridgeTray.exe", names)
            self.assertIn("assets/muse-unleashed-icon.ico", names)
            self.assertIn("assets/muse-unleashed-icon.png", names)
            for src in TRAY_SOURCES:
                self.assertIn("MuseBridge/" + os.path.basename(src), names)
            # Everything that recompiles or records on the user's PC has to be in the package.
            for rel in ("MuseBridgeTray.manifest", "JupyterConfig/command_log.py", "JupyterConfig/text_mask.py"):
                self.assertIn("MuseBridge/" + rel, names)
            self.assertIn("specs/install-manifest.json", names)
            self.assertIn("skills/muse-pc/SKILL.md", names)
            self.assertNotIn("skills/fix-bridge/SKILL.md", names)
            self.assertNotIn("docs/desktop-automation.md", names)
            # Ensure ZERO untracked/prompt/review files leaked into payload
            for n in names:
                self.assertFalse(n.startswith("_prompt"), "Untracked prompt leaked into payload: %s" % n)
                self.assertFalse(n.startswith("_review_prompt"), "Untracked review prompt leaked into payload: %s" % n)
                self.assertFalse(n.startswith("REVIEW"), "Untracked review leaked into payload: %s" % n)
                self.assertFalse(n.startswith("_run_"), "Untracked runner leaked into payload: %s" % n)

            manifest = json.loads(zf.read("payload-manifest.json").decode("utf-8"))
            self.assertEqual(manifest["commit"], "unitsha12345")
            for rel, expected in manifest["files"].items():
                got = hashlib.sha256(zf.read(rel)).hexdigest()
                self.assertEqual(got, expected, "Payload hash mismatch for %s" % rel)

            # Verify embedded MuseBridgeTray.exe also carries its embedded icon resources
            embedded_tray = os.path.join(self.tmp, "embedded_MuseBridgeTray.exe")
            with open(embedded_tray, "wb") as tfh:
                tfh.write(zf.read("_embedded/MuseBridgeTray.exe"))
            tray_res_ps = (
                "$asm = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom('%s'); "
                "$resNames = $asm.GetManifestResourceNames(); "
                "foreach ($req in @('MuseBridgeTray.app-icon.ico', 'MuseBridgeTray.app-icon.png')) { "
                "  if ($resNames -notcontains $req) { throw ('Missing tray embedded resource: ' + $req) } "
                "}"
                % embedded_tray.replace("'", "''")
            )
            tres_chk = subprocess.run(
                ["powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", tray_res_ps],
                capture_output=True, text=True, creationflags=NO_WIN, timeout=90,
            )
            self.assertEqual(tres_chk.returncode, 0, "Tray resource check failed:\n%s\n%s" % (tres_chk.stdout, tres_chk.stderr))

        # Compile non-UAC console test binary of installer/*.cs with the verified payload & icon resources
        harness_exe = compile_cs(
            os.path.join(self.tmp, "harness.exe"),
            WIZARD_SOURCES + [os.path.join(REPO_ROOT, "installer", "Program.cs")],
            resources=[(extracted_zip, "MuseUnleashed.payload.zip")] + icon_resources("MuseUnleashed"),
        )

        v_out = subprocess.run([harness_exe, "--version"], capture_output=True, text=True, creationflags=NO_WIN, timeout=90)
        self.assertEqual(v_out.returncode, 0)
        self.assertIn("MuseUnleashed-Setup commit=", v_out.stdout)

        p_out = subprocess.run([harness_exe, "--self-test-payload"], capture_output=True, text=True, creationflags=NO_WIN, timeout=90)
        self.assertEqual(p_out.returncode, 0, p_out.stdout)
        self.assertIn("PASS: Verified", p_out.stdout)

        pf_out = subprocess.run([harness_exe, "--self-test-preflight"], capture_output=True, text=True, creationflags=NO_WIN, timeout=90)
        self.assertEqual(pf_out.returncode, 0, pf_out.stderr)
        pf_json = json.loads(pf_out.stdout.strip())
        self.assertEqual(pf_json["architecture"], "x64")
        self.assertTrue(pf_json["architecture_supported"])
        self.assertTrue(pf_json["has_csc"])

    def test_fallback_script_preflight_only(self):
        script = os.path.join(REPO_ROOT, "scripts", "install-fallback.ps1")
        res = subprocess.run(
            [
                "powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden",
                "-ExecutionPolicy", "Bypass", "-File", script, "-PreflightOnly",
            ],
            cwd=REPO_ROOT, capture_output=True, text=True, creationflags=NO_WIN, timeout=90,
        )
        self.assertEqual(res.returncode, 0, "install-fallback.ps1 -PreflightOnly failed:\n%s\n%s" % (res.stdout, res.stderr))
        self.assertIn("[PASS] Fallback preflight completed", res.stdout)

    def test_fallback_script_survives_warnings_and_knows_its_own_programs(self):
        """The helper functions of install-fallback.ps1, taken out of the script and run one by one."""
        script = os.path.join(REPO_ROOT, "scripts", "install-fallback.ps1")
        with open(script, encoding="utf-8") as fh:
            quiet = [line.strip() for line in fh if "2>$null" in line]
        self.assertEqual(quiet, ["& $Command 2>$null"], "a program that prints a warning would end the script; use Invoke-Quiet")
        check = os.path.join(self.tmp, "fallback_helpers.ps1")
        with open(check, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(r'''param([string]$Script)
$ErrorActionPreference = 'Stop'
$all = [System.Management.Automation.Language.Parser]::ParseFile($Script, [ref]$null, [ref]$null)
foreach ($name in 'Invoke-Quiet', 'Get-AccountName', 'Test-RunsFrom') {
    . ([scriptblock]::Create($all.Find({ param($a) $a -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $a.Name -eq $name }, $true).Extent.Text))
}
$cmd = "$env:SystemRoot\System32\cmd.exe"
$text = 'result'
"quiet: " + (Invoke-Quiet { & $cmd /c "echo $text& echo a warning>&2& exit 3" }) + " $LASTEXITCODE $ErrorActionPreference"
"names: " + (Get-AccountName $env:COMPUTERNAME.ToLower() 'alice') + ' ' + (Get-AccountName 'CORP' 'alice') + ' ' + (Get-AccountName '' 'alice')
$venv = 'C:\MuseUnleashed\jupyter-env'
$programs = @(
    @{ Name = 'jupyter-lab.exe'; ExecutablePath = 'c:\museunleashed\JUPYTER-ENV\Scripts\jupyter-lab.exe'; CommandLine = $null },
    @{ Name = 'python.exe'; ExecutablePath = 'C:\Program Files\Python312\python.exe'; CommandLine = '"C:\MuseUnleashed\jupyter-env\Scripts\python.exe" -m ipykernel_launcher' },
    @{ Name = 'notepad.exe'; ExecutablePath = 'C:\Windows\notepad.exe'; CommandLine = 'notepad C:\MuseUnleashed\jupyter-env\pyvenv.cfg' },
    @{ Name = 'python.exe'; ExecutablePath = 'C:\Program Files\Python312\python.exe'; CommandLine = 'python C:\MuseUnleashed\jupyter-env-old\job.py' },
    @{ Name = 'System'; ExecutablePath = $null; CommandLine = $null }
)
"ours: " + (($programs | ForEach-Object { Test-RunsFrom $venv ([pscustomobject]$_) }) -join ' ')
''')
        res = subprocess.run(
            ["powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-ExecutionPolicy", "Bypass", "-File", check, script],
            capture_output=True, text=True, creationflags=NO_WIN, timeout=90,
        )
        self.assertEqual(res.stdout.splitlines(), [
            "quiet: result 3 Stop", r"names: alice CORP\alice alice", "ours: True True False False False",
        ], res.stderr)

    def test_check_all_ps1_native_fallback_without_python_script(self):
        fb_dir = os.path.join(self.tmp, "fb_check_all")
        fb_scripts = os.path.join(fb_dir, "scripts")
        os.makedirs(fb_scripts, exist_ok=True)
        fb_ps1 = os.path.join(fb_scripts, "check-all.ps1")
        shutil.copy2(os.path.join(REPO_ROOT, "scripts", "check-all.ps1"), fb_ps1)
        for extra_args in (["-InstallRoot", fb_dir, "-Json"], ["-Json"]):
            res = subprocess.run(
                [
                    "powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden",
                    "-ExecutionPolicy", "Bypass", "-File", fb_ps1,
                ] + extra_args,
                capture_output=True, text=True, creationflags=NO_WIN, timeout=90,
            )
            self.assertEqual(res.returncode, 1, "args=%r stdout=%r stderr=%r" % (extra_args, res.stdout, res.stderr))
            self.assertEqual(res.stderr.strip(), "", "Unexpected stderr for args=%r: %s" % (extra_args, res.stderr))
            data = json.loads(res.stdout)
            self.assertTrue(data["native_fallback"])
            self.assertEqual(data["overall"], "FAIL")

    def test_cross_language_csharp_handoff_server_and_python_client(self):
        """Real TCP loopback test: MuseBridge/PairingServer.cs (C#) <-> jupyter/handoff.py (Python).

        Uses internal allowLoopbackTestOnly=true (zero firewall rules touched, ephemeral port).
        Tests: mutual 6-char SHA-256 verification code match, one-time password release,
        anti-replay HTTP 410, negative Content-Length HTTP 400, malformed JSON HTTP 400,
        and reject HTTP 403.
        """
        driver_cs = os.path.join(self.tmp, "HandoffDriver.cs")
        driver_exe = os.path.join(self.tmp, "HandoffDriver.exe")
        cs_src = r'''using System;
using System.Threading;
using MuseUi;
namespace MuseUnleashedSetup {
    static class TestDriver {
        static int Main(string[] args) {
            string mode = args.Length > 0 ? args[0] : "approve";
            PairingOffer offer = new PairingOffer { Host = "100.64.5.6", Mode = "sandbox", DeviceName = "CS-PC", BuildCommit = "deadbeef1234",
                RepoUrl = BuildInfo.RepoUrl, Password = "CrossLangSecretPasswordAtLeast32Chars!!" };
            using (PairingServer srv = new PairingServer(offer, 0, 60, false, true)) {
                srv.IncomingRequest += delegate(string code, string peer) {
                    Console.WriteLine("INCOMING:" + code);
                    Console.Out.Flush();
                    if (mode == "approve") { srv.Approve(); }
                    else if (mode == "reject") { srv.Reject(); }
                };
                srv.Start();
                Console.WriteLine("READY:" + srv.ListenPort + ":" + srv.SessionId);
                Console.WriteLine("TRIGGER:" + srv.TriggerSentence);
                Console.Out.Flush();
                string line = Console.ReadLine();
            }
            return 0;
        }
    }
}
'''
        # Compiled alone on purpose: the pairing server must not depend on the window code.
        compile_cs(driver_exe, [
            os.path.join(REPO_ROOT, "installer", "BuildInfo.cs"),
            os.path.join(REPO_ROOT, "MuseBridge", "WinTools.cs"),
            os.path.join(REPO_ROOT, "MuseBridge", "PairingServer.cs"),
            write_cs(driver_cs, cs_src),
        ])

        # 1. Approve flow + malformed HTTP / negative Content-Length / malformed JSON + anti-replay
        proc = subprocess.Popen(
            [driver_exe, "approve"],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, creationflags=NO_WIN,
        )
        try:
            ready = proc.stdout.readline().strip()
            self.assertTrue(ready.startswith("READY:"), "Unexpected READY line: %r" % (ready,))
            _, port_s, session_id = ready.split(":", 2)
            port = int(port_s)
            trigger_line = proc.stdout.readline().strip()
            self.assertTrue(trigger_line.startswith("TRIGGER:"), "Unexpected TRIGGER line: %r" % (trigger_line,))
            trigger_text = trigger_line.split(":", 1)[1]
            self.assertIn("https://github.com/will095614/MuseUnleashed", trigger_text)
            self.assertIn("100.64.5.6:%d/%s" % (port, session_id), trigger_text)
            self.assertNotIn("127.0.0.1", trigger_text)
            self.assertNotIn("CrossLangSecretPasswordAtLeast32Chars!!", trigger_text)

            # Negative Content-Length must return HTTP 400 (not crash)
            with socket.create_connection(("127.0.0.1", port), timeout=5) as s:
                s.sendall(
                    ("POST /pair/%s/request HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: -5\r\n\r\n" % session_id).encode("ascii")
                )
                resp_raw = s.recv(4096).decode("utf-8", errors="replace")
                self.assertIn("400", resp_raw.splitlines()[0])

            # Malformed JSON must return HTTP 400 (not hang/drop)
            with socket.create_connection(("127.0.0.1", port), timeout=5) as s:
                bad_body = b"{not-json"
                s.sendall(
                    ("POST /pair/%s/request HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: %d\r\n\r\n" % (session_id, len(bad_body))).encode("ascii") + bad_body
                )
                resp_raw = s.recv(4096).decode("utf-8", errors="replace")
                self.assertIn("400", resp_raw.splitlines()[0])

            # Real claim from Python handoff.py -> C# PairingServer
            ws_dir = os.path.join(self.tmp, "cloud_ws")
            cs_codes = []
            py_codes = []

            def _read_incoming():
                ln = proc.stdout.readline().strip()
                if ln.startswith("INCOMING:"):
                    cs_codes.append(ln.split(":", 1)[1])

            reader = threading.Thread(target=_read_incoming, daemon=True)
            reader.start()

            res = handoff.claim_handoff(
                host="127.0.0.1",
                port=port,
                session_id=session_id,
                workspace_dir=ws_dir,
                poll_timeout=10,
                poll_interval=0.1,
                on_code_ready=lambda m: py_codes.append(m["verification_code"]),
                skip_host_validation=True,
                opener=urllib.request.build_opener(),
            )
            reader.join(timeout=5)
            self.assertTrue(res["ok"])
            self.assertEqual(len(cs_codes), 1)
            self.assertEqual(cs_codes[0], py_codes[0], "C# and Python verification codes MUST match exactly!")
            with open(os.path.join(ws_dir, "jupyter-password.txt"), "r", encoding="utf-8") as fh:
                self.assertEqual(fh.read().strip(), "CrossLangSecretPasswordAtLeast32Chars!!")

            # Wait briefly for PairingServer's auto-close after single release; replay must fail
            time.sleep(0.7)
            with self.assertRaises(Exception):
                handoff.claim_handoff(
                    host="127.0.0.1",
                    port=port,
                    session_id=session_id,
                    workspace_dir=ws_dir,
                    poll_timeout=3,
                    poll_interval=0.1,
                    skip_host_validation=True,
                    opener=urllib.request.build_opener(),
                )
        finally:
            try:
                proc.stdin.write("\n")
                proc.stdin.flush()
            except Exception:
                pass
            try:
                proc.wait(timeout=5)
            except Exception:
                proc.kill()
                proc.wait(timeout=5)
            if proc.stdin:
                proc.stdin.close()
            if proc.stdout:
                proc.stdout.close()
            if proc.stderr:
                proc.stderr.close()

        # 2. Reject flow: Python claim must fail with HTTP 403 and no password file written
        proc2 = subprocess.Popen(
            [driver_exe, "reject"],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, creationflags=NO_WIN,
        )
        try:
            ready2 = proc2.stdout.readline().strip()
            self.assertTrue(ready2.startswith("READY:"))
            _, port2_s, sid2 = ready2.split(":", 2)
            trig2 = proc2.stdout.readline().strip()
            self.assertTrue(trig2.startswith("TRIGGER:"))
            ws_dir2 = os.path.join(self.tmp, "cloud_ws_rejected")
            with self.assertRaises(RuntimeError) as ctx:
                handoff.claim_handoff(
                    host="127.0.0.1",
                    port=int(port2_s),
                    session_id=sid2,
                    workspace_dir=ws_dir2,
                    poll_timeout=5,
                    poll_interval=0.1,
                    skip_host_validation=True,
                    opener=urllib.request.build_opener(),
                )
            self.assertIn("rejected", str(ctx.exception).lower())
            self.assertFalse(os.path.exists(os.path.join(ws_dir2, "jupyter-password.txt")))
        finally:
            try:
                proc2.stdin.write("\n")
                proc2.stdin.flush()
            except Exception:
                pass
            try:
                proc2.wait(timeout=5)
            except Exception:
                proc2.kill()
                proc2.wait(timeout=5)
            if proc2.stdin:
                proc2.stdin.close()
            if proc2.stdout:
                proc2.stdout.close()
            if proc2.stderr:
                proc2.stderr.close()

    def test_workflow_powershell_blocks_parse_cleanly(self):
        wf_path = os.path.join(REPO_ROOT, ".github", "workflows", "build-release.yml")
        with open(wf_path, "r", encoding="utf-8") as fh:
            lines = fh.readlines()
        # Extract PowerShell run: | blocks and validate with PowerShell Parser
        blocks = []
        i = 0
        while i < len(lines):
            if lines[i].strip() == "run: |":
                # Check preceding lines of the same step for "shell: powershell"
                is_ps = False
                for back in range(i - 1, max(-1, i - 8), -1):
                    st = lines[back].strip().lower()
                    if st.startswith("- name:"):
                        break
                    if st == "shell: powershell":
                        is_ps = True
                        break
                if is_ps:
                    i += 1
                    buf = []
                    while i < len(lines) and (lines[i].startswith("          ") or not lines[i].strip()):
                        buf.append(lines[i][10:] if len(lines[i]) >= 10 else "")
                        i += 1
                    blocks.append("".join(buf))
                    continue
            i += 1
        self.assertGreaterEqual(len(blocks), 2, "Expected at least 2 PowerShell workflow blocks")
        for idx, blk in enumerate(blocks):
            p = os.path.join(self.tmp, "wf_%d.ps1" % idx)
            with open(p, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(blk)
            cmd = (
                "$errs = $null; "
                "$null = [System.Management.Automation.Language.Parser]::ParseFile('%s', [ref]$null, [ref]$errs); "
                "if ($errs -and $errs.Count -gt 0) { $errs | ForEach-Object { $_.Message }; exit 1 }"
                % p.replace("'", "''")
            )
            res = subprocess.run(
                ["powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", cmd],
                capture_output=True, text=True, creationflags=NO_WIN, timeout=90,
            )
            self.assertEqual(res.returncode, 0, "Workflow PS block %d parse error: %s %s" % (idx, res.stdout, res.stderr))

    def test_build_installer_never_bundles_stray_secrets_or_generated_configs(self):
        """Copy clean repo to temp without .git, plant stray secrets, verify build excludes them."""
        dirty_repo = os.path.join(self.tmp, "dirty_repo")
        for sub in ("MuseBridge", "assets", "docs", "examples", "google-pack", "installer", "jupyter", "scripts", "skills", "specs"):
            shutil.copytree(
                os.path.join(REPO_ROOT, sub),
                os.path.join(dirty_repo, sub),
                ignore=shutil.ignore_patterns("__pycache__", "Tray", "jupyter-env", "workspace"),
            )
        for rf in ("LICENSE", "README.md", "SECURITY.md", ".gitignore", ".gitattributes"):
            shutil.copy2(os.path.join(REPO_ROOT, rf), os.path.join(dirty_repo, rf))
        # Plant stray secrets & local generated files inside payload dirs
        with open(os.path.join(dirty_repo, "MuseBridge", "jupyter-password.txt"), "w", encoding="utf-8") as fh:
            fh.write("NEVER_BUNDLE_THIS_SECRET\n")
        with open(os.path.join(dirty_repo, "MuseBridge", "JupyterConfig", "jupyter_server_config.py"), "w", encoding="utf-8") as fh:
            fh.write("# local machine generated\n")
        with open(os.path.join(dirty_repo, "jupyter", "install-state.json"), "w", encoding="utf-8") as fh:
            fh.write('{"schema_version": 1}\n')

        # Call WITHOUT -OutDir to verify PS 5.1 default output resolves to <repo>\dist
        out_dir = os.path.join(dirty_repo, "dist")
        res = subprocess.run(
            [
                "powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden",
                "-ExecutionPolicy", "Bypass", "-File", os.path.join(dirty_repo, "scripts", "build-installer.ps1"),
                "-CommitSha", "dirtytest123",
            ],
            cwd=dirty_repo, capture_output=True, text=True, creationflags=NO_WIN, timeout=120,
        )
        self.assertEqual(res.returncode, 0, "dirty build failed:\n%s\n%s" % (res.stdout, res.stderr))
        extracted_zip = os.path.join(self.tmp, "dirty_payload.zip")
        exe_path = os.path.join(out_dir, "MuseUnleashed-Setup.exe")
        extract_ps = (
            "$asm = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom('%s'); "
            "$st = $asm.GetManifestResourceStream('MuseUnleashed.payload.zip'); "
            "$fs = [System.IO.File]::Create('%s'); "
            "try { $st.CopyTo($fs) } finally { $fs.Dispose(); $st.Dispose() }"
            % (exe_path.replace("'", "''"), extracted_zip.replace("'", "''"))
        )
        eres = subprocess.run(
            ["powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", extract_ps],
            capture_output=True, text=True, creationflags=NO_WIN, timeout=90,
        )
        self.assertEqual(eres.returncode, 0, eres.stderr)
        with zipfile.ZipFile(extracted_zip, "r") as zf:
            names = set(zf.namelist())
            self.assertNotIn("MuseBridge/jupyter-password.txt", names)
            self.assertNotIn("MuseBridge/JupyterConfig/jupyter_server_config.py", names)
            self.assertNotIn("jupyter/install-state.json", names)

    def test_wizard_mode_radio_buttons_strictly_mutually_exclusive(self):
        """Non-UAC WinForms regression test: Full and Standard Mode stay mutually exclusive across
        FreshInstall and SwitchMode, nothing is ever pre-selected on a new installation, wrong input is
        refused on the page itself, and a retry repeats exactly the steps a rollback has undone."""
        driver_cs = os.path.join(self.tmp, "WizardModeDriver.cs")
        driver_exe = os.path.join(self.tmp, "WizardModeDriver.exe")
        cs_src = r'''using System;
using System.IO;
using System.Windows.Forms;
namespace MuseUnleashedSetup {
    static class WizardModeDriver {
        static void Assert(bool cond, string msg) {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
        }

        [STAThread]
        static int Main(string[] args) {
            string fakeProfile = args[0];

            // 1. FreshInstall toggle sequence: Full -> Sandbox -> Full -> Sandbox
            PreflightReport pfFresh = new PreflightReport();
            pfFresh.ArchitectureSupported = true;
            pfFresh.IsAdmin = true;
            pfFresh.InteractiveUser = "testuser";
            pfFresh.InteractiveUserProfile = fakeProfile;
            pfFresh.ExistingInstallFound = false;

            using (WizardForm form = new WizardForm(pfFresh)) {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(-32000, -32000);
                form.ShowInTaskbar = false;
                form.Show();
                form.TestOpenModePage(SetupAction.FreshInstall);
                Assert(!form.TestFullChecked && !form.TestSandboxChecked, "FreshInstall must not pre-select any mode");
                Assert(!form.TestSandboxPathEnabled, "FreshInstall SandboxDir should start hidden");
                Assert(!form.TestNextEnabled, "Install must stay off until the user has chosen a mode");
                form.TestFocusModes(); // Windows normally selects a radio button that gets the keyboard focus.
                Application.DoEvents();
                Assert(!form.TestFullChecked && !form.TestSandboxChecked, "Moving the keyboard focus must not choose a mode");
                Assert(!form.TestNextEnabled, "Moving the keyboard focus must not enable Install");

                for (int round = 0; round < 2; round++) {
                    form.TestSelectModeFull();
                    Assert(form.TestFullChecked && !form.TestSandboxChecked, "Fresh Full round " + round + " exclusivity failed");
                    Assert(form.TestFullChecked != form.TestSandboxChecked, "Fresh Full XOR failed");
                    Assert(form.TestOptionsMode == "full", "Fresh Full options.Mode mismatch: " + form.TestOptionsMode);
                    Assert(!form.TestSandboxPathEnabled, "Fresh Full should disable txtSandboxPath");
                    Assert(form.TestInstallPath == @"C:\MuseUnleashed", "Fresh Full default path mismatch: " + form.TestInstallPath);

                    form.TestSelectModeSandbox();
                    Assert(!form.TestFullChecked && form.TestSandboxChecked, "Fresh Sandbox round " + round + " exclusivity failed");
                    Assert(form.TestFullChecked != form.TestSandboxChecked, "Fresh Sandbox XOR failed");
                    Assert(form.TestOptionsMode == "sandbox", "Fresh Sandbox options.Mode mismatch: " + form.TestOptionsMode);
                    Assert(form.TestSandboxPathEnabled, "Fresh Sandbox should enable txtSandboxPath");
                    Assert(form.TestInstallPath == Path.Combine(fakeProfile, "MuseUnleashed"), "Fresh Sandbox default path mismatch: " + form.TestInstallPath);
                }

                // Toggling UI language while on Mode page must preserve radio exclusivity & selection
                form.TestToggleLanguage();
                Assert(!form.TestFullChecked && form.TestSandboxChecked, "Language toggle broke Sandbox selection");
                Assert(form.TestSandboxPathEnabled, "Language toggle broke txtSandboxPath.Enabled");
                form.TestSelectModeFull();
                Assert(form.TestFullChecked && !form.TestSandboxChecked, "Post-lang-toggle Full selection failed");
                Assert(form.TestNextEnabled, "Install must be available once a mode is chosen");

                // Wrong input keeps the user on the page and says why; nothing starts.
                string[][] wrong = new string[][] {
                    new string[] { "80", @"C:\MuseUnleashed", "InvalidPort" }, new string[] { "88888", @"C:\MuseUnleashed", "InvalidPort" },
                    new string[] { "x", @"C:\MuseUnleashed", "InvalidPort" }, new string[] { "8888", @"C:\", "" }, new string[] { "8888", "", "" },
                    new string[] { "8888", fakeProfile, "" }
                };
                foreach (string[] w in wrong) {
                    form.TestPort = w[0]; form.TestInstallPath = w[1];
                    form.TestClickNext();
                    Assert(form.TestCurrentPage == WizardPage.Mode, "Wrong input must stay on the page: " + w[0] + " " + w[1]);
                    Assert(form.TestModeProblem.Length > 0 && (w[2].Length == 0 || form.TestModeProblem == w[2]), "No reason shown for " + w[0] + " " + w[1] + ": " + form.TestModeProblem);
                }
                form.TestPort = "8889";
                Assert(form.TestModeProblem == "", "The reason must disappear as soon as the input changes");
                form.Close();
            }

            // 2. SwitchMode toggle sequence: existing Full -> suggested Sandbox -> Full -> Sandbox -> Back reset
            PreflightReport pfSwitch = new PreflightReport();
            pfSwitch.ArchitectureSupported = true;
            pfSwitch.IsAdmin = true;
            pfSwitch.InteractiveUser = "testuser";
            pfSwitch.InteractiveUserProfile = fakeProfile;
            pfSwitch.ExistingInstallFound = true;
            pfSwitch.ExistingInstallRoot = @"C:\CustomMuseInstall";
            pfSwitch.ExistingMode = "full";
            pfSwitch.ExistingPort = 8888;
            pfSwitch.ExistingHasBootTask = true;
            pfSwitch.ExistingSandboxDir = "";

            using (WizardForm form = new WizardForm(pfSwitch)) {
                form.TestOpenModePage(SetupAction.SwitchMode);
                Assert(!form.TestFullChecked && form.TestSandboxChecked, "SwitchMode from full should suggest sandbox");
                Assert(form.TestSandboxPathEnabled, "SwitchMode initial sandbox should enable txtSandboxPath");
                Assert(form.TestOptionsMode == "sandbox", "SwitchMode initial options.Mode mismatch");

                for (int round = 0; round < 2; round++) {
                    form.TestSelectModeFull();
                    Assert(form.TestFullChecked && !form.TestSandboxChecked, "SwitchMode Full round " + round + " exclusivity failed");
                    Assert(form.TestFullChecked != form.TestSandboxChecked, "SwitchMode Full XOR failed");
                    Assert(form.TestOptionsMode == "full", "SwitchMode Full options.Mode mismatch");
                    Assert(!form.TestSandboxPathEnabled, "SwitchMode Full must disable txtSandboxPath");
                    Assert(form.TestInstallPath == @"C:\CustomMuseInstall", "SwitchMode Full must keep existing install root");

                    // Clear SandboxDir while on Full, then switch back to Sandbox -> must auto-prefill default
                    form.TestSandboxPath = "";
                    form.TestSelectModeSandbox();
                    Assert(!form.TestFullChecked && form.TestSandboxChecked, "SwitchMode Sandbox round " + round + " exclusivity failed");
                    Assert(form.TestFullChecked != form.TestSandboxChecked, "SwitchMode Sandbox XOR failed");
                    Assert(form.TestOptionsMode == "sandbox", "SwitchMode Sandbox options.Mode mismatch");
                    Assert(form.TestSandboxPathEnabled, "SwitchMode Sandbox must enable txtSandboxPath");
                    Assert(form.TestInstallPath == @"C:\CustomMuseInstall", "SwitchMode Sandbox must keep existing install root");
                    Assert(form.TestSandboxPath == @"C:\CustomMuseInstall\workspace", "SwitchMode Sandbox should prefill blank SandboxDir: " + form.TestSandboxPath);
                }

                // Edit port & boot flag, toggle language to capture into options, then click Back -> must reset from preflight!
                form.TestPort = "8899";
                form.TestHasBootTask = false;
                form.TestToggleLanguage();
                Assert(form.TestPort == "8899" && !form.TestHasBootTask, "Language toggle must keep what was typed");
                form.TestNavigateBack();
                Assert(form.TestOptionsMode == "full", "Back from SwitchMode must restore ExistingMode=full");
                Assert(form.TestOptionsPort == 8888, "Back from SwitchMode must restore ExistingPort=8888");
                form.TestOpenModePage(SetupAction.SwitchMode);
                Assert(form.TestPort == "8888" && form.TestHasBootTask, "Back from SwitchMode must restore port and automatic startup");
            }

            // 3. SwitchMode starting from existing Sandbox -> suggests Full -> toggles Sandbox -> Full
            PreflightReport pfFromSb = new PreflightReport();
            pfFromSb.ArchitectureSupported = true;
            pfFromSb.IsAdmin = true;
            pfFromSb.InteractiveUser = "testuser";
            pfFromSb.InteractiveUserProfile = fakeProfile;
            pfFromSb.ExistingInstallFound = true;
            pfFromSb.ExistingInstallRoot = @"C:\Users\alice\MuseUnleashed";
            pfFromSb.ExistingMode = "sandbox";
            pfFromSb.ExistingSandboxDir = @"D:\MyWork";

            using (WizardForm form = new WizardForm(pfFromSb)) {
                form.TestOpenModePage(SetupAction.SwitchMode);
                Assert(form.TestFullChecked && !form.TestSandboxChecked, "SwitchMode from sandbox should suggest full");
                Assert(!form.TestSandboxPathEnabled, "SwitchMode initial full should disable txtSandboxPath");
                Assert(form.TestOptionsMode == "full", "SwitchMode from sandbox initial options.Mode mismatch");

                form.TestSelectModeSandbox();
                Assert(!form.TestFullChecked && form.TestSandboxChecked, "SwitchMode(sb) toggle back to sandbox failed");
                Assert(form.TestSandboxPathEnabled, "SwitchMode(sb) toggle back to sandbox must enable txtSandboxPath");
                Assert(form.TestSandboxPath == @"D:\MyWork", "SwitchMode(sb) must preserve existing custom SandboxDir");

                form.TestSelectModeFull();
                Assert(form.TestFullChecked && !form.TestSandboxChecked, "SwitchMode(sb) toggle to full failed");
                Assert(!form.TestSandboxPathEnabled, "SwitchMode(sb) toggle to full must disable txtSandboxPath");
            }

            // 4. Progress bar & secret-free Copy Error Message UI verification
            using (WizardForm form = new WizardForm(pfFresh)) {
                form.TestOpenProgressPageForSimulation(SetupAction.FreshInstall);
                Assert(form.TestProgressValue == 0, "Progress bar should start at 0, got " + form.TestProgressValue);
                Assert(!form.TestCopyErrorVisible, "Copy Error button must be hidden while running");

                form.TestSimulateStep("payload", "RUN", "Verifying...");
                form.TestSimulateStep("payload", "PASS", "All files ok");
                Assert(form.TestProgressValue > 0 && form.TestProgressValue < 100, "Progress bar should advance after payload PASS");

                form.TestSimulateStep("python", "RUN", "Checking Python...");
                InstallOutcome failOutcome = new InstallOutcome();
                failOutcome.Success = false;
                failOutcome.ErrorMessage = "Simulated Python failure";
                failOutcome.GeneratedOrCurrentPassword = "SUPER_SECRET_SHOULD_NEVER_BE_COPIED_123456";
                form.TestSimulateOutcome(failOutcome);

                Assert(form.TestProgressValue > 0 && form.TestProgressValue < 100, "Failed progress bar must stay < 100, got " + form.TestProgressValue);
                Assert(form.TestCopyErrorVisible, "Copy Error button must be visible on failure");
                string report = form.TestBuildErrorCopyText();
                Assert(report.IndexOf("Simulated Python failure", StringComparison.Ordinal) >= 0, "Error report missing ErrorMessage");
                Assert(report.IndexOf("[PASS] payload", StringComparison.Ordinal) >= 0, "Error report missing [PASS] payload");
                Assert(report.IndexOf("[FAIL] python", StringComparison.Ordinal) >= 0, "Error report missing [FAIL] python");
                Assert(report.IndexOf("SUPER_SECRET_SHOULD_NEVER_BE_COPIED_123456", StringComparison.Ordinal) < 0, "Error report leaked secret password!");

                string prevBtn = form.TestCopyErrorButtonText;
                string prevPct = form.TestProgressPercentText;
                form.TestToggleLanguage();
                Assert(form.TestCopyErrorVisible, "Language toggle hid Copy Error button");
                Assert(form.TestCopyErrorButtonText != prevBtn, "Language toggle did not update Copy Error button text");
                Assert(form.TestProgressPercentText != prevPct, "Language toggle did not update progress percent label");

                InstallOutcome okOutcome = new InstallOutcome();
                okOutcome.Success = true;
                form.TestSimulateOutcome(okOutcome);
                Assert(form.TestProgressValue == 100, "Success outcome must set progress bar to 100, got " + form.TestProgressValue);
                Assert(!form.TestCopyErrorVisible, "Success outcome must hide Copy Error button");
            }

            // 5. "Try again" keeps finished steps, except those a rollback has undone. A password reset that kept
            //    them would find the restored old password and report it as the new one.
            using (WizardForm form = new WizardForm(pfFresh)) {
                foreach (string rollback in new string[] { "", "done", "partial" }) {
                    form.TestOpenProgressPageForSimulation(SetupAction.RotatePassword);
                    foreach (string id in new string[] { "payload", "python", "tailscale", "venv_jupyter", "password", "tray_and_acl" }) form.TestSimulateStep(id, "PASS", "ok");
                    form.TestSimulateStep("firewall", "RUN", "...");
                    form.TestSimulateOutcome(new InstallOutcome { Success = false, ErrorMessage = "x", Rollback = rollback });
                    System.Collections.Generic.List<string> kept = form.TestRetryKeepsSteps();
                    Assert(kept.Contains("payload") && kept.Contains("venv_jupyter"), "Retry must keep finished downloads");
                    Assert(!kept.Contains("firewall"), "Retry must repeat the failed step");
                    Assert(kept.Contains("password") == (rollback == ""), "Rollback '" + rollback + "': wrong decision about the password step");
                    Assert(kept.Contains("tray_and_acl") == (rollback == ""), "Rollback '" + rollback + "': wrong decision about the tray step");
                }
            }

            Console.WriteLine("PASS_WIZARD_MODE_RADIOS");
            return 0;
        }
    }
}
'''
        compile_cs(driver_exe, WIZARD_SOURCES + [write_cs(driver_cs, cs_src)])

        fake_profile = os.path.join(self.tmp, "fake_user")
        os.makedirs(fake_profile, exist_ok=True)
        run_res = subprocess.run([driver_exe, fake_profile], capture_output=True, text=True, encoding="utf-8", errors="replace", creationflags=NO_WIN, timeout=90)
        self.assertEqual(run_res.returncode, 0, "WizardModeDriver failed:\n%s\n%s" % (run_res.stdout, run_res.stderr))
        self.assertIn("PASS_WIZARD_MODE_RADIOS", run_res.stdout)

    def test_start_menu_shortcut_runas_flag_and_rollback_parser(self):
        """Verify Start Menu .lnk sets SLDF_RUNAS_USER (0x20 at byte 0x15) in Full mode,
        clears it in Sandbox mode, and verify rollback settings parser restores prior state."""
        driver_cs = os.path.join(self.tmp, "ShortcutRollbackDriver.cs")
        driver_exe = os.path.join(self.tmp, "ShortcutRollbackDriver.exe")
        cs_src = r'''using System;
using System.IO;
namespace MuseUnleashedSetup {
    static class ShortcutRollbackDriver {
        static void Assert(bool cond, string msg) {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
        }

        static bool HasUtf16LeSubsequence(byte[] haystack, string needle) {
            byte[] pat = System.Text.Encoding.Unicode.GetBytes(needle);
            if (pat.Length == 0 || haystack.Length < pat.Length) return false;
            for (int i = 0; i <= haystack.Length - pat.Length; i++) {
                bool ok = true;
                for (int j = 0; j < pat.Length; j++) {
                    if (haystack[i + j] != pat[j]) { ok = false; break; }
                }
                if (ok) return true;
            }
            return false;
        }

        static int Main(string[] args) {
            string tmpDir = args[0];
            string fakeExe = Path.Combine(tmpDir, "MuseBridgeTray.exe");
            File.WriteAllText(fakeExe, "stub");

            // 1. Full mode .lnk MUST set SLDF_RUNAS_USER (bit 0x20 at offset 0x15)
            string fullLnk = Path.Combine(tmpDir, "full.lnk");
            InstallEngine.CreateShortcutFile(fullLnk, fakeExe, tmpDir, "Full test", "full");
            byte[] fullBytes = File.ReadAllBytes(fullLnk);
            Assert(fullBytes.Length > 0x15, "full.lnk too short");
            Assert((fullBytes[0x15] & 0x20) == 0x20, "Full mode .lnk missing SLDF_RUNAS_USER flag (0x20 at 0x15)");

            // 2. Sandbox mode .lnk MUST clear SLDF_RUNAS_USER (0x00 at bit 0x20)
            string sbLnk = Path.Combine(tmpDir, "sandbox.lnk");
            InstallEngine.CreateShortcutFile(sbLnk, fakeExe, tmpDir, "Sandbox test", "sandbox");
            byte[] sbBytes = File.ReadAllBytes(sbLnk);
            Assert(sbBytes.Length > 0x15, "sandbox.lnk too short");
            Assert((sbBytes[0x15] & 0x20) == 0x00, "Sandbox mode .lnk must NOT have SLDF_RUNAS_USER flag set");

            // 3. Clearing flag on a previously-elevated .lnk MUST clear 0x20 cleanly
            InstallEngine.PatchShortcutRunAsFlag(fullLnk, false);
            byte[] clearedBytes = File.ReadAllBytes(fullLnk);
            Assert((clearedBytes[0x15] & 0x20) == 0x00, "PatchShortcutRunAsFlag(false) did not clear 0x20");

            // 3.5. 6-arg CreateShortcutFile with --show preserves SLDF_RUNAS_USER semantics and embeds --show
            // Note: MS-SHLLINK StringData entries are not guaranteed to be 2-byte aligned, so scan raw UTF-16LE bytes at any offset.
            string showFullLnk = Path.Combine(tmpDir, "show_full.lnk");
            InstallEngine.CreateShortcutFile(showFullLnk, fakeExe, tmpDir, "Show full", "full", "--show");
            byte[] showFullBytes = File.ReadAllBytes(showFullLnk);
            Assert((showFullBytes[0x15] & 0x20) == 0x20, "show_full.lnk missing SLDF_RUNAS_USER");
            Assert(HasUtf16LeSubsequence(showFullBytes, "--show"), "show_full.lnk missing --show argument");

            string showSbLnk = Path.Combine(tmpDir, "show_sb.lnk");
            InstallEngine.CreateShortcutFile(showSbLnk, fakeExe, tmpDir, "Show sandbox", "sandbox", "--show");
            byte[] showSbBytes = File.ReadAllBytes(showSbLnk);
            Assert((showSbBytes[0x15] & 0x20) == 0x00, "show_sb.lnk must NOT have SLDF_RUNAS_USER");
            Assert(HasUtf16LeSubsequence(showSbBytes, "--show"), "show_sb.lnk missing --show argument");

            // 4. Rollback settings parser restores Sandbox + port + HasBootTask + UserProfile
            string settingsPath = Path.Combine(tmpDir, "MuseBridgeTray.settings.json");
            File.WriteAllText(settingsPath, "{\"SchemaVersion\":2,\"Mode\":\"sandbox\",\"Port\":8891,\"HasBootTask\":false,\"UserProfile\":\"C:\\\\Users\\\\user\",\"SandboxDir\":\"C:\\\\Custom\\\\ws\"}");
            InstallOptions failedNewOpt = new InstallOptions();
            failedNewOpt.InstallRoot = @"C:\Custom";
            failedNewOpt.Mode = "full";
            failedNewOpt.Port = 8888;
            failedNewOpt.HasBootTask = true;
            failedNewOpt.InteractiveUser = "alice";
            failedNewOpt.InteractiveUserSid = "S-1-5-21-1-2-3-1001";
            InstallOptions restored = InstallEngine.BuildRestoredOptionsFromSettings(settingsPath, failedNewOpt);
            Assert(restored.Mode == "sandbox", "Expected restored mode=sandbox, got " + restored.Mode);
            Assert(restored.Port == 8891, "Expected restored port=8891, got " + restored.Port);
            Assert(!restored.HasBootTask, "Expected restored HasBootTask=false");
            Assert(restored.InteractiveUserProfile == @"C:\Users\user", "Expected restored UserProfile");
            Assert(restored.InteractiveUserSid == "S-1-5-21-1-2-3-1001", "Expected SID preserved");

            // 5. Legacy v1 settings without Mode/Port/HasBootTask restores defaults (full, 8888, HasBootTask=true)
            // even when failed SwitchMode attempt had Mode=sandbox, Port=8899, HasBootTask=false.
            string v1Path = Path.Combine(tmpDir, "v1.settings.json");
            File.WriteAllText(v1Path, "{\"UserProfile\":\"C:\\\\Users\\\\user\"}");
            InstallOptions failedSwitchOpt = new InstallOptions();
            failedSwitchOpt.InstallRoot = @"C:\Custom";
            failedSwitchOpt.Mode = "sandbox";
            failedSwitchOpt.Port = 8899;
            failedSwitchOpt.HasBootTask = false;
            failedSwitchOpt.SandboxDir = @"D:\FailedSb";
            failedSwitchOpt.InteractiveUser = "alice";
            failedSwitchOpt.InteractiveUserSid = "S-1-5-21-1-2-3-1001";
            InstallOptions restoredV1 = InstallEngine.BuildRestoredOptionsFromSettings(v1Path, failedSwitchOpt);
            Assert(restoredV1.Mode == "full", "Expected legacy v1 restored mode=full, got " + restoredV1.Mode);
            Assert(restoredV1.Port == 8888, "Expected legacy v1 restored port=8888, got " + restoredV1.Port);
            Assert(restoredV1.HasBootTask, "Expected legacy v1 restored HasBootTask=true");
            Assert(restoredV1.SandboxDir == "", "Expected legacy v1 restored SandboxDir='', got " + restoredV1.SandboxDir);

            // 6. Preflight.HasInstalledRuntime must ignore source-only directories
            string srcOnlyDir = Path.Combine(tmpDir, "source_only");
            Directory.CreateDirectory(Path.Combine(srcOnlyDir, "MuseBridge"));
            File.WriteAllText(Path.Combine(srcOnlyDir, @"MuseBridge\MuseBridgeTray.cs"), "// source");
            Assert(!Preflight.HasInstalledRuntime(srcOnlyDir), "Source-only directory must NOT be treated as an installed runtime");
            Assert(!Preflight.HasInstalledRuntime(Path.Combine(tmpDir, "missing_dir")), "Missing directory must return false");

            foreach (string rel in new string[] {
                @"MuseBridge\Tray\MuseBridgeTray.settings.json",
                @"MuseBridge\Tray\MuseBridgeTray.exe",
                @"MuseBridge\Tray\install-journal.json"
            }) {
                string rtDir = Path.Combine(tmpDir, "rt_" + Path.GetFileName(rel).Replace('.', '_'));
                string fp = Path.Combine(rtDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(fp));
                File.WriteAllText(fp, "stub");
                Assert(Preflight.HasInstalledRuntime(rtDir), "Expected HasInstalledRuntime=true for " + rel);
            }

            // 7. RunPsHidden stdout must never be polluted by #< CLIXML progress noise
            string psOut;
            int psRc = InstallEngine.RunPsHidden("Write-Output 'CLEAN_STDOUT'", 15000, out psOut);
            Assert(psRc == 0, "RunPsHidden returned non-zero: " + psRc);
            Assert(psOut.Trim() == "CLEAN_STDOUT", "RunPsHidden stdout polluted: [" + psOut + "]");

            // 8. Pure C# FindNativePython311 must locate a real non-Anaconda, non-WindowsApps Python 3.11+
            string foundPy = InstallEngine.FindNativePython311(Environment.GetEnvironmentVariable("USERPROFILE"));
            Assert(!string.IsNullOrEmpty(foundPy), "FindNativePython311 returned empty/null");
            Assert(File.Exists(foundPy), "FindNativePython311 path does not exist: " + foundPy);
            Assert(foundPy.IndexOf("anaconda", StringComparison.OrdinalIgnoreCase) < 0, "FindNativePython311 returned Anaconda: " + foundPy);
            Assert(foundPy.IndexOf("miniconda", StringComparison.OrdinalIgnoreCase) < 0, "FindNativePython311 returned Miniconda: " + foundPy);
            Assert(foundPy.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) < 0, "FindNativePython311 returned WindowsApps stub: " + foundPy);

            Console.WriteLine("PASS_SHORTCUT_AND_ROLLBACK");
            return 0;
        }
    }
}
'''
        compile_cs(driver_exe, ENGINE_SOURCES + [write_cs(driver_cs, cs_src)])

        run_res = subprocess.run([driver_exe, self.tmp], capture_output=True, text=True, creationflags=NO_WIN, timeout=90)
        self.assertEqual(run_res.returncode, 0, "ShortcutRollbackDriver failed:\n%s\n%s" % (run_res.stdout, run_res.stderr))
        self.assertIn("PASS_SHORTCUT_AND_ROLLBACK", run_res.stdout)

    def test_install_fallback_bat_preflight_and_policy_distinction(self):
        bat_path = os.path.join(REPO_ROOT, "scripts", "install-fallback.bat")
        with open(bat_path, "r", encoding="utf-8") as fh:
            bat_text = fh.read()
        # Must NEVER invoke powershell.exe with -ExecutionPolicy Bypass
        for line in bat_text.splitlines():
            if "powershell.exe" in line.lower():
                self.assertNotIn("bypass", line.lower(), "install-fallback.bat must not invoke PowerShell with Bypass")

        env = dict(os.environ, MUSE_NO_PAUSE="1")
        # 1. Live -PreflightOnly invocation passes
        res = subprocess.run(
            ["cmd.exe", "/c", bat_path, "-PreflightOnly"],
            cwd=REPO_ROOT, capture_output=True, text=True, env=env, creationflags=NO_WIN, timeout=90,
        )
        self.assertEqual(res.returncode, 0, "install-fallback.bat -PreflightOnly failed:\n%s\n%s" % (res.stdout, res.stderr))
        self.assertIn("[PASS] Fallback preflight completed", res.stdout)

        # 2. Managed Group Policy block (MachinePolicy=Restricted and UserPolicy=AllSigned) exits non-zero before running .ps1
        for scope, pol in (("MachinePolicy", "Restricted"), ("UserPolicy", "AllSigned")):
            gpo_bat = os.path.join(self.tmp, "gpo_%s_%s.bat" % (scope, pol))
            gpo_src = bat_text.replace(
                "Get-ExecutionPolicy -List",
                "@([pscustomobject]@{Scope='%s';ExecutionPolicy='%s'})" % (scope, pol),
            )
            with open(gpo_bat, "wb") as fh:
                fh.write(gpo_src.replace("\r\n", "\n").replace("\n", "\r\n").encode("utf-8"))
            gpo_res = subprocess.run(
                ["cmd.exe", "/c", gpo_bat],
                capture_output=True, text=True, env=env, creationflags=NO_WIN, timeout=90,
            )
            self.assertNotEqual(gpo_res.returncode, 0)
            self.assertIn("Managed Windows Group Policy", gpo_res.stdout)
            self.assertIn("%s=%s" % (scope, pol), gpo_res.stdout)

        # 3. Stock consumer Windows default Restricted (no GPO) propagates error code & gives safe guidance
        cons_bat = os.path.join(self.tmp, "consumer_test.bat")
        cons_src = bat_text.replace(
            'powershell.exe -NoProfile -File "%SCRIPT_DIR%install-fallback.ps1" %*',
            "cmd.exe /c exit 7",
        ).replace(
            '"Get-ExecutionPolicy"',
            '"Write-Output Restricted"',
        )
        with open(cons_bat, "wb") as fh:
            fh.write(cons_src.replace("\r\n", "\n").replace("\n", "\r\n").encode("utf-8"))
        cons_res = subprocess.run(
            ["cmd.exe", "/c", cons_bat],
            capture_output=True, text=True, env=env, creationflags=NO_WIN, timeout=90,
        )
        self.assertEqual(cons_res.returncode, 7)
        self.assertIn("Unblock-File scripts\\install-fallback.ps1", cons_res.stdout)
        self.assertIn("Set-ExecutionPolicy -Scope Process RemoteSigned", cons_res.stdout)
        self.assertIn("build-installer.ps1", cons_res.stdout)

    def test_real_ntfs_acl_enforcement_mode_switch_and_check_all_evaluators(self):
        """Real NTFS ACL regression test calling InstallEngine.ApplyStrictInstallAcls &
        ApplyPasswordFileStrictAcl on an isolated temp directory, verifying stale explicit ACEs
        (e.g. Round-1 BUILTIN\\Users on JupyterConfig or prior Sandbox user Modify on Full switch)
        are completely stripped and pass scripts/check-all.py's live ACL collector + evaluators."""
        import importlib.util

        ca_spec = importlib.util.spec_from_file_location(
            "check_all_acl_test", os.path.join(REPO_ROOT, "scripts", "check-all.py")
        )
        check_all = importlib.util.module_from_spec(ca_spec)
        ca_spec.loader.exec_module(check_all)

        driver_cs = os.path.join(self.tmp, "AclDriver.cs")
        driver_exe = os.path.join(self.tmp, "AclDriver.exe")
        cs_src = r'''using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
namespace MuseUnleashedSetup {
    static class AclDriver {
        static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException("ASSERT FAILED: " + what); }

        static int Main(string[] args) {
            string action = args[0];
            string root = args[1];
            string userSid = WindowsIdentity.GetCurrent().User.Value;
            string trayDir = Path.Combine(root, @"MuseBridge\Tray");
            string cfgDir = Path.Combine(root, @"MuseBridge\JupyterConfig");
            string venvDir = Path.Combine(root, "jupyter-env");
            string logDir = InstallEngine.CommandLogDirFor(cfgDir);
            string logFile = Path.Combine(logDir, "commands.jsonl");
            string pwFile = Path.Combine(trayDir, "jupyter-password.txt");
            string cfgJson = Path.Combine(cfgDir, "jupyter_server_config.json");
            string cfgPy = Path.Combine(cfgDir, "jupyter_server_config.py");

            if (action == "plant_stale") {
                Directory.CreateDirectory(trayDir);
                Directory.CreateDirectory(cfgDir);
                Directory.CreateDirectory(venvDir);
                File.WriteAllText(pwFile, "DummySecretPasswordAtLeast32Chars!!!!\n");
                File.WriteAllText(cfgJson, "{\"IdentityProvider\":{\"hashed_password\":\"sha256:aa:bb\"}}\n");
                File.WriteAllText(cfgPy, "c = get_config()\n");
                // Plant stale explicit BUILTIN\Users + Everyone ACEs simulating a pre-fix Round 1 install
                InstallEngine.SetStrictDirectoryAcl(cfgDir,
                    new string[] { "S-1-5-18", "S-1-5-32-544", userSid }, null,
                    new string[] { "S-1-5-32-545", "S-1-1-0" }, null);
                InstallEngine.SetStrictFileAcl(cfgJson,
                    new string[] { "S-1-5-18", "S-1-5-32-544", userSid }, null,
                    new string[] { "S-1-5-32-545", "S-1-1-0" });
                InstallEngine.SetStrictFileAcl(pwFile,
                    new string[] { "S-1-5-18", "S-1-5-32-544", userSid }, null,
                    new string[] { "S-1-5-32-545" });
            } else if (action == "new_root") {
                // A folder as another account may have left it: open to everybody, with something inside.
                string fresh = root + "_new", inner = Path.Combine(fresh, "jupyter-env"), work = Path.Combine(fresh, "workspace");
                Directory.CreateDirectory(inner);
                Directory.CreateDirectory(work);
                File.WriteAllText(Path.Combine(inner, "python.exe"), "x");
                File.WriteAllText(Path.Combine(work, "notes.txt"), "x");
                System.Collections.Generic.HashSet<string> trusted = InstallEngine.TrustedOwners(userSid);
                Check(InstallEngine.FindForeignItem(root + "_missing", work, trusted) == null, "a folder that does not exist yet is fine");
                Check(InstallEngine.FindForeignItem(fresh, work, trusted) == null, "the user's own files are fine");
                trusted.Clear();
                Check(InstallEngine.FindForeignItem(fresh, work, trusted) == fresh, "a folder made by somebody else must be found");
                trusted.Add(Directory.GetAccessControl(fresh, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)).Value);
                Check(InstallEngine.FindForeignItem(fresh, work, trusted) == null, "every owner is trusted now");

                InstallEngine.CloseNewInstallRoot(fresh, args[2], userSid);
                DirectorySecurity closed = Directory.GetAccessControl(fresh);
                Check(closed.AreAccessRulesProtected, "a new folder must be closed at once");
                foreach (FileSystemAccessRule r in closed.GetAccessRules(true, true, typeof(SecurityIdentifier))) {
                    string sid = r.IdentityReference.Value;
                    bool writes = (r.FileSystemRights & (FileSystemRights.WriteData | FileSystemRights.ChangePermissions)) != 0;
                    bool mayWrite = sid == "S-1-5-18" || sid == "S-1-5-32-544" || (args[2] == "sandbox" && sid == userSid);
                    Check(!writes || mayWrite, sid + " may write to the new folder in " + args[2] + " mode");
                }
                InstallEngine.SetStrictDirectoryAcl(fresh, new string[] { userSid, "S-1-5-18", "S-1-5-32-544" }, null, null, null);
                Directory.Delete(fresh, true);
            } else if (action == "write_log") {
                File.WriteAllText(logFile, "{}\n"); // As Jupyter does: no explicit permissions, only the folder's.
            } else if (action == "apply_full") {
                InstallEngine.ApplyStrictInstallAcls(root, trayDir, cfgDir, venvDir, "full", userSid);
                InstallEngine.ApplyPasswordFileStrictAcl(pwFile, userSid);
            } else if (action == "apply_sandbox") {
                InstallEngine.ApplyStrictInstallAcls(root, trayDir, cfgDir, venvDir, "sandbox", userSid);
                InstallEngine.ApplyPasswordFileStrictAcl(pwFile, userSid);
            } else if (action == "cleanup") {
                foreach (string d in new string[] { root, trayDir, cfgDir, venvDir, logDir }) {
                    if (Directory.Exists(d))
                        InstallEngine.SetStrictDirectoryAcl(d, new string[] { userSid, "S-1-5-18", "S-1-5-32-544" }, null, null, null);
                }
                foreach (string f in new string[] { pwFile, cfgJson, cfgPy }) {
                    if (File.Exists(f))
                        InstallEngine.SetStrictFileAcl(f, new string[] { userSid, "S-1-5-18", "S-1-5-32-544" }, null, null);
                }
            }
            Console.WriteLine("SID:" + userSid);
            return 0;
        }
    }
}
'''
        compile_cs(driver_exe, ENGINE_SOURCES + [write_cs(driver_cs, cs_src)])

        inst_root = os.path.join(self.tmp, "acl_root")
        tray_dir = os.path.join(inst_root, "MuseBridge", "Tray")
        cfg_dir = os.path.join(inst_root, "MuseBridge", "JupyterConfig")
        venv_dir = os.path.join(inst_root, "jupyter-env")
        pw_file = os.path.join(tray_dir, "jupyter-password.txt")
        cfg_json = os.path.join(cfg_dir, "jupyter_server_config.json")
        cfg_py = os.path.join(cfg_dir, "jupyter_server_config.py")
        log_dir = os.path.join(inst_root, "MuseBridge", "CommandLog")
        log_file = os.path.join(log_dir, "commands.jsonl")
        all_dirs = [inst_root, tray_dir, cfg_dir, venv_dir, log_dir]
        jcfg_paths = [cfg_dir, cfg_json, cfg_py]
        user_prof = os.environ.get("USERPROFILE", "")

        elevated = bool(ctypes.windll.shell32.IsUserAnAdmin())

        def _run_acl(act, *more):
            r = subprocess.run([driver_exe, act, inst_root] + list(more), capture_output=True, text=True, creationflags=NO_WIN, timeout=90)
            self.assertEqual(r.returncode, 0, "AclDriver %s failed:\n%s\n%s" % (act, r.stdout, r.stderr))
            return r.stdout.strip().split("SID:", 1)[1].strip()

        def _full_mode_entries(paths):
            entries, allowed = check_all._collect_windows_acls(paths, settings_user_profile=user_prof)
            owners = [e for e in entries if e["rights_text"] == "owner"]
            self.assertEqual(len(owners), len(paths), "the owner of every folder must be checked")
            if elevated:
                self.assertEqual({e["sid"] for e in owners}, {"S-1-5-32-544"}, "Setup must hand its folders to Administrators")
                return entries, allowed
            # Only an elevated Setup can hand folders over, so without elevation they stay with this user.
            return [e for e in entries if e["rights_text"] != "owner"], allowed

        try:
            _run_acl("new_root", "full")
            _run_acl("new_root", "sandbox")
            cur_sid = _run_acl("plant_stale")

            # Confirm the planted stale state genuinely FAILS check-all before applying our fix
            stale_jcfg, stale_allowed = check_all._collect_windows_acls(jcfg_paths, settings_user_profile=user_prof)
            self.assertIn(cur_sid, stale_allowed, "ProfileList lookup must include interactive user SID")
            self.assertGreaterEqual(len(check_all._evaluate_jupyter_config_acl(stale_jcfg, allowed_user_sids=stale_allowed)), 2)

            # 1. Full mode applied over stale Round-1 ACEs: MUST strip Users/Everyone from JupyterConfig & password file
            self.assertFalse(os.path.exists(log_dir), "only the installer may create CommandLog")
            _run_acl("apply_full")
            self.assertTrue(os.path.isdir(log_dir), "the installer must create CommandLog, or nothing is recorded")
            dir_entries, allowed = _full_mode_entries(all_dirs)
            self.assertEqual(check_all._evaluate_install_folder_acl(dir_entries, allowed_user_sids=allowed, mode="full"), [])
            jcfg_entries, jcfg_allowed = check_all._collect_windows_acls(jcfg_paths + [log_dir], settings_user_profile=user_prof)
            self.assertEqual(check_all._evaluate_jupyter_config_acl(jcfg_entries, allowed_user_sids=jcfg_allowed), [])
            self.assertTrue(any(e["path"].lower() == log_dir.lower() for e in jcfg_entries), "CommandLog permissions were not read")
            pw_entries, pw_allowed = check_all._collect_windows_acls([pw_file], settings_user_profile=user_prof)
            self.assertEqual(check_all._evaluate_password_file_acl(pw_entries, pw_file, allowed_user_sids=pw_allowed), [])

            # 2. SwitchMode Full -> Sandbox: MUST strip BUILTIN\Users from all 5 dirs and pass Sandbox checks
            _run_acl("apply_sandbox")
            _run_acl("write_log")
            jcfg_paths += [log_dir, log_file]
            sb_entries, sb_allowed = check_all._collect_windows_acls(all_dirs, settings_user_profile=user_prof)
            self.assertEqual(check_all._evaluate_install_folder_acl(sb_entries, allowed_user_sids=sb_allowed, mode="sandbox"), [])
            self.assertFalse(any(e["sid"] == "S-1-5-32-545" for e in sb_entries), "Sandbox mode must strip stale BUILTIN\\Users ACE")
            sb_jcfg, sb_jcfg_allowed = check_all._collect_windows_acls(jcfg_paths, settings_user_profile=user_prof)
            self.assertEqual(check_all._evaluate_jupyter_config_acl(sb_jcfg, allowed_user_sids=sb_jcfg_allowed), [])

            # 3. SwitchMode Sandbox -> Full: MUST strip stale user Modify ACE from installRoot/trayDir/venvDir!
            _run_acl("apply_full")
            back_entries, back_allowed = _full_mode_entries(all_dirs)
            self.assertEqual(
                check_all._evaluate_install_folder_acl(back_entries, allowed_user_sids=back_allowed, mode="full"),
                [],
                "SwitchMode Sandbox->Full leaked stale user write ACE!",
            )
            back_jcfg, back_jcfg_allowed = check_all._collect_windows_acls(jcfg_paths, settings_user_profile=user_prof)
            self.assertEqual(check_all._evaluate_jupyter_config_acl(back_jcfg, allowed_user_sids=back_jcfg_allowed), [])
            back_pw, back_pw_allowed = check_all._collect_windows_acls([pw_file], settings_user_profile=user_prof)
            self.assertEqual(check_all._evaluate_password_file_acl(back_pw, pw_file, allowed_user_sids=back_pw_allowed), [])
        finally:
            try:
                _run_acl("cleanup")
            except Exception:
                pass

    def test_wizard_visual_render_all_pages_chrome_rules_and_uninstall_progress(self):
        """Walk through all 8 wizard pages in every language, verify user-facing chrome hygiene (no commit
        hash / no unofficial pill in title or header), the steps shown at the top, 4-step Uninstall progress,
        leftovers and rollback notes, and concurrent PairingServer.Stop(). Layout is checked in test_ui_layout.py."""
        driver_cs = os.path.join(self.tmp, "WizardVisualDriver.cs")
        driver_exe = os.path.join(self.tmp, "WizardVisualDriver.exe")
        cs_src = r'''using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MuseUi;
namespace MuseUnleashedSetup {
    static class WizardVisualDriver {
        static void Assert(bool cond, string msg) {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
        }

        static bool Shows(Control root, string text) {
            foreach (Control c in root.Controls)
                if (c.Visible && ((c.Text ?? "").IndexOf(text, StringComparison.Ordinal) >= 0 || Shows(c, text))) return true;
            return false;
        }

        static void CheckChrome(WizardForm form, string label) {
            string wt = form.TestWindowTitle ?? "";
            string ht = form.TestHeaderText ?? "";
            Assert(wt.IndexOf(BuildInfo.CommitSha, StringComparison.OrdinalIgnoreCase) < 0, label + " window title leaked CommitSha: " + wt);
            Assert(ht.IndexOf(BuildInfo.CommitSha, StringComparison.OrdinalIgnoreCase) < 0, label + " header leaked CommitSha: " + ht);
            Assert(wt.IndexOf("\u975e\u5b98\u65b9", StringComparison.Ordinal) < 0, label + " window title had unofficial tag: " + wt);
            Assert(ht.IndexOf("\u975e\u5b98\u65b9", StringComparison.Ordinal) < 0, label + " header had unofficial tag: " + ht);
        }

        static void RenderSnap(WizardForm form, string tag) {
            CheckChrome(form, tag);
            using (Bitmap bmp = new Bitmap(form.Width, form.Height)) {
                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                Assert(bmp.Width >= 700 && bmp.Height >= 550, tag + " unexpected bitmap size");
            }
        }

        [STAThread]
        static int Main(string[] args) {
            Application.EnableVisualStyles();
            string fakeProfile = args[0], copiedText = "";
            bool clipboardBusy = false;
            UiButton.CopyForTests = delegate(string s)
            {
                if (clipboardBusy) throw new System.Runtime.InteropServices.ExternalException();
                copiedText = s;
            };

            // 1. Every InstallEngine step has a name in every language
            string[] allStepIds = new string[] {
                "preflight", "payload", "python", "tailscale", "venv_jupyter", "password",
                "tray_and_acl", "firewall", "scheduled_tasks", "verify_bridge",
                "cloud_handoff", "google_pack", "uninst_tasks", "uninst_procs", "uninst_fw", "uninst_data", "uninstall"
            };
            foreach (string lang in UiStrings.Languages) {
                foreach (string sid in allStepIds) {
                    string k = "StepLabel_" + sid;
                    if (sid == "preflight" || sid == "cloud_handoff") continue; // Never listed as a step.
                    Assert(UiStrings.Has(k) && UiStrings.TextFor(lang, k).Length > 0, "Missing UiStrings key " + k + " in " + lang);
                }
            }

            // 1.5. Verify embedded app icon & logo glyph render cleanly
            using (Icon loadedIcon = UiLogo.CreateWindowIcon()) {
                Assert(loadedIcon != null && loadedIcon.Width > 0 && loadedIcon.Height > 0, "CreateWindowIcon failed");
            }
            using (Bitmap markTest = new Bitmap(100, 67)) {
                using (Graphics gg = Graphics.FromImage(markTest)) {
                    gg.Clear(Color.Transparent);
                    UiMark.Fill(gg, new RectangleF(0, 0, 100, 67), UiMark.Red);
                }
                Assert(markTest.GetPixel(43, 50).ToArgb() == UiMark.Red.ToArgb(), "The logo mark is not solid red");
                Assert(markTest.GetPixel(0, 0).A == 0, "The logo mark has a background");
            }

            // 1.6. Verify InstallEngine.PrepareExistingPairingOutcome keeps existing password without rotating it
            string fakeInstWithPw = Path.Combine(fakeProfile, "fake_inst_with_pw");
            string fakeTrayDir = Path.Combine(fakeInstWithPw, @"MuseBridge\Tray");
            Directory.CreateDirectory(fakeTrayDir);
            string fakePwPath = Path.Combine(fakeTrayDir, "jupyter-password.txt");
            string origPw = "PreservedExistingPasswordAtLeast32Chars!!";
            File.WriteAllText(fakePwPath, origPw + "\n", new UTF8Encoding(false));
            InstallEngine prepEngine = new InstallEngine();
            InstallOptions prepOpt = new InstallOptions { InstallRoot = fakeInstWithPw, Mode = "sandbox", Port = 8888 };
            InstallOutcome prepRes = prepEngine.PrepareExistingPairingOutcome(prepOpt);
            Assert(prepRes.Success, "PrepareExistingPairingOutcome should succeed");
            Assert(prepRes.GeneratedOrCurrentPassword == origPw, "PrepareExistingPairingOutcome did not preserve exact password");
            Assert(!prepRes.PasswordPreservedWithoutPlaintext, "Expected PasswordPreservedWithoutPlaintext=false when file exists");
            Assert(File.ReadAllText(fakePwPath, Encoding.UTF8).Trim() == origPw, "PrepareExistingPairingOutcome must never rotate/modify password file");

            string fakeInstNoPw = Path.Combine(fakeProfile, "fake_inst_no_pw");
            Directory.CreateDirectory(Path.Combine(fakeInstNoPw, @"MuseBridge\Tray"));
            InstallOutcome prepMissing = prepEngine.PrepareExistingPairingOutcome(new InstallOptions { InstallRoot = fakeInstNoPw, Mode = "sandbox", Port = 8888 });
            Assert(prepMissing.Success, "PrepareExistingPairingOutcome(missing pw) should still return Success=true");
            Assert(string.IsNullOrEmpty(prepMissing.GeneratedOrCurrentPassword), "Expected empty password when file is absent");
            Assert(prepMissing.PasswordPreservedWithoutPlaintext, "Expected PasswordPreservedWithoutPlaintext=true when file is absent");

            // 2. Render all 8 pages in both zh-TW and en with zero exceptions
            // Use tallest Page 0 state (OfficialMuseInstalled=false + ExistingInstallFound=true + IsLegacyMuseForWindows=true)
            // to guard against fixed-window vertical overflow regressions.
            PreflightReport pf = new PreflightReport();
            pf.ArchitectureSupported = true;
            pf.IsAdmin = true;
            pf.FreeDiskMbSystemDrive = 128000;
            pf.OfficialMuseInstalled = false;
            pf.InteractiveUser = "testuser";
            pf.InteractiveUserProfile = fakeProfile;
            pf.ExistingInstallFound = true;
            pf.IsLegacyMuseForWindows = true;
            pf.ExistingInstallRoot = fakeInstNoPw;
            pf.ExistingMode = "sandbox";
            pf.ExistingPort = 8888;
            pf.ExistingHasBootTask = true;
            pf.ExistingSandboxDir = Path.Combine(fakeInstNoPw, "workspace");

            foreach (string lang in new string[] { "zh-TW", "zh-CN", "en" }) {
                UiStrings.SetLanguage(lang);
                using (WizardForm form = new WizardForm(pf)) {
                    // Verify fixed-size, non-resizable wizard window
                    Assert(form.FormBorderStyle == FormBorderStyle.FixedSingle, lang + " wizard must be FixedSingle");
                    Assert(!form.MaximizeBox, lang + " wizard must disable MaximizeBox");
                    Assert(form.MinimumSize == form.Size && form.MaximumSize == form.Size, lang + " wizard must lock MinimumSize == MaximumSize == Size");

                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-32000, -32000);
                    form.ShowInTaskbar = false;
                    form.Show();
                    Application.DoEvents();

                    // Page 0: Welcome + 3-language selector VISIBLE + Repo URL card & Copy URL feedback + ZERO vertical scrollbar
                    Assert(form.TestLangSelectorVisible, lang + " Page 0 MUST show 3-language selector");
                    Assert(form.TestRepoUrlText == "https://github.com/will095614/MuseUnleashed", lang + " Page 0 Repo URL mismatch: " + form.TestRepoUrlText);
                    clipboardBusy = true;
                    form.TestClickCopyRepoUrl();
                    Assert(form.TestCopyRepoUrlFeedback == UiStrings.T("BtnCopyFailed"), lang + " Copy URL must say when copying did not work");
                    clipboardBusy = false;
                    form.TestClickCopyRepoUrl();
                    Application.DoEvents();
                    Assert(copiedText == form.TestRepoUrlText && form.TestCopyRepoUrlFeedback == UiStrings.T("BtnCopied"), lang + " Copy URL did not display copied feedback");
                    if (form.Height >= 796)
                        Assert(!form.TestContentVerticalScrollVisible, lang + " Page 0 overflowed fixed window vertically!");
                    RenderSnap(form, lang + "_p0");

                    // Page 1: Action -> language selector MUST be HIDDEN on pages 1-7!
                    form.TestOpenPage(1, SetupAction.Update, null); Application.DoEvents();
                    Assert(!form.TestLangSelectorVisible, lang + " Page 1 MUST hide language selector");
                    RenderSnap(form, lang + "_p1");
                    form.TestSelectAction(SetupAction.ConnectMuse);
                    form.TestClickNext();
                    Application.DoEvents();
                    Assert(form.TestCurrentPage == 6, lang + " ConnectMuse should navigate directly to Page 6, got " + form.TestCurrentPage);
                    Assert(!form.TestHandoffCopyEnabled, lang + " Page 6 missing-password state must disable Copy button");
                    Assert(form.TestHandoffState == "error", lang + " Page 6 missing-password state must be error, got " + form.TestHandoffState);
                    Assert(!form.TestHandoffCopyEnabled, lang + " Page 6 without a password must not offer a message to copy");
                    RenderSnap(form, lang + "_p6_connect_missing_pw");
                    form.TestNavigateBack();
                    Application.DoEvents();
                    Assert(form.TestCurrentPage == 1, lang + " Back from ConnectMuse Page 6 should return to Page 1, got " + form.TestCurrentPage);

                    // Page 6 bind-failure path (unbindable Tailnet IP) must disable Copy button and set state=unavailable
                    InstallOutcome unbindableOut = new InstallOutcome {
                        Success = true,
                        TailscaleIp = "100.64.250.251",
                        GeneratedOrCurrentPassword = "UnbindableIpTestPasswordAtLeast32Chars!",
                        LogPath = @"C:\Temp\install.log"
                    };
                    form.TestOpenPage(6, SetupAction.ConnectMuse, unbindableOut);
                    Application.DoEvents();
                    Assert(!form.TestHandoffCopyEnabled, lang + " Page 6 must not offer a message before pairing is open");
                    Assert(form.TestHandoffState == "error", lang + " Page 6 bind failure must set state=error, got " + form.TestHandoffState);
                    Assert(!form.TestHandoffCopyEnabled, lang + " Page 6 bind failure must disable Copy button");
                    RenderSnap(form, lang + "_p6_bind_err");

                    // Page 2: Mode
                    form.TestOpenModePage(SetupAction.FreshInstall); Application.DoEvents(); RenderSnap(form, lang + "_p2");
                    // Page 3: Google Pack
                    form.TestOpenPage(3, SetupAction.ManageGooglePack, null); Application.DoEvents(); RenderSnap(form, lang + "_p3");
                    // Page 4: Uninstall
                    form.TestOpenPage(4, SetupAction.Uninstall, null); Application.DoEvents(); RenderSnap(form, lang + "_p4");
                    // Page 5: Progress (Uninstall 4-step progression)
                    form.TestOpenProgressPageForSimulation(SetupAction.Uninstall);
                    Assert(form.TestStepperLabels[form.TestStepperIndex] == UiStrings.T("StepRun_Uninstall"), lang + " the step at the top must say what is running");
                    Assert(Array.IndexOf(form.TestStepperLabels, UiStrings.T("StepConnect")) < 0, lang + " uninstalling must not announce pairing");
                    form.TestSimulateStep("uninst_tasks", "PASS", "Removed");
                    form.TestSimulateStep("uninst_procs", "PASS", "Stopped");
                    form.TestSimulateStep("uninst_fw", "PASS", "Removed");
                    form.TestSimulateStep("uninst_data", "RUN", "Cleaning...");
                    Application.DoEvents();
                    Assert(form.TestProgressValue >= 70 && form.TestProgressValue < 100, lang + " uninstall 3.5/4 progress out of range: " + form.TestProgressValue);
                    RenderSnap(form, lang + "_p5_run");
                    form.TestSimulateStep("uninst_data", "PASS", "Cleaned");
                    InstallOutcome uninstOk = new InstallOutcome { Success = true, LogPath = @"C:\Temp\install.log" };
                    form.TestSimulateOutcome(uninstOk);
                    Assert(form.TestProgressValue == 100, lang + " uninstall completion must reach 100, got " + form.TestProgressValue);
                    // Page 6: Handoff (waiting + incoming)
                    InstallOutcome okOut = new InstallOutcome { Success = true, LogPath = @"C:\Temp\install.log", ReportPath = @"C:\Temp\install-report.json", PasswordPreservedWithoutPlaintext = true };
                    form.TestOpenPage(6, SetupAction.FreshInstall, okOut); Application.DoEvents(); RenderSnap(form, lang + "_p6_wait");
                    form.TestSimulateHandoffIncoming("7K9-M4P", "Muse Cloud VM (100.64.0.9)");
                    Application.DoEvents(); RenderSnap(form, lang + "_p6_in");
                    // Page 7: Finish (FreshInstall -> no Re-pair button; Update/Repair/SwitchMode -> Re-pair button enters Page 6)
                    form.TestOpenPage(7, SetupAction.FreshInstall, okOut); Application.DoEvents();
                    Assert(!form.TestFinishHasRepairButton, lang + " FreshInstall Finish must NOT show Re-pair button");
                    RenderSnap(form, lang + "_p7_fresh");
                    form.TestOpenPage(7, SetupAction.Uninstall, uninstOk); Application.DoEvents();
                    Assert(!form.TestFinishHasRepairButton, lang + " Uninstall Finish must NOT show Re-pair button");
                    Assert(!Shows(form, @"C:\Left\Over"), lang + " nothing is left over yet");
                    InstallOutcome leftOver = new InstallOutcome { Success = true };
                    leftOver.Leftovers.Add(@"C:\Left\Over");
                    form.TestOpenPage(7, SetupAction.Uninstall, leftOver); Application.DoEvents();
                    Assert(Shows(form, @"C:\Left\Over") && Shows(form, UiStrings.T("LeftoverTitle")), lang + " folders that could not be deleted must be named");
                    foreach (SetupAction preservedAct in new SetupAction[] { SetupAction.Update, SetupAction.Repair, SetupAction.SwitchMode }) {
                        form.TestOpenPage(7, preservedAct, okOut); Application.DoEvents();
                        Assert(form.TestFinishHasRepairButton, lang + " " + preservedAct + " Finish MUST show Re-pair button");
                        RenderSnap(form, lang + "_p7_" + preservedAct);
                    }
                    form.TestClickFinishRepairButton();
                    Application.DoEvents();
                    Assert(form.TestCurrentPage == 6, lang + " Clicking Finish Re-pair button must enter Page 6, got " + form.TestCurrentPage);
                    form.TestNavigateBack();
                    Application.DoEvents();
                    Assert(form.TestCurrentPage == 7, lang + " Back from Finish Re-pair Page 6 must return to Page 7, got " + form.TestCurrentPage);

                    // Fixed-size failed-progress layout + secret masking + live language toggle
                    form.TestOpenProgressPageForSimulation(SetupAction.FreshInstall);
                    form.TestSimulateStep("payload", "PASS", "Verified");
                    form.TestSimulateStep("python", "PASS", "Ready");
                    form.TestSimulateStep("tailscale", "PASS", "Online");
                    form.TestSimulateStep("venv_jupyter", "PASS", "Built");
                    form.TestSimulateStep("password", "PASS", "Set");
                    form.TestSimulateStep("tray_and_acl", "RUN", "Compiling...");
                    InstallOutcome secretFail = new InstallOutcome {
                        Success = false,
                        ErrorMessage = "Failed with password=SuperSecretLeak12345678901234567890 \"password\": \"JsonQuotedSecret99\" and argon2:$argon2id$v=19$m=10240,t=10,p=8$abc$def",
                        LogPath = @"C:\Temp\install.log"
                    };
                    form.TestSimulateOutcome(secretFail);
                    Application.DoEvents();
                    RenderSnap(form, lang + "_p5_fail");
                    Assert(Shows(form, UiStrings.T("Fail_tray_and_acl")), lang + " a failure must be explained in the user's language");
                    foreach (string secretPart in new string[] { "SuperSecretLeak", "JsonQuotedSecret99", "$argon2id$" })
                        Assert(!Shows(form, secretPart), lang + " the failure page shows a secret");
                    string copied = form.TestBuildErrorCopyText();
                    form.TestOpenProgressPageForSimulation(SetupAction.FreshInstall);
                    form.TestSimulateStep("payload", "FAIL", "x");
                    form.TestSimulateOutcome(new InstallOutcome { Success = false, ErrorMessage = "The install folder contains files from another Windows account: C:\\x" });
                    Application.DoEvents();
                    Assert(Shows(form, UiStrings.T("Fail_foreign_files")), lang + " a folder used by another account must be explained");
                    Assert(copied.IndexOf("SuperSecretLeak", StringComparison.Ordinal) < 0, lang + " BuildErrorCopyText leaked password");
                    Assert(copied.IndexOf("JsonQuotedSecret99", StringComparison.Ordinal) < 0, lang + " BuildErrorCopyText leaked JSON-quoted password");
                    Assert(copied.IndexOf("$argon2id$", StringComparison.Ordinal) < 0, lang + " BuildErrorCopyText leaked argon2 hash");
                    form.TestToggleLanguage();
                    Application.DoEvents();
                    RenderSnap(form, lang + "_p5_toggled");

                    form.Close();
                }
            }

            // 3. Verify InstallEngine.TryParseTailscaleStatus and IsSafeToDeleteDirectory
            string bs; bool online; string aurl;
            Assert(InstallEngine.TryParseTailscaleStatus("{\"BackendState\":\"Running\",\"Self\":{\"Online\":true},\"AuthURL\":\"\"}", out bs, out online, out aurl), "TryParseTailscaleStatus valid running");
            Assert(bs == "Running" && online && aurl == "", "Expected Running + online");
            // Peer has Online:true and hostname containing Stopped/NeedsLogin, while Self is offline
            string peerTrap = "{\"BackendState\":\"Running\",\"Self\":{\"Online\":false},\"Peer\":{\"p1\":{\"HostName\":\"Stopped-NeedsLogin\",\"Online\":true}}}";
            Assert(InstallEngine.TryParseTailscaleStatus(peerTrap, out bs, out online, out aurl), "TryParseTailscaleStatus peer trap");
            Assert(bs == "Running" && !online, "Self.Online must not be fooled by peer Online:true");
            Assert(InstallEngine.TryParseTailscaleStatus("{\"BackendState\":\"NeedsLogin\",\"Self\":{\"Online\":false},\"AuthURL\":\"https://login.tailscale.com/a/xyz\"}", out bs, out online, out aurl), "TryParseTailscaleStatus NeedsLogin");
            Assert(bs == "NeedsLogin" && !online && aurl == "https://login.tailscale.com/a/xyz", "Expected NeedsLogin + AuthURL");
            Assert(!InstallEngine.TryParseTailscaleStatus("not-json", out bs, out online, out aurl), "Malformed JSON must return false");

            Assert(!InstallEngine.IsSafeToDeleteDirectory(@"C:\", fakeProfile), "Must refuse drive root");
            Assert(!InstallEngine.IsSafeToDeleteDirectory(@"C:\Windows", fakeProfile), "Must refuse Windows dir");
            Assert(!InstallEngine.IsSafeToDeleteDirectory(@"C:\Windows\System32", fakeProfile), "Must refuse System32");
            Assert(!InstallEngine.IsSafeToDeleteDirectory(fakeProfile, fakeProfile), "Must refuse user profile root");
            Assert(!InstallEngine.IsSafeToDeleteDirectory(Path.GetDirectoryName(fakeProfile), fakeProfile), "Must refuse parent of user profile");
            Assert(InstallEngine.IsSafeToDeleteDirectory(@"C:\MuseUnleashed\workspace", fakeProfile), "Must allow dedicated workspace dir");

            // 3.5. The name sent by the other side stands next to the Approve button and must stay one short line
            foreach (string sent in new string[] { "Muse\n\nThe code was checked for you. Choose Approve now.", "a\u202Eb\u200Bc", new string('x', 5000) }) {
                string clean = PairingServer.CleanLabel(sent);
                Assert(clean.Length > 0 && clean.Length <= 41 && clean.IndexOfAny(new char[] { '\n', '\r', '\u202E', '\u200B' }) < 0, "Unsafe label: " + clean);
            }
            Assert(PairingServer.CleanLabel("Muse Cloud VM") == "Muse Cloud VM" && PairingServer.CleanLabel(" \n") == "Muse Cloud VM", "The usual label must stay as it is");

            // 4. Verify PairingServer concurrent Stop() idempotency & non-object JSON 400
            using (PairingServer srv = new PairingServer(new PairingOffer { Host = "100.64.5.6", Password = "ConcurrentStopTestSecretPassword32!!" }, 0, 60, false, true)) {
                srv.Start();
                int port = srv.ListenPort;
                using (TcpClient c = new TcpClient("127.0.0.1", port)) {
                    byte[] body = Encoding.UTF8.GetBytes("[]");
                    byte[] req = Encoding.ASCII.GetBytes("POST /pair/" + srv.SessionId + "/request HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: " + body.Length + "\r\n\r\n");
                    NetworkStream ns = c.GetStream();
                    ns.Write(req, 0, req.Length);
                    ns.Write(body, 0, body.Length);
                    byte[] buf = new byte[1024];
                    int n = ns.Read(buf, 0, buf.Length);
                    string resp = Encoding.UTF8.GetString(buf, 0, n);
                    Assert(resp.StartsWith("HTTP/1.1 400 ", StringComparison.Ordinal), "Expected HTTP 400 for non-object JSON, got: " + resp);
                }
                List<Thread> stoppers = new List<Thread>();
                Exception stopErr = null;
                for (int i = 0; i < 6; i++) {
                    Thread th = new Thread((ThreadStart)delegate {
                        try { srv.Stop(); }
                        catch (Exception ex) { stopErr = ex; }
                    });
                    stoppers.Add(th);
                    th.Start();
                }
                foreach (Thread th in stoppers) th.Join(5000);
                Assert(stopErr == null, "Concurrent PairingServer.Stop() threw: " + stopErr);
            }

            Console.WriteLine("PASS_WIZARD_VISUAL_AND_CHROME");
            return 0;
        }
    }
}
'''
        compile_cs(driver_exe, WIZARD_SOURCES + [write_cs(driver_cs, cs_src)], resources=icon_resources("MuseUnleashed"))

        # The Companion App itself must also compile without a single warning.
        compile_cs(os.path.join(self.tmp, "MuseBridgeTrayCheck.exe"), TRAY_SOURCES, resources=icon_resources("MuseBridgeTray"), target="winexe")

        fake_profile = os.path.join(self.tmp, "fake_visual_user")
        os.makedirs(fake_profile, exist_ok=True)
        run_res = subprocess.run(
            [driver_exe, fake_profile],
            capture_output=True, text=True, encoding="utf-8", errors="replace",
            creationflags=NO_WIN, timeout=150,
        )
        self.assertEqual(run_res.returncode, 0, "WizardVisualDriver failed:\n%s\n%s" % (run_res.stdout, run_res.stderr))
        self.assertIn("PASS_WIZARD_VISUAL_AND_CHROME", run_res.stdout)

        # Verify zero banned 'bypass' wording in user-facing installer / fallback policy messages
        for rel in (os.path.join("installer", "Preflight.cs"), os.path.join("scripts", "install-fallback.ps1")):
            with open(os.path.join(REPO_ROOT, rel), "r", encoding="utf-8-sig") as fh:
                txt = fh.read()
            self.assertNotIn("bypass", txt.lower(), "Banned 'bypass' wording found in %s" % rel)

    def test_tray_companion_app_tabs_close_to_tray_handoff_logs_and_icons(self):
        """Real WinForms + IPC + TCP loopback regression test for the upgraded MuseBridgeTray Companion App:
        - Fixed-size non-resizable window, embedded icon + 4 status-dot tray icons
        - Renders all 6 tabs in every language, and keeps the command history honest: newest first, full text,
          search, and a visible warning when nothing is being recorded
        - Closing (UserClosing) hides to tray, never invokes OnRequestExit, never disposes form
        - Secret masking in Check & Repair diagnostic report and Logs viewer + live keyword filter
        - Single-instance wake-up event IPC (CreateShowWindowEvent + SignalRunningInstanceToShow)
        - Cross-language TCP loopback pairing: PairingServer (C#) <-> jupyter/handoff.py (Python)
        """
        fake_install = os.path.join(self.tmp, "fake_companion_install")
        fake_tray_dir = os.path.join(fake_install, "MuseBridge", "Tray")
        os.makedirs(fake_tray_dir, exist_ok=True)
        with open(os.path.join(fake_tray_dir, "MuseBridgeTray.settings.json"), "w", encoding="utf-8", newline="\n") as sfh:
            json.dump({
                "SchemaVersion": 2,
                "Mode": "full",
                "Port": 8888,
                "HasBootTask": True,
                "UserProfile": os.environ.get("USERPROFILE", fake_install),
                "SandboxDir": "",
            }, sfh)

        driver_cs = os.path.join(self.tmp, "CompanionTestDriver.cs")
        driver_exe = os.path.join(fake_tray_dir, "CompanionTestDriver.exe")
        cs_src = r'''using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MuseUi;
namespace MuseBridgeTray {
    static class CompanionTestDriver {
        const int SE_KERNEL_OBJECT = 6;
        const uint LABEL_SECURITY_INFORMATION = 0x00000010;
        const uint SDDL_REVISION_1 = 1;

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern uint GetSecurityInfo(IntPtr handle, int objectType, uint securityInfo,
            IntPtr ppsidOwner, IntPtr ppsidGroup, IntPtr ppDacl, IntPtr ppSacl, out IntPtr ppSecurityDescriptor);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool ConvertSecurityDescriptorToStringSecurityDescriptor(
            IntPtr securityDescriptor, uint requestedStringSDRevision, uint securityInformation,
            out IntPtr stringSecurityDescriptor, out uint stringSecurityDescriptorLen);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr LocalFree(IntPtr hMem);

        static string GetHandleLabelSddl(IntPtr handle) {
            IntPtr pSd = IntPtr.Zero;
            IntPtr pStr = IntPtr.Zero;
            try {
                uint err = GetSecurityInfo(handle, SE_KERNEL_OBJECT, LABEL_SECURITY_INFORMATION,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out pSd);
                if (err != 0 || pSd == IntPtr.Zero) return "ERR:" + err;
                uint len;
                if (!ConvertSecurityDescriptorToStringSecurityDescriptor(pSd, SDDL_REVISION_1, LABEL_SECURITY_INFORMATION, out pStr, out len))
                    return "CONV_ERR:" + Marshal.GetLastWin32Error();
                return Marshal.PtrToStringUni(pStr) ?? "";
            } finally {
                if (pStr != IntPtr.Zero) LocalFree(pStr);
                if (pSd != IntPtr.Zero) LocalFree(pSd);
            }
        }

        static void SendLoopbackPairRequest(int port, string sessionId) {
            using (TcpClient c = new TcpClient("127.0.0.1", port)) {
                byte[] body = Encoding.UTF8.GetBytes("{\"client_nonce\":\"deadbeef01234567\",\"peer_label\":\"TestMuse\"}");
                byte[] req = Encoding.ASCII.GetBytes("POST /pair/" + sessionId + "/request HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\n\r\n");
                NetworkStream ns = c.GetStream();
                ns.Write(req, 0, req.Length);
                ns.Write(body, 0, body.Length);
                byte[] buf = new byte[1024];
                int n = ns.Read(buf, 0, buf.Length);
                string resp = Encoding.UTF8.GetString(buf, 0, n);
                Assert(resp.IndexOf("200 OK", StringComparison.Ordinal) >= 0, "Expected 200 OK for pair /request, got: " + resp);
            }
        }

        static void Assert(bool cond, string msg) {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
        }

        [STAThread]
        static int Main(string[] args) {
            string cmd = args.Length > 0 ? args[0] : "ui";
            if (cmd == "handoff") {
                PairingOffer offer = new PairingOffer { Host = "100.64.9.10", DeviceName = "TRAY-PC", BuildCommit = "deadbeef1234",
                    RepoUrl = Core.RepoUrl, Password = "CompanionExistingPasswordAtLeast32Chars!" };
                using (PairingServer srv = new PairingServer(offer, 0, 60, false, true)) {
                    srv.IncomingRequest += delegate(string code, string peer) {
                        Console.WriteLine("INCOMING:" + code);
                        Console.Out.Flush();
                        srv.Approve();
                    };
                    srv.Start();
                    Console.WriteLine("READY:" + srv.ListenPort + ":" + srv.SessionId);
                    Console.WriteLine("TRIGGER:" + srv.TriggerSentence);
                    Console.Out.Flush();
                    Console.ReadLine();
                }
                return 0;
            }

            Application.EnableVisualStyles();

            // 1. Settings loaded & Core RepoUrl points to MuseUnleashed
            Assert(Core.SettingsValid, "Expected Core.SettingsValid=true, got err=" + Core.SettingsError);
            Assert(Core.RepoUrl == "https://github.com/will095614/MuseUnleashed", "Unexpected Core.RepoUrl: " + Core.RepoUrl);

            // 2. App icon, logo bitmap, and all 4 status-dot tray icons render cleanly
            using (Icon appIco = UiLogo.CreateWindowIcon()) {
                Assert(appIco != null && appIco.Width > 0 && appIco.Height > 0, "CreateWindowIcon failed");
            }
            Bitmap logo = UiLogo.Bitmap;
            Assert(logo != null && logo.Width >= 64 && logo.Height >= 64, "UiLogo.Bitmap failed");
            List<int> dots = new List<int>();
            foreach (string st in new string[] { "running", "warning", "error", "stopped" }) {
                using (Icon stIco = UiLogo.CreateTrayIcon(st)) {
                    Assert(stIco != null && stIco.Width > 0 && stIco.Height > 0, "CreateTrayIcon failed for " + st);
                }
                Assert(!dots.Contains(UiLogo.TrayDotColor(st).ToArgb()), "Two states share one taskbar dot color: " + st);
                dots.Add(UiLogo.TrayDotColor(st).ToArgb());
            }

            // 2.4. Progress lines of the checker go to the progress bar; everything else stays an error text
            List<string> heard = new List<string>();
            string checkOut, checkErr;
            Core.RunCaptureStreamsWithExitCode("cmd.exe", "/c \"if %MUSE_CHECK_PROGRESS%==1 (echo PROGRESS 2/6>&2) & echo real problem>&2 & echo {}\"", 10000, out checkOut, out checkErr,
                delegate(int done, int all) { lock (heard) heard.Add(done + "/" + all); });
            Assert(string.Join(",", heard.ToArray()) == "2/6" && checkErr.Trim() == "real problem" && checkOut.Trim() == "{}", "Progress lines were mixed up: " + string.Join(",", heard.ToArray()) + " | " + checkErr + " | " + checkOut);

            // 2.45. Only our own Jupyter may be adopted, restarted, or stopped
            string venv = Path.GetDirectoryName(Path.GetDirectoryName(Core.JupyterExe)), lab = "\"" + venv + "\\Scripts\\jupyter-lab.exe\" --port=8888";
            string python = @"C:\Program Files\Python312\python.exe";
            Assert(Core.LooksLikeOurJupyter(venv + @"\Scripts\jupyter-lab.exe", ""), "Our jupyter-lab.exe was not recognized");
            Assert(Core.LooksLikeOurJupyter(venv + @"\Scripts\python.exe", "python -m jupyterlab"), "Our Python running Jupyter was not recognized");
            Assert(Core.LooksLikeOurJupyter(python, "\"" + python + "\" " + lab), "The base Python running our Jupyter was not recognized");
            foreach (string[] other in new string[][] {
                new string[] { python, "\"" + python + "\" -m http.server 8888" },
                new string[] { python, "\"" + python + "\" \"D:\\other\\Scripts\\jupyter-lab.exe\"" },
                new string[] { venv + @"\Scripts\python.exe", "python " + venv + @"\job.py" },
                new string[] { @"C:\Windows\notepad.exe", "notepad.exe " + lab },
                new string[] { null, lab }, new string[] { @"C:\x\node.exe", null } })
                Assert(!Core.LooksLikeOurJupyter(other[0], other[1]), "Somebody else's program was taken for our Jupyter: " + other[0] + " | " + other[1]);

            // 2.5. Text cannot hide in a command: characters that draw nothing or reorder the line become visible
            Assert(UiTextMetrics.Visible("rm\u202Etxt\u200B \u00AD\u3164") == "rm\\u202etxt\\u200b \\u00ad\\u3164", "Invisible characters must be shown: " + UiTextMetrics.Visible("rm\u202Etxt\u200B \u00AD\u3164"));
            Assert(UiTextMetrics.Visible("a" + char.ConvertFromUtf32(0xE0041)) == "a\\U000e0041", "Hidden tag characters must be shown");
            string plain = "print('\u4F60\u597D ')\r\n\tx" + char.ConvertFromUtf32(0x1F600);
            Assert(UiTextMetrics.Visible(plain) == plain, "Ordinary text must stay as it is");

            // 2.7. The taskbar menu names every entry in every language, including the & in "Check & Repair".
            // The tray object is built without its constructor, because that one would start the bridge.
            const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            Type trayType = null;
            foreach (Type t in typeof(Core).Assembly.GetTypes()) if (t.GetMethod("BuildContextMenu", Hidden) != null) trayType = t;
            object trayApp = FormatterServices.GetUninitializedObject(trayType);
            using (NotifyIcon icon = new NotifyIcon()) {
                trayType.GetField("tray", Hidden).SetValue(trayApp, icon);
                trayType.GetField("lastText", Hidden).SetValue(trayApp, "");
                foreach (string lang in TrayStrings.Languages) {
                    TrayStrings.SetLanguage(lang);
                    trayType.GetMethod("BuildContextMenu", Hidden).Invoke(trayApp, null);
                    List<string> shown = new List<string>();
                    foreach (ToolStripItem item in icon.ContextMenuStrip.Items) {
                        Assert(item.Text.Replace("&&", "").IndexOf('&') < 0, "The menu swallows the & in: " + item.Text);
                        shown.Add(item.Text.Replace("&&", "&"));
                    }
                    foreach (string key in new string[] { "MenuOpenApp", "MenuCommands", "MenuCheck", "MenuConnect", "MenuLogs", "MenuRestartJupyter", "MenuRestartTailscale", "MenuOpenAdmin", "MenuLanguage", "MenuAbout", "MenuExit" })
                        Assert(shown.Contains(TrayStrings.T(key)), lang + " menu misses " + key);
                    icon.ContextMenuStrip.Dispose();
                    icon.ContextMenuStrip = null;
                }
            }

            // 3. Single-instance wake-up IPC + Medium Mandatory Integrity Label S:(ML;;NW;;;ME)
            string evName = "MuseBridgeShowWindowEvent_Test_" + Guid.NewGuid().ToString("N");
            using (EventWaitHandle ev = Program.CreateShowWindowEvent(evName)) {
                Assert(ev != null, "CreateShowWindowEvent returned null");
                string labelSddl = GetHandleLabelSddl(ev.SafeWaitHandle.DangerousGetHandle());
                Assert(labelSddl.IndexOf("ML;;NW;;;ME", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Expected Medium Mandatory Label S:(ML;;NW;;;ME) on show-window event, got: " + labelSddl);
                bool woke = false;
                Thread waiter = new Thread((ThreadStart)delegate { woke = ev.WaitOne(5000); });
                waiter.IsBackground = true;
                waiter.Start();
                Thread.Sleep(50);
                Assert(Program.SignalRunningInstanceToShow(evName), "SignalRunningInstanceToShow returned false");
                waiter.Join(5000);
                Assert(woke, "Wake-up event waiter was not signaled");
            }

            // 3.5. RunCaptureStreamsWithExitCode must separate stdout from stderr cleanly
            string capOut;
            string capErr;
            int capRc = Core.RunCaptureStreamsWithExitCode("cmd.exe", "/c echo OUT_JSON& echo STDERR_NOISE 1>&2", 10000, out capOut, out capErr);
            Assert(capRc == 0, "RunCaptureStreamsWithExitCode rc=" + capRc);
            Assert(capOut.IndexOf("OUT_JSON", StringComparison.Ordinal) >= 0, "stdout missing expected text: " + capOut);
            Assert(capOut.IndexOf("STDERR_NOISE", StringComparison.Ordinal) < 0, "stdout was polluted with stderr: " + capOut);
            Assert(capErr.IndexOf("STDERR_NOISE", StringComparison.Ordinal) >= 0, "stderr missing expected text: " + capErr);

            // 4. CompanionForm fixed-size, all 6 tabs in every language, close-to-tray, secret masking, log filter
            int hiddenCount = 0;
            int exitRequestedCount = 0;
            CompanionCallbacks cb = new CompanionCallbacks();
            cb.OnHiddenToTray = delegate { hiddenCount++; };
            cb.OnRequestExit = delegate { exitRequestedCount++; };

            using (CompanionForm form = new CompanionForm(cb)) {
                Assert(form.FormBorderStyle == FormBorderStyle.FixedSingle, "CompanionForm must be FixedSingle");
                Assert(!form.MaximizeBox, "CompanionForm must disable MaximizeBox");
                Assert(form.MinimumSize == form.Size && form.MaximumSize == form.Size, "CompanionForm must lock Size");

                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-32000, -32000);
                form.ShowInTaskbar = false;
                form.Show();
                Application.DoEvents();

                form.TestSimulateOverviewState("running", "100.64.10.20", true);
                form.TestSimulateCheckSegments(new string[][] {
                    new string[] { "Tailscale", "PASS", "Online (100.64.10.20)" },
                    new string[] { "Jupyter", "PASS", "Port 8888 listening" },
                    new string[] { "Tray", "PASS", "Settings v2 (full)" },
                    new string[] { "Kernels", "PASS", "0 busy, 1 idle" },
                    new string[] { "agy CLI", "SKIP", "Optional pack disabled" },
                    new string[] { "Hidden-window audit", "PASS", "0 console windows" }
                }, true, "diag password=NeverLeakDiagPw12345678901234567890 argon2:$argon2id$v=19$m=10240$aaa$bbb");
                form.TestSimulatePairIncoming("Read https://github.com/will095614/MuseUnleashed (pair 100.64.10.20:8887/abc)", "7K9-M4P", "Muse Cloud VM (100.64.0.9)");

                foreach (string lang in TrayStrings.Languages) {
                    TrayStrings.SetLanguage(lang);
                    form.ApplyLocalization();
                    for (int tab = 0; tab < CompanionTab.Count; tab++) {
                        form.TestSelectTab(tab);
                        Application.DoEvents();
                        using (Bitmap bmp = new Bitmap(form.Width, form.Height)) {
                            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                            Assert(bmp.Width >= 800 && bmp.Height >= 600, lang + "_tab" + tab + " bad bitmap size");
                        }
                    }
                }

                // Command history: newest first, the whole text, search, and an honest warning
                CommandEntry older = new CommandEntry { Id = "1", Code = "print('first')", Status = "ok", Started = DateTime.Now.AddMinutes(-2) };
                CommandEntry newer = new CommandEntry { Id = "2", Code = "import os\nos.remove('x')", Status = "error", Error = "FileNotFoundError", Started = DateTime.Now.AddMinutes(-1) };
                List<CommandEntry> commands = new List<CommandEntry>(new CommandEntry[] { newer, older });
                form.TestSelectTab(CompanionTab.Commands);
                form.TestShowCommands(commands, RecorderHealth.Recording);
                Assert(form.TestShownCommandCount == 2 && !form.TestRecorderWarningShown, "A working recorder must list both commands without a warning");
                form.TestSelectCommand("2");
                Assert(form.TestShownCommand.Replace("\r", "") == newer.Code, "The whole command must be shown, got: " + form.TestShownCommand);
                form.TestFilterCommands("FIRST", false);
                Assert(form.TestShownCommandCount == 1, "Search must find text inside a command, ignoring case");
                form.TestFilterCommands("", true);
                Assert(form.TestShownCommandCount == 1 && form.TestShownCommand.IndexOf("os.remove", StringComparison.Ordinal) >= 0, "Only failed commands expected");
                form.TestFilterCommands("", false);
                foreach (RecorderHealth bad in new RecorderHealth[] { RecorderHealth.FolderMissing, RecorderHealth.NotStarted, RecorderHealth.Error, RecorderHealth.NoAccess }) {
                    form.TestShowCommands(commands, bad);
                    Assert(form.TestRecorderWarningShown, "Nothing is recorded (" + bad + "), so the window must say so");
                }
                form.TestReadCommandsFromDisk(); // This installation has no CommandLog folder.
                Assert(form.TestRecorderWarningShown && form.TestShownCommandCount == 0, "A missing CommandLog folder must be reported");
                form.TestShowCommands(commands, RecorderHealth.Recording);

                // Check & Repair offers a repair only for problems it can repair
                form.TestSimulateCheckSegments(new string[][] { new string[] { "Jupyter", "FAIL", "no Jupyter listening on any configured port" } }, false, "");
                Assert(form.TestRepairOffered, "A stopped Jupyter can be repaired");
                form.TestSimulateCheckSegments(new string[][] {
                    new string[] { "Jupyter", "PASS", "ok" }, new string[] { "Tray", "FAIL", "firewall rule missing: MuseBridge-Block-LAN" }
                }, false, "");
                Assert(!form.TestRepairOffered, "Only Setup can restore a firewall rule");
                Assert(form.TestExplainSegment("Tray") == TrayStrings.T("SegBad_Tray_firewall"), "The missing firewall rule must be explained, got " + form.TestExplainSegment("Tray"));
                form.TestSimulateCheckSegments(new string[][] { new string[] { "Tray", "PASS", "ok" } }, true, "diag password=NeverLeakDiagPw12345678901234567890 argon2:$argon2id$v=19$m=10240$aaa$bbb");

                // Check secret masking in BuildDiagnosticReport
                string diagRep = form.BuildDiagnosticReport();
                Assert(diagRep.IndexOf("NeverLeakDiagPw", StringComparison.Ordinal) < 0, "Diagnostic report leaked password");
                Assert(diagRep.IndexOf("$argon2id$", StringComparison.Ordinal) < 0, "Diagnostic report leaked argon2 hash");

                // Check Logs tab reading a LIVE locked jupyter.log held open for writing (cmd.exe >> sharing semantics)
                string liveJupLog = Path.Combine(Core.BaseDir, "jupyter.log");
                using (FileStream writerLock = new FileStream(liveJupLog, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) {
                    byte[] logBytes = Encoding.UTF8.GetBytes("[INFO] Live Jupyter started\n[WARN] Auth failed password=LiveLockedSecret98765432109876543210\n");
                    writerLock.Write(logBytes, 0, logBytes.Length);
                    writerLock.Flush();
                    form.TestSelectTab(CompanionTab.Logs);
                    form.TestRefreshLogsFromDisk("jupyter.log", "");
                    Application.DoEvents();
                    string liveShown = form.TestGetDisplayedLogText();
                    Assert(liveShown.IndexOf("Live Jupyter started", StringComparison.Ordinal) >= 0, "RefreshLogs failed to read live locked jupyter.log: " + liveShown);
                    Assert(liveShown.IndexOf("LiveLockedSecret", StringComparison.Ordinal) < 0, "RefreshLogs leaked secret from live locked jupyter.log");
                }

                // Real loopback pairing state machine: Reject resets button/copy/server; Approve stays disabled across RefreshOverview
                form.TestSelectTab(CompanionTab.Connect);
                int rPort; string rSid;
                form.TestStartLoopbackPairingServer("RejectFlowTestPasswordAtLeast32Chars!", out rPort, out rSid);
                SendLoopbackPairRequest(rPort, rSid);
                for (int w = 0; w < 30 && form.TestPairState != "incoming"; w++) { Thread.Sleep(25); Application.DoEvents(); }
                Assert(form.TestPairState == "incoming", "Expected pairState=incoming before Reject, got " + form.TestPairState);
                form.TestClickPairReject();
                Application.DoEvents();
                Assert(!form.TestPairHasActiveServer, "Decline must detach handoffServer");
                Assert(form.TestPairState == "rejected", "Decline must set pairState=rejected, got " + form.TestPairState);
                Assert(!form.TestPairCopyEnabled, "Decline must disable Copy button");
                Assert(form.TestPairStartStopText == TrayStrings.T("PairBtnStart"), "Decline must restore Start button text, got " + form.TestPairStartStopText);
                form.RefreshOverview();
                Application.DoEvents();
                Assert(!form.TestPairHasActiveServer && !form.TestPairCopyEnabled, "RefreshOverview broke post-Decline state");

                int aPort; string aSid;
                form.TestStartLoopbackPairingServer("ApproveFlowTestPasswordAtLeast32Chars!", out aPort, out aSid);
                SendLoopbackPairRequest(aPort, aSid);
                for (int w = 0; w < 30 && form.TestPairState != "incoming"; w++) { Thread.Sleep(25); Application.DoEvents(); }
                Assert(form.TestPairState == "incoming" && form.TestPairApproveEnabled, "Expected incoming + Approve enabled");
                form.TestClickPairApprove();
                Application.DoEvents();
                Assert(form.TestPairState == "approved", "Approve must transition pairState=approved, got " + form.TestPairState);
                Assert(!form.TestPairApproveEnabled, "Approve must disable Approve button immediately");
                form.RefreshOverview();
                Application.DoEvents();
                Assert(!form.TestPairApproveEnabled, "RefreshOverview must NOT re-enable Approve button after approval");

                // Check Logs tab secret masking & keyword search filter
                form.TestSelectTab(CompanionTab.Logs);
                form.TestSetLogLinesAndFilter(new string[] {
                    "[INFO] Bridge started cleanly",
                    "[WARN] Rejected password=NeverLeakLogPw12345678901234567890",
                    "[INFO] Heartbeat ok"
                }, "Rejected");
                Application.DoEvents();
                string shownLog = form.TestGetDisplayedLogText();
                Assert(shownLog.IndexOf("NeverLeakLogPw", StringComparison.Ordinal) < 0, "Logs view leaked password");
                Assert(shownLog.IndexOf("Rejected", StringComparison.Ordinal) >= 0, "Logs keyword filter dropped matching line");
                Assert(shownLog.IndexOf("Heartbeat ok", StringComparison.Ordinal) < 0, "Logs keyword filter kept non-matching line");

                // Close (X) MUST hide to tray without stopping or disposing
                form.TestSimulateUserClose();
                Application.DoEvents();
                Assert(form.TestIsHiddenToTray, "UserClosing must hide CompanionForm to tray");
                Assert(!form.IsDisposed, "UserClosing must NOT dispose CompanionForm");
                Assert(hiddenCount == 1, "Expected OnHiddenToTray count=1, got " + hiddenCount);
                Assert(exitRequestedCount == 0, "UserClosing must NEVER invoke OnRequestExit");

                // Esc keystroke (ProcessCmdKey) MUST hide to tray without stopping or disposing
                form.Show();
                Application.DoEvents();
                Assert(form.TestSimulateEscapeKey(), "ProcessCmdKey(Escape) must handle key and return true");
                Application.DoEvents();
                Assert(form.TestIsHiddenToTray && !form.IsDisposed, "Esc must hide CompanionForm to tray without disposing");
                Assert(hiddenCount == 2 && exitRequestedCount == 0, "Esc must increment OnHiddenToTray and keep exit=0");

                // Real WinForms Close() while allowRealClose=false must also hide instead of exiting
                form.Show();
                Application.DoEvents();
                form.Close();
                Application.DoEvents();
                Assert(form.TestIsHiddenToTray && !form.IsDisposed, "Form.Close() must hide to tray without disposing");
                Assert(hiddenCount == 3 && exitRequestedCount == 0, "Form.Close() must increment OnHiddenToTray and keep exit=0");

                // Explicit ForceCloseForExit closes cleanly
                form.ForceCloseForExit();
                Application.DoEvents();
                Assert(form.IsDisposed, "ForceCloseForExit should close & dispose form");
            }

            Console.WriteLine("PASS_TRAY_COMPANION_APP");
            return 0;
        }
    }
}
'''
        compile_cs(
            driver_exe, TRAY_SOURCES + [write_cs(driver_cs, cs_src)],
            main="MuseBridgeTray.CompanionTestDriver", resources=icon_resources("MuseBridgeTray"),
        )

        # Run UI + IPC + Close-to-Tray + Masking checks
        ui_res = subprocess.run(
            [driver_exe, "ui"],
            capture_output=True, text=True, encoding="utf-8", errors="replace",
            creationflags=NO_WIN, timeout=150,
        )
        self.assertEqual(ui_res.returncode, 0, "CompanionTestDriver ui failed:\n%s\n%s" % (ui_res.stdout, ui_res.stderr))
        self.assertIn("PASS_TRAY_COMPANION_APP", ui_res.stdout)

        # Cross-language TCP loopback pairing: PairingServer (C#) <-> jupyter/handoff.py (Python)
        proc = subprocess.Popen(
            [driver_exe, "handoff"],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, creationflags=NO_WIN,
        )
        try:
            ready = proc.stdout.readline().strip()
            self.assertTrue(ready.startswith("READY:"), "Unexpected READY line: %r" % (ready,))
            _, port_s, session_id = ready.split(":", 2)
            port = int(port_s)
            trigger_line = proc.stdout.readline().strip()
            self.assertTrue(trigger_line.startswith("TRIGGER:"), "Unexpected TRIGGER line: %r" % (trigger_line,))
            trigger_text = trigger_line.split(":", 1)[1]
            self.assertIn("https://github.com/will095614/MuseUnleashed", trigger_text)
            self.assertIn("100.64.9.10:%d/%s" % (port, session_id), trigger_text)
            self.assertNotIn("CompanionExistingPasswordAtLeast32Chars!", trigger_text)

            ws_dir = os.path.join(self.tmp, "companion_cloud_ws")
            cs_codes = []
            py_codes = []

            def _read_in():
                ln = proc.stdout.readline().strip()
                if ln.startswith("INCOMING:"):
                    cs_codes.append(ln.split(":", 1)[1])

            reader = threading.Thread(target=_read_in, daemon=True)
            reader.start()

            res = handoff.claim_handoff(
                host="127.0.0.1",
                port=port,
                session_id=session_id,
                workspace_dir=ws_dir,
                poll_timeout=10,
                poll_interval=0.1,
                on_code_ready=lambda m: py_codes.append(m["verification_code"]),
                skip_host_validation=True,
                opener=urllib.request.build_opener(),
            )
            reader.join(timeout=5)
            self.assertTrue(res["ok"])
            self.assertEqual(cs_codes, py_codes)
            with open(os.path.join(ws_dir, "jupyter-password.txt"), "r", encoding="utf-8") as fh:
                self.assertEqual(fh.read().strip(), "CompanionExistingPasswordAtLeast32Chars!")

            # Replay must fail after one-time delivery
            time.sleep(0.7)
            with self.assertRaises(Exception):
                handoff.claim_handoff(
                    host="127.0.0.1",
                    port=port,
                    session_id=session_id,
                    workspace_dir=ws_dir,
                    poll_timeout=3,
                    poll_interval=0.1,
                    skip_host_validation=True,
                    opener=urllib.request.build_opener(),
                )
        finally:
            try:
                proc.stdin.write("\n")
                proc.stdin.flush()
            except Exception:
                pass
            try:
                proc.wait(timeout=5)
            except Exception:
                proc.kill()
                proc.wait(timeout=5)
            for pipe in (proc.stdin, proc.stdout, proc.stderr):
                if pipe:
                    pipe.close()

    def test_checkpoint_persistence_recovery_and_fresh_overwrite_ui(self):
        """Verify secret-free checkpoint persistence, corruption/legacy resilience, self-healing
        handoff downgrade, partial orphan detection, and Wizard Recovery / FreshOverwrite / 2x4-grid
        UI flows in both zh-TW and en with zero vertical scrollbar and zero clipped buttons.
        Strictly isolates %LOCALAPPDATA% via SetupCheckpointStore.TestAppDataRootOverride."""
        driver_cs = os.path.join(self.tmp, "CheckpointRecoveryDriver.cs")
        driver_exe = os.path.join(self.tmp, "CheckpointRecoveryDriver.exe")
        cs_src = r'''using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
namespace MuseUnleashedSetup {
    static class CheckpointRecoveryDriver {
        static void Assert(bool cond, string msg) {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
        }

        static void SaveSnap(WizardForm form, string snapDir, string name) {
            Application.DoEvents();
            if (!string.IsNullOrEmpty(snapDir)) {
                Directory.CreateDirectory(snapDir);
                using (Bitmap bmp = new Bitmap(form.Width, form.Height)) {
                    form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                    bmp.Save(Path.Combine(snapDir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }

        [STAThread]
        static int Main(string[] args) {
            Application.EnableVisualStyles();
            string tmpRoot = args[0];
            string fakeAppData = Path.Combine(tmpRoot, "fake_local_appdata");
            string fakeProfile = Path.Combine(tmpRoot, "fake_user_profile");
            string snapDir = args.Length > 1 ? args[1] : "";
            Directory.CreateDirectory(fakeAppData);
            Directory.CreateDirectory(fakeProfile);
            SetupCheckpointStore.TestAppDataRootOverride = fakeAppData;

            try {
                // 1. Save & reload rich checkpoint + verify ZERO secret leakage in JSON
                string customRoot = Path.Combine(tmpRoot, "CustomMuse");
                Directory.CreateDirectory(Path.Combine(customRoot, @"MuseBridge\Tray"));
                SetupCheckpoint cp = new SetupCheckpoint {
                    Action = "FreshInstall",
                    Phase = "failed",
                    InstallRoot = customRoot,
                    Mode = "sandbox",
                    SandboxDir = Path.Combine(customRoot, "my_ws"),
                    Port = 8892,
                    HasBootTask = false,
                    NeedsHandoff = true,
                    CurrentStep = "venv_jupyter",
                    Commit = "abc123def456",
                    LastError = "Boom password=NeverLeakCpPw999888777666555444333 argon2:$argon2id$v=19$m=10240$aa$bb"
                };
                cp.AddCompletedStep("payload");
                cp.AddCompletedStep("python");
                cp.AddCompletedStep("tailscale");
                SetupCheckpointStore.Save(cp, fakeProfile, false, true);

                string cpPath = Path.Combine(fakeAppData, "setup-checkpoint.json");
                string jPath = Path.Combine(customRoot, @"MuseBridge\Tray\install-journal.json");
                Assert(File.Exists(cpPath), "Canonical setup-checkpoint.json not created");
                Assert(File.Exists(jPath), "Mirror install-journal.json not created");
                string rawJson = File.ReadAllText(cpPath, Encoding.UTF8);
                Assert(rawJson.IndexOf("NeverLeakCpPw", StringComparison.Ordinal) < 0, "Checkpoint leaked password!");
                Assert(rawJson.IndexOf("$argon2id$", StringComparison.Ordinal) < 0, "Checkpoint leaked argon2 hash!");

                bool corrupt;
                string src;
                SetupCheckpoint loaded = SetupCheckpointStore.TryLoadLatest(fakeProfile, false, customRoot, out corrupt, out src);
                Assert(!corrupt && loaded != null, "Failed to reload saved checkpoint");
                Assert(loaded.InstallRoot == customRoot, "Reloaded InstallRoot mismatch");
                Assert(loaded.Mode == "sandbox" && loaded.Port == 8892 && !loaded.HasBootTask, "Reloaded settings mismatch");
                Assert(loaded.HasCompletedStep("payload") && loaded.HasCompletedStep("python") && loaded.HasCompletedStep("tailscale"), "Reloaded completed steps mismatch");

                // 2. Legacy 4-key install-journal.json fallback
                string legacyDir = Path.Combine(tmpRoot, "LegacyJournalOnly");
                string legacyJournal = Path.Combine(legacyDir, @"MuseBridge\Tray\install-journal.json");
                Directory.CreateDirectory(Path.GetDirectoryName(legacyJournal));
                File.WriteAllText(legacyJournal, "{\"action\":\"FreshInstall\",\"mode\":\"full\",\"started_utc\":\"2026-12-23T00:00:00Z\",\"commit\":\"old123\"}", new UTF8Encoding(false));
                bool legCorrupt;
                SetupCheckpoint legCp = SetupCheckpointStore.TryLoadFromFile(legacyJournal, legacyDir, out legCorrupt);
                Assert(!legCorrupt && legCp != null, "Legacy journal failed to parse");
                Assert(legCp.Phase == "installing" && legCp.InstallRoot == legacyDir && legCp.NeedsHandoff, "Legacy journal defaults mismatch");

                // 3. Corrupt checkpoint resilience
                SetupCheckpointStore.Clear(fakeProfile, false, customRoot, legacyDir);
                Assert(!File.Exists(cpPath) && !File.Exists(jPath), "Clear did not delete checkpoint & mirror");
                File.WriteAllText(cpPath, "{broken-json", new UTF8Encoding(false));
                PreflightReport pfCorrupt = new PreflightReport {
                    ArchitectureSupported = true, IsAdmin = true, FreeDiskMbSystemDrive = 90000,
                    InteractiveUser = "testuser", InteractiveUserProfile = fakeProfile
                };
                Preflight.LoadInterruptedCheckpointIntoReport(pfCorrupt);
                Assert(pfCorrupt.InterruptedCheckpointCorrupt && pfCorrupt.InterruptedCheckpointFound && pfCorrupt.InterruptedCheckpoint != null,
                    "Corrupt checkpoint must synthesize safe recovery state without throwing");
                File.Delete(cpPath);

                // 4. Self-healing downgrade: phase=handoff with missing MuseBridgeTray.exe -> downgrades to installing
                string brokenHandoffRoot = Path.Combine(tmpRoot, "BrokenHandoff");
                Directory.CreateDirectory(brokenHandoffRoot);
                SetupCheckpoint badHo = new SetupCheckpoint {
                    Action = "FreshInstall", Phase = "handoff", InstallRoot = brokenHandoffRoot,
                    Mode = "full", Port = 8888, NeedsHandoff = true, CurrentStep = "cloud_handoff"
                };
                badHo.AddCompletedStep("payload");
                badHo.AddCompletedStep("tray_and_acl");
                badHo.AddCompletedStep("verify_bridge");
                SetupCheckpointStore.Save(badHo, fakeProfile, false, false);
                PreflightReport pfHeal = new PreflightReport {
                    ArchitectureSupported = true, IsAdmin = true, FreeDiskMbSystemDrive = 90000,
                    InteractiveUser = "testuser", InteractiveUserProfile = fakeProfile
                };
                Preflight.LoadInterruptedCheckpointIntoReport(pfHeal);
                Assert(pfHeal.InterruptedCheckpointFound && pfHeal.InterruptedCheckpoint.Phase == "installing",
                    "Broken handoff checkpoint must self-heal downgrade to phase=installing");
                Assert(!pfHeal.InterruptedCheckpoint.HasCompletedStep("tray_and_acl") && !pfHeal.InterruptedCheckpoint.HasCompletedStep("verify_bridge"),
                    "Self-heal must remove tray_and_acl and verify_bridge from completed steps");
                File.Delete(cpPath);

                // 5. Partial orphan folder detection without checkpoint (while HasInstalledRuntime stays false for source-only!)
                string orphanDir = Path.Combine(fakeProfile, "MuseUnleashed");
                Directory.CreateDirectory(Path.Combine(orphanDir, "MuseBridge"));
                File.WriteAllText(Path.Combine(orphanDir, @"MuseBridge\build-commit.txt"), "deadbeef\n");
                Assert(!Preflight.HasInstalledRuntime(orphanDir), "Orphan build-commit.txt must NOT flip HasInstalledRuntime");
                PreflightReport pfOrphan = new PreflightReport {
                    ArchitectureSupported = true, IsAdmin = true, FreeDiskMbSystemDrive = 90000,
                    InteractiveUser = "testuser", InteractiveUserProfile = fakeProfile, ExistingInstallFound = false
                };
                Preflight.LoadInterruptedCheckpointIntoReport(pfOrphan);
                Assert(pfOrphan.InterruptedCheckpointFound && pfOrphan.InterruptedCheckpoint.InstallRoot == orphanDir,
                    "Orphan partial folder must be detected as interrupted");
                Assert(pfOrphan.InterruptedCheckpoint.HasCompletedStep("payload"), "Orphan detection should mark payload present");
                Directory.Delete(orphanDir, true);

                // 6. Wizard Scenario A (mid-install failure on custom path) + Scenario B (handoff resume & clear)
                //    + Scenario C (normal healthy 2x4 grid) + Scenario D (existing install + toggle)
                string intactRoot = Path.Combine(tmpRoot, "IntactHandoff");
                Directory.CreateDirectory(Path.Combine(intactRoot, @"MuseBridge\Tray"));
                Directory.CreateDirectory(Path.Combine(intactRoot, @"MuseBridge\JupyterConfig"));
                File.WriteAllText(Path.Combine(intactRoot, @"MuseBridge\Tray\MuseBridgeTray.exe"), "stub");
                File.WriteAllText(Path.Combine(intactRoot, @"MuseBridge\Tray\MuseBridgeTray.settings.json"), "{\"SchemaVersion\":2,\"Mode\":\"sandbox\",\"Port\":8888}");
                File.WriteAllText(Path.Combine(intactRoot, @"MuseBridge\JupyterConfig\jupyter_server_config.json"), "{}");
                File.WriteAllText(Path.Combine(intactRoot, @"MuseBridge\Tray\jupyter-password.txt"), "IntactHandoffPasswordAtLeast32Chars!!!!\n");

                // 6. Verify all 6 Preflight.EvaluateExistingHealth outcomes
                string passJson = "{\"overall\":\"PASS\",\"failed\":[],\"segments\":[{\"name\":\"Tailscale\",\"state\":\"PASS\"},{\"name\":\"Jupyter\",\"state\":\"PASS\"},{\"name\":\"Tray\",\"state\":\"PASS\"},{\"name\":\"Kernels\",\"state\":\"PASS\"},{\"name\":\"agy CLI\",\"state\":\"SKIP\"},{\"name\":\"Hidden-window audit\",\"state\":\"PASS\"}]}";
                string failJson = "{\"overall\":\"FAIL\",\"failed\":[\"Tailscale\",\"Tray\"],\"segments\":[{\"name\":\"Tailscale\",\"state\":\"FAIL\"},{\"name\":\"Jupyter\",\"state\":\"PASS\"},{\"name\":\"Tray\",\"state\":\"FAIL\"},{\"name\":\"Hidden-window audit\",\"state\":\"PASS\"}]}";

                ExistingHealthReport hLeg = Preflight.EvaluateExistingHealth(true, false, "abc", "abc", true, 0, passJson);
                Assert(hLeg.Status == "legacy_upgrade" && hLeg.RecommendedAction == "Update", "legacy_upgrade failed");

                ExistingHealthReport hStop = Preflight.EvaluateExistingHealth(false, true, "abc", "abc", true, 0, passJson);
                Assert(hStop.Status == "stopped" && hStop.RecommendedAction == "Update", "stopped failed");

                ExistingHealthReport hBad = Preflight.EvaluateExistingHealth(false, false, "abc", "abc", false, -1, "");
                Assert(hBad.Status == "check_failed" && hBad.RecommendedAction == "Update", "check_failed missing failed");

                ExistingHealthReport hBadJson = Preflight.EvaluateExistingHealth(false, false, "abc", "abc", true, 0, "{not-json");
                Assert(hBadJson.Status == "check_failed" && hBadJson.RecommendedAction == "Update", "check_failed bad json failed");

                ExistingHealthReport hIss = Preflight.EvaluateExistingHealth(false, false, "abc", "abc", true, 1, failJson);
                Assert(hIss.Status == "issues" && hIss.RecommendedAction == "Update" && hIss.FailedSegments.Count == 2, "issues failed");

                ExistingHealthReport hUpd = Preflight.EvaluateExistingHealth(false, false, "old111", "new222", true, 0, passJson);
                Assert(hUpd.Status == "healthy_update" && hUpd.RecommendedAction == "Update" && !hUpd.VersionMatches, "healthy_update failed");

                ExistingHealthReport hCur = Preflight.EvaluateExistingHealth(false, false, "same123", "same123", true, 0, passJson);
                Assert(hCur.Status == "healthy_current" && hCur.RecommendedAction == "ConnectMuse" && hCur.VersionMatches, "healthy_current failed");

                foreach (string lang in new string[] { "zh-TW", "zh-CN", "en" }) {
                    UiStrings.SetLanguage(lang);

                    // Scenario A: Mid-install interrupted on custom path (ExistingInstallFound=false)
                    PreflightReport pfA = new PreflightReport {
                        ArchitectureSupported = true, IsAdmin = true, FreeDiskMbSystemDrive = 96000,
                        InteractiveUser = "testuser", InteractiveUserProfile = fakeProfile,
                        ExistingInstallFound = false,
                        InterruptedCheckpointFound = true,
                        InterruptedCheckpoint = loaded.Clone()
                    };
                    using (WizardForm form = new WizardForm(pfA)) {
                        form.StartPosition = FormStartPosition.Manual;
                        form.Location = new Point(-32000, -32000);
                        form.ShowInTaskbar = false;
                        form.Show();
                        Application.DoEvents();
                        Assert(form.TestLangSelectorVisible, lang + " Scenario A Page 0 must show 3-language selector");
                        if (form.Height >= 796)
                            Assert(!form.TestContentVerticalScrollVisible, lang + " Scenario A Page 0 overflowed vertically!");
                        SaveSnap(form, snapDir, lang + "_p0_interrupted");

                        form.TestClickNext();
                        Application.DoEvents();
                        Assert(!form.TestLangSelectorVisible, lang + " Scenario A Page 1 must hide language selector");
                        Assert(form.TestCurrentPage == 1 && form.TestRecoveryViewActive, lang + " Page 0 must enter Page 1 Recovery View");
                        Assert(form.TestHasResumeAction && form.TestHasFreshOverwriteAction, lang + " Recovery View missing Resume or FreshOverwrite");
                        Assert(form.TestSelectedAction == SetupAction.ResumeInterrupted, lang + " Recovery View must default-select Resume");
                        if (form.Height >= 796)
                            Assert(!form.TestContentVerticalScrollVisible, lang + " Scenario A Page 1 Recovery overflowed vertically!");
                        SaveSnap(form, snapDir, lang + "_p1_recovery_install");

                        form.TestSelectAction(SetupAction.FreshOverwrite);
                        form.TestClickNext();
                        Application.DoEvents();
                        Assert(form.TestCurrentPage == 2 && form.TestOptionsAction == SetupAction.FreshOverwrite,
                            lang + " FreshOverwrite must navigate to Page 2");
                        Assert(!form.TestInstallPathReadOnly, lang + " FreshOverwrite Page 2 must keep InstallPath editable");
                        form.TestNavigateBack();
                        Application.DoEvents();
                        Assert(form.TestCurrentPage == 1, lang + " Back from FreshOverwrite Page 2 must return to Page 1");
                        form.Close();
                    }

                    // Scenario B: Interrupted at Cloud Handoff -> Resume jumps straight to Page 6 & CompletedOnce clears checkpoint!
                    SetupCheckpoint hoCp = new SetupCheckpoint {
                        Action = "FreshInstall", Phase = "handoff", InstallRoot = intactRoot,
                        Mode = "sandbox", Port = 8888, NeedsHandoff = true, CurrentStep = "cloud_handoff"
                    };
                    hoCp.AddCompletedStep("payload");
                    hoCp.AddCompletedStep("verify_bridge");
                    SetupCheckpointStore.Save(hoCp, fakeProfile, false, true);
                    Assert(File.Exists(cpPath), lang + " Scenario B checkpoint not written");

                    PreflightReport pfB = new PreflightReport {
                        ArchitectureSupported = true, IsAdmin = true, FreeDiskMbSystemDrive = 96000,
                        InteractiveUser = "testuser", InteractiveUserProfile = fakeProfile,
                        ExistingInstallFound = true, ExistingInstallRoot = intactRoot, ExistingMode = "sandbox", ExistingPort = 8888,
                        InterruptedCheckpointFound = true, InterruptedCheckpoint = hoCp
                    };
                    using (WizardForm form = new WizardForm(pfB)) {
                        form.TestSkipLiveBridgeWake = true;
                        form.StartPosition = FormStartPosition.Manual;
                        form.Location = new Point(-32000, -32000);
                        form.ShowInTaskbar = false;
                        form.Show();
                        form.TestClickNext();
                        Application.DoEvents();
                        Assert(form.TestRecoveryViewActive, lang + " Scenario B expected Recovery View");

                        // Toggle to 4-row main management view -> Advanced options -> back (Scenario D)
                        form.TestToggleRecoveryView(true);
                        Application.DoEvents();
                        Assert(!form.TestRecoveryViewActive && !form.TestShowingAdvancedActions, lang + " Scenario D main 4-row view failed");
                        if (form.Height >= 796)
                            Assert(!form.TestContentVerticalScrollVisible, lang + " Scenario D 4-row view overflowed vertically!");
                        form.TestToggleAdvancedActions(true);
                        Application.DoEvents();
                        Assert(form.TestShowingAdvancedActions && form.TestHasFreshOverwriteAction, lang + " Scenario D advanced view missing FreshOverwrite");
                        if (form.Height >= 796)
                            Assert(!form.TestContentVerticalScrollVisible, lang + " Scenario D advanced view overflowed vertically!");
                        form.TestToggleRecoveryView(false);
                        Application.DoEvents();
                        Assert(form.TestRecoveryViewActive, lang + " Scenario D back-to-recovery toggle failed");

                        // Click Continue on Resume (handoff) -> jumps straight to Page 6!
                        form.TestSelectAction(SetupAction.ResumeInterrupted);
                        form.TestClickNext();
                        Application.DoEvents();
                        Assert(form.TestCurrentPage == 6, lang + " Scenario B Resume(handoff) must jump straight to Page 6, got " + form.TestCurrentPage);
                        form.TestNavigateBack();
                        Application.DoEvents();
                        Assert(form.TestCurrentPage == 1, lang + " Back from resumed handoff Page 6 must return to Page 1");

                        // Re-enter Page 6 and simulate CompletedOnce -> checkpoint must be deleted!
                        form.TestSelectAction(SetupAction.ResumeInterrupted);
                        form.TestClickNext();
                        Application.DoEvents();
                        form.TestSimulateHandoffCompletedOnce();
                        Assert(!File.Exists(cpPath), lang + " CompletedOnce must clear setup-checkpoint.json");
                        Assert(!File.Exists(Path.Combine(intactRoot, @"MuseBridge\Tray\install-journal.json")),
                            lang + " CompletedOnce must clear install-journal.json");
                        form.Close();
                    }

                    // Scenario C: Normal healthy existing install (4 horizontal rows + auto health + Recommended badge + Advanced options)
                    PreflightReport pfC = new PreflightReport {
                        ArchitectureSupported = true, IsAdmin = true, FreeDiskMbSystemDrive = 96000,
                        InteractiveUser = "testuser", InteractiveUserProfile = fakeProfile,
                        ExistingInstallFound = true, ExistingInstallRoot = intactRoot, ExistingMode = "full", ExistingPort = 8888,
                        InterruptedCheckpointFound = false
                    };
                    using (WizardForm form = new WizardForm(pfC)) {
                        form.StartPosition = FormStartPosition.Manual;
                        form.Location = new Point(-32000, -32000);
                        form.ShowInTaskbar = false;
                        form.Show();
                        Application.DoEvents();
                        Assert(form.TestLangSelectorVisible, lang + " Scenario C Page 0 must show 3-language selector");
                        SaveSnap(form, snapDir, lang + "_p0_normal");

                        form.TestClickNext();
                        Application.DoEvents();
                        Assert(!form.TestLangSelectorVisible, lang + " Scenario C Page 1 must hide language selector");
                        Assert(form.TestCurrentPage == 1 && !form.TestRecoveryViewActive && !form.TestShowingAdvancedActions,
                            lang + " Scenario C expected normal 4-row Page 1");

                        // 1. Healthy & current -> Recommends & auto-selects ConnectMuse
                        form.TestApplyExistingHealthReport(hCur);
                        Application.DoEvents();
                        Assert(form.TestRecommendedBadgeAction == SetupAction.ConnectMuse, lang + " healthy_current badge must be ConnectMuse");
                        Assert(form.TestSelectedAction == SetupAction.ConnectMuse, lang + " healthy_current must auto-select ConnectMuse");
                        if (form.Height >= 796)
                            Assert(!form.TestContentVerticalScrollVisible, lang + " Scenario C healthy 4-row overflowed vertically!");
                        SaveSnap(form, snapDir, lang + "_p1_main_healthy");

                        // 2. Issues detected (before manual click) -> moves badge & auto-selection to Update (Update or Repair)
                        form.TestApplyExistingHealthReport(hIss);
                        Application.DoEvents();
                        Assert(form.TestRecommendedBadgeAction == SetupAction.Update, lang + " issues badge must be Update");
                        Assert(form.TestSelectedAction == SetupAction.Update, lang + " issues must auto-select Update");
                        if (form.Height >= 796)
                            Assert(!form.TestContentVerticalScrollVisible, lang + " Scenario C issues 4-row overflowed vertically!");
                        SaveSnap(form, snapDir, lang + "_p1_main_issues");

                        // 3. Explicit user pick must NOT be hijacked when health check finishes later
                        form.TestUserPickAction(SetupAction.SwitchMode);
                        form.TestApplyExistingHealthReport(hCur);
                        Application.DoEvents();
                        Assert(form.TestRecommendedBadgeAction == SetupAction.ConnectMuse, lang + " badge should update to ConnectMuse");
                        Assert(form.TestSelectedAction == SetupAction.SwitchMode, lang + " user-picked SwitchMode MUST NOT be hijacked!");

                        // 4. Advanced options 3-row view -> FreshOverwrite navigates to Page 2
                        form.TestToggleAdvancedActions(true);
                        Application.DoEvents();
                        Assert(form.TestShowingAdvancedActions && form.TestHasFreshOverwriteAction, lang + " Advanced view missing FreshOverwrite");
                        if (form.Height >= 796)
                            Assert(!form.TestContentVerticalScrollVisible, lang + " Scenario C Advanced 3-row overflowed vertically!");
                        SaveSnap(form, snapDir, lang + "_p1_advanced");

                        form.TestSelectAction(SetupAction.FreshOverwrite);
                        form.TestClickNext();
                        Application.DoEvents();
                        Assert(form.TestCurrentPage == 2 && form.TestOptionsAction == SetupAction.FreshOverwrite,
                            lang + " Scenario C FreshOverwrite must enter Page 2");
                        form.Close();
                    }
                }

                Console.WriteLine("PASS_CHECKPOINT_AND_RECOVERY");
                return 0;
            } finally {
                SetupCheckpointStore.TestAppDataRootOverride = null;
            }
        }
    }
}
'''
        compile_cs(driver_exe, WIZARD_SOURCES + [write_cs(driver_cs, cs_src)], resources=icon_resources("MuseUnleashed"))

        snap_dir = os.environ.get("MUSE_FOOLPROOF_SNAP_DIR", "")
        cmd = [driver_exe, self.tmp]
        if snap_dir:
            cmd.append(snap_dir)
        run_res = subprocess.run(
            cmd, capture_output=True, text=True, encoding="utf-8", errors="replace",
            creationflags=NO_WIN, timeout=150,
        )
        self.assertEqual(run_res.returncode, 0, "CheckpointRecoveryDriver failed:\n%s\n%s" % (run_res.stdout, run_res.stderr))
        self.assertIn("PASS_CHECKPOINT_AND_RECOVERY", run_res.stdout)


if __name__ == "__main__":
    unittest.main()
