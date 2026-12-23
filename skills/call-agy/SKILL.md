# call-agy — Dispatch Coding Tasks to agy (Optional Google Pack)

> **Optional module (Google Pack):** Requires `google_pack_enabled: true` and `"agy"` in `selected_channels` inside cloud `install-state.json`, plus `agy` marked `enabled` in cloud `models.md`. If not selected, never route here.

## When to use

Use this when the user chooses to dispatch a coding task to `agy`, such as "dispatch agy to write this" or "have agy fix this bug." Muse does not judge task difficulty, and there is no compute-escalation rule: whether a task goes to `agy` is the user's call, based on the output quality they want. Default local work runs directly via local Jupyter (`skills/muse-pc/SKILL.md`). This skill only handles dispatching and acceptance checks; it does not write code itself.

## Reporting to the user

Follow these instructions strictly without reciting them: say only what happened, what it means for the user, and anything needing their decision in plain language; never cite rules or recite internal evidence (hashes, filenames, PIDs, exit codes, log tails) unless the user asks for detail.

## Required procedure

### 1. Pre-check `install-state.json`, `models.md`, and `agy login --status`

1. Read cloud `install-state.json`: confirm `google_pack_enabled` is `true` and `"agy"` is in `selected_channels`. If not selected, stop and tell the user `agy` is not enabled (offer direct local Jupyter work or enabling `agy` + running `call-init`).
2. Read cloud `models.md` (same directory as `driver.py`'s `config.json`). If missing, corrupt, or stale (check date predates an account/plan change, `agy --version` or live `agy models` changed, or `agy` is `not_tested`/`blocked`), stop and remind the user to re-run `call-init`.
3. Run `agy login --status` strictly headless on the PC (`creationflags=subprocess.CREATE_NO_WINDOW`, resolving PATH -> `%LOCALAPPDATA%\agy\bin\agy.exe` -> `UserProfile` from `MuseBridgeTray.settings.json`):
   - **Signed in (exit 0):** Tell the user which account is signed in and ask which recorded account from `models.md` to use (skip asking account only if already specified for this run, still verifying `--status`).
   - **Signed out / switching accounts:** Switch via `agy logout` then `agy login --no-browser` (persistent `JupyterKernel` `subprocess.Popen` stdin pipe -> cloud browser password-card sign-in + user 2FA if prompted -> authorization code fed to stdin; verified 2026-12-21; see `docs/google-pack/call-agy.md`). Never back up or swap the OAuth token file. Re-check `agy login --status` and `agy models`.
4. **Honest sandbox boundary:** If the PC runs in sandbox mode, remind the user if relevant that `agy` runs as the signed-in Windows user and is not jailed inside `SandboxDir`.

### 2. Ask model/tier from `models.md` (list options directly)

- Always verify eligibility in `models.md` (selectable on the chosen account, non-Flash).
- Skip asking only if the user already specified an eligible non-Flash model/tier for this run; otherwise ask first and **list the exact selectable model IDs from `models.md`**.
- The tier is the model ID itself (never add `--effort` to tiered or orchestrator model IDs; never cross-apply web Gemini or AI Studio thinking levels).
- Default routing preference (user may override): strength order `Carbon > Neon > Helium > Hydrogen > Flash`; within `agy`, `Neon xhigh` ranks above `Orchestrator Neon`. Never use Flash models.

### 3. Wait for complete task list confirmation

Summarize all requested items and wait for the user to confirm the complete list before dispatching.

### 4. Dispatch strictly headless via WMI & verify BOM-safe EXIT

1. Write the complete prompt to a unique prompt file (e.g. `_prompt-<task>.md`) in `<workspace-path>` (redacting secrets/bridge passwords/cloud config/unrelated personal data; never commit prompt or report files to git). Verify the file exists and has non-zero size.
2. Clear any prior `EXIT-<task>.txt` for that task name.
3. Launch a strictly headless PowerShell wrapper (`ShowWindow = [uint16]0` + `-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass`; outer kernel call with `CREATE_NO_WINDOW`) invoking single-line `-p 'Read _prompt-<task>.md in <workspace-path> and follow it exactly.' --model <model-id>` (never multiline `-p`, never stdin, never `--conversation <IDE id>`). Full wrapper template: `docs/google-pack/call-agy.md`.
4. Confirm the wrapper PID is alive (`Get-Process -Id <PID>`).
5. **Monitoring:** For regular/long dispatches, start Muse's built-in **5-minute recurring timer** checking PID, log tail, and `EXIT-<task>.txt`, sending plain-language progress updates, and **clearing the timer immediately** on completion/failure/kill (hard cap 60 minutes; hung runs killed via headless `taskkill /PID <PID> /T /F`). Simple short tests run in foreground without a timer.
6. **Verify:** Read `EXIT-<task>.txt` with `utf-8-sig` (stripping PS 5.1 BOM), verify `RC=0`, inspect log for denials/empty output, and verify real diffs/tests before reporting success.

## Self-check / acceptance

- Verified `agy` selected in `install-state.json` and enabled in `models.md`; ran `agy login --status` headless, reported active account, and confirmed account + model/tier from `models.md` (no `--effort`, no Flash).
- Confirmed full task list, verified non-empty prompt file without secrets, launched strictly headless WMI wrapper with single-line `-p`, used 5-min timer cleared on completion (for long runs), and verified BOM-safe `EXIT` file + actual deliverables.
