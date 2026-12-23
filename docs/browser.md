# Core Browser Preferences (browser)

> **Headless-only local execution:** Any command Muse runs on the user's Windows PC must run strictly headless (`creationflags=subprocess.CREATE_NO_WINDOW`, PowerShell `-NoProfile -WindowStyle Hidden`, WMI `ShowWindow = [uint16]0`).

This document covers **core** cloud browser rules (Tailscale admin console for 180-day key expiry and general browsing). Optional Google Pack cloud browser multi-account rules live separately in [docs/google-pack/browser-google.md](google-pack/browser-google.md).

## Core principles

- **Use Muse's cloud browser by default** — do not open the user's local Chrome on their Windows PC.
- **Tailscale admin console (`https://login.tailscale.com/admin/machines`):** Always open in Muse's cloud browser when verifying or disabling 180-day key expiry on both the Windows PC and Muse cloud VM. Confirm which identity provider the user uses for Tailscale (Google, GitHub, Microsoft, email/OIDC — do not assume Google), collect credentials only via the chat password card, ask the user to assist with 2FA, and explain any consent screen before letting the user click it themselves.
- **When local Chrome is allowed:** Only if the user explicitly asks, or if a task strictly requires a session or local browser profile that exists only in their PC's Chrome. In that case, ask the user to open Chrome themselves rather than launching Chrome from a kernel.

## Failure routes

- If the cloud browser profile/cookies were cleared or a sign-in challenge appears, recover inside the cloud browser with user assistance rather than switching unprompted to the user's local Chrome.
- Never retry rejected passwords repeatedly (retries can trigger lockouts); stop after one failed attempt and report the exact screen plainly.
