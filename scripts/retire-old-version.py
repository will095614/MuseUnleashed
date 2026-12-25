#!/usr/bin/env python3
"""Put away what the older MuseForWindows left behind, after the new version is known to work.

Setup and install-fallback.ps1 run this as the last step of an upgrade. It knows two states of the older
project, 2026-12-23 and 2026-12-25, and every place on the PC that they used:

  install folder            retired docs, skills, scripts, RunLocalMuse.bat, a .git folder of the older project
  MuseBridge\\Tray           jupyter-home (settings and password), command-log, pairing file, state files
  jupyter-env               the hook that loads the old command recorder in every kernel
  %USERPROFILE%\\.jupyter    2026-12-23 only: the password, in a file that the user's own Jupyter may share
  %APPDATA%\\jupyter\\runtime  2026-12-23 only: notes about servers that no longer run

Nothing of value is deleted: files move into "old-version" in the backup folder. Files that are not listed
here belong to the user and stay. The password in .jupyter is removed only when everything says that the
older project put it there; when that cannot be told, it stays as it is.
"""
import argparse
import glob
import json
import os
import shutil
import sys

try:
    import winreg
except ImportError:  # Not Windows
    winreg = None

ITEMS = r"""
MuseBridge/Tray/jupyter-home MuseBridge/Tray/command-log MuseBridge/Tray/heartbeat.txt MuseBridge/Tray/watchdog_hb_state.txt
jupyter/.muse-kernels jupyter/muse_command_log.py scripts/bridge-gate.py scripts/pair.ps1
RunLocalMuse.bat COMPARISON.md wmi-task-status.json skills/fix-bridge/SKILL.md skills/fix-bridge/skill.yaml
docs/bridge-changes.md docs/call-agy.md docs/call-gemini-web.md docs/design.md docs/desktop-automation.md docs/local-work.md
docs/quota-routing.md docs/google/accounts.md docs/google/desktop-automation.md docs/google/optional-skills.md docs/google/routing.md
docs/images/architecture.png docs/images/getting-started.png docs/images/how-it-works.png
""".split()
HOOK = "jupyter-env/etc/ipython/ipython_kernel_config.py"
HOOK_MARK = "# Written by MuseForWindows"
# Only made to be sent to Muse once; it holds the password as plain text.
PAIRING_FILES = ("muse-pairing-password.json", ".pairing-password-*")
PASSWORD_PLACES = (("IdentityProvider", "hashed_password"), ("PasswordIdentityProvider", "hashed_password"),
                   ("ServerApp", "password"), ("NotebookApp", "password"))
SETTINGS_NAME = "jupyter_server_config.json"
JUPYTER_PROGRAMS = ("jupyter.exe", "jupyter-lab.exe", "jupyter-notebook.exe", "jupyter-server.exe")


def read_json(path):
    try:
        with open(path, encoding="utf-8-sig") as fh:
            data = json.load(fh)
        return data if isinstance(data, dict) else {}
    except (OSError, ValueError):
        return {}


def read_start(path, size=4096):
    try:
        with open(path, encoding="utf-8", errors="replace") as fh:
            return fh.read(size)
    except OSError:
        return ""


def inside(path, folder):
    path, folder = (os.path.normcase(os.path.abspath(p)).rstrip("\\/") for p in (path, folder))
    return path.startswith(folder + os.sep)


def created(path):
    st = os.stat(path)
    return getattr(st, "st_birthtime", st.st_ctime)  # Older Python versions call it st_ctime on Windows.


def password_hashes(settings):
    found = set()
    for section, key in PASSWORD_PLACES:
        value = settings.get(section)
        if isinstance(value, dict) and isinstance(value.get(key), str) and value[key]:
            found.add(value[key])
    return found


# ---------- Does the user have a Jupyter of their own? ----------

def registered_pythons(sid):
    """Folders of the Python versions that are installed for everybody or for this user."""
    folders = []
    if winreg is None:
        return folders
    for hive, base in ((winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\Python"), (winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\WOW6432Node\Python"),
                       (winreg.HKEY_USERS, sid + r"\SOFTWARE\Python")):
        if hive == winreg.HKEY_USERS and not sid:
            continue
        for company in subkeys(hive, base):
            for tag in subkeys(hive, base + "\\" + company):
                try:
                    folders.append(winreg.QueryValue(hive, "\\".join((base, company, tag, "InstallPath"))))
                except OSError:
                    pass
    return [f for f in folders if f]


def subkeys(hive, path):
    try:
        with winreg.OpenKey(hive, path) as key:
            return [winreg.EnumKey(key, i) for i in range(winreg.QueryInfoKey(key)[0])]
    except OSError:
        return []


def pythons_in_profile(profile):
    """Folders where a user usually has Python environments and Python programs."""
    roaming, local = os.path.join(profile, "AppData", "Roaming"), os.path.join(profile, "AppData", "Local")
    folders = [line.strip() for line in read_start(os.path.join(profile, ".conda", "environments.txt"), 1 << 20).splitlines() if line.strip()]
    for name in ("anaconda3", "miniconda3", "miniforge3", "mambaforge"):
        folders += [os.path.join(profile, name), os.path.join(local, name), os.path.join(os.environ.get("ProgramData", r"C:\ProgramData"), name)]
    for pattern in ((roaming, "Python", "Python3*"), (local, "Programs", "Python", "Python3*"), (profile, "pipx", "venvs", "*"),
                    (local, "pipx", "pipx", "venvs", "*"), (roaming, "uv", "tools", "*"), (profile, ".virtualenvs", "*")):
        folders += glob.glob(os.path.join(glob.escape(pattern[0]), *pattern[1:]))
    return folders


def other_jupyter(profile, folders, install_root):
    """A sign that the user has a Jupyter besides ours, or ""."""
    for folder in folders:
        for sub in ("Scripts", "bin", ""):
            for name in JUPYTER_PROGRAMS:
                program = os.path.join(folder, sub, name)
                if os.path.isfile(program) and not inside(program, install_root):
                    return program
    for path in (os.path.join(profile, ".local", "bin", "jupyter.exe"), os.path.join(profile, ".local", "bin", "jupyter-lab.exe"),
                 os.path.join(profile, "AppData", "Roaming", "jupyterlab-desktop"), os.path.join(profile, "AppData", "Local", "Programs", "JupyterLab"),
                 os.path.join(profile, "AppData", "Roaming", "jupyter", "kernels"), os.path.join(profile, "AppData", "Roaming", "jupyter", "python3-kernelspec.bak")):
        if os.path.isfile(path) or (os.path.isdir(path) and os.listdir(path)):
            return path
    return ""


def reason_to_keep_password(profile, install_root, folders):
    """Why the password in .jupyter may be the user's own, or "" when the older project must have set it."""
    shared = os.path.join(profile, ".jupyter")
    if os.path.normcase(os.path.realpath(os.path.join(shared, SETTINGS_NAME))) != os.path.normcase(
            os.path.join(os.path.realpath(profile), ".jupyter", SETTINGS_NAME)):
        return "it is a link to another place"
    try:
        # The instructions of the older project create jupyter-env first and set the password after that.
        installed = created(os.path.join(install_root, "jupyter-env", "pyvenv.cfg"))
        if min(created(shared), created(os.path.join(shared, SETTINGS_NAME))) < installed:
            return "it is older than this installation"
        others = [n for n in os.listdir(shared) if n.lower() not in (SETTINGS_NAME, "migrated", "lab")]
    except OSError as e:
        return "its age is unknown (%s)" % e
    if others:
        return "there are other Jupyter settings next to it: %s" % ", ".join(sorted(others)[:5])
    found = other_jupyter(profile, folders, install_root)
    return "there is another Jupyter on this PC: %s" % found if found else ""


# ---------- Putting away ----------

class Retirement:
    def __init__(self, install_root, backup, profile, sid, log=print):
        self.root, self.backup, self.profile, self.sid, self.log = install_root, backup, profile, sid, log
        self.keep = os.path.join(backup, "old-version")
        self.moved = []

    def put_away(self, rel):
        source, target = os.path.join(self.root, *rel.split("/")), os.path.join(self.keep, *rel.split("/"))
        if not os.path.lexists(source):
            return
        try:
            os.makedirs(os.path.dirname(target), exist_ok=True)
            shutil.move(source, target)
            self.moved.append(rel)
            parent = os.path.dirname(source)
            while inside(parent, self.root) and not os.listdir(parent):
                os.rmdir(parent)
                parent = os.path.dirname(parent)
        except OSError as e:
            self.log("could not move %s: %s" % (rel, e))

    def install_folder(self):
        for rel in ITEMS:
            self.put_away(rel)
        if read_start(os.path.join(self.root, *HOOK.split("/"))).startswith(HOOK_MARK):
            self.put_away(HOOK)
        # With it, "git pull" in this folder would bring the older version back.
        if "/museforwindows" in read_start(os.path.join(self.root, ".git", "config")).lower():
            self.put_away(".git")
        tray = os.path.join(self.root, "MuseBridge", "Tray")
        for pattern in PAIRING_FILES:
            for path in glob.glob(os.path.join(glob.escape(tray), pattern)):
                try:
                    os.remove(path)
                    self.log("deleted the pairing file with the password")
                except OSError as e:
                    self.log("could not delete %s: %s" % (path, e))
        # A password file at another place inside our folder. One outside belongs to the user.
        old = read_json(os.path.join(self.backup, "jupyter", "config.json")).get("password_file")
        old = os.path.expandvars(old.strip()) if isinstance(old, str) else ""
        if os.path.isabs(old) and os.path.isfile(old) and not inside(old, os.path.join(self.root, "workspace")) and inside(old, self.root):
            rel = os.path.relpath(old, self.root).replace("\\", "/")
            if rel.lower() != "musebridge/tray/jupyter-password.txt":
                self.put_away(rel)

    def shared_password(self):
        """2026-12-23: take the bridge's password out of the user's .jupyter folder, and nothing else."""
        path = os.path.join(self.profile, ".jupyter", SETTINGS_NAME)
        settings = read_json(path)
        ours = password_hashes(read_json(os.path.join(self.root, "MuseBridge", "JupyterConfig", SETTINGS_NAME)))
        if not password_hashes(settings) & ours:
            return  # No password there, or another one than the one that was taken over.
        reason = reason_to_keep_password(self.profile, self.root, registered_pythons(self.sid) + pythons_in_profile(self.profile))
        if reason:
            self.log("left the password in %s, because %s" % (path, reason))
            return
        copy = os.path.join(self.keep, "user-jupyter", SETTINGS_NAME)
        try:
            os.makedirs(os.path.dirname(copy), exist_ok=True)
            shutil.copyfile(path, copy)
            for section, key in PASSWORD_PLACES:
                if isinstance(settings.get(section), dict) and settings[section].get(key) in ours:
                    del settings[section][key]
                    if not settings[section]:
                        del settings[section]
            if settings:
                with open(path, "w", encoding="utf-8", newline="\n") as fh:  # In place, so the file keeps its owner.
                    json.dump(settings, fh, indent=2, ensure_ascii=False)
                    fh.write("\n")
            else:
                os.remove(path)
            self.moved.append("password in .jupyter")
        except OSError as e:
            self.log("could not take the password out of %s: %s" % (path, e))

    def server_notes(self):
        """2026-12-23: Jupyter's notes about servers of this folder that have ended."""
        runtime = os.path.join(self.profile, "AppData", "Roaming", "jupyter", "runtime")
        old = read_json(os.path.join(self.backup, "MuseBridge", "Tray", "MuseBridgeTray.settings.json"))
        roots = {os.path.normcase(os.path.normpath(r)) for r in (old.get("SandboxDir"), old.get("RootDir"), self.root) if isinstance(r, str) and r.strip()}
        host = read_json(os.path.join(self.backup, "jupyter", "config.json")).get("host")
        for path in glob.glob(os.path.join(glob.escape(runtime), "jpserver-*.json")):
            note = read_json(path)
            root = note.get("root_dir")
            ours = isinstance(root, str) and os.path.normcase(os.path.normpath(root)) in roots or (host and note.get("hostname") == host)
            if not ours:
                continue
            for name in (path, path[:-len(".json")] + "-open.html"):
                try:
                    os.remove(name)
                    self.moved.append(os.path.basename(name))
                except OSError:
                    pass

    def run(self):
        self.install_folder()
        if self.profile:
            self.shared_password()
            self.server_notes()
        if self.moved:
            self.log("put away %d item(s) of the older version, see %s" % (len(self.moved), self.keep))


def main():
    parser = argparse.ArgumentParser(description="Put away what the older version left behind.")
    parser.add_argument("--install-root", required=True)
    parser.add_argument("--backup", required=True, help="Existing backup folder outside of the install folder.")
    parser.add_argument("--user-profile", default="")
    parser.add_argument("--user-sid", default="")
    args = parser.parse_args()
    root, backup = os.path.abspath(args.install_root), os.path.abspath(args.backup)
    if not os.path.isfile(os.path.join(root, "MuseBridge", "JupyterConfig", SETTINGS_NAME)):
        parser.error("the new version is not installed in %s" % root)
    if not os.path.isdir(backup) or inside(backup, root) or os.path.normcase(backup) == os.path.normcase(root):
        parser.error("--backup must be an existing folder outside of the install folder")
    Retirement(root, backup, args.user_profile, args.user_sid).run()


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    main()
