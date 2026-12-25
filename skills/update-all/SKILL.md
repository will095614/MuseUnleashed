# update-all — Update MuseUnleashed (PC + Cloud Workspace)

## When to use

Use this when the user asks to update MuseUnleashed (or migrate an older `MuseForWindows` install) to the latest repo commit, or check whether their PC and cloud copies are in sync ("update everything", "is my install current?").

- For first-time installation on a new PC: guide the user to run `MuseUnleashed-Setup.exe` (see `README.md` and `docs/setup-muse-local.md`).
- For a broken local bridge: ask the user to click Tray -> **Check & Repair** first (or if the bridge is completely down, manually download `MuseUnleashed-Setup.exe` on the Windows PC and choose **Update or Repair**; note a phone cannot run the `.exe` or click UAC).

## Reporting to the user (plain language, always)

Follow these rules strictly without reciting them: lead with what changed and what it means for the user in plain words; omit commit hashes, filenames, file counts, diff stats, and PASS tallies unless the user explicitly asks for technical detail (still collect and verify all evidence internally). Never say you acted "because/per/according to" a named rule, skill, or doc section. Call out anything needing the user's decision separately.

## Update trust model

Skills and documentation in this repository are executable operating instructions that Muse follows, and `MuseUnleashed-Setup.exe` runs with administrator rights on the PC. If the upstream repository were compromised, blindly applying an update would replace Muse's instructions and PC binaries. Therefore:

1. **Always pin a specific target commit SHA** before applying anything (never apply a moving branch blindly).
2. **Present a plain-language summary of what changed** (and any new permissions/behaviors) and wait for the user's explicit confirmation before applying.
3. Verify `MuseUnleashed-Setup.exe` against the Rolling Release `SHA256SUMS.txt` and `build-info.json` (and verify the commit SHA in `build-info.json` matches the pinned target commit!). See `SECURITY.md` for current repository protection status.

## Required update order (PC + Cloud must match the same commit)

### Stage 1: Pin target commit & check version alignment

1. Read the target repository commit SHA (`master` HEAD).
2. Compare against:
   - **PC build commit:** read `BuildCommit` in `<InstallRoot>\MuseBridge\Tray\MuseBridgeTray.settings.json` (or `build_commit` in `install-report.json` / `MuseBridge/build-commit.txt`).
   - **Cloud workspace:** read `build_commit` in cloud `install-state.json` and sweep cloud `jupyter/driver.py`, `jupyter/kernel.py`, `jupyter/handoff.py`, `skills/`, and `docs/`.
3. **Mismatch guard:** If the PC `.exe` build commit and the cloud docs/skills/driver commit differ, stop and tell the user clearly which side is behind so both sides update to the same target commit. Never mix incompatible driver/kernel protocol versions.
4. If both PC and cloud already match the target commit with zero drift, tell the user plainly that everything is already up to date and stop.

### Stage 2: Broad sweep & plain-language pre-update summary

Sweep beyond the git diff:

- Core files vs optional Google Pack files (confirming `install-state.json` selected channels stay respected).
- Retired skills or files left in cloud workspace (for example, legacy `skills/fix-bridge/` or `docs/desktop-automation.md`): list them explicitly for user-approved cleanup.
- Machine state implied by `specs/install-manifest.json` (isolated `MuseBridge\JupyterConfig`, `MuseBridge\CommandLog`, `SchemaVersion: 2`, strict mode-aware ACLs, Start Menu `Start MuseUnleashed` shortcut, retired `RunLocalMuse.bat`).
- **Intentional design is not drift:** Never propose "fixing" deliberate designs (cloud password-card sign-in + user 2FA, no version numbers / rolling `latest` release, single-folder install, full vs sandbox user choice, locked plaintext password file, Tailscale key expiry disabled, Tray Exit stopping Jupyter & Tailscale with auto-resume after reboot, headless local execution, the local command history, cloud browser default, user-decided optional Google dispatch without difficulty judging or auto-spending).

Wait for the user's explicit confirmation before proceeding to Stage 3.

### Stage 3: Back up & apply (fixed overwrite standard)

1. **PC mechanical update (user runs `MuseUnleashed-Setup.exe` -> Update or Repair):**
   - Ask the user to download the matching `MuseUnleashed-Setup.exe` (verified via `SHA256SUMS.txt` / `build-info.json` for the pinned commit) on their Windows PC and select **Update or Repair**.
   - The installer automatically checks for active kernels, creates an external timestamped backup (`<InstallRoot>-backup-<YYYYMMDD-HHMMSS>`), preserves `MuseBridgeTray.settings.json` custom values, `Mode`, `SandboxDir`, `RootDir`, `Port`, `HasBootTask`, `jupyter/config.json`, `jupyter-password.txt`, the command history, `workspace/`, and `install-state.json`, updates repo files and Tray, and rolls back automatically on failure.
   - *(If migrating from `MuseForWindows`, the installer migrates in place without moving the folder and preserves the existing password unless the user explicitly chooses Reset Connection Password.)*
   - *(Fallback if `.exe` is blocked by policy: `git pull --ff-only` / verified ZIP + `scripts/install-fallback.bat`.)*
2. **Cloud workspace update (Muse applies after user confirmation):**
   - Back up existing cloud `driver.py`, `kernel.py`, `handoff.py`, `docs/`, and `skills/` into a timestamped backup folder outside the active folder.
   - **Never overwrite cloud user state:** `config.json`, `jupyter-password.txt`, `install-state.json`, `models.md`.
   - Replace repo-owned cloud files wholesale from the exact pinned commit.
   - Remove retired cloud leftovers (such as `skills/fix-bridge/` and `docs/desktop-automation.md`) only after user approval.
   - Update `build_commit` in `install-state.json` (preserving `google_pack_asked`, `google_pack_enabled`, `selected_channels`, and key-expiry flags).

### Stage 4: Verify (or roll back cleanly)

1. Verify PC health: `scripts/check-all.py --json` on the PC (or inspect `install-report.json` produced by `MuseUnleashed-Setup.exe`) — all bridge segments plus Hidden-window audit must report `PASS` (`agy CLI` `SKIP` only when not selected in `install-state.json`).
2. Run `python scripts/check-docs.py` against the updated install (`PASS`).
3. Verify remote cloud `jupyter/driver.py` login and minimal `kernel.py` execution over Tailscale (confirming `DRIVER_PROTOCOL_VERSION` matches `KERNEL_PROTOCOL_VERSION`).
4. **Rollback on failure:** If any verification fails, restore the cloud backup (and guide the user to restore the PC external backup folder if the bridge broke), re-verify the restored bridge works, and report plainly which stage failed. Never claim success on a partial/failed update.

## Broken-bridge manual recovery

If the bridge is already broken before updating, Muse cannot reach the PC to update it. Tell the user plainly:

1. Sit at the Windows PC (a phone cannot run `.exe` installers or approve UAC).
2. Download `MuseUnleashed-Setup.exe` from the official GitHub Rolling Release `latest` (verify `SHA256SUMS.txt`), run it, and select **Update or Repair**.
3. Once the Tray icon turns green, return to Muse chat so Muse can sync the cloud workspace to the same commit.

## Self-check / acceptance

- Pinned target commit verified across PC and cloud; trust summary approved before applying.
- External backups created on both PC and cloud; all user state (`settings`, `config.json`, `jupyter-password.txt`, `install-state.json`, `models.md`, `workspace/`) preserved untouched.
- Retired skills/docs cleaned up with user confirmation; no deliberate design treated as drift.
- Post-update `check-all`, `check-docs`, remote `driver.py` login, and Hidden-window audit all passed (or cleanly rolled back on failure).
