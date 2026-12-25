# Tray Companion App Specification (tray)

This document specifies **MuseUnleashed** Tray Companion App behavior (internal executable name: `MuseBridgeTray.exe`, English / Traditional Chinese / Simplified Chinese UI via `MuseBridge/TrayStrings.cs` only).

**Headless requirement:** Every child process Tray spawns internally (`schtasks`, `tailscale`, `sc`, Jupyter, `taskkill`, `check-all.py`, `cleanup-kernels.py`, hidden PowerShell firewall cleanup) MUST use `UseShellExecute = false` with `CreateNoWindow = true` so no console window ever flashes on the user's desktop. The only visible external launches are single-argument shell opens when the user explicitly clicks a URL, tutorial HTML, or folder button (such as **Tailscale Admin Console**, **Open visual guide**, or **Open folder**).

## Startup, window lifecycle, and single-instance wake-up

- **Silent login startup:** Starting `MuseBridgeTray.exe` at Windows login (`MuseBridge-Login`) starts quietly in the system tray without popping up a window.
- **Opening the Companion App:** Left-clicking or double-clicking the tray icon opens the fixed-size blue-and-white rounded **MuseUnleashed Companion App** (`FormBorderStyle.FixedSingle`, non-resizable, `MaximizeBox = false`). It is DPI aware (`MuseBridgeTray.manifest`), so text stays sharp at any display scale; on a small screen the window shrinks to fit and pages scroll.
- **Single-instance wake-up & Start Menu launch:** Start Menu -> **Start MuseUnleashed** launches `MuseBridgeTray.exe --show`, so when Tray was stopped it starts and opens the Companion App window directly (unlike `MuseBridge-Login`, which runs without `--show` to stay silent in the tray). Launching `MuseBridgeTray.exe` while an instance is already running signals the running instance via a user-scoped named event (`MuseBridgeShowWindowEvent`, with Medium Mandatory Integrity Label so a standard-user launch can wake an elevated Full-mode instance) and brings the Companion App window to the foreground instead of silently exiting.
- **Close-to-tray safety (`X` or `Esc`):** Closing the Companion App window with `X` or pressing `Esc` **only hides the window back to the system tray** and **never** stops Tray, Jupyter, or Tailscale. `Ctrl+Tab` moves between tabs and `F5` refreshes the current one. The first time the window is hidden to the tray in a session, Tray displays a subtle balloon tip confirming the bridge is still running.
- **Explicit Exit only:** Stopping Jupyter and Tailscale happens **only** when the user explicitly clicks **Stop & Exit** (in the **Guide & About** tab) or right-clicks the tray icon -> **Exit (stop Jupyter & Tailscale)** and confirms the warning dialog.

## Tray icon states & accessibility

The tray taskbar icon uses the MuseUnleashed app icon (`assets/muse-unleashed-icon.png` / `.ico`) with a high-contrast corner status dot overlay, always paired with a clear text status line in the context menu and the Companion App's Overview tab (never color-only):

| Status Dot | Meaning |
|---|---|
| **Green** | Jupyter running, Tailscale connected |
| **Yellow** | Starting, waiting for a Tailscale address (continues by itself), or Jupyter running while Tailscale is disconnected |
| **Red** | Startup failed, port 8888 conflict, 24h auto-restart failure limit reached, settings invalid/corrupt (fail-closed), or Sandbox mode launched elevated (fail-closed) |
| **Gray** | Stopped (`user_stopped.flag` present after confirmed Exit; icon subtly dimmed) |

## Six Companion App tabs

1. **Overview:**
   - Displays live bridge health status with the matching next step (stopped, Tailscale offline, port conflict, 24h crash limit, fail-closed settings or elevation errors), the 4 latest commands, Tailscale IPv4 with 1-click Copy, connection port, PC name, access mode, process privilege, boot startup state, and install path.
   - Quick action buttons: **Restart Jupyter** (prompts if active/busy kernels exist), **Restart Tailscale** (requires elevation; shows clear Standard Mode guidance when non-elevated), and **Tailscale Admin Console**.
2. **Command History:**
   - Shows every piece of code Muse sent to this PC through Jupyter: newest first, with time, duration, result (finished, failed with the error type, canceled, still running), and the sender's Tailscale address. Selecting a row shows the full text.
   - Supports search, **Failed only**, **Copy**, and **Clear history...** (asks first; recording continues with an empty list). New commands appear within 2 seconds.
   - The Jupyter server on this PC writes the record before the kernel receives the command, so nothing on the cloud side has to cooperate. Recognizable passwords and keys are masked before anything reaches the disk. Output and answers typed into `input()` are never recorded. Details and file format: [docs/jupyter.md](jupyter.md).
   - **Never silently off:** If recording does not work, Muse keeps working, and both this tab and Overview show a warning that names the reason (folder missing, not started yet, write error, or no permission to read).
   - It is a convenience view, not an audit log. See D-10 in [docs/security-design-decisions.md](security-design-decisions.md).
3. **Check & Repair (replaces legacy `/fix-bridge` skill):**
   - Protected against concurrent runs and mutually exclusive with `MuseUnleashed-Setup.exe` via `MuseBridgeFixMutex` / `MuseUnleashedInstallerMutex` (acquired for the duration of active check/repair/cleanup operations and released on completion).
   - Runs `scripts/check-all.py --json` (all 6 segments: Tailscale, Jupyter, Tray, Kernels, optional CLI check, Hidden-window audit) and explains each result in one plain sentence, problems first. **Show details** reveals the technical output. Falls back automatically to native C# checks if Python or `jupyter-env` is missing/broken.
   - A progress bar shows how many of the 6 segments are done (`check-all.py` reports each one when `MUSE_CHECK_PROGRESS=1` is set).
   - **Respects `user_stopped.flag`:** If the user previously clicked Exit, Check & Repair runs diagnostics ONLY, disables repair/cleanup actions, and never overrides the stop flag.
   - **Repair scope:**
     - *Handled locally:* Tailscale reconnect (`EnsureTailscale`), clearing 24h failure budget and restarting unhealthy Jupyter safely while `watchdog_pause_until.txt` is set, cleaning stale `MuseBridge-Handoff-Temp` firewall rule (when elevated), and manual idle kernel cleanup (**Clean Idle Kernels...** keeps the newest 5 idle kernels, never touches busy/starting/connected kernels, shows exact counts and a process-kill warning, and deletes only after explicit confirmation).
     - **Repair** is offered only when one of these can help.
     - *Requires re-running `MuseUnleashed-Setup.exe` -> Update or Repair:* Rebuilding a broken Python venv / kernelspec, recreating deleted firewall rules or scheduled tasks, repairing corrupt `MuseBridgeTray.settings.json`, or resetting the locked password.
     - *Sandbox mode boundary:* Tray runs Limited (non-elevated), so it refuses privileged service/task/firewall repairs and directs the user to run `MuseUnleashed-Setup.exe` -> Update or Repair (never attempting remote UAC prompts).
   - **Copy report:** Copies a secret-redacted report (`Core.MaskSecrets`) containing mode, privilege, commit, command history state, all 6 segment states/details, and masked diagnostic output.
4. **Connect Muse:**
   - Built-in one-time Tailnet-only PC-approved pairing listener (`PairingServer.cs`, the same code as in the Setup Wizard; the other side is `jupyter/handoff.py`) using the **existing password without rotating it**.
   - Adds temporary firewall rule `MuseBridge-Handoff-Temp` when elevated and removes it unconditionally on completion, rejection, TTL expiry (10 minutes), stop, or Tray exit. In Sandbox mode (non-elevated), notes that if Windows Firewall blocks direct pairing, the user can use **Open Password File Folder** (file attachment fallback, never pasting passwords as text) or re-run `MuseUnleashed-Setup.exe` -> **Connect / Re-pair with Muse**.
   - Opening and closing the listener runs in the background, so the window never freezes.
   - Includes 1-click **Copy instructions** (3 lines) for Muse Space / persistent instructions.
5. **Logs:**
   - Redacted log viewer covering all 6 log files: `tray.log`, `jupyter.log`, `watchdog.log`, `headless.log`, `fix.log`, and `install.log` (checks Tray folder first, then `%LOCALAPPDATA%\MuseUnleashed\install.log`).
   - Supports live case-insensitive keyword search filtering with matching line counts, **Refresh**, **Copy text** (always passed through `Core.MaskSecrets`), and **Open folder**.
6. **Guide & About:**
   - Plain-language guide cards explaining close-to-tray vs. stop, tray icon colors, Tailscale key expiry & sleep behavior, and maintenance via Setup.
   - Quick buttons to open `MuseBridge-Tutorial.html`, open the workspace folder, open the install folder, and copy the repository URL.
   - Shows build commit SHA, mode, MIT license, the prominent unofficial / non-affiliated with Meta Platforms, Inc. notice, and the bottom **Stop & Exit** button.

## Right-click context menu (`Open JupyterLab` remains removed)

Right-clicking the Tray icon provides quick shortcuts:

```text
Status: Jupyter running, Tailscale connected
──────────────────────────────────────────
Open MuseUnleashed              (default — also click / double-click)
Command History
Check & Repair
Connect / Pair with Muse
View Logs
──────────────────────────────────────────
Restart Jupyter
Restart Tailscale service
Open Tailscale admin console
──────────────────────────────────────────
Language -> English / Traditional Chinese / Simplified Chinese
About MuseUnleashed
──────────────────────────────────────────
Exit (stop Jupyter & Tailscale)
```

- Switching **Language** updates both the Tray menu and the Companion App immediately and persists `"Language"` in `MuseBridgeTray.settings.json`.

## Settings validation & fail-closed behavior

On every startup, `MuseBridgeTray.exe` validates `<InstallRoot>\MuseBridge\Tray\MuseBridgeTray.settings.json`:

- Missing settings file, corrupt/unparseable JSON, invalid `Mode`, unsupported `SchemaVersion > 2`, or `SchemaVersion >= 2` missing `Mode` **fails closed** (red icon, refuses to start Jupyter, shows error dialog, logs reason).
- Legacy v1 settings (no `SchemaVersion`, no `Mode`) treat `Mode` as `"full"` for backward-compatible migration.
- `"Mode": "sandbox"` running with an administrator token **fails closed** in both UI and `--headless` boot modes.

## Watchdog, `--headless`, `--version`, and Exit semantics

- **CLI flags preserved:** `--headless` (pre-login boot runner), `--watchdog` (per-minute health/liveness check), `--version` (prints build commit).
- **Watchdog (`MuseBridge-Watchdog`):** Runs every minute via `S4U`, checks per-mode heartbeats (`heartbeat-ui.txt` / `heartbeat-headless.txt`), restarts Tray only after two consecutive unchanged heartbeats, and skips whenever `watchdog_pause_until.txt` (clamped to max 15 min), `user_stopped.flag`, or an active installer/Fix mutex is present. Watchdog does **not** silently revert user-modified security settings or deleted firewall rules.
- **Exit (`Exit (stop Jupyter & Tailscale)` / **Stop & Exit**):** Prompts with an explicit confirmation dialog explaining:
  1. Stops Jupyter and runs `tailscale down` — disconnecting both Muse and any other Tailscale traffic on this PC.
  2. Writes `user_stopped.flag` so Watchdog and Check & Repair remain paused for the current boot.
  3. **Automatically resumes after reboot** (`MuseBridge-Boot` / `MuseBridge-Login` clear `user_stopped.flag` on boot/login).
  4. To restart manually before rebooting: open Start Menu -> **Start MuseUnleashed** or re-run `MuseUnleashed-Setup.exe`.
