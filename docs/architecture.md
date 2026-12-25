# Architecture (architecture)

This document explains the **MuseUnleashed** architecture: strict separation between the **Core Bridge** and the **Optional Google Pack**, the single-folder PC layout, isolated `JupyterConfig`, Core Cloud Handoff, concurrency boundaries, and Tray/watchdog behavior.

## Core Bridge vs Optional Google Pack

```text
Muse (Cloud — desktop app, web, or phone)
  │
  ├── [CORE BRIDGE — required]
  │     Tailscale encrypted tunnel (IPv4 100.64.0.0/10 only, port 8888)
  │       └── Windows PC (<MuseUnleashed>\)
  │             ├── MuseBridge\Tray\MuseBridgeTray.exe   (internal name: MuseBridge)
  │             │     ├── Companion App UI (Overview, Command History, Check & Repair, Connect Muse, Logs, Guide & About)
  │             │     ├── Pre-login --headless boot runner
  │             │     └── Per-minute --watchdog (two-strike heartbeat)
  │             ├── MuseBridge\JupyterConfig\            (isolated JUPYTER_CONFIG_DIR)
  │             │     ├── jupyter_server_config.json     (locked password hash, terminals=False, token="")
  │             │     ├── sandbox_contents.py            (blocks symlink/junction escape in sandbox)
  │             │     └── command_log.py                 (records commands before they run)
  │             ├── MuseBridge\CommandLog\               (command history, same strict ACL as JupyterConfig)
  │             └── jupyter-env\                         (isolated Python venv + JupyterLab)
  │
  └── [OPTIONAL EXTERNAL PACKS — ONLY if opted in via install-state.json]
        └── Selected optional dispatch channels (disabled by default; see docs/google-pack/README.md)
```

- **Core Bridge:** Works completely standalone with zero Google accounts or subscriptions. Official Meta Muse Windows app is recommended for desktop GUI convenience, not a technical prerequisite.
- **Optional Google Pack:** Controlled by cloud and PC `install-state.json` (`google_pack_enabled`, `selected_channels`). Unselected channels are never loaded, probed, or routed to. See [docs/google-pack/README.md](google-pack/README.md).

## Single-folder layout & internal naming

- **Project name:** `MuseUnleashed` (new installs default to `C:\MuseUnleashed` for Full mode or `%USERPROFILE%\MuseUnleashed` for Sandbox mode; legacy `MuseForWindows` installs migrate in place without moving).
- **Internal component name:** `MuseBridge` is intentionally kept for `MuseBridgeTray.exe`, `MuseBridge-Login` / `MuseBridge-Boot` / `MuseBridge-Watchdog` tasks, `MuseBridge-*` firewall rules, and `MuseBridge-Tutorial.html` so existing users migrate cleanly without breaking tasks or shortcuts.
- **Isolated `JUPYTER_CONFIG_DIR`:** `<InstallRoot>\MuseBridge\JupyterConfig\` keeps Jupyter's password hash, disabled terminals, disabled token auth, and sandbox `SandboxContentsManager` completely separate from `%USERPROFILE%\.jupyter`.
- **One look for both programs:** `MuseBridge\UiTheme.cs`, `UiLayout.cs`, and `UiControls.cs` hold the colors, fonts, scaling, layout, and controls; `PairingServer.cs`, `TextMask.cs`, and `WinTools.cs` hold pairing, masking, and calls to Windows. `MuseUnleashed-Setup.exe` and `MuseBridgeTray.exe` compile the same files, and `tests/test_ui_layout.py` checks every page in every language at common display scales. The logo mark is decoration only: it stands still everywhere except in the small window shown while Setup starts, and progress is always shown by a progress bar.

## Core Cloud Handoff & `install-state.json`

1. `MuseUnleashed-Setup.exe` handles all PC mechanical steps (Steps 0–8 in [docs/install-steps.md](install-steps.md)) and verifies them with `scripts/check-all.py --json`.
2. Setup then runs a temporary one-time Tailnet-only pairing listener (`PairingServer.cs` on `<tailscale-ip>:8887` with temporary `MuseBridge-Handoff-Temp` rule removed unconditionally on close) and displays a password-free trigger sentence.
3. Cloud `jupyter/handoff.py claim` exchanges ephemeral nonces, derives a mutual 6-character code (`SHA256(session_id:client_nonce:pc_nonce)`), and waits for the user to match the code and click **Approve & Connect Once** on the PC (anti-replay returns HTTP 410 after single release). Fallback: restricted-ACL `jupyter-password.txt` file upload via `handoff.py import-file`.
4. Cloud `install-state.json` (`schema_version: 1`) stores `core_handoff_complete`, `pc_name`, `mode`, `build_commit`, `google_pack_asked`, `google_pack_enabled`, `selected_channels`, and key-expiry flags, synced back to PC `<InstallRoot>\MuseBridge\Tray\install-state.json` so `check-all.py` knows which optional channels are selected.

## Concurrency, coexistence, and failure boundaries

- **Multi-chat concurrency:** Each task uses a fresh `with JupyterKernel() as k:` (auto-deleted on close; never shares kernel state across tasks) and unique WMI status/log filenames (`wmi-status-<task-id>.json`), preventing concurrent Muse chats from stepping on each other.
- **Concurrent PC user edits:** File writes use `driver.api_get_with_meta()` + `driver.api_put_text_checked()` (`last_modified` + SHA-256) so user edits on the PC are never silently overwritten.
- **Large file transfers:** `driver.api_download_file()` and `driver.api_upload_file()` enforce a 50 MiB default cap and SHA-256 verification.
- **Uncertain disconnect:** `kernel.py` raises `ConnectionLostUncertainError` on mid-execution websocket drop and never automatically resends commands that may already have taken effect.
- **Official app fallback disclosure:** If Jupyter is unreachable and Muse falls back to the official Meta Muse Windows app tools, Muse explicitly informs the user which path is used.
- **Single-owner access:** Bridge credentials belong strictly to the installing user; shared chats/other Muse accounts never inherit kernel access.
- **Command history:** The Jupyter server class in `command_log.py` sees every `execute_request` before the kernel does and appends it to `MuseBridge\CommandLog\`. It fails open: a recorder problem never blocks or changes a command, and the Companion App warns the user. Format and limits: [docs/jupyter.md](jupyter.md).
- **Watchdog & Exit semantics:** Per-minute watchdog restarts a hung Tray only after two consecutive unchanged heartbeats; maintenance pauses use `watchdog_pause_until.txt` (max 15 min, never `Disable-ScheduledTask`); Tray **Exit (stop Jupyter & Tailscale)** writes `user_stopped.flag` (respected by Watchdog and Tray Fix for the current boot, and cleared automatically on reboot by `MuseBridge-Boot` / `MuseBridge-Login`).
