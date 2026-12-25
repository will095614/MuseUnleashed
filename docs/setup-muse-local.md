# Setup and Local Operations Guide (setup-muse-local)

This guide covers the **MuseUnleashed** installer-first setup workflow, Core Cloud Handoff, legacy `MuseForWindows` migration (Part 1), and post-install daily operations & maintenance (Part 2). Detailed internal mechanical step specs and the full Uninstall checklist live in [docs/install-steps.md](install-steps.md) (backed by `specs/install-manifest.json`).

**Reporting to the user:** Follow this guide strictly without reciting it. Tell the user only what happened, what it means for them, and what they need to decide next in plain language — no rule citations and no internal evidence (hashes, filenames, PIDs, exit codes, log tails) unless asked.

---

## Part 1: Installation, Core Cloud Handoff, and Migration

### Single-folder local layout

All PC files live inside **one** top-level folder (`C:\MuseUnleashed` for Full mode, `%USERPROFILE%\MuseUnleashed` for Sandbox mode; legacy `C:\MuseForWindows` or `%USERPROFILE%\MuseForWindows` installs stay in place during migration):

- `<InstallRoot>\MuseBridge\` — Tray C# source (`tray_sources` in [specs/install-manifest.json](../specs/install-manifest.json)), offline tutorial (`MuseBridge-Tutorial.html`), `build-commit.txt`.
- `<InstallRoot>\MuseBridge\Tray\` — Gitignored Tray runtime (`MuseBridgeTray.exe`, `MuseBridgeTray.settings.json`, `install-state.json`, `install-report.json`, `jupyter-password.txt`, rotating logs `tray.log`/`jupyter.log`/`watchdog.log`/`headless.log`/`fix.log`/`install.log`, `heartbeat-*.txt`, `failure_budget.json`, `user_stopped.flag`, `runtime\`).
- `<InstallRoot>\MuseBridge\JupyterConfig\` — Isolated `JUPYTER_CONFIG_DIR` (`sandbox_contents.py`, `command_log.py`, `text_mask.py`, `build_jupyter_config.py`, and gitignored generated `jupyter_server_config.json` / `jupyter_server_config.py`; never touches `%USERPROFILE%\.jupyter`).
- `<InstallRoot>\MuseBridge\CommandLog\` — Gitignored command history (`commands*.jsonl`, `recorder-status.json`), closed to other Windows accounts.
- `<InstallRoot>\jupyter-env\` — Gitignored isolated Python venv and JupyterLab (`Scripts\python.exe`, `Scripts\jupyter.exe`, `share\jupyter\kernels\python3`).
- `<InstallRoot>\jupyter\config.json` — Gitignored local connection config (schema v2).
- `<InstallRoot>\workspace\` — Gitignored default `SandboxDir` in Sandbox mode.
- Start Menu shortcut: `%APPDATA%\Microsoft\Windows\Start Menu\Programs\MuseUnleashed\Start MuseUnleashed.lnk` (manual start entry after Tray Exit; never placed in Startup).

### Step-by-step installation order (Google Pack asked last)

> **When the user pastes only the repository URL in Muse chat (before `(pair ...)`):** Keep your reply brief (**2–4 plain sentences**): confirm you are ready, advise them to follow the on-screen Setup Wizard (`MuseUnleashed-Setup.exe`), and explicitly tell them you will wait here for them to paste the pairing message when Setup reaches **"Connect Your Muse"** (or any error message if stuck). Do **not** dump a long list of manual installation steps.

1. **Preflight & Informed Consent (automatic, read-only):** User runs `MuseUnleashed-Setup.exe` (verified against `SHA256SUMS.txt` / `build-info.json`; fallback: `scripts/install-fallback.bat`). Setup checks Windows x64 (blocks Arm64/x86), administrator token, actual interactive user profile (even when elevated via another admin account), official Meta Muse app (`Facebook.Muse` — informational only, never blocks), port 8888, disk space (~350 MB download / ~900 MB disk), path safety, legacy `MuseForWindows` / `Seed-*` installs, and Group Policy. Page 0 also displays the repository URL (`https://github.com/will095614/MuseUnleashed`) with a Copy URL button so the user can share it with Muse smoothly. User reviews Informed Consent and clicks **Continue**.
2. **Choose Mode & Paths (new install):** User explicitly chooses **Full mode** (red: `Highest` tasks, elevated kernel, default root `C:\`, ACL write restricted to `SYSTEM` + `Administrators`) or **Sandbox mode** (blue: `Limited` tasks, non-elevated kernel, Jupyter file browser locked to `SandboxDir` with symlink/junction guard, ACL write restricted to installing user + `SYSTEM` + `Administrators`). Setup never picks a mode on the user's behalf. Setup validates that `SandboxDir` does not contain `MuseBridge\Tray`, `MuseBridge\JupyterConfig`, or `MuseBridge\CommandLog`.
3. **Mechanical Install & Verification (Steps 1–8 in [docs/install-steps.md](install-steps.md)):** Setup automatically deploys verified payload files, ensures native Python 3.11+ and Tailscale (checking official Authenticode signatures before executing downloads), builds `jupyter-env` and isolated `MuseBridge\JupyterConfig`, generates a **locked 32+ character random password**, deploys `MuseBridgeTray.exe` (local `csc.exe` compile with SHA-256 verified embedded fallback), creates the 3 firewall rules **before** Jupyter listens, creates the 3 scheduled tasks, starts Tray via `MuseBridge-Login`, and verifies everything with `scripts/check-all.py --json` + Hidden-window audit.
4. **Core Cloud Handoff (required core step — works from desktop, web, or phone):**
   - **Primary (PC-approved one-time Tailnet pairing):** Setup opens a temporary Tailnet-only HTTP listener on `<tailscale-ip>:8887` (with a temporary `MuseBridge-Handoff-Temp` firewall rule removed unconditionally in `finally`) and shows a **password-free** trigger sentence. The user pastes that sentence into Muse chat. Muse runs `python jupyter/handoff.py claim ...`, displays the mutual **6-character verification code**, PC name, and mode in chat, and waits for the user to match the code and click **Approve & Connect Once** on the PC. The password is released once, replay attempts get HTTP 410, and `handoff.py` saves cloud `jupyter-password.txt` (`0600`), `config.json` (v2), and `install-state.json` (v1), then tests live `driver.py` login and a minimal `kernel.py` call.
   - **Fallback (restricted-ACL password file attachment):** If Tailnet ACLs block the temporary pairing port, the user clicks **Open Password File Folder** in Setup and uploads `jupyter-password.txt` directly as a file attachment in Muse chat (NEVER paste the password as text!), then shares Tailscale IP, port `8888`, and mode. Muse runs `python jupyter/handoff.py import-file ...`.
   - **Disable Tailscale 180-day key expiry (core closing step):** Muse confirms the user's Tailscale identity provider (do not assume Google!), signs into `https://login.tailscale.com/admin/machines` in the cloud browser (chat password card + user 2FA), and disables key expiry on BOTH the Windows PC and Muse cloud VM.
   - On Muse's cloud VM, ensure `websocket-client` is installed (`pip install websocket-client`) so `jupyter/kernel.py` can connect.
5. **Optional Google Pack (asked ONCE by Muse in chat after Core Cloud Handoff succeeds):**
   - Muse checks `google_pack_asked` in cloud `install-state.json`. If `false`, Muse asks once whether the user wants the optional Google Pack and which optional channels to enable (see [docs/google-pack/README.md](google-pack/README.md)).
   - Muse writes the decision to cloud `install-state.json` and syncs it to `<InstallRoot>\MuseBridge\Tray\install-state.json` on the PC.
   - If the user declines, setup finishes cleanly and Muse never asks again. If they opt in, Muse initializes only the selected optional channels documented in [docs/google-pack/README.md](google-pack/README.md).

### Migrating from an older `MuseForWindows` install

Running `MuseUnleashed-Setup.exe` on a PC with `MuseForWindows` finds it by its scheduled task or in `C:\MuseForWindows` / `%USERPROFILE%\MuseForWindows`, whatever the folder is called. An installation whose `MuseBridgeTray.settings.json` has no `SchemaVersion` is the older project. Two states of it are supported and tested (`tests/test_upgrade_from_museforwindows.py`): the one of 2026-12-23, and the one of 2026-12-25 with its own command log and pairing script. **Update or Repair** then:

- Keeps the existing install folder in place (does **not** move or rename it).
- Creates an external timestamped backup (`<InstallRoot>-backup-<YYYYMMDD-HHMMSS>`) before making changes. If the upgrade fails, the older version is restored and goes on working with its own files.
- Keeps `Mode` (missing means `"full"`), `SandboxDir`, `RootDir`, `Port`, `HasBootTask`, and custom settings keys.
- Keeps the password that Muse already uses. The hash comes from `MuseBridge\Tray\jupyter-home\config` (2026-12-25) or else from the user's `.jupyter` folder (2026-12-23), in the order the older version used itself. The user's own Jupyter settings are only read. A `jupyter-password.txt` that no longer matches stays in the backup only; one kept in another folder is found through `jupyter\config.json`. A short password is kept too, and Setup offers **Reset Connection Password**.
- Adds isolated `MuseBridge\JupyterConfig` and `MuseBridge\CommandLog`, the **MuseUnleashed Companion App**, and the Start Menu `Start MuseUnleashed` shortcut, and replaces the scheduled tasks and firewall rules, which have the same names.
- After everything works, moves what only the older version used into `old-version` in the backup folder: `RunLocalMuse.bat`, `jupyter-home`, the old command recorder and its log, `pair.ps1`, `bridge-gate.py`, retired docs, `skills/fix-bridge`, and a `.git` folder that belongs to `MuseForWindows` (with it, `git pull` would bring the older version back). It deletes `muse-pairing-password.json`, old Desktop launchers, and the Startup `MuseBridge.lnk`. Files that the user added stay.
- Takes the bridge's password out of the user's `.jupyter\jupyter_server_config.json` (2026-12-23) only when it surely came from the older project: it is the password that was taken over, the file is newer than `jupyter-env`, there are no other Jupyter settings files next to it, and no other Jupyter is found (registered Pythons, conda, pip, pipx, uv, JupyterLab Desktop, own kernels). Other settings in the same file stay, a copy goes into the backup, and the folder is never deleted. In every case of doubt nothing there is touched, and `install.log` says why. It also removes Jupyter's notes about its own ended servers in `%APPDATA%\jupyter\runtime`.
- `scripts/retire-old-version.py` holds these rules; Setup and `install-fallback.ps1` both use it as the last step.
- Does not touch Muse's cloud workspace. Muse stays connected, but still follows the older project's instructions, so the last page of Setup asks the user to give Muse the link to this repository. Then run `update-all` there; never update such a workspace from the `MuseForWindows` repository again.
- If active legacy `Seed-*` scheduled tasks or `SeedJupyterTray` occupy port 8888, Setup stops and reports the conflict without silently killing legacy processes.

---

## Part 2: Daily Local Operations & Maintenance

All everyday local PC work follows [skills/muse-pc/SKILL.md](../skills/muse-pc/SKILL.md) and [docs/jupyter.md](jupyter.md).

### Everyday Tray Companion App & logs

- **Opening the Companion App:** Click or double-click the Tray icon (or launch Start Menu -> **Start MuseUnleashed** while already running) to open the 6-tab fixed-size **MuseUnleashed Companion App** (Overview, Command History, Check & Repair, Connect Muse, Logs, Guide & About). Closing the window (`X` or `Esc`) only hides it back to the system tray and never stops Jupyter or Tailscale.
- **Command History:** Open the **Command History** tab to see the exact code Muse ran on this PC, with time and result. Search it, copy one entry, or clear the list. Output is not recorded, and recognizable passwords and keys are masked. If the tab says that commands are not being recorded, use the button it offers (usually **Restart Jupyter**). See [docs/tray.md](tray.md) and [docs/jupyter.md](jupyter.md).
- **Check & Repair (Fix bridge):** Open the **Check & Repair** tab (or right-click Tray -> **Check & Repair**) to view the 6-segment health results (`scripts/check-all.py` + Hidden-window audit), repair broken stages safely, copy a secret-free diagnostic report, or manually clean excess idle kernels (keeping newest 5, never touching busy/starting/connected kernels, showing count & process-kill confirmation first). See [docs/tray.md](tray.md) for the exact scope table.
- **Connect / Re-pair without resetting password:** Open the Companion App's **Connect Muse** tab (or re-run `MuseUnleashed-Setup.exe` -> **Connect / Re-pair with Muse**) to start a one-time pairing session using the existing password without rotating it, open the password file folder, or copy the 3-line persistent Muse instructions.
- **Logs:** Open the **Logs** tab to search, filter, and copy secret-masked tails of `tray.log`, `jupyter.log`, `watchdog.log`, `headless.log`, `fix.log`, and `install.log`. Log folder: `<InstallRoot>\MuseBridge\Tray\` (installer primary log: `%LOCALAPPDATA%\MuseUnleashed\install.log`).
- **Exit and restarting after Exit:** Click **Stop & Exit** in **Guide & About** (or right-click Tray -> **Exit (stop Jupyter & Tailscale)**) — prompts for confirmation, stops Jupyter, writes `user_stopped.flag`, and runs `tailscale down` (disconnecting the whole PC from Tailscale). Watchdog and Check & Repair do **not** override `user_stopped.flag` during this boot. **After rebooting**, `MuseBridge-Boot` / `MuseBridge-Login` automatically clear `user_stopped.flag` and bring the bridge back. To restart manually before rebooting, open Start Menu -> **Start MuseUnleashed** or re-run `MuseUnleashed-Setup.exe`.

### Switching modes (`full` <-> `sandbox`)

Re-run `MuseUnleashed-Setup.exe` on the Windows PC and choose **Switch Mode**:

1. Setup checks for active/busy kernels and backs up the current install externally before changing anything.
2. Preserves your existing Jupyter password and all files inside `SandboxDir`.
3. Updates `MuseBridgeTray.settings.json`, regenerates isolated `MuseBridge\JupyterConfig` (enabling/disabling `SandboxContentsManager`), re-applies strict mode-aware install-folder ACLs, updates all scheduled tasks to `Highest` (full) or `Limited` (sandbox), restarts Tray via `MuseBridge-Login` so running process privileges match the new mode, and verifies with `scripts/check-all.py`.
4. Update `"mode"` in cloud `install-state.json` / `config.json` to match.

### Rotating the locked Jupyter password

Daily Tray UI does not allow changing the password. The **only** way to change it is:

1. Re-run `MuseUnleashed-Setup.exe` on the Windows PC and choose **Advanced options** -> **Reset Connection Password**.
2. Setup backs up the current config externally, generates a new 32+ character random password, updates both isolated `jupyter_server_config.json` and restricted-ACL `jupyter-password.txt` atomically, verifies the hash matches, and restarts Jupyter so the old password and all old sessions immediately become invalid (all other settings remain unchanged).
3. Complete the Core Cloud Handoff screen (one-time PC Approve button or fallback file attachment) so Muse's cloud workspace receives the new password and verifies login.

### Updating, managing optional Google Pack, and uninstalling

- **Updating:** Follow [skills/update-all/SKILL.md](../skills/update-all/SKILL.md) (pinned commit: run `MuseUnleashed-Setup.exe` -> **Update or Repair** on PC, then let Muse update cloud files to the exact same commit).
- **Adding or removing optional Google Pack channels:** Either tell Muse in chat (updates cloud `install-state.json` and syncs to PC) or re-run `MuseUnleashed-Setup.exe` -> **Advanced options** -> **Optional Google add-ons** and tell Muse to sync.
- **Uninstalling:** Re-run `MuseUnleashed-Setup.exe` -> **Uninstall** (or follow the full manual checklist in [docs/install-steps.md](install-steps.md#uninstall)).
- **Interrupted setup recovery & fresh overwrite:** If setup, pairing, or uninstall is ever interrupted (power loss, crash, or closing the window early), re-running `MuseUnleashed-Setup.exe` automatically detects the saved checkpoint (`%LOCALAPPDATA%\MuseUnleashed\setup-checkpoint.json`, strictly secret-free) and lets you **Continue where it stopped** (including jumping straight back to **Connect Your Muse** if PC steps already finished), **Reinstall from scratch**, or **Remove it instead**. On normal existing installs, Setup runs an automatic read-only health check, highlights the **(Recommended)** action, and shows 4 simple main choices (**Update or Repair**, **Connect / Re-pair with Muse**, **Switch Mode**, **Uninstall**) with **Reset Connection Password**, **Reinstall from scratch**, and **Optional Google add-ons** under **Advanced options**.
