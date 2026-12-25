"""Compiles small C# test programs together with the real source files of Setup and the Companion App."""
import json
import os
import platform
import subprocess

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
NO_WIN = getattr(subprocess, "CREATE_NO_WINDOW", 0)
FW = r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
CSC64 = os.path.join(FW, "csc.exe")
HAS_CSC = platform.system() == "Windows" and os.path.isfile(CSC64)
REFERENCES = (
    "System.Windows.Forms", "System.Drawing", "System.Web.Extensions", "System.Management",
    "System.IO.Compression", "System.IO.Compression.FileSystem",
)

with open(os.path.join(REPO_ROOT, "specs", "install-manifest.json"), "r", encoding="utf-8") as _fh:
    _MANIFEST = json.load(_fh)


def repo(*parts):
    return os.path.join(REPO_ROOT, *parts)


TRAY_SOURCES = [repo("MuseBridge", n) for n in _MANIFEST["tray_sources"]]
SHARED_SOURCES = [repo("MuseBridge", n) for n in _MANIFEST["setup_shared_sources"]]
ENGINE_SOURCES = SHARED_SOURCES + [
    repo("installer", n + ".cs") for n in ("BuildInfo", "UiStrings", "Preflight", "HandoffServer", "InstallEngine")
]
WIZARD_SOURCES = ENGINE_SOURCES + [repo("installer", "WizardForm.cs")]
MANIFEST = repo("MuseBridge", "MuseBridgeTray.manifest")  # asInvoker, so tests never ask for administrator rights


def icon_resources(prefix):
    """The embedded icons under the names the program looks for: MuseUnleashed or MuseBridgeTray."""
    return [
        (repo("assets", "muse-unleashed-icon.ico"), prefix + ".app-icon.ico"),
        (repo("assets", "muse-unleashed-icon.png"), prefix + ".app-icon.png"),
    ]


def compile_cs(out_exe, sources, main="", resources=(), target="exe"):
    """Compile with every warning treated as an error, like a careful reviewer would."""
    cmd = [CSC64, "/nologo", "/warn:4", "/warnaserror", "/target:" + target, "/codepage:65001",
           "/win32manifest:" + MANIFEST, "/out:" + out_exe]
    if main:
        cmd.append("/main:" + main)
    cmd += ["/resource:%s,%s" % r for r in resources]
    cmd += ["/reference:%s\\%s.dll" % (FW, n) for n in REFERENCES]
    res = subprocess.run(cmd + list(sources), capture_output=True, text=True, encoding="utf-8", errors="replace",
                         creationflags=NO_WIN, timeout=90)
    if res.returncode != 0 or res.stdout.strip():
        raise AssertionError("C# compile failed for %s:\n%s\n%s" % (os.path.basename(out_exe), res.stdout, res.stderr))
    return out_exe


def write_cs(path, source):
    with open(path, "w", encoding="utf-8-sig", newline="\n") as fh:
        fh.write(source)
    return path


def run_exe(args, timeout=60):
    return subprocess.run(args, capture_output=True, text=True, encoding="utf-8", errors="replace",
                          creationflags=NO_WIN, timeout=timeout)
