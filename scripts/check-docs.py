#!/usr/bin/env python3
"""Offline repository hygiene, architecture-isolation, manifest-consistency, and syntax check.

Requires no Tailscale tunnel, no config.json, and no live PC bridge.
Run from anywhere inside the repository:

    python scripts/check-docs.py
"""
import ast
import fnmatch
import json
import os
import platform
import re
import subprocess
import sys

_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0) if sys.platform == "win32" else 0


def _run_headless(*args, **kwargs):
    if _NO_WINDOW:
        kwargs["creationflags"] = (kwargs.get("creationflags") or 0) | _NO_WINDOW
    if "input" not in kwargs:
        kwargs.setdefault("stdin", subprocess.DEVNULL)
    return subprocess.run(*args, **kwargs)


def _check_output_headless(*args, **kwargs):
    if _NO_WINDOW:
        kwargs["creationflags"] = (kwargs.get("creationflags") or 0) | _NO_WINDOW
    kwargs.setdefault("stdin", subprocess.DEVNULL)
    return subprocess.check_output(*args, **kwargs)


ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TEXT_EXTS = (".md", ".yaml", ".yml", ".py", ".ps1", ".cs", ".html", ".json", ".manifest", ".gitignore", ".gitattributes")
SKIP_DIRS = {".git", ".freebuff", "__pycache__", "jupyter-env", "Tray", "CommandLog", "workspace", "dist", "build"}
LEGACY_BAT = "\u555f\u52d5 MuseBridge.bat"

# Dedicated UI localization tables permitted to carry Traditional Chinese strings
CJK_ALLOWED_FILES = {
    "MuseBridge/TrayStrings.cs",
    "installer/UiStrings.cs",
}

# Core operational docs/skills that MUST NOT contain Google dispatch rules
CORE_NO_GOOGLE_DISPATCH_FILES = {
    "MuseBridge/MuseBridge-Tutorial.html",
    "docs/architecture.md",
    "docs/browser.md",
    "docs/install-steps.md",
    "docs/jupyter.md",
    "docs/security-design-decisions.md",
    "docs/setup-muse-local.md",
    "docs/tailscale.md",
    "docs/tray.md",
    "examples/disk-cleanup.md",
    "skills/muse-pc/SKILL.md",
    "skills/muse-pc/skill.yaml",
}

GOOGLE_DISPATCH_BANNED_IN_CORE = (
    re.compile(r"\bagy\b", re.IGNORECASE),
    re.compile(r"\bweb\s+Gemini\b", re.IGNORECASE),
    re.compile(r"\bgemini-web\b", re.IGNORECASE),
    re.compile(r"\bAI\s+Studio\b", re.IGNORECASE),
    re.compile(r"\bai-studio\b", re.IGNORECASE),
    re.compile(r"\bcall-init\b", re.IGNORECASE),
    re.compile(r"\bOrchestrator\s+Neon\b", re.IGNORECASE),
    re.compile(r"\bcall-gemini-web\b", re.IGNORECASE),
    re.compile(r"\bcall-ai-studio\b", re.IGNORECASE),
    re.compile(r"\bcall-agy\b", re.IGNORECASE),
    re.compile(r"\bquota-routing\.md\b", re.IGNORECASE),
    re.compile(r"Carbon\s*>\s*Neon", re.IGNORECASE),
)

LOCAL_IGNORED_RELPATHS = {
    "jupyter/config.json",
    "RunLocalMuse.bat",
    "MuseBridgeTray.settings.json",
    "MuseBridge/JupyterConfig/jupyter_server_config.json",
    "MuseBridge/JupyterConfig/jupyter_server_config.py",
    "MuseBridge/build-commit.txt",
    "install-state.json",
    "install-report.json",
    "install-journal.json",
    "models.md",
    "jupyter/models.md",
    "wmi-task-status.json",
    "failure_budget.json",
    "watchdog_pause_until.txt",
    "watchdog_hb_state.txt",
    "heartbeat.txt",
    "EXIT.txt",
    "SHA256SUMS.txt",
    "build-info.json",
}
LOCAL_IGNORED_BASENAME_GLOBS = (
    "*password*",
    "*passwd*",
    "*token*",
    "*api_key*",
    "*apikey*",
    "*.log",
    "*.log.*",
    "*.flag",
    "EXIT-*.txt",
    "heartbeat-*.txt",
    "watchdog_hb_state-*.txt",
    "*.status.json",
    "config.local.*",
    "*.local.json",
    "settings.local.*",
    "models.md",
    "_prompt*.md",
    "_review_prompt*.md",
    "_run_*.ps1",
    "REVIEW*.md",
)


def _read_text(path, encoding="utf-8"):
    with open(path, "r", encoding=encoding) as fh:
        return fh.read()


def _read_bytes(path):
    with open(path, "rb") as fh:
        return fh.read()


def _git_cmd(root, *args):
    return ["git", "-c", "safe.directory=" + root.replace("\\", "/")] + list(args)


def _is_local_artifact(rel):
    if rel in LOCAL_IGNORED_RELPATHS:
        return True
    base_lower = os.path.basename(rel).lower()
    for pat in LOCAL_IGNORED_BASENAME_GLOBS:
        if fnmatch.fnmatch(base_lower, pat.lower()):
            return True
    return False


def walk_repo(root):
    files = []
    for dp, dn, fn in os.walk(root):
        dn[:] = sorted(d for d in dn if d not in SKIP_DIRS)
        for f in sorted(fn):
            rel = os.path.relpath(os.path.join(dp, f), root).replace("\\", "/")
            if _is_local_artifact(rel):
                continue
            files.append(rel)
    files = sorted(files)
    if files and os.path.isdir(os.path.join(root, ".git")):
        try:
            res = _run_headless(
                _git_cmd(root, "check-ignore", "--stdin"),
                cwd=root, input="\n".join(files), text=True, capture_output=True,
            )
            if res.returncode in (0, 1):
                ignored = {ln.strip() for ln in (res.stdout or "").splitlines() if ln.strip()}
                if ignored:
                    files = [f for f in files if f not in ignored]
        except Exception:
            pass
    return files


def exists_exact(root, path_rel):
    parts = [p for p in path_rel.split("/") if p and p != "."]
    cur = root
    for p in parts:
        if p == "..":
            cur = os.path.dirname(cur)
            continue
        try:
            entries = os.listdir(cur)
        except OSError:
            return False
        if p not in entries:
            return False
        cur = os.path.join(cur, p)
    return os.path.exists(cur)


def gfm_anchors(md_text):
    anchors = set()
    counts = {}
    in_code = False
    for line in md_text.splitlines():
        if line.strip().startswith("```"):
            in_code = not in_code
            continue
        if in_code:
            continue
        m = re.match(r"^#{1,6}\s+(.+)$", line.strip())
        if m:
            heading = re.sub(r"[`*_]", "", m.group(1).strip())
            slug = re.sub(r"\s", "-", re.sub(r"[^a-z0-9\s-]", "", heading.lower()))
            if slug in counts:
                counts[slug] += 1
                anchors.add("%s-%d" % (slug, counts[slug]))
            else:
                counts[slug] = 0
                anchors.add(slug)
    return anchors


def _load_manifest(root):
    mpath = os.path.join(root, "specs", "install-manifest.json")
    with open(mpath, "r", encoding="utf-8") as f:
        return json.load(f)


def check_links(root, files, record):
    link_re = re.compile(r"\[[^\]]*\]\(([^)]+)\)")
    anchor_cache = {}
    broken = []
    md_files = [f for f in files if f.endswith(".md")]
    for f in md_files:
        text = _read_text(os.path.join(root, f), "utf-8")
        fdir = os.path.dirname(f)
        for m in link_re.finditer(text):
            target = m.group(1).strip()
            if target.startswith(("http://", "https://", "mailto:")):
                continue
            path_part, anchor_part = (target.split("#", 1) + [""])[:2]
            if path_part:
                resolved = os.path.normpath(os.path.join(fdir, path_part)).replace("\\", "/")
                if not exists_exact(root, resolved):
                    broken.append("%s -> %s (missing file %s)" % (f, target, resolved))
                    continue
            else:
                resolved = f
            if anchor_part and resolved.endswith(".md"):
                if resolved not in anchor_cache:
                    content = _read_text(os.path.join(root, resolved), "utf-8")
                    anchor_cache[resolved] = gfm_anchors(content)
                if anchor_part not in anchor_cache[resolved]:
                    broken.append("%s -> %s (missing anchor #%s)" % (f, target, anchor_part))
    if broken:
        record("Markdown links", "FAIL", "; ".join(broken))
    else:
        record("Markdown links", "PASS", "%d markdown files checked, 0 broken links/anchors" % len(md_files))


def check_tutorial_html(root, record):
    tpath = os.path.join(root, "MuseBridge", "MuseBridge-Tutorial.html")
    if not os.path.isfile(tpath):
        record("Tutorial HTML", "FAIL", "MuseBridge/MuseBridge-Tutorial.html missing")
        return
    html = _read_text(tpath, "utf-8")
    errs = []
    # Offline requirement: zero external CDN/tracking scripts, stylesheets, or images
    for m in re.finditer(r"<(?:script|link|img)\b[^>]*(?:src|href)\s*=\s*['\"](https?:|//)[^'\"]+['\"]", html, re.IGNORECASE):
        errs.append("external CDN/tracking asset disallowed in offline tutorial: %s" % m.group(0)[:80])
    # Internal anchor verification
    ids = set(re.findall(r'\bid\s*=\s*"([^"]+)"', html)) | set(re.findall(r"\bid\s*=\s*'([^']+)'", html))
    for href in re.findall(r'href\s*=\s*"#([^"]+)"', html):
        if href not in ids:
            errs.append("broken internal HTML anchor #%s" % href)
    if "not affiliated" not in html.lower() and "unofficial" not in html.lower():
        errs.append("Tutorial HTML missing unofficial/non-affiliation notice")
    if errs:
        record("Tutorial HTML", "FAIL", "; ".join(errs))
    else:
        record("Tutorial HTML", "PASS", "offline-safe, %d internal anchors verified" % len(ids))


def check_skills_and_refs(root, files, manifest, record):
    expected_skills = set(manifest["skills"]["core"]) | set(manifest["skills"]["google_pack"])
    retired_skills = set(manifest["skills"]["retired"])
    skills_dir = os.path.join(root, "skills")
    actual_skills = {
        d for d in os.listdir(skills_dir)
        if os.path.isdir(os.path.join(skills_dir, d))
    } if os.path.isdir(skills_dir) else set()

    problems = []
    if actual_skills != expected_skills:
        problems.append("skills dirs=%s expected=%s" % (sorted(actual_skills), sorted(expected_skills)))
    for ret in retired_skills:
        if ret in actual_skills:
            problems.append("retired skill still present: skills/%s" % ret)
    for sk in sorted(expected_skills):
        for fn in ("SKILL.md", "skill.yaml"):
            p = os.path.join(skills_dir, sk, fn)
            if not os.path.isfile(p):
                problems.append("missing skills/%s/%s" % (sk, fn))
        yp = os.path.join(skills_dir, sk, "skill.yaml")
        if os.path.isfile(yp):
            ytxt = _read_text(yp, "utf-8")
            if ('name: "%s"' % sk) not in ytxt and ("name: %s" % sk) not in ytxt:
                problems.append("skills/%s/skill.yaml name mismatch" % sk)

    if os.path.exists(os.path.join(root, "docs", "desktop-automation.md")):
        problems.append("retired docs/desktop-automation.md still exists")

    banned_patterns = [
        (re.compile(r"run[- _]muse[- _]local", re.IGNORECASE), "stale run-muse-local ref"),
        (re.compile(r"dispatch to agy when the user asks for it", re.IGNORECASE), "banned regression phrasing"),
        (re.compile(r"(?<!no )(?<!never )(?<!not )\b(?:escalate compute|upgrade compute|judge task difficulty)\b", re.IGNORECASE), "banned compute-escalation/difficulty-judging phrasing"),
        (re.compile(r"\bbypass(?:es|ed|ing)?\b.{0,40}\bsafety\b|\bsafety\b.{0,40}\bbypass(?:es|ed|ing)?\b", re.IGNORECASE), "banned safety-bypass phrasing"),
    ]
    # Verify AI Studio canonical System instructions text lives ONLY in skills/call-ai-studio/SKILL.md
    ai_studio_sig = "You are a conversational assistant. Reply in text only"
    ai_studio_hits = []
    for f in files:
        if f == "scripts/check-docs.py" or f.startswith("tests/") or not f.endswith(TEXT_EXTS):
            continue
        with open(os.path.join(root, f), "r", encoding="utf-8-sig") as fh:
            for idx, line in enumerate(fh, 1):
                if ai_studio_sig in line:
                    ai_studio_hits.append(f)
                for rx, label in banned_patterns:
                    if rx.search(line):
                        problems.append("%s:%d %s" % (f, idx, label))
    if ai_studio_hits != ["skills/call-ai-studio/SKILL.md"]:
        problems.append("AI Studio canonical System instructions must appear ONLY in skills/call-ai-studio/SKILL.md (found in %s)" % ai_studio_hits)
    if problems:
        record("Skills & refs", "FAIL", "; ".join(problems))
    else:
        record("Skills & refs", "PASS", "%d skills (%d core + %d Google pack), 0 retired/regression refs"
               % (len(expected_skills), len(manifest["skills"]["core"]), len(manifest["skills"]["google_pack"])))


def check_rename_clean(root, files, record):
    """Ensure legacy name MuseForWindows does not appear outside allowed migration contexts."""
    old_re = re.compile(r"MuseForWindows", re.IGNORECASE)
    allowed_line_markers = (
        "legacy",
        "migrat",
        "rename",
        "previous",
        "prior",
        "older",
        "formerly",
        "old ",
        "museforwindows ->",
        "# written by museforwindows",
        "/museforwindows",
        ".equals(\"museforwindows\"",
        "islegacymuseforwindows",
        "\"legacy_name\"",
    )
    violations = []
    for f in files:
        if f in ("scripts/check-docs.py", "specs/install-manifest.json") or f.startswith("tests/"):
            continue
        if not f.endswith(TEXT_EXTS):
            continue
        with open(os.path.join(root, f), "r", encoding="utf-8-sig") as fh:
            for idx, line in enumerate(fh, 1):
                if old_re.search(line):
                    low = line.lower()
                    if any(m in low for m in allowed_line_markers):
                        continue
                    violations.append("%s:%d" % (f, idx))
    if violations:
        record("Project rename", "FAIL", "unexpected MuseForWindows references at %s" % violations[:12])
    else:
        record("Project rename", "PASS", "0 stray MuseForWindows references outside migration notes")


def check_google_isolation(root, files, manifest, record):
    """Verify Google dispatch content stays isolated from core operational docs, and Google docs mark optional."""
    errs = []
    for f in sorted(CORE_NO_GOOGLE_DISPATCH_FILES):
        p = os.path.join(root, f)
        if not os.path.isfile(p):
            errs.append("missing core file %s" % f)
            continue
        with open(p, "r", encoding="utf-8-sig") as fh:
            for idx, line in enumerate(fh, 1):
                for rx in GOOGLE_DISPATCH_BANNED_IN_CORE:
                    if rx.search(line):
                        errs.append("%s:%d leaked Google dispatch ref (%s)" % (f, idx, rx.pattern))

    gp_docs = [f for f in files if f.startswith("docs/google-pack/") and f.endswith(".md")]
    gp_skills = ["skills/%s/SKILL.md" % s for s in manifest["skills"]["google_pack"]]
    if not gp_docs:
        errs.append("no docs found under docs/google-pack/")
    for f in gp_docs + gp_skills:
        p = os.path.join(root, f)
        if not os.path.isfile(p):
            errs.append("missing optional Google Pack file %s" % f)
            continue
        head = "\n".join(_read_text(p, "utf-8-sig").splitlines()[:20]).lower()
        if "optional" not in head:
            errs.append("%s missing 'optional' Google Pack marker near top" % f)

    if errs:
        record("Google isolation", "FAIL", "; ".join(errs[:10]))
    else:
        record("Google isolation", "PASS",
               "%d core files clean; %d Google Pack docs/skills marked optional"
               % (len(CORE_NO_GOOGLE_DISPATCH_FILES), len(gp_docs) + len(gp_skills)))


def check_manifest_consistency(root, manifest, record):
    """Verify single-source-of-truth specs/install-manifest.json stays synchronized with code and docs."""
    errs = []
    targets = {
        "docs/install-steps.md": _read_text(os.path.join(root, "docs/install-steps.md"), "utf-8"),
        "scripts/check-all.py": _read_text(os.path.join(root, "scripts/check-all.py"), "utf-8"),
        "installer/InstallEngine.cs": _read_text(os.path.join(root, "installer/InstallEngine.cs"), "utf-8-sig"),
        "scripts/install-fallback.ps1": _read_text(os.path.join(root, "scripts/install-fallback.ps1"), "utf-8"),
    }
    tray_txt = _read_text(os.path.join(root, "MuseBridge/MuseBridgeTray.cs"), "utf-8-sig")
    for task in manifest["scheduled_tasks"]:
        tname = task["name"]
        for fname, txt in targets.items():
            if tname not in txt:
                errs.append("%s missing manifest scheduled task %s" % (fname, tname))
        if tname not in tray_txt:
            errs.append("MuseBridge/MuseBridgeTray.cs missing manifest scheduled task %s" % tname)
    for fw in manifest["firewall_rules"]:
        fname_rule = fw["name"]
        for fname, txt in targets.items():
            if fname_rule not in txt:
                errs.append("%s missing manifest firewall rule %s" % (fname, fname_rule))
    for step in manifest["steps"]:
        sid = step["id"]
        if sid not in targets["docs/install-steps.md"]:
            errs.append("docs/install-steps.md missing manifest step id '%s'" % sid)
        if sid != "cloud_handoff" and ('"' + sid + '"') not in targets["installer/InstallEngine.cs"]:
            errs.append("installer/InstallEngine.cs missing manifest step id '%s'" % sid)

    # The Companion App is compiled in several places. A forgotten file only shows up on a user's PC.
    sources = manifest["tray_sources"]
    build_txt = _read_text(os.path.join(root, "scripts/build-installer.ps1"), "utf-8")
    tray_block = build_txt.split("$trayFiles = @(")[-1].split("\n    )")[0]
    setup_block = build_txt.split("$csFiles = @(")[-1].split("\n    )")[0]
    fallback_block = targets["scripts/install-fallback.ps1"].split("$trayCscArgs += @(")[-1].split("\n)")[0]
    engine_block = targets["installer/InstallEngine.cs"].split("TraySources = new string[]")[-1].split("};")[0]
    comment_block = tray_txt.split("using System;")[0].split("/reference:")[-1]
    copies = {
        "scripts/build-installer.ps1 (tray)": (tray_block, sources),
        "scripts/build-installer.ps1 (setup)": (setup_block, manifest["setup_shared_sources"]),
        "scripts/install-fallback.ps1": (fallback_block, sources),
        "installer/InstallEngine.cs": (engine_block, sources),
        "MuseBridge/MuseBridgeTray.cs build comment": (comment_block, sources),
        "docs/install-steps.md": (targets["docs/install-steps.md"], sources),
    }
    for where, (txt, wanted) in copies.items():
        missing = [n for n in wanted if not re.search(r"(?<![A-Za-z])" + re.escape(n), txt)]
        if missing:
            errs.append("%s misses source file(s) %s" % (where, ", ".join(missing)))
    for n in set(sources) | set(manifest["setup_shared_sources"]):
        if not os.path.isfile(os.path.join(root, "MuseBridge", n)):
            errs.append("MuseBridge/%s is listed in tray_sources but does not exist" % n)
    known = set(sources)
    for n in os.listdir(os.path.join(root, "MuseBridge")):
        if n.endswith(".cs") and n not in known:
            errs.append("MuseBridge/%s is not listed in tray_sources, so nothing compiles it" % n)

    if errs:
        record("Manifest sync", "FAIL", "; ".join(errs[:10]))
    else:
        record("Manifest sync", "PASS",
               "specs/install-manifest.json (%d steps, %d tasks, %d firewall rules, %d Companion App sources) matches docs and code"
               % (len(manifest["steps"]), len(manifest["scheduled_tasks"]), len(manifest["firewall_rules"]), len(sources)))


def check_encoding_cjk_json(root, files, record):
    bom = []
    crlf = []
    bad_json = []
    cjk = []
    cjk_re = re.compile(r"[\u4e00-\u9fff\u3400-\u4dbf]")
    checked = 0
    for f in files:
        if f.endswith(".bat"):
            checked += 1
            raw = _read_bytes(os.path.join(root, f))
            if raw.startswith(b"\xef\xbb\xbf"):
                bom.append(f + " (.bat must NOT have UTF-8 BOM)")
            if b"\r\n" not in raw or b"\n" in raw.replace(b"\r\n", b""):
                crlf.append(f + " (.bat must use strict CRLF)")
            continue
        if not (f.endswith(TEXT_EXTS) or f in (".gitignore", ".gitattributes")):
            continue
        checked += 1
        raw = _read_bytes(os.path.join(root, f))
        has_bom = raw.startswith(b"\xef\xbb\xbf")
        need_bom = f.endswith(".cs")
        if need_bom:
            if not has_bom:
                bom.append(f + " (missing required UTF-8 BOM)")
        elif has_bom:
            bom.append(f)
        if b"\r" in raw:
            crlf.append(f)
        try:
            text = (raw[3:] if (has_bom and need_bom) else raw).decode("utf-8")
        except UnicodeDecodeError as e:
            bad_json.append("%s decode error: %s" % (f, e))
            continue
        if f.endswith(".json"):
            try:
                json.loads(text)
            except Exception as e:
                bad_json.append("%s invalid json: %s" % (f, e))
        if f != "scripts/check-docs.py" and f not in CJK_ALLOWED_FILES and not f.startswith("tests/"):
            for idx, line in enumerate(text.splitlines(), 1):
                if cjk_re.search(line):
                    if LEGACY_BAT in line and "Remove-Item" in line:
                        continue
                    cjk.append("%s:%d" % (f, idx))

    errs = []
    if bom:
        errs.append("UTF-8 BOM issue in %s" % bom)
    if crlf:
        errs.append("line ending issue in %s" % crlf)
    if bad_json:
        errs.append("invalid JSON/UTF-8: %s" % bad_json)
    if cjk:
        errs.append("unexpected non-English text outside UI string tables at %s" % cjk[:10])
    if errs:
        record("Encoding & text", "FAIL", "; ".join(errs))
    else:
        record("Encoding & text", "PASS", "%d files UTF-8/EOL/English clean (UI tables allowlisted)" % checked)


def check_secrets_and_personal_data(root, files, record):
    errs = []
    # Generic personal Windows profile path detector: flags any C:\Users\<name>
    # where <name> is not a known system folder or generic doc placeholder.
    user_path_re = re.compile(r"[A-Za-z]:\\+Users\\+([^\s\\\"'`/<>%|*?]+)", re.IGNORECASE)
    allowed_user_placeholders = {
        "public", "default", "all users", "user", "alice", "bob",
        "yourname", "exampleuser", "x",
    }
    private_key_re = re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----")
    for f in files:
        if f == "scripts/check-docs.py" or not f.endswith(TEXT_EXTS):
            continue
        text = _read_text(os.path.join(root, f), "utf-8-sig")
        for m in user_path_re.finditer(text):
            uname = m.group(1).strip().lower()
            if uname not in allowed_user_placeholders:
                errs.append("%s matched personal Windows path (C:\\Users\\%s)" % (f, m.group(1)))
                break
        if private_key_re.search(text):
            errs.append("%s matched private key block" % f)

    tracked_count = 0
    if os.path.isdir(os.path.join(root, ".git")):
        try:
            tracked_out = _check_output_headless(_git_cmd(root, "ls-files"), cwd=root, text=True)
            tracked = [line.strip() for line in tracked_out.splitlines() if line.strip()]
            tracked_count = len(tracked)
            forbidden_substrings = (
                "config.json", "password", ".settings.json", ".exe", ".log", ".pyc",
                "models.md", "runlocalmuse.bat", "install-state.json", "install-report.json",
            )
            forbidden_prefixes = ("MuseBridge/Tray/", "MuseBridge/CommandLog/", "jupyter-env/", "workspace/", "dist/", "build/")
            for f in tracked:
                fl = f.lower()
                if any(f.startswith(p) for p in forbidden_prefixes):
                    errs.append("forbidden tracked path: %s" % f)
                elif any(s in fl for s in forbidden_substrings) and not f.endswith(".example.json") and f != "MuseBridge/JupyterConfig/build_jupyter_config.py":
                    errs.append("forbidden tracked artifact: %s" % f)
            if tracked:
                res = _run_headless(
                    _git_cmd(root, "check-ignore", "--stdin"),
                    cwd=root, input="\n".join(tracked), text=True, capture_output=True,
                )
                ignored_tracked = [line.strip() for line in (res.stdout or "").splitlines() if line.strip()]
                if ignored_tracked:
                    errs.append("tracked files match .gitignore: %s" % ignored_tracked)
        except Exception as e:
            errs.append("git ls-files failed: %s" % e)

    if errs:
        record("Tracked & secrets", "FAIL", "; ".join(errs[:10]))
    else:
        record("Tracked & secrets", "PASS",
               "%d tracked files + content personal-data scan clean" % tracked_count)


def check_python_syntax(root, files, record):
    py_files = [f for f in files if f.endswith(".py")]
    errs = []
    for f in py_files:
        src = _read_text(os.path.join(root, f), "utf-8-sig")
        try:
            compile(src, f, "exec")
        except SyntaxError as e:
            errs.append("%s:%s %s" % (f, e.lineno, e.msg))
    if errs:
        record("Python syntax", "FAIL", "; ".join(errs))
    else:
        record("Python syntax", "PASS", "%d Python files compiled cleanly" % len(py_files))


def check_powershell_syntax(root, files, record):
    ps_files = [f for f in files if f.endswith(".ps1")]
    if platform.system() != "Windows":
        record("PowerShell syntax", "SKIP", "non-Windows host (%s)" % platform.system())
        return
    # One PowerShell for all files, because starting it takes far longer than reading them.
    cmd = (
        "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; "
        "$files = ConvertFrom-Json $env:MUSE_PS_FILES; "  # Windows PowerShell only splits an array that has a name.
        "foreach ($f in $files) { $errs = $null; "
        "$null = [System.Management.Automation.Language.Parser]::ParseFile($f, [ref]$null, [ref]$errs); "
        "foreach ($e in @($errs)) { if ($e) { '{0}:{1} {2}' -f $f, $e.Extent.StartLineNumber, $e.Message } } }"
    )
    env = dict(os.environ, MUSE_PS_FILES=json.dumps([os.path.join(root, f) for f in ps_files]))
    res = _run_headless(
        ["powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", cmd],
        cwd=root, env=env, text=True, encoding="utf-8", errors="replace", capture_output=True,
    )
    errs = [ln.strip().replace(root + os.sep, "") for ln in (res.stdout or "").splitlines() if ln.strip()]
    if res.returncode != 0 or (res.stderr or "").strip():
        errs.append("could not check: %s" % ((res.stderr or "").strip()[:300] or "exit %d" % res.returncode))
    if errs:
        record("PowerShell syntax", "FAIL", "; ".join(errs))
    else:
        record("PowerShell syntax", "PASS", "%d PowerShell scripts parsed cleanly" % len(ps_files))


def _check_python_headless(f, src):
    errs = []
    try:
        tree = ast.parse(src, filename=f)
    except SyntaxError:
        return errs

    os_aliases = set()
    os_direct_banned = {}
    sp_aliases = set()
    sp_direct_funcs = {}
    sp_spawn_names = {"run", "Popen", "call", "check_output", "check_call"}

    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                asname = alias.asname or alias.name
                if alias.name == "os":
                    os_aliases.add(asname)
                elif alias.name == "subprocess":
                    sp_aliases.add(asname)
        elif isinstance(node, ast.ImportFrom):
            if node.module == "os":
                for alias in node.names:
                    if alias.name in ("system", "popen") or alias.name.startswith("spawn"):
                        os_direct_banned[alias.asname or alias.name] = "os." + alias.name
            elif node.module == "subprocess":
                for alias in node.names:
                    if alias.name in sp_spawn_names:
                        sp_direct_funcs[alias.asname or alias.name] = "subprocess." + alias.name

    def _expr_has_no_window(expr):
        for n in ast.walk(expr):
            if isinstance(n, ast.Name) and n.id in ("CREATE_NO_WINDOW", "_NO_WINDOW"):
                return True
            if isinstance(n, ast.Attribute) and n.attr in ("CREATE_NO_WINDOW", "_NO_WINDOW"):
                return True
        return False

    def _visit(node, in_helper=False):
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            child_helper = in_helper or ("_headless" in node.name)
            for child in ast.iter_child_nodes(node):
                _visit(child, child_helper)
            return
        if isinstance(node, ast.Call):
            fn = node.func
            lineno = getattr(node, "lineno", 0)
            if isinstance(fn, ast.Attribute) and isinstance(fn.value, ast.Name):
                if fn.value.id in os_aliases and (fn.attr in ("system", "popen") or fn.attr.startswith("spawn")):
                    errs.append("%s:%d os.%s banned (use subprocess + CREATE_NO_WINDOW)" % (f, lineno, fn.attr))
                elif fn.value.id in sp_aliases and fn.attr in sp_spawn_names and not in_helper:
                    cf = next((kw.value for kw in node.keywords if kw.arg == "creationflags"), None)
                    if cf is None or not _expr_has_no_window(cf):
                        errs.append("%s:%d subprocess.%s without CREATE_NO_WINDOW" % (f, lineno, fn.attr))
            elif isinstance(fn, ast.Name):
                if fn.id in os_direct_banned:
                    errs.append("%s:%d %s banned" % (f, lineno, os_direct_banned[fn.id]))
                elif fn.id in sp_direct_funcs and not in_helper:
                    cf = next((kw.value for kw in node.keywords if kw.arg == "creationflags"), None)
                    if cf is None or not _expr_has_no_window(cf):
                        errs.append("%s:%d %s without CREATE_NO_WINDOW" % (f, lineno, sp_direct_funcs[fn.id]))
        for child in ast.iter_child_nodes(node):
            _visit(child, in_helper)

    _visit(tree, False)
    return errs


def _strip_ps_comments(src):
    def _keep_newlines(m):
        return "\n" * m.group(0).count("\n")

    no_blocks = re.sub(r"<#.*?#>", _keep_newlines, src, flags=re.DOTALL)
    cleaned_lines = []
    for line in no_blocks.splitlines():
        in_sq = False
        in_dq = False
        out = []
        i = 0
        while i < len(line):
            ch = line[i]
            if ch == "`" and in_dq and i + 1 < len(line):
                out.append(line[i:i + 2])
                i += 2
                continue
            if ch == "'" and not in_dq:
                in_sq = not in_sq
            elif ch == '"' and not in_sq:
                in_dq = not in_dq
            elif ch == "#" and not in_sq and not in_dq:
                break
            out.append(ch)
            i += 1
        cleaned_lines.append("".join(out))
    return cleaned_lines


def _check_ps_headless(f, src):
    errs = []
    lines = _strip_ps_comments(src)
    stmts = []
    i = 0
    while i < len(lines):
        start_ln = i + 1
        buf = [lines[i]]
        while lines[i].rstrip().endswith("`") and i + 1 < len(lines):
            i += 1
            buf.append(lines[i])
        stmts.append((start_ln, " ".join(buf)))
        i += 1

    hidden_re = re.compile(r"-WindowStyle\s+['\"]?Hidden['\"]?", re.IGNORECASE)
    ps_launch_re = re.compile(r"\b(?:powershell|pwsh)(?:\.exe)?\b", re.IGNORECASE)
    start_proc_re = re.compile(r"\bStart-Process\b", re.IGNORECASE)

    for ln, stmt in stmts:
        if start_proc_re.search(stmt) and not hidden_re.search(stmt):
            errs.append("%s:%d Start-Process without -WindowStyle Hidden" % (f, ln))
        if ps_launch_re.search(stmt) and not hidden_re.search(stmt):
            errs.append("%s:%d powershell/pwsh launch without -WindowStyle Hidden" % (f, ln))

    joined = "\n".join(lines)
    if re.search(r"Win32_Process\b", joined, re.IGNORECASE) and re.search(
        r"-MethodName\s+['\"]?Create['\"]?|\.Create\(", joined, re.IGNORECASE
    ):
        has_startup = bool(re.search(r"Win32_ProcessStartup", joined, re.IGNORECASE))
        has_show0 = bool(re.search(r"ShowWindow\s*=\s*(?:\[uint16\])?\s*0\b", joined, re.IGNORECASE))
        has_psi = bool(re.search(r"ProcessStartupInformation", joined, re.IGNORECASE))
        if not (has_startup and has_show0 and has_psi):
            errs.append("%s: WMI Win32_Process Create without Win32_ProcessStartup ShowWindow = 0" % f)
    return errs


def _strip_cs_comments(src):
    out = []
    i = 0
    n = len(src)
    while i < n:
        ch = src[i]
        nxt = src[i + 1] if i + 1 < n else ""
        if ch == "@" and nxt == '"':
            out.append('@"')
            i += 2
            while i < n:
                if src[i] == '"' and i + 1 < n and src[i + 1] == '"':
                    out.append('""')
                    i += 2
                elif src[i] == '"':
                    out.append('"')
                    i += 1
                    break
                else:
                    out.append(src[i])
                    i += 1
            continue
        if ch == '"':
            out.append(ch)
            i += 1
            while i < n:
                if src[i] == "\\" and i + 1 < n:
                    out.append(src[i:i + 2])
                    i += 2
                elif src[i] == '"':
                    out.append('"')
                    i += 1
                    break
                else:
                    out.append(src[i])
                    i += 1
            continue
        if ch == "'":
            out.append(ch)
            i += 1
            while i < n:
                if src[i] == "\\" and i + 1 < n:
                    out.append(src[i:i + 2])
                    i += 2
                elif src[i] == "'":
                    out.append("'")
                    i += 1
                    break
                else:
                    out.append(src[i])
                    i += 1
            continue
        if ch == "/" and nxt == "/":
            while i < n and src[i] != "\n":
                i += 1
            continue
        if ch == "/" and nxt == "*":
            i += 2
            while i < n and not (src[i] == "*" and i + 1 < n and src[i + 1] == "/"):
                if src[i] == "\n":
                    out.append("\n")
                i += 1
            i += 2
            continue
        out.append(ch)
        i += 1
    return "".join(out)


def _check_cs_headless(f, src):
    errs = []
    cleaned = _strip_cs_comments(src)
    lines = cleaned.splitlines()
    for i, line in enumerate(lines):
        if re.search(r"\bnew\s+ProcessStartInfo\s*(?:\(|\{)", line):
            block_lines = []
            for j in range(i, min(len(lines), i + 15)):
                block_lines.append(lines[j])
                if j > i and (".Start(" in lines[j] or ".Start()" in lines[j]):
                    break
            block = "\n".join(block_lines)
            if not re.search(r"CreateNoWindow\s*=\s*true", block):
                errs.append("%s:%d ProcessStartInfo without CreateNoWindow = true" % (f, i + 1))
            if not re.search(r"UseShellExecute\s*=\s*false", block):
                errs.append("%s:%d ProcessStartInfo without UseShellExecute = false" % (f, i + 1))
        for m in re.finditer(r"\bProcess\.Start\s*\(", line):
            arg_start = m.end()
            depth = 1
            in_str = False
            has_top_comma = False
            k = arg_start
            while k < len(line) and depth > 0:
                c = line[k]
                if c == "\\" and in_str:
                    k += 2
                    continue
                if c == '"':
                    in_str = not in_str
                elif not in_str:
                    if c == "(":
                        depth += 1
                    elif c == ")":
                        depth -= 1
                    elif c == "," and depth == 1:
                        has_top_comma = True
                k += 1
            if has_top_comma:
                errs.append("%s:%d multi-argument Process.Start bypasses ProcessStartInfo/CreateNoWindow" % (f, i + 1))
    return errs


def check_headless_spawns(root, files, record):
    errs = []
    checked = 0
    for f in files:
        if not f.endswith((".py", ".ps1", ".cs")):
            continue
        if f.startswith("tests/"):
            continue
        checked += 1
        src = _read_text(os.path.join(root, f), "utf-8-sig")
        if f.endswith(".py"):
            errs.extend(_check_python_headless(f, src))
        elif f.endswith(".ps1"):
            errs.extend(_check_ps_headless(f, src))
        elif f.endswith(".cs"):
            errs.extend(_check_cs_headless(f, src))
    if errs:
        record("Headless spawns", "FAIL", "; ".join(errs[:10]))
    else:
        record("Headless spawns", "PASS", "%d code files scanned, every spawn headless" % checked)


def run_all_checks(root=ROOT, quiet=False):
    results = []

    def record(name, status, detail):
        results.append((name, status, detail))
        if not quiet:
            print("%-6s %-22s %s" % (status, name + ":", detail))

    files = walk_repo(root)
    try:
        manifest = _load_manifest(root)
    except Exception as e:
        record("Manifest load", "FAIL", "could not read specs/install-manifest.json: %s" % e)
        return results

    check_links(root, files, record)
    check_tutorial_html(root, record)
    check_skills_and_refs(root, files, manifest, record)
    check_rename_clean(root, files, record)
    check_google_isolation(root, files, manifest, record)
    check_manifest_consistency(root, manifest, record)
    check_encoding_cjk_json(root, files, record)
    check_secrets_and_personal_data(root, files, record)
    check_python_syntax(root, files, record)
    check_powershell_syntax(root, files, record)
    check_headless_spawns(root, files, record)
    return results


def main():
    root = sys.argv[1] if len(sys.argv) > 1 else ROOT
    results = run_all_checks(root=root, quiet=False)
    fails = [r for r in results if r[1] == "FAIL"]
    skips = [r for r in results if r[1] == "SKIP"]
    if fails:
        print("Result: FAIL (%d failing check(s))" % len(fails))
        sys.exit(1)
    if skips:
        print("Result: PASS (with %d skipped check(s))" % len(skips))
    else:
        print("Result: PASS - all checks ok.")


if __name__ == "__main__":
    main()
