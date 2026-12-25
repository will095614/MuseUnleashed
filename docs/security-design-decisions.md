# Deliberate Security Design Decisions (security-design-decisions)

Read this before any security review of this repository, whether a person or an AI tool does the review. It lists behavior that looks dangerous in isolation but was chosen on purpose, why it was chosen, what already limits it, and which nearby problems are still real bugs.

## How to use this list in a review

1. Start from the threat model: MuseUnleashed gives **the PC owner's own Muse** remote control of **the PC owner's own computer**. The people we defend against are everyone else: other tailnet members, the local network, the internet, other Windows accounts on the PC, a tampered download, and hostile text inside files or web pages that Muse reads.
2. A finding may be closed as "accepted by design" only when it restates a decision below **and** none of that decision's "Still report" conditions apply. Quote the decision ID (for example `D-02`).
3. When a finding only touches a decision, report it and name the ID. Do not drop it.
4. This list never lowers the bar for code that enforces a limit. If a guard named under "What limits it" is missing, weaker than described, or can be skipped, that is a finding of its own.
5. "It is documented" is not a mitigation by itself. If a decision's limits no longer match the code, report the mismatch.

## Decisions

### D-01 Full Mode runs Tray, Jupyter, and every kernel as administrator

- **Why:** Installing software, changing services, and repairing Windows are the main reasons people choose Full Mode. A non-admin kernel cannot do them.
- **What limits it:** The user picks the mode explicitly on first install (never pre-selected). Standard Mode exists and runs everything with a Limited token. Reaching the kernel requires being on the user's tailnet and knowing the locked password. A new install folder is refused if it holds files from another Windows account, and closed to other accounts before anything runs from it.
- **Still report:** any way to reach the kernel without both; Full Mode chosen or restored without the user choosing it; Standard Mode running elevated without being blocked; files that elevated processes load or execute being writable by a non-administrator.

### D-02 Full Mode exposes the whole `C:\` drive through Jupyter's file browser

- **Why:** An administrator kernel can read the whole disk anyway, so a narrower file browser would look like a boundary without being one.
- **What limits it:** `RootDir` can be narrowed in the Tray settings. Standard Mode locks the root to `SandboxDir` and blocks symlink and junction escapes.
- **Still report:** escapes from `SandboxDir` in Standard Mode; any unauthenticated file access; wording that calls either mode a jail.

### D-03 Standard Mode is not a sandbox for code

- **Why:** Kernel code runs as the signed-in Windows user. A real jail would need a separate account, AppContainer, or VM, which would break the everyday tasks this mode is for.
- **What limits it:** The hard boundary is the non-elevated Limited token. The UI and docs say plainly that this is not full isolation.
- **Still report:** anything that lets Standard Mode gain administrator rights; UI or docs that promise isolation it does not have.

### D-04 The password is locked, long, random, and stored in plain text

- **Why:** People pick weak passwords and lose them. Muse's cloud driver must present the real password to log in, so a one-way hash is not enough for the handoff copy.
- **What limits it:** 36 random characters; only a hash is stored in the Jupyter config; `jupyter-password.txt` sits outside `SandboxDir` with an ACL for the installing user, `SYSTEM`, and `Administrators` only; the user may delete the PC copy after pairing; **Reset Connection Password** invalidates the old one at once.
- **Still report:** the password reaching a command line, environment variable, log, report, screenshot, diagnostic copy, or commit; a broader ACL than described; predictable or biased generation; a silent password change that disconnects the user's Muse.

### D-05 Password login only, with token login turned off

- **Why:** A Jupyter token travels in URLs and logs and would be a second, unlocked way in.
- **What limits it:** `IdentityProvider.token = ""` together with `password_required = True`, a valid stored hash, XSRF checks on, and cross-origin access off.
- **Still report:** any configuration state where an empty token means "no login needed"; startup succeeding without a valid hash; XSRF or origin checks weakened.

### D-06 Plain HTTP inside the Tailscale tunnel, with `allow_remote_access = True`

- **Why:** WireGuard already encrypts and authenticates the path. The cloud VM connects from another tailnet address, which Jupyter rejects unless remote access is allowed.
- **What limits it:** Jupyter binds only to the PC's Tailscale IPv4 address, never `0.0.0.0` and never IPv6. Three firewall rules block the LAN and public networks and exist before Jupyter listens. The driver refuses hosts outside `100.64.0.0/10` or `*.ts.net`.
- **Still report:** any other bind address; a window in which Jupyter listens before the firewall rules exist; the driver sending credentials to another host or following a redirect to one.

### D-07 Tailscale key expiry is turned off on both devices

- **Why:** The default 180-day expiry silently cuts Muse off from an unattended PC.
- **What limits it:** Either device can be revoked from the Tailscale admin console at any time, and the docs describe that as the first step after a loss.
- **Still report:** changes to any other tailnet setting, such as exit nodes, subnet routes, Funnel, Serve, or ACLs.

### D-08 Startup tasks run before sign-in and at the highest level in Full Mode

- **Why:** Muse should still be able to reach the PC after an unattended reboot.
- **What limits it:** Standard Mode registers the same tasks as Limited. The pre-login task can be switched off during setup. The install folder is writable only by `SYSTEM` and `Administrators` in Full Mode.
- **Still report:** a task that points at a path a normal user can write or replace; a RunLevel that does not match the chosen mode.

### D-09 Local work never shows a console window

- **Why:** Popping terminals interrupt the person using the PC. This is a usability rule, not an attempt to hide from the owner.
- **What limits it:** The Companion App's **Command History** tab shows the commands Muse ran. The tray icon is always visible while the bridge runs.
- **Still report:** anything that hides activity from the owner, such as removing the tray icon, disabling the history, or evading Defender or event logging.

### D-10 The command history is a convenience record, not an audit log

- **Why:** The owner wants to see what Muse ran. Code running as administrator can change any file on the PC, so a local log cannot be proof against that same code.
- **What limits it:** The Jupyter server writes the record before the command runs, without relying on the cloud side. Secrets in the formats `text_mask.py` knows are masked before anything reaches the disk. The folder ACL excludes other Windows accounts. Output is never stored.
- **Also deliberate:** Files that Muse reads or writes through Jupyter's file API are not commands and are not listed. Recording fails open. If the recorder breaks, Muse keeps working and the Companion App shows a warning. The owner can clear the history.
- **Still report:** a normal command path that is not recorded; an unmasked secret in a supported format; a recorder error that blocks or changes a command; a silent failure with no warning; the log being readable by other accounts.

### D-11 Pairing hands over the password once through a short-lived listener

- **Why:** It replaces copying a password through chat.
- **What limits it:** The listener binds to the Tailscale address on port 8887 for at most 10 minutes, releases the password once, and only after the person at the PC compares a 6-character code and clicks Approve. The pairing message contains no password. The temporary firewall rule is removed afterwards.
- **Still report:** release without approval, a second release, a code that does not bind both sides, a listener or firewall rule that outlives its session, or the password appearing in the message.

### D-12 Unsigned installer, rolling release, no version numbers

- **Why:** This is a one-person open-source project without a code-signing certificate. The rolling `latest` build always matches `master`.
- **What limits it:** Each build publishes `SHA256SUMS.txt` and `build-info.json` with the commit. The payload is hash-checked before it is unpacked. Setup usually runs from the Downloads folder, where any website can place a file, so it uses nothing that lies next to it: it starts Windows programs by their full path, loads libraries only from Windows, and starts other programs in a folder that only administrators can change. Its own downloads are kept in such a folder as well. Users can build locally with the compiler that ships with Windows. The docs tell people never to turn off Defender or SmartScreen.
- **Still report:** a hash check that can pass on altered files; anything that Setup loads or runs from its own folder or another place that a normal user can write; instructions that weaken Windows protections; downloads of Python or Tailscale that run before their publisher signature is verified.

### D-13 `jupyterlab` and `ipykernel` are not pinned

- **Why:** A pinned version in this repository would already be old on the day somebody installs it.
- **What limits it:** They install from PyPI over HTTPS into an isolated environment inside the install folder.
- **Known gap:** **Update or Repair** keeps the versions that are installed, because a new release could break a working bridge. Newer ones arrive with a fresh environment (delete `jupyter-env`, then choose **Update or Repair**).
- **Still report:** use of another package index, extra unneeded packages, or code that breaks unsafely when a dependency changes.

### D-14 The Tray program is compiled on the user's PC

- **Why:** People can inspect the source that becomes the running program, and it avoids shipping one more unsigned binary.
- **What limits it:** Sources come from the hash-verified payload. The compiler is the one in the Windows .NET Framework folder. A verified prebuilt copy is used only when compiling fails.
- **Still report:** compiling from a folder a normal user can write in Full Mode; an unverified fallback binary.

### D-15 Exit stops Jupyter and disconnects Tailscale

- **Why:** "Exit" should mean Muse can no longer reach the PC.
- **What limits it:** A confirmation explains that every Tailscale connection on the PC drops. The bridge resumes after a reboot.
- **Still report:** the bridge restarting by itself in the same session after the user chose Exit.

### D-16 Muse signs in to web consoles in its own cloud browser

- **Why:** The user gives credentials through Muse's password card, and Muse finishes the task there. The user handles two-factor prompts.
- **What limits it:** Credentials are never pasted as chat text or written to this repository or the PC. Muse uses its own browser, not the user's.
- **Still report:** instructions that ask for a password in plain chat text, store it in a file, or skip a two-factor or CAPTCHA prompt.

## Outside review guides

These public skills were read on 2026-12-25 to decide which are useful for reviewing this project. **None are bundled, installed, or copied here.** Do not add them under `skills/`: that folder ships to users and may be loaded by Muse automatically. Keep a separate checkout outside the repository, pinned to a commit you have read.

| Source and commit read | Used for | Notes |
|---|---|---|
| [trailofbits/skills](https://github.com/trailofbits/skills) `c8b8821` — Differential Review | Reviewing a branch before merge | Its method switches commits, so run it in a separate `git worktree`. |
| Same source — Sharp Edges | Easy-to-misuse settings and APIs | Read-only. Has C# and Python notes, none for PowerShell. |
| Same source — FP Check | Confirming or rejecting one finding | Use the text only. The plugin adds checks that run at the end of every conversation. |
| Same source — Insecure Defaults | Category checklist only | The full workflow starts at least eight agents. |
| Same source — Static Analysis | Not used yet | Needs Semgrep or CodeQL, and downloads third-party rule sets. |
| [anthropics/skills](https://github.com/anthropics/skills) `719bc4d` — Webapp Testing | Headless page-test pattern | Its server helper opens console windows on Windows, which breaks D-09. The tutorial page needs no server. |
| [google-gemini/demolab](https://github.com/google-gemini/demolab) `19edd06` — Frontend Design | Ideas for the tutorial page | Skip its web-font advice, because the tutorial must work offline. Not an officially supported Google product. |

Trail of Bits publishes its skills under CC BY-SA 4.0. This project is MIT, so do not paste their text into this repository. Write findings and checklists in your own words and link to the source.
