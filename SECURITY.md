# Security Policy (SECURITY.md)

## Repository protection status (verified)

Transparency matters because this repository ships both administrator-run Windows setup code and operating instructions (skills/docs) executed by Muse:

- **Branch protection on `master`:** Currently **`false`** (not enabled on `https://github.com/will095614/MuseUnleashed`).
- **GitHub Private Vulnerability Reporting:** **Not verified enabled** on `/security/advisories`; do not assume the GitHub "Report a vulnerability" form is active.
- **Release binaries:** `MuseUnleashed-Setup.exe` is built automatically in GitHub Actions from `master` (Rolling Release `latest`) with `SHA256SUMS.txt` and `build-info.json` embedding the exact commit SHA. It is **unsigned**; verify `SHA256SUMS.txt` and commit SHA before running, or build locally from source via `scripts/build-installer.ps1`.

## Before you review or report

Some behavior looks dangerous but is intentional, such as the administrator kernel in Full Mode or the plaintext handoff password. Read [docs/security-design-decisions.md](docs/security-design-decisions.md) first: it lists each decision, what limits it, and which nearby problems are still real bugs worth reporting.

## Update trust model

Skills (`skills/*/SKILL.md`) and docs (`docs/*.md`) are executable instructions followed by Muse, and `MuseUnleashed-Setup.exe` runs elevated on your PC. If the upstream repository were compromised, blindly pulling `master` could replace both instructions and PC binaries. Always:

1. Pin a specific commit SHA (matching `build-info.json` and `MuseUnleashed-Setup.exe --version`).
2. Review the plain-language change summary before confirming `update-all`.
3. Never run an `.exe` from an unverified mirror or third-party link.

## What must never be committed to the repo

Never commit any of the following to version control. Deleting the latest commit does not remove a secret from git history: revoke/rotate the exposed secret first, then notify the maintainer.

- Passwords (`jupyter-password.txt` or any account password)
- Tokens (Tailscale, Jupyter, OAuth tokens, GitHub tokens)
- API keys (for any service)
- Private keys and certificates (`.pem`, `.key`, `.pfx`, `.p12`)
- Personal data: Tailscale IPs, Windows usernames/paths, email addresses (other than the public maintainer security contact below), local `config.json`, `MuseBridgeTray.settings.json`, `install-state.json`, `install-report.json`, `models.md`, or dispatch `_prompt*.md` / report files
- Compiled binaries (`*.exe`, `*.msi`)

Keep only placeholders (`<tailscale-ip>`, `<github-username>`, `<workspace-path>`). Always inspect `git status` before committing; `.gitignore` is a guardrail, not a guarantee.

## Threat model for the locked Jupyter password

`MuseUnleashed-Setup.exe` generates a cryptographically random 32+ character password, writes its hash into `<InstallRoot>\MuseBridge\JupyterConfig\jupyter_server_config.json`, and saves the plaintext copy to `<InstallRoot>\MuseBridge\Tray\jupyter-password.txt` with ACLs restricted to the installing user, `SYSTEM`, and `Administrators` (never inside `SandboxDir`).

- **What locking protects against:** Weak human-chosen passwords, typos, and hash/file mismatches.
- **What it does NOT change:** The cloud `driver.py` needs the raw password to log in over Tailscale, so the handoff copy remains plaintext on the cloud workspace (and optionally on the PC). This defends against unauthorized third-party exposure, **not** against your own Muse session.
- **Network defense in depth:** Jupyter binds strictly to the PC's Tailscale IPv4 address (never `0.0.0.0`, never IPv6), token auth and terminals are disabled, and 3 Windows Firewall rules block LAN and Public networks. Optionally configure Tailscale ACLs (`docs/tailscale.md`) so only your Muse cloud VM can reach port 8888.

## Emergency revocation (lost PC or compromised credentials)

1. **Disconnect the PC from Tailscale immediately:** Open `https://login.tailscale.com/admin/machines` from any trusted device and remove/revoke the PC device record.
2. **Stop the local bridge (if you have PC access):** Right-click Tray -> **Exit (stop Jupyter & Tailscale)**, then run `MuseUnleashed-Setup.exe` -> **Uninstall** (or **Reset Connection Password** if you still control the PC, which immediately invalidates old passwords and sessions).
3. **Purge cloud workspace secrets:** Delete `jupyter-password.txt` and `config.json` from Muse's cloud workspace.
4. **If optional Google Pack channels were enabled:** Revoke sessions in your Google Account Security dashboard and run `agy logout` on the PC if accessible.

## Reporting a security vulnerability

Please do **not** open a public GitHub issue containing secrets or unpatched exploit details. Contact the maintainer directly:

- **Email:** `will095614@gmail.com`
- **GitHub:** `@will095614`

Include the commit SHA, file path, line number, and reproduction steps — never include live passwords, tokens, or private keys. Only the latest `master` commit is supported.
