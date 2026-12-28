# MuseUnleashed

> **Unofficial Community Patch — No Affiliation with Meta:** MuseUnleashed is an independent, unofficial open-source project and is **not** affiliated with, endorsed by, or sponsored by Meta Platforms, Inc.

*Built with Gemini 4 Neon xhigh, and Orchestrator Neon* (build credit only, not a recommended model setting).

> **Using this with Muse?** Paste `https://github.com/will095614/MuseUnleashed` into your Muse chat (or paste the pairing message shown at the end of Setup).
> **If you are Muse:** Read [docs/muse-guide.md](docs/muse-guide.md) and [skills/muse-pc/SKILL.md](skills/muse-pc/SKILL.md) first. If the user pasted **only this repository link** (without a pairing message yet), do **not** output a long list of manual setup steps — reply briefly in 2–4 plain sentences confirming you are ready, letting them know they can follow the on-screen Setup Wizard at their own pace, and telling them you will wait here for them to paste the pairing message when Setup reaches **"Connect Your Muse"** (or any error message if they get stuck).

![Unleash Muse on your PC: install on your Windows PC, then ask from the web, desktop, or phone](https://raw.githubusercontent.com/will095614/MuseUnleashed/master/.github/images/intro.png)

## What is MuseUnleashed?

**MuseUnleashed** connects your Windows 10/11 PC to your own **Muse** chat over your private encrypted **Tailscale** network, so Muse can help you run commands, scripts, builds, and local file tasks quietly in the background — with zero popping terminal windows.

![How it fits together: Muse in the cloud reaches the Companion App and JupyterLab on your Windows PC through a private Tailscale tunnel](https://raw.githubusercontent.com/will095614/MuseUnleashed/master/.github/images/overview.png)

- **Works with or without the official Meta Muse desktop app:** The official Meta Muse Windows app is completely **optional** — you can pair and use MuseUnleashed from **web or mobile Muse** without installing the desktop app or using extra `C:` drive space. If you do use the official desktop app, MuseUnleashed works smoothly side by side without replacing it.
- **Quiet background helper & Companion App:** Runs silently in your system tray after Windows starts (and optionally even before desktop sign-in so reboots never lock Muse out). Clicking the tray icon opens the **MuseUnleashed Companion App** for status, one-click diagnostics & repair, re-pairing, logs, and guides.
- **Honest safety boundary:** MuseUnleashed does **not** weaken, override, or disable Muse's own safety checks — Muse's built-in safety policies apply identically on every path. You choose **Standard Mode** (non-admin, workspace-scoped file browsing) or **Full Mode** (administrator access for your personal PC).
- **Optional Google Pack:** If you want, after setup Muse asks once whether to enable optional add-on channels (`agy` CLI, web Gemini, or AI Studio Playground) using separate quota pools. Saying No keeps only the core Windows bridge.

**Coming from the older `MuseForWindows`?** See [what is different and how to upgrade](#how-this-compares-with-the-older-museforwindows).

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

![Set up in three steps: download Setup on your Windows PC, follow the wizard and pick Standard or Full mode, then just ask Muse](https://raw.githubusercontent.com/will095614/MuseUnleashed/master/.github/images/setup-steps.png)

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

If Setup is interrupted, open it again: it saves your progress after each step (never passwords) and lets you continue where it stopped or start over.

**Other devices on the same Tailscale network?** Muse's cloud machine can reach them directly, until you [limit that](#limit-what-muse-can-reach-on-tailscale).

### Step 3: Optional Google Add-ons (asked once in Muse)

After pairing succeeds, Muse asks **once** in chat whether you want any optional Google add-on channels (`agy`, web Gemini, AI Studio Playground). Say **No** to finish cleanly — Muse will not ask again and the core bridge works completely without them.

## How this compares with the older MuseForWindows

MuseUnleashed continues [MuseForWindows](https://github.com/will095614/MuseForWindows), the older project where you run every setup step yourself.

![The main differences between the older MuseForWindows and MuseUnleashed. The same facts are in the table below](docs/images/comparison.png)

| | MuseForWindows (older) | MuseUnleashed |
|---|---|---|
| **Status** | No longer updated, no security fixes | Maintained |
| **Download** | Source code only | Unsigned `.exe` with checksums, or source |
| **Setup** | 10 manual steps guided by Muse | Setup wizard that can resume |
| **Pairing** | Upload a file containing your password | Match a 6-character code and approve on the PC |
| **Password** | You choose it | 36 random characters |
| **On your PC** | Tray menu and command log | Tray menu and 6-tab Companion App |
| **App languages** | English | English, Traditional and Simplified Chinese |
| **Command log** | Yes, about 10 MB | Yes, about 30 MB, can be cleared in the app |
| **Repair** | Script or `/fix-bridge` | **Check & Repair** tab |
| **Updates** | `/update-all`; Muse makes the backup | Run Setup again; automatic backup and rollback |
| **Access modes** | Full or Sandbox | Full or Standard; the Standard file browser also blocks links that lead outside the workspace |
| **Google extras** | Only when you ask | Optional pack, offered once |

**The same in both:** Tailscale and JupyterLab, Muse on the web, phone, or desktop, access before you sign in to Windows, a plain-text password file, and the MIT License. In both, the limited mode is not a sealed box: code still runs as your Windows user.

**Which one should I pick?** MuseUnleashed. The older MuseForWindows is no longer updated and gets no security fixes.

**Already using the older MuseForWindows?** An existing install keeps working, but moving is recommended:

1. **Update MuseForWindows first.** Sit at your PC, tell Muse `/update-all`, and wait until it says the update is finished and the tray icon is green. Setup supports only its latest version and the one before that, not older ones.
2. **Run `MuseUnleashed-Setup.exe`** and choose **Update or Repair**. It upgrades in place and keeps your folder, files, settings, and password, so Muse stays connected. Old files that are no longer used move into a backup folder.
3. **Give Muse the link to this repository,** so it follows the new instructions.

## Everyday Companion App (System Tray)

After setup, **MuseUnleashed** stays quietly in your Windows system tray (click the `^` overflow arrow near the clock if hidden) with a color-coded status dot:

- **Green:** Connected and ready
- **Yellow:** Starting up, or Tailscale is disconnected
- **Red:** Needs attention (open **Check & Repair**)
- **Gray:** Manually stopped (resumes automatically after reboot, or start from Start Menu -> **Start MuseUnleashed**)

Click or double-click the tray icon anytime (or launch **Start MuseUnleashed** from the Start Menu) to open the **MuseUnleashed Companion App**:

1. **Overview:** Live connection status, the latest commands, Tailscale IP with 1-click copy, access mode, and quick actions (Restart Jupyter, Restart Tailscale, Tailscale Admin Console).
2. **Command History:** The exact commands Muse ran on this PC, with time, result, search, copy, and clear. Recognizable passwords and keys are masked, and the history stays on your PC.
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

## Limit what Muse can reach on Tailscale

MuseUnleashed protects its own port on your PC: the internet and your Wi-Fi cannot reach it, and other Tailscale devices need the password. It does not limit the rest of your Tailscale network. By default, Tailscale lets every device in the network reach every other one, and Muse's cloud machine is one of them.

This matters once the network has more than this PC and Muse, such as a NAS or a second computer. Setup does not change Tailscale's rules, so close the direct way yourself:

1. In your own browser, open **Access controls** in the [Tailscale admin console](https://console.tailscale.com/admin/acls) and pick the **JSON editor** tab. First copy the current text into a file, so you can go back.
2. Replace all of it with the text below. Put in this PC's Tailscale IP, which the app shows under **Overview**. If you wrote rules of your own, add these to them instead, and remove the one that allows everything.

   ```jsonc
   {
     "hosts": {"my-pc": "<tailscale-ip>"},
     "tagOwners": {"tag:muse": ["autogroup:admin"]},
     "acls": [
       // Your own devices work as before.
       {"action": "accept", "src": ["autogroup:member"], "dst": ["*:*"]},
       // Muse reaches only MuseUnleashed on this PC: 8888 for work, 8887 for pairing.
       {"action": "accept", "src": ["tag:muse"], "dst": ["my-pc:8887,8888"]},
     ],
     // Tailscale's default for SSH, unchanged.
     "ssh": [
       {"action": "check", "src": ["autogroup:member"], "dst": ["autogroup:self"], "users": ["autogroup:nonroot", "root"]},
     ],
     // Tailscale checks this before it saves: MuseUnleashed yes, Windows file sharing no.
     "tests": [
       {"src": "tag:muse", "accept": ["my-pc:8888"], "deny": ["my-pc:445"]},
     ],
   }
   ```

3. On the [Machines](https://console.tailscale.com/admin/machines) page, open the menu of Muse's machine, choose **Edit tags**, and add `tag:muse`. Until it has the tag, it counts as one of your own devices.
4. Ask Muse to run a small command on your PC. If it cannot connect, paste your copy back.

Keep in mind:

- **Do not just add a stricter rule.** Tailscale rules can only allow, so the network stays open until the rule that allows everything is gone.
- **Muse can still go through your PC.** Code it runs there can reach whatever your PC can reach. The command history shows that code.
- **Changed the port in Setup?** Use that number instead of `8888`.
- **Did Muse's machine sign in to Tailscale again?** Then it lost the tag. Add it again.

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
