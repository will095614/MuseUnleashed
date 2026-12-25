# MuseUnleashed

> **Unofficial Community Patch — No Affiliation with Meta:** MuseUnleashed is an independent, unofficial open-source project and is **not** affiliated with, endorsed by, or sponsored by Meta Platforms, Inc.

*Built with Gemini 4 Neon xhigh, and Orchestrator Neon* (build credit only, not a recommended model setting).

> **Using this with Muse?** Paste `https://github.com/will095614/MuseUnleashed` into your Muse chat (or paste the pairing message shown at the end of Setup).
> **If you are Muse:** Read [docs/muse-guide.md](docs/muse-guide.md) and [skills/muse-pc/SKILL.md](skills/muse-pc/SKILL.md) first. If the user pasted **only this repository link** (without a pairing message yet), do **not** output a long list of manual setup steps — reply briefly in 2–4 plain sentences confirming you are ready, letting them know they can follow the on-screen Setup Wizard at their own pace, and telling them you will wait here for them to paste the pairing message when Setup reaches **"Connect Your Muse"** (or any error message if they get stuck).

## What is MuseUnleashed?

**MuseUnleashed** connects your Windows 10/11 PC to your own **Muse** chat over your private encrypted **Tailscale** network, so Muse can help you run commands, scripts, builds, and local file tasks quietly in the background — with zero popping terminal windows.

- **Works with or without the official Meta Muse desktop app:** The official Meta Muse Windows app is completely **optional** — you can pair and use MuseUnleashed from **web or mobile Muse** without installing the desktop app or using extra `C:` drive space. If you do use the official desktop app, MuseUnleashed works smoothly side by side without replacing it.
- **Quiet background helper & Companion App:** Runs silently in your system tray after Windows starts (and optionally even before desktop sign-in so reboots never lock Muse out). Clicking the tray icon opens the **MuseUnleashed Companion App** for status, one-click diagnostics & repair, re-pairing, logs, and guides.
- **Honest safety boundary:** MuseUnleashed does **not** weaken, override, or disable Muse's own safety checks — Muse's built-in safety policies apply identically on every path. You choose **Standard Mode** (non-admin, workspace-scoped file browsing) or **Full Mode** (administrator access for your personal PC).
- **Optional Google Pack:** If you want, after setup Muse asks once whether to enable optional add-on channels (`agy` CLI, web Gemini, or AI Studio Playground) using separate quota pools. Saying No keeps only the core Windows bridge.

## How this compares with the previous `MuseForWindows`

This project grew out of the older [MuseForWindows](https://github.com/will095614/MuseForWindows) repository (still available for anyone who prefers a manual, guide-first setup). Both connect Muse over Tailscale to a local JupyterLab helper on your Windows PC, and both work with web, mobile, or desktop Muse — the main difference is that `MuseUnleashed` replaces most manual steps with a friendly app while tightening safety and isolation:

| Area | Previous `MuseForWindows` (guide-first) | `MuseUnleashed` (installer & Companion App) |
|---|---|---|
| **Best for** | People who like reading docs and running every PowerShell command themselves with Muse walking them through | Everyday users who want a guided app that installs, checks, pairs, and repairs cleanly in minutes |
| **How you install** | No `.exe` installer — download/clone the repo and follow 10 manual steps guided by Muse (~20–30 minutes) | Run **`MuseUnleashed-Setup.exe`** (English, Traditional Chinese & Simplified Chinese chosen on the welcome screen; checks official digital signatures before installing missing Python or Tailscale). Source-only backup script `scripts/install-fallback.bat` is also included |
| **If setup stops midway** | Note which step failed and ask Muse to help fix and re-run that PowerShell command | Saves your progress automatically after each step (no passwords stored). Re-opening Setup detects the pause and lets you **continue where it stopped** — even jumping straight back to pairing — or **reinstall from scratch** |
| **Web / mobile / desktop Muse** | Connects cloud Muse over Tailscale (no dependency on the desktop app) | Official Meta Muse Windows app is explicitly **optional** — web and mobile Muse work completely without taking extra `C:` drive space, and the desktop app coexists smoothly if installed |
| **Connecting your PC to Muse** | Manual password/file handoff following the chat guide | Built-in **one-time PC-approved pairing**: paste a password-free message into Muse, match the 6-character code on both screens, and click **Approve & Connect Once** (includes **Refresh Code**, auto-close after one delivery, and file-attachment fallback) |
| **Daily system tray tool** | Compact system tray icon with right-click menu plus a separate browser tutorial | Fixed-size 6-tab **MuseUnleashed Companion App** in English, Traditional Chinese, and Simplified Chinese (Overview, Command History, Check & Repair, Connect Muse, Logs, Guide & About). Closing the window hides it to the tray without stopping your connection |
| **Seeing what Muse ran** | Server logs show logins and session starts, not the commands themselves | The **Command History** tab lists the exact code Muse sent, written down before it runs, with search, copy, and clear. Recognizable passwords and keys are masked, and the history is stored only on your PC |
| **Health checks & repair** | Run `scripts/check-all.ps1` or ask Muse to follow the `fix-bridge` skill | Built-in **Check & Repair** tab with visual 6-segment results, one-click local repair, safe idle-kernel cleanup, and secret-free diagnostic copy (`fix-bridge` is retired into the app) |
| **Updating & changing settings** | Paste the repo link in chat and run `update-all` | Re-run `MuseUnleashed-Setup.exe` anytime — it runs an automatic read-only health check, highlights the **(Recommended)** choice, and keeps 4 simple main actions (**Update or Repair**, **Connect / Re-pair**, **Switch Mode**, **Uninstall**) plus **Advanced options** (**Reset Connection Password**, **Reinstall from scratch**, **Optional Google add-ons**) |
| **Password & settings isolation** | Uses your setup password file; older layouts could share `~/.jupyter` settings | Automatically generates a locked 36-character random password stored with strict NTFS permissions outside your workspace, isolates Jupyter settings inside `MuseBridge\JupyterConfig` (never touches `~/.jupyter`), and keeps your existing password during updates and repairs |
| **Standard (Sandbox) vs. Full mode** | Both Full (admin) and Sandbox (non-admin) supported; neither is a full OS jail since code runs as your Windows user | Same honest boundary, plus explicit mode choice on first run (never pre-selected), `SandboxContentsManager` blocking symlink/NTFS-junction escapes, and full permission cleanup whenever you switch modes |
| **Optional Google tools** | `agy`, web Gemini, and AI Studio are woven into the main README, docs, and skills | Separated into an **Optional Google Pack** — the core Windows bridge has zero Google dependency, and Muse asks **once** after pairing whether you want any optional channels |
| **Pasting only the repo link in Muse** | Muse reads the guides and walks you through the full manual setup list in chat | Muse replies briefly (2–4 plain sentences) confirming it is ready and simply waits for you to paste the pairing message once Setup reaches **"Connect Your Muse"** |
| **Releases & upgrading** | Source code and docs only (no prebuilt `.exe` binaries) | GitHub Actions builds `MuseUnleashed-Setup.exe` automatically on every push to `master` with `SHA256SUMS.txt` and `build-info.json`. Existing legacy `MuseForWindows` installs upgrade **in place** without moving your folder |

**Which one should I pick?**
- **New user?** Pick **`MuseUnleashed`** — download `MuseUnleashed-Setup.exe` below and let the wizard handle the heavy lifting.
- **Already using the older `MuseForWindows`?** Keep going if it works well for you, or run `MuseUnleashed-Setup.exe` anytime to upgrade in place. It keeps your folder, files, settings, and password, so Muse stays connected, and moves old files that are no longer used into a backup folder. Afterwards, give Muse the link to this repository so it follows the new instructions.
- **Prefer inspecting and running every step manually from source?** The previous `MuseForWindows` repository remains available.

## What you need

| Item | Needed for Core Bridge | Notes |
|---|---|---|
| **Windows 10 / 11 (64-bit) PC** | Required | Must be powered on and awake while Muse connects (Arm64 & 32-bit are not supported) |
| **Administrator approval once during setup** | Required once | Needed to set up private firewall protection and background startup (even for Standard Mode) |
| **Muse account** | Required | Works from web, mobile, or desktop (cloud VM / Tailscale availability depends on your Muse plan) |
| **Tailscale account** | Required | Free Personal plan works (sign in with Google, GitHub, Microsoft, or email) |
| **Official Meta Muse Windows app** | **Optional** | Not required — web and mobile Muse work cleanly without using extra `C:` drive space |
| **Google AI subscription / API key** | **Not required** | Only needed if you later opt in to the optional Google Pack |

## Getting started (3 simple steps)

Already installed? Run `MuseUnleashed-Setup.exe` anytime — it checks your setup automatically, marks the **(Recommended)** option, and shows 4 simple choices (**Update or Repair**, **Connect / Re-pair with Muse**, **Switch Mode**, **Uninstall**) plus **Advanced options** (**Reset Connection Password**, **Reinstall from scratch**, **Optional Google add-ons**).

> **Run Setup at your Windows PC:** Pairing finishes in Muse on desktop, web, or phone, while `MuseUnleashed-Setup.exe` itself runs on your Windows PC.

### Step 1: Download `MuseUnleashed-Setup.exe` and share this link with Muse

1. Download **`MuseUnleashed-Setup.exe`** from the official Rolling Release:
   - Repository: `https://github.com/will095614/MuseUnleashed`
   - Download (`latest`): `https://github.com/will095614/MuseUnleashed/releases/tag/latest`
2. Paste `https://github.com/will095614/MuseUnleashed` into Muse chat so Muse is ready to pair once Setup finishes.

### Step 2: Follow the Setup Wizard & Connect Your Muse

1. Open **`MuseUnleashed-Setup.exe`** on your Windows PC and pick **English**, **Traditional Chinese**, or **Simplified Chinese** on the welcome screen.
2. Review the welcome summary and click **Continue**.
3. Pick **Standard Mode** (recommended for everyday use, non-admin) or **Full Mode** (administrator access on your own personal PC) and confirm your install folder (`C:\MuseUnleashed` for Full, `%USERPROFILE%\MuseUnleashed` for Standard; older `MuseForWindows` installs upgrade in place automatically).
4. Setup automatically prepares Python and Tailscale if missing (checking official publisher signatures first), creates an isolated workspace and a locked 36-character random password, applies private firewall rules, installs the Tray Companion App, and verifies the connection.
5. On **"Connect Your Muse"**, click **Copy Pairing Message** (it does **not** contain your password) and paste it into Muse chat. Match the **6-character verification code** shown on both screens and click **Approve & Connect Once** on your PC. *(If direct pairing is blocked by a Tailnet policy, click **Open Password File Folder** and attach `jupyter-password.txt` directly as a file in Muse chat — never paste the password as text.)*
6. Muse tests the connection and helps turn off Tailscale's 180-day key expiry so your PC stays reachable.

### Step 3: Optional Google Add-ons (asked once in Muse)

After pairing succeeds, Muse asks **once** in chat whether you want any optional Google add-on channels (`agy`, web Gemini, AI Studio Playground). Say **No** to finish cleanly — Muse will not ask again and the core bridge works completely without them.

## Everyday Companion App (System Tray)

After setup, **MuseUnleashed** stays quietly in your Windows system tray (click the `^` overflow arrow near the clock if hidden) with a color-coded status dot:

- **Green:** Connected and ready
- **Yellow:** Starting up, or Tailscale is disconnected
- **Red:** Needs attention (open **Check & Repair**)
- **Gray:** Manually stopped (resumes automatically after reboot, or start from Start Menu -> **Start MuseUnleashed**)

Click or double-click the tray icon anytime (or launch **Start MuseUnleashed** from the Start Menu) to open the **MuseUnleashed Companion App**:

1. **Overview:** Live connection status, the latest commands, Tailscale IP with 1-click copy, access mode, and quick actions (Restart Jupyter, Restart Tailscale, Tailscale Admin Console).
2. **Command History:** The exact commands Muse ran on this PC, with time, result, search, copy, and clear.
3. **Check & Repair:** Visual 6-segment health check in plain language, one-click local repair, safe idle-kernel cleanup, and 1-click secret-free diagnostic report copy.
4. **Connect Muse:** Built-in one-time pairing using your existing password (without resetting it), fallback password folder button, and 1-click copy for the 3-line persistent Muse instructions.
5. **Logs:** Searchable, secret-redacted viewer for all 6 local log files.
6. **Guide & About:** Plain-language tips, offline visual guide (`MuseBridge-Tutorial.html`), quick folder buttons, project info, and the **Stop & Exit** button.

**Closing vs. Stopping:** Closing the Companion App window (`X` or `Esc`) only hides it back to the system tray — it **never** stops your bridge. Only clicking **Stop & Exit** (or right-clicking the tray icon -> **Exit**) after confirming stops Jupyter and disconnects Tailscale.

## Good to know upfront

- **Standard Mode vs. Full Mode:** Standard Mode runs non-elevated (`Limited`) and locks remote file browsing to your chosen workspace folder (note: it is not a full OS jail, as code still runs under your signed-in Windows account). Full Mode runs with administrator privileges across your PC.
- **Locked random password:** Setup creates a 36-character random password stored with strict NTFS permissions outside your workspace folder. You can re-pair anytime without changing it, or re-run Setup -> **Reset Connection Password** to generate a new password and immediately disconnect old sessions.
- **What the command history can and cannot show:** It records every piece of code Muse sends through MuseUnleashed, before it runs, and keeps about 30 MB. It does not record output or files that Muse copies to or from the PC, and `python job.py` appears as that one line. It is a convenience view, not a tamper-proof audit log: in Full Mode, code runs as administrator and could change any file on the PC, including the history.
- **Single-owner access & zero telemetry:** Never share `jupyter-password.txt`, `config.json`, or Tailscale access with anyone else. MuseUnleashed sends zero telemetry.
- **If something goes wrong:** Click the tray icon -> **Check & Repair**, or re-run `MuseUnleashed-Setup.exe` -> **Update or Repair**.
- **Emergency revocation (lost PC or suspected leak):**
  1. Immediately open `https://login.tailscale.com/admin/machines` from any trusted device and **remove/revoke** the PC from your tailnet.
  2. On the PC (if accessible): right-click Tray -> **Exit (stop Jupyter & Tailscale)**, then run `MuseUnleashed-Setup.exe` -> **Reset Connection Password** or **Uninstall**.
  3. Delete `jupyter-password.txt` and `config.json` from your Muse cloud workspace.

## License and security

- **License:** MIT License — see [LICENSE](LICENSE) (Copyright (c) 2026 will095614).
- **Security:** See [SECURITY.md](SECURITY.md). Never commit passwords, tokens, IPs, or API keys.

---

<details>
<summary><b>Technical details, SHA-256 verification, build from source, and full documentation</b></summary>

### Verify `MuseUnleashed-Setup.exe` (SHA-256 & commit freshness)

`MuseUnleashed-Setup.exe` is compiled automatically from open source by GitHub Actions on every push to `master` (Rolling Release `latest`, no version numbers) alongside `SHA256SUMS.txt` and `build-info.json`:

1. Verify the SHA-256 checksum in PowerShell matches `SHA256SUMS.txt`:
   ```powershell
   Get-FileHash .\MuseUnleashed-Setup.exe -Algorithm SHA256
   ```
2. Verify freshness by comparing the `commit` SHA in `build-info.json` (or `MuseUnleashed-Setup.exe --version`) against `master`.
3. **SmartScreen / unsigned binary notice:** Open-source release binaries are unsigned. **Never disable Windows Defender, SmartScreen, or Smart App Control.** Instead, you can inspect the source and either:
   - Build locally with Windows' built-in `.NET Framework 4.x csc.exe` (no Visual Studio needed): `.\scripts\build-installer.ps1`, or
   - Run the console source installer: `scripts\install-fallback.bat` (same security invariants; respects Windows ExecutionPolicy and Group Policy without bypassing them).

### Single-folder layout, network disclosure & architecture

All PC files live inside **one** top-level folder (`C:\MuseUnleashed` in Full mode, `%USERPROFILE%\MuseUnleashed` in Standard/Sandbox mode; legacy `MuseForWindows` installs upgrade in place without moving). Internal component names (`MuseBridgeTray.exe`, `MuseBridge-*` tasks and firewall rules) remain `MuseBridge` for smooth migration.

- **Network connections:** Official downloads only when missing (`python.org`, `pkgs.tailscale.com`, verified by Authenticode signature), PyPI (`pypi.org` / `files.pythonhosted.org`) for `jupyterlab` + `ipykernel`, and your private Tailscale tunnel. **Zero telemetry.**
- **Footprint:** ~350 MB download, ~900 MB disk space (1.5 GB free required in preflight).

```text
Muse (Cloud: web, mobile, or optional desktop app)
  │
  ├── Tailscale encrypted tunnel (IPv4 100.64.0.0/10 only, port 8888)
  │     └── Your Windows PC (<MuseUnleashed>\)
  │           ├── MuseBridge\Tray\MuseBridgeTray.exe   (Companion App, Command History, Check & Repair, Pairing, Logs, Watchdog)
  │           ├── MuseBridge\JupyterConfig\            (isolated JUPYTER_CONFIG_DIR; terminals & token auth disabled; command recorder)
  │           ├── MuseBridge\CommandLog\               (command history, readable only by you and administrators)
  │           └── jupyter-env\                         (isolated Python venv + JupyterLab)
  │
  └── [Optional Google Pack — ONLY if opted in via install-state.json]
        ├── agy -p          (local PC CLI coding dispatch)
        ├── web Gemini      (cloud browser Q&A / vision)
        └── AI Studio       (cloud browser pure text chat)
```

### Skills overview (2 Core + 4 Optional Google Pack)

| Skill | Pack | Purpose |
|---|---|---|
| `muse-pc` | **Core** | Core Cloud Handoff, everyday headless local PC work via Jupyter, official-app coexistence & fallback disclosure, concurrency/file-edit safety, remote diagnostics |
| `update-all` | **Core** | Pinned-commit PC + cloud updates with trust summary, external backups, user-state preservation, retired-skill cleanup, and rollback on failure |
| `call-init` | Optional Google Pack | Two-stage channel initializer (`google-pack/call_init_pc.py` + `call_init_runner.py`), live model inventory & billing provenance into cloud `models.md` |
| `call-agy` | Optional Google Pack | Dispatches user-chosen coding tasks to local `agy -p` via headless WMI (no difficulty judging, no compute escalation, multi-account `logout -> login`) |
| `call-gemini-web` | Optional Google Pack | Dispatches user-chosen Q&A / vision tasks to web Gemini in the cloud browser (transfers PC images via Jupyter with SHA-256 verification) |
| `call-ai-studio` | Optional Google Pack | Dispatches pure text conversations to AI Studio Playground matching recorded billing mode (never auto-spends) with conditional System instructions |

*(The legacy `/fix-bridge` skill is retired into the Companion App's **Check & Repair** tab.)*

### Full documentation index

- **Core:**
  - [docs/muse-guide.md](docs/muse-guide.md) — Muse's entry guide, routing, and global safety boundaries
  - [docs/setup-muse-local.md](docs/setup-muse-local.md) — Setup workflow, Core Cloud Handoff, daily operations, mode switch, password rotation, and migration
  - [docs/install-steps.md](docs/install-steps.md) — Installer mechanical step specification (synced with `specs/install-manifest.json`), fallback install, and full Uninstall checklist
  - [MuseBridge/MuseBridge-Tutorial.html](MuseBridge/MuseBridge-Tutorial.html) — Offline visual guide, Companion App reference, and FAQ
  - [docs/architecture.md](docs/architecture.md) — Core vs optional pack architecture, isolated `JupyterConfig`, and concurrency boundaries
  - [docs/tray.md](docs/tray.md) — Tray Companion App (6 tabs), close-to-tray semantics, single-instance wake-up, watchdog, and Exit semantics
  - [docs/tailscale.md](docs/tailscale.md) — Tailscale setup, non-Google IdP key expiry, IP change recovery, firewall, and optional ACL narrowing
  - [docs/jupyter.md](docs/jupyter.md) — Driver, kernel protocol & safety guards, `SandboxContentsManager`, command history, and WMI long tasks
  - [docs/browser.md](docs/browser.md) — Core cloud browser defaults (Tailscale admin console & routine browsing)
  - [docs/security-design-decisions.md](docs/security-design-decisions.md) — Deliberate security decisions, their limits, and what reviewers should still report
- **Optional Google Pack:**
  - [docs/google-pack/README.md](docs/google-pack/README.md) — Optional Google Pack overview, regional/account disclaimers, and channel management
  - [docs/google-pack/quota-routing.md](docs/google-pack/quota-routing.md) — Optional dispatch decision tree and pre-dispatch rules
  - [docs/google-pack/call-agy.md](docs/google-pack/call-agy.md) / [docs/google-pack/call-gemini-web.md](docs/google-pack/call-gemini-web.md) / [docs/google-pack/browser-google.md](docs/google-pack/browser-google.md) — Optional channel guides
- **Optional Example:** [examples/disk-cleanup.md](examples/disk-cleanup.md)

</details>
