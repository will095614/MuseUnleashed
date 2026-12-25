# Installer Step Specification & Uninstall Guide (install-steps)

This document is the authoritative specification for the mechanical PC steps executed by **`MuseUnleashed-Setup.exe`** (and its console fallback **`scripts/install-fallback.bat`** / **`scripts/install-fallback.ps1`**). The single source of truth for step IDs, scheduled tasks, firewall rules, schema versions, and defaults is [specs/install-manifest.json](../specs/install-manifest.json) (automatically verified by `scripts/check-docs.py`).

## Most important verification rule

Every step verifies **actual system state** (running process, bound Tailscale IPv4 port, task `RunLevel`/`LogonType`/`Settings`, enabled firewall rules, isolated Jupyter config, strict ACLs, real kernel execution) — never exit codes alone. If any step fails, Setup stops immediately, rolls back from external backup on existing installs (or leaves new installs resumable; a later resume repeats the steps a rollback has undone), logs the masked detail to `%LOCALAPPDATA%\MuseUnleashed\install.log` and `<InstallRoot>\MuseBridge\Tray\install.log`, writes `<InstallRoot>\MuseBridge\Tray\install-report.json` (zero secrets), and presents the plain-language cause and fix.

**Crash-safe interruption recovery & fresh overwrite:** Setup writes a strictly secret-free checkpoint file atomically before and after every step at `%LOCALAPPDATA%\MuseUnleashed\setup-checkpoint.json` (mirrored to `<InstallRoot>\MuseBridge\Tray\install-journal.json` once `Tray\` exists). The checkpoint remains active through **Connect Your Muse** pairing (`phase = "handoff"`) and is cleared only after pairing finishes (or after non-pairing actions complete cleanly). If Setup is closed, crashes, or loses power at any point — including mid-install on a custom folder, mid-uninstall, or while waiting to pair with Muse — the next launch automatically detects the unfinished progress and offers clear choices (or removing the unfinished setup):

- **Continue where it stopped:** Re-verifies already-completed heavy steps (`payload`, `venv_jupyter`, locked `password` hash match without double-rotating passwords) and completes only the remaining steps, or jumps straight back to **Connect Your Muse** if PC setup already finished and on-disk runtime files are intact (otherwise downgrading back to repair automatically).
- **Reinstall from scratch:** Clears the stale interrupted state, lets the user re-choose Access Mode, Install Folder, Workspace Folder, Port, and Boot Task, confirms explicitly before overwriting, creates a fresh 36-char locked password, and keeps personal workspace files inside `SandboxDir` intact. Existing healthy installs also expose this option under **Advanced options** in the management menu.
- **Automatic existing-install health check & streamlined menu:** On the Welcome screen, users pick **English**, **Traditional Chinese**, or **Simplified Chinese** once for the rest of the wizard. When an existing install is found, Setup runs a non-blocking read-only `scripts/check-all.py --json` check in the background, displays a plain-language summary, marks the **Recommended** action without hijacking manual selections, and presents 4 main horizontal choices (**Update or Repair**, **Connect / Re-pair with Muse**, **Switch Mode**, **Uninstall**) plus **Advanced options** (**Reset Connection Password**, **Reinstall from scratch**, **Optional Google add-ons**).

**Mandatory ordering invariant:** Step 6 (`firewall`) MUST complete and verify all three Windows Firewall rules BEFORE Jupyter listens on port 8888.

## Supported platforms & pre-execution disclosures

- **Supported:** Windows 10 / Windows 11 **x64** personal PCs. **Arm64 and x86 are detected and blocked in `preflight`** before modifying the system.
- **Administrator privileges:** Required once during installation in both modes (to register firewall rules and scheduled tasks). In Sandbox mode, all scheduled tasks and runtime processes run **Limited** (non-elevated). When elevated under a different administrator account, Setup resolves the actual interactive desktop user (owner SID of `explorer.exe` in the same Windows session -> `ProfileList`) so paths and scheduled tasks belong to the interactive user.
- **Estimated footprint & network:** ~350 MB download, ~900 MB disk (1,500 MB free required). Official downloads only (`python.org`, `pkgs.tailscale.com`, PyPI) with Authenticode signature verification before running. Zero telemetry.
- **Official Meta Muse Windows app (`Facebook.Muse`):** Detected in `preflight` for **informational display only** (never blocks).

## Full mode vs Sandbox mode branch table

| Step / Component | Full Mode (Red) | Sandbox Mode (Blue) |
|---|---|---|
| Default install root | `C:\MuseUnleashed` | `%USERPROFILE%\MuseUnleashed` |
| Install-folder ACL | `SYSTEM` + `Administrators` (+ inherited `TrustedInstaller`) write; `Users` read/execute on install root, `Tray`, and `jupyter-env` ONLY; `MuseBridge\JupyterConfig` restricted to `SYSTEM`, `Administrators`, and installing user read-only (never `BUILTIN\Users`) | Installing user + `SYSTEM` + `Administrators` (+ inherited `TrustedInstaller`) across all 4 folders; no broad groups |
| Password file ACL | Installing user + `SYSTEM` + `Administrators` only (`inheritance:r`), re-applied after directory ACLs | Same; verified **outside** `SandboxDir` |
| Isolated `JupyterConfig` | Terminals off, token off, XSRF on, default root `C:\` (narrowable via `RootDir`) | Same + `SandboxContentsManager` blocking symlink & NTFS junction escape from `SandboxDir` |
| Scheduled tasks (`MuseBridge-Login`, `MuseBridge-Boot`, `MuseBridge-Watchdog`) | `-RunLevel Highest` (`S4U` for Boot/Watchdog; battery flags false; `PT0S`) | `-RunLevel Limited` (`S4U` for Boot/Watchdog; battery flags false; `PT0S`) |
| Runtime privilege check | Tray & Jupyter run elevated | Tray & Jupyter MUST run Limited; elevated process **fails closed** |
| Honest boundary | Full administrator kernel on personal PC | **Not a filesystem jail:** kernel runs as your signed-in Windows user; hard OS boundary is the non-elevated Limited token |

## Mechanical step specification (Steps 0–9)

### Step 0 (`preflight`): Preflight checks and informed consent

- **Checks:** Windows 10/11 x64, admin token, interactive user resolution, free disk >= 1,500 MB, path validation (rejects drive roots, `Windows`, `Program Files`, `ProgramData`, `C:\Users\Public`, profile root directly, and any `SandboxDir` containing `MuseBridge\Tray`, `MuseBridge\JupyterConfig`, or `MuseBridge\CommandLog`), official `Facebook.Muse` info check, existing `MuseUnleashed` or legacy `MuseForWindows` detection, active legacy `Seed-*` / `SeedJupyterTray` conflict detection, port 8888 owner check, Group Policy `ExecutionPolicy` check, and single-instance / Tray Fix mutex exclusion (`MuseUnleashedInstallerMutex` / `MuseBridgeFixMutex`).
- **Consent:** Displays the Informed Consent Summary and waits for explicit user continuation.
- **Closing a new folder first:** On many PCs every Windows account may change new folders under `C:\`, and Setup runs programs from `<InstallRoot>` as administrator. A new installation therefore refuses a folder that already holds files from another Windows account, and applies the strict ACL to `<InstallRoot>` before the first file goes in. Folders that Setup locks belong to `Administrators`, because an owner can always undo permissions.

### Step 1 (`python`): Native Python 3.11+ runtime

- Locates native non-Anaconda, non-Microsoft-Store-stub Python 3.11+.
- If absent, downloads the official installer from `https://www.python.org/ftp/python/3.12.10/python-3.12.10-amd64.exe` into a temporary folder that only administrators can change, verifies Authenticode signature (`Python Software Foundation`) before running silently headless (`InstallAllUsers=1` so the runtime is readable by the interactive desktop user even when Setup is elevated under a separate admin account), and logs the actual version.
- **Verification:** `python --version` succeeds (`>= 3.11`), base is not Anaconda/Miniconda, and `-m venv` works.

### Step 2 (`tailscale`): Tailscale client and Tailnet IP

- Locates `C:\Program Files\Tailscale\tailscale.exe`; if absent, downloads official MSI from `https://pkgs.tailscale.com/stable/tailscale-setup-latest-amd64.msi` into the same kind of closed folder, verifies Authenticode signature (`Tailscale Inc.`), and installs silently (`/qn /norestart`).
- Ensures `Tailscale` service is `auto` and running; applies `tailscale set --unattended=true` without modifying exit nodes, subnet routes, DNS, or enabling Funnel/Serve.
- A service that has only just started reports `NoState` or `Starting` first. Setup waits for it to settle, so nobody who is already signed in is asked again. If the PC was disconnected (`Stopped`), Setup runs plain `tailscale up`, which keeps all other settings.
- If `BackendState == NeedsLogin`, triggers user sign-in and waits until `Self.Online == true` and `tailscale ip -4` returns a `100.64.0.0/10` IPv4 address.
- **Verification:** Service running/auto, `BackendState == Running`, `Self.Online == true`, valid IPv4 in `100.64.0.0/10`.

### Step 3 (`venv_jupyter`): Isolated Python venv, JupyterLab, and isolated `JupyterConfig`

- Creates `<InstallRoot>\jupyter-env`, installs `jupyterlab` + `ipykernel` (the current releases at that moment; a later update keeps the installed versions), and registers `python3` kernelspec with `--prefix <InstallRoot>\jupyter-env`.
- Leaves a `python3` kernel that another Python registered for the user (`%APPDATA%\jupyter\kernels\python3`) alone. The app starts Jupyter with `JUPYTER_PREFER_ENV_PATH=1`, so the kernel in `jupyter-env` is used.
- Generates `<InstallRoot>\MuseBridge\JupyterConfig\jupyter_server_config.json` and `jupyter_server_config.py` using `build_jupyter_config.py` (`JUPYTER_CONFIG_DIR`, never polluting `%USERPROFILE%\.jupyter`): disables terminals (`terminals_enabled=False`), disables token auth (`token=""`), preserves XSRF/origin checks, wires `SandboxContentsManager` in Sandbox mode, and turns on the command history recorder (`command_log.py`).
- **Verification:** Venv `python.exe` and `jupyter.exe` answer, `kernelspec list --json` points inside `jupyter-env`, base prefix is not Anaconda/Miniconda, and isolated config passes verification.

### Step 4 (`password`): Locked 32+ character random Jupyter password

- On fresh install or explicit **Reset Connection Password**: generates a cryptographically random 36-character password (`RNGCryptoServiceProvider`), pipes it via **stdin** (never command-line arguments or environment variables) to `build_jupyter_config.py --password-stdin`, writes `<InstallRoot>\MuseBridge\Tray\jupyter-password.txt` with strict ACL (`inheritance:r`, installing user + `SYSTEM` + `Administrators` only), and writes schema v2 `<InstallRoot>\jupyter\config.json`.
- On **Update / Repair / Switch Mode / Migration**: preserves the existing password and hash (never silently regenerating a password and disconnecting cloud Muse). If `jupyter-password.txt` exists, verifies the hash matches and warns explicitly if a preserved legacy password is under 32 characters (not installer-locked, offering **Reset Connection Password**). If the user intentionally deleted PC-side `jupyter-password.txt` after handoff (or migrated from legacy `%USERPROFILE%\.jupyter\jupyter_server_config.json`), preserves/imports the existing password hash (`--preserve-hash` / `--import-hash-from`) without requiring plaintext.
- **Verification:** `build_jupyter_config.py --verify-password-file` confirms stored hash matches `jupyter-password.txt` when present, `password_file` is outside `SandboxDir`, and `MuseBridge\JupyterConfig` / `jupyter_server_config.json` deny broad-group read access.

### Step 5 (`tray_and_acl`): Tray deployment, settings v2, Start Menu shortcut, and strict ACLs

- Stops existing Tray/venv Jupyter safely while `watchdog_pause_until.txt` is active. Only programs that run from `jupyter-env` are stopped, not an editor that has one of its files open.
- Compiles all 10 Tray source files (`MuseBridgeTray.cs`, `TrayStrings.cs`, `TextMask.cs`, `WinTools.cs`, `UiTheme.cs`, `UiLayout.cs`, `UiControls.cs`, `CommandHistory.cs`, `PairingServer.cs`, `CompanionForm.cs`; `tray_sources` in the manifest) locally with `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (`/codepage:65001`, `/win32manifest:MuseBridgeTray.manifest` for sharp text at any display scale, `/win32icon`, embedded icon `/resource`s, and all 4 full `/reference:` paths). If `csc.exe` is missing, deploys the SHA-256-verified embedded precompiled `MuseBridgeTray.exe`.
- Writes/merges `<InstallRoot>\MuseBridge\Tray\MuseBridgeTray.settings.json` (`SchemaVersion: 2`, preserving custom keys, setting `UserProfile`, `Mode`, `SandboxDir`, `Port`, `HasBootTask`, `JupyterConfigDir`, `BuildCommit`, `Language`).
- Creates Start Menu shortcut `MuseUnleashed\Start MuseUnleashed.lnk` passing `--show` so manual launch opens the Companion App window directly (never in Startup; `MuseBridge-Login` runs without `--show` to stay silent in the tray; sets `SLDF_RUNAS_USER` in Full mode so manual launch elevates cleanly, and clears it in Sandbox mode so Sandbox never elevates) and removes legacy Desktop bats / Startup `MuseBridge.lnk`.
- Creates `MuseBridge\CommandLog` for the command history. The recorder writes nothing until this folder exists with its final permissions.
- Applies strict mode-aware NTFS ACLs across `<InstallRoot>`, `MuseBridge\Tray`, `MuseBridge\JupyterConfig` and `MuseBridge\CommandLog` (never granting `BUILTIN\Users` read access), and `jupyter-env`, and then re-applies strict non-inherited ACL on `jupyter-password.txt` (if present).
- **Verification:** `MuseBridgeTray.exe` exists, settings v2 parses cleanly, ACLs verified by `check-all.py`.

### Step 6 (`firewall`): Three inbound Windows Firewall rules

Created and verified **before** Jupyter starts listening:

- `MuseBridge-Allow-Tailnet` — Inbound TCP port `8888`, RemoteAddress `100.64.0.0/10`, `127.0.0.1`, Action `Allow`
- `MuseBridge-Block-LAN` — Inbound TCP port `8888`, RemoteAddress `10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, Action `Block`
- `MuseBridge-Block-Public` — Inbound TCP port `8888`, RemoteAddress `Any`, Action `Block`, Profile `Public` (Tailscale adapter uses Private profile; never apply Block-Public to all profiles)

### Step 7 (`scheduled_tasks`): Scheduled tasks (`Login`, `Boot`, `Watchdog`)

- `MuseBridge-Login` — `AtLogOn` (+30s delay), `Interactive`, `-RunLevel` matching `Mode`
- `MuseBridge-Boot` — `AtStartup`, `S4U`, `--headless`, `-RunLevel` matching `Mode` (omitted when `"HasBootTask": false`)
- `MuseBridge-Watchdog` — Every 1 minute indefinitely, `S4U`, `--watchdog`, `-RunLevel` matching `Mode`
- All tasks set `-AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)` (`DisallowStartIfOnBatteries=False`, `StopIfGoingOnBatteries=False`, `ExecutionTimeLimit=PT0S`).
- **Verification:** Every required task exists and matches expected `RunLevel`, `LogonType`, and `-Settings`.

### Step 8 (`verify_bridge`): Start bridge and run `check-all.py` + Hidden-window audit

- Starts Tray via `schtasks /run /tn "MuseBridge-Login"` (ensuring Sandbox mode launches non-elevated `Limited`, never inheriting installer admin privileges).
- Waits for Jupyter `/login` on `<tailscale-ipv4>:8888` and runs `scripts/check-all.py --install-root <InstallRoot> --json` (checking Tailscale, Jupyter login or Windows hash+`/login` check if PC plaintext was intentionally removed + IPv4-only/no-IPv6 bind + isolated config, Tray + process privilege + tasks + firewall + venv + kernelspec + strict folder/`JupyterConfig`/password ACLs + heartbeat, Kernels, pack-aware optional CLI channel = `SKIP` before pack choice, and Hidden-window audit).
- On failure: rolls back backed-up files, ACLs, Start Menu shortcut, firewall rules, and scheduled tasks from external backup on updates/migrations and prints plain-language cause + next step.

### Step 9 (`cloud_handoff`): Core Cloud Handoff & Tailscale key expiry

- PC status (`[PASS]`) and Cloud status (`Waiting...`) are shown separately.
- Primary: one-time PC-approved Tailnet pairing listener (`PairingServer.cs` on `<tailscale-ip>:8887` with temporary `MuseBridge-Handoff-Temp` rule removed in `finally`), password-free trigger sentence, mutual 6-character code, single release on PC **Approve** click (anti-replay HTTP 410).
- Fallback: user attaches restricted-ACL `jupyter-password.txt` directly in Muse chat (never pastes password text).
- Muse verifies live `driver.py` login + `kernel.py` execution and disables Tailscale 180-day key expiry on both PC and Muse VM in the cloud browser (confirming the user's Tailscale identity provider first).

## Fallback installation & local self-build

If Windows SmartScreen or local policy blocks the unsigned GitHub Release `.exe` (**never disable Defender, SmartScreen, or Group Policy**):

- **Build locally from source:** Run `.\scripts\build-installer.ps1` in PowerShell (uses Windows' built-in `csc.exe`, outputs `dist\MuseUnleashed-Setup.exe`, `SHA256SUMS.txt`, `build-info.json`).
- **Fallback console installer:** Run `scripts\install-fallback.bat` as Administrator. It invokes `scripts/install-fallback.ps1` without `-ExecutionPolicy Bypass`, executing the same mechanical security invariants (interactive-user resolution, path validation, isolated `JupyterConfig`, locked 36-char password, strict ACLs, firewall before Jupyter, tasks, Start Menu shortcut, `check-all.py`), with console prompts instead of WinForms GUI and file-attachment handoff. If Windows ExecutionPolicy or Group Policy (`MachinePolicy`/`UserPolicy`) restricts PowerShell scripts, it stops cleanly and reports the policy block without bypassing it.

## Failure notes & boundaries

- **Port 8888 occupied:** Setup reports the owning PID and process name and never kills an unknown process. Changing the port requires updating Tray `Port`, all 3 firewall rules, and both PC and cloud `config.json` together.
- **Pre-login Boot boundaries:** BitLocker pre-boot PIN waits for user entry before Windows boots; S4U pre-login tasks cannot access network shares or EFS/DPAPI-encrypted files until sign-in. Test pre-login boot with **Restart** (not Shut down + power on, since Windows Fast Startup can skip full startup triggers).
- **Non-ASCII / OneDrive paths / Controlled Folder Access:** Avoid synced folders (OneDrive/Dropbox) for `<InstallRoot>` and `jupyter-password.txt`; if antivirus Controlled Folder Access blocks writes, allow only the verified binary or install to a non-protected folder — never disable Defender globally.

---

## Uninstall

### Recommended: Re-run `MuseUnleashed-Setup.exe` -> **Uninstall**

The installer executes the exact ordered cleanup below (or run `scripts\install-fallback.bat -Uninstall` as Administrator, or execute manually in an **administrator PowerShell**):

1. **Delete scheduled tasks FIRST** (never stop Tray before deleting tasks, or Watchdog will relaunch it within 1 minute):
   ```powershell
   schtasks /delete /tn "MuseBridge-Login" /f
   schtasks /delete /tn "MuseBridge-Boot" /f
   schtasks /delete /tn "MuseBridge-Watchdog" /f
   ```
2. **Stop Tray and venv Jupyter processes:**
   ```powershell
   Get-Process -Name "MuseBridgeTray" -ErrorAction SilentlyContinue | Stop-Process -Force
   Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -like '*\jupyter-env\*' -or ($_.Name -like 'python*' -and $_.CommandLine -like '*\jupyter-env\*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
   ```
3. **Delete all firewall rules (including any temp handoff rule):**
   ```powershell
   Remove-NetFirewallRule -DisplayName "MuseBridge-Allow-Tailnet" -ErrorAction SilentlyContinue
   Remove-NetFirewallRule -DisplayName "MuseBridge-Block-LAN" -ErrorAction SilentlyContinue
   Remove-NetFirewallRule -DisplayName "MuseBridge-Block-Public" -ErrorAction SilentlyContinue
   Remove-NetFirewallRule -DisplayName "MuseBridge-Handoff-Temp" -ErrorAction SilentlyContinue
   ```
4. **Remove Start Menu shortcut & legacy launchers:**
   ```powershell
   Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\MuseUnleashed" -Recurse -Force -ErrorAction SilentlyContinue
   Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\MuseBridge.lnk" -Force -ErrorAction SilentlyContinue
   foreach ($n in "Start MuseBridge.bat","啟動 MuseBridge.bat") { Remove-Item (Join-Path ([Environment]::GetFolderPath("Desktop")) $n) -Force -ErrorAction SilentlyContinue }
   ```
5. **Optional local data cleanup (default: SandboxDir workspace files and external backups are KEPT unless explicitly selected):**
   - Runtime folders: `<InstallRoot>\MuseBridge\Tray`, `<InstallRoot>\MuseBridge\JupyterConfig`, `<InstallRoot>\MuseBridge\CommandLog`, `<InstallRoot>\jupyter-env`, `<InstallRoot>\jupyter\config.json`
   - The wizard also deletes the connection password file. Repository documents and source files stay in `<InstallRoot>`; delete that folder yourself for a complete removal.
   - Optional (ask/opt-in only): `<InstallRoot>\workspace` (`SandboxDir`), external `<InstallRoot>-backup-*` folders, or the entire `<InstallRoot>` folder.

### Complete removal accounting (items NOT automatically deleted by PC uninstall)

Be transparent — uninstalling on the PC leaves these external/cloud items intact until you remove them yourself:

- **Muse cloud workspace copies:** `jupyter/config.json`, `jupyter-password.txt`, `install-state.json`, `models.md`, and repo `skills/` copies.
- **Tailscale admin console:** Uninstalling locally does not remove your PC's machine entry from `https://login.tailscale.com/admin/machines`.
- **System Python & Tailscale client:** Kept by default because other tools on your PC may depend on them.
- **External credentials & cloud sessions (if optional packs were used):** Local optional CLI OAuth credentials, cloud browser login cookies/sessions, and any custom System instructions previously saved inside cloud browser local storage (see [docs/google-pack/README.md](google-pack/README.md) for optional Google Pack details).
- **Official Meta Muse Windows desktop app (`Facebook.Muse`):** Completely unaffected by installing or uninstalling MuseUnleashed.
