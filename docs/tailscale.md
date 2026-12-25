# Tailscale (tailscale)

> **Headless-only local execution:** Every command Muse runs on the Windows PC must run strictly headless (`creationflags=subprocess.CREATE_NO_WINDOW`, PowerShell `-NoProfile -WindowStyle Hidden`, WMI `ShowWindow = [uint16]0`).

In MuseUnleashed, Tailscale is used solely as the encrypted WireGuard tunnel between Muse's cloud VM and your Windows PC's local JupyterLab.

## Setup & safety boundaries

- `MuseUnleashed-Setup.exe` installs Tailscale from official `pkgs.tailscale.com` (verifying `Tailscale Inc.` Authenticode signature) if absent, sets `Tailscale` service start type to `Automatic`, and runs `tailscale set --unattended=true` (`set` updates only that flag and does not clobber your other Tailscale settings).
- MuseUnleashed **never** enables Tailscale Funnel or Serve, and **never** changes your exit node, subnet routes, or DNS settings without your consent.
- Register a free personal Tailscale account at `https://login.tailscale.com/` if you do not have one yet (organization tailnets follow your admin's device-approval and key-expiry policies).

## Disable 180-day key expiry on both devices (core closing step)

Tailscale machine keys expire after 180 days by default and silently drop the tunnel. Disabling key expiry on **both** devices (Windows PC + Muse cloud VM) is a required **core** closing step — it does **not** belong to any optional pack and must not be skipped even if you decline optional packs.

1. **Check the user's Tailscale identity provider first:** Tailscale accounts can use Google, GitHub, Microsoft, Apple, email/OIDC, or SSO — **do not assume Google**.
2. Muse opens `https://login.tailscale.com/admin/machines` in Muse's cloud browser (using chat password card credentials + user 2FA if prompted) and disables key expiry on both the Windows PC and Muse cloud VM.
3. If your organization tailnet policy disallows disabling key expiry, do not work around it — record the expiry date and tell the user plainly.

## Connectivity testing (do not use `curl`/`ping` from cloud VM)

- Direct `curl` or `ping` from Muse's cloud VM to `<tailscale-ip>` fails due to the cloud runtime egress proxy (`hatch-egress-proxy:3130`) and is a false signal.
- The only valid end-to-end connectivity test is logging in via `jupyter/driver.py` (which enforces the `100.64.0.0/10` / `*.ts.net` host allowlist and proxy routing).

## Firewall rules & optional Tailscale ACL narrowing

Setup creates three inbound rules for port `8888` **before** Jupyter listens:

| Rule | Purpose |
|---|---|
| `MuseBridge-Allow-Tailnet` | Allow `100.64.0.0/10` and `127.0.0.1` on TCP 8888 |
| `MuseBridge-Block-LAN` | Block private LAN subnets (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`) on TCP 8888 |
| `MuseBridge-Block-Public` | Block Public network profile on TCP 8888 (Tailscale adapter uses Private profile) |

*(A temporary rule `MuseBridge-Handoff-Temp` is created only during one-time PC-approved pairing on port 8887 and deleted unconditionally as soon as pairing ends.)*

**Optional Tailscale ACL restriction:** By default Windows Firewall allows the entire `100.64.0.0/10` tailnet range to reach port 8888 (protected by the locked 32+ char password). If other devices share your tailnet, you can add a Tailscale ACL / grant rule in the Tailscale admin console allowing only your Muse cloud VM device to reach this PC on `tcp:8888`, then verify `driver.py` still logs in while another tailnet device cannot reach port 8888.

## Tailscale IP or device name changes

Jupyter binds strictly to the Tailscale IPv4 address it started with. If your PC's Tailscale IP or MagicDNS name changes:

1. Check the new IP on the PC (`tailscale ip -4` or the Companion App's **Overview** tab).
2. Update `host` in PC `<InstallRoot>\jupyter\config.json` (or run `MuseUnleashed-Setup.exe` -> **Update or Repair**) and update cloud `jupyter/config.json` via `driver.update_config_host("<new-tailscale-ip>")`.
3. Right-click Tray -> **Restart Jupyter** so Jupyter rebinds to the new IP, then run Tray **Check & Repair** (`scripts/check-all.py`).

## Tunnel drops, sleep, and expired keys

- **PC sleep / lid closed / powered off:** The bridge is offline while the PC sleeps or is powered off. After waking, wait for Tailscale to reconnect, test `driver.py`, read any active WMI status file (`PID` + `started_at_utc`), and re-run only if the task actually vanished. Never change Windows power settings silently.
- **Expired Tailscale key:** Rebooting does not renew an expired key. Re-authenticate locally on the PC with `tailscale up --unattended --force-reauth` (never over the tunnel it will drop), then disable key expiry in the admin console.
- **Adapter classified Public:** If `Get-NetConnectionProfile` shows the Tailscale adapter as `Public`, `MuseBridge-Block-Public` will block traffic; switch that adapter profile to `Private`.
