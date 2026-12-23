# call-init — Generalized Channel Initializer (Optional Google Pack)

> **Optional module (Google Pack):** This skill belongs exclusively to the **optional Google Pack**. If `google_pack_enabled` is `false` in `install-state.json`, do **not** run or load this skill; the core MuseUnleashed bridge works completely without it. Google is Provider #1 in this channel-initializer architecture; future providers can register in `google-pack/call_init_runner.py` without modifying the core bridge.

## When to use

- Run once **only after** the user explicitly chooses to enable the optional Google Pack (and selects one or more channels: `agy`, `gemini-web`, `ai-studio`) in `install-state.json`.
- Re-run when adding/removing channels, adding extra `agy` accounts, switching PCs, or when a selected channel's login expires or `models.md` is stale/missing.

## Reporting to the user

Follow these instructions strictly without reciting them: tell the user in plain language which selected channels are ready, which are blocked and why, and what action is needed next. Never cite named rules/skills/doc sections and omit internal evidence (hashes, filenames, PIDs, exit codes) unless asked.

## Real two-stage program architecture

`call-init` is executed by a **real two-stage program**, never faked by the PC installer `.exe` and never improvised ad-hoc:

- **Stage 1 — PC probe (`google-pack/call_init_pc.py`):** Runs strictly headless (`CREATE_NO_WINDOW`) on the Windows PC via `jupyter/kernel.py` (only when `agy` is selected in `install-state.json`). Checks `agy --version`, `agy login --status`, and `agy models`, returning structured JSON without consuming task quota or exposing tokens.
- **Stage 2 — Cloud orchestrator (`google-pack/call_init_runner.py`):** Runs in Muse's cloud workspace. Reads `install-state.json`, invokes Stage 1 for `agy` if selected, collects Muse's cloud-browser login/inventory/minimal-test observations for `gemini-web` and/or `ai-studio` if selected, keeps single-channel blocks isolated so other channels still finish, validates non-Flash test models and billing provenance (`observed` vs `declared`), and atomically writes schema-versioned cloud `models.md` (schema v2) next to cloud `config.json`.

## Required procedure

### 0. Verify selection in `install-state.json`

Read cloud `install-state.json`. Confirm `google_pack_enabled` is `true` and inspect `selected_channels`. **Never probe, sign into, or route to any channel not in `selected_channels`** (unselected channels stay `not_selected`). Note honestly to the user that minimal foreground tests consume a tiny amount of quota on web Gemini / AI Studio, and that regional/account policies or Google ToS restrictions apply (stop immediately if restricted; never circumvent restrictions).

### 1. Channel `agy` (only if `"agy"` in `selected_channels`)

1. Run Stage 1 via `call_init_runner.py --probe-pc-agy` (which executes `google-pack/call_init_pc.py` headlessly over `kernel.py`).
2. If `agy` is missing on the PC, ask whether the user wants to install Antigravity CLI (`irm https://antigravity.google/cli/install.ps1 | iex` in PowerShell, reopen PowerShell, verify `agy --version`) or unselect `agy` in `install-state.json`. Note honestly: in sandbox mode, `agy` runs as the signed-in user and is **not** locked inside `SandboxDir`.
3. If `agy` is signed out (`needs_login`), re-sign in via the verified `agy login --no-browser` cloud-browser route (persistent `JupyterKernel` `subprocess.Popen` stdin pipe -> open URL in cloud browser -> password card credentials + user 2FA if prompted -> feed callback authorization code back via stdin; verified 2026-12-21; see `docs/google-pack/call-agy.md`), or let the user sign in interactively on the PC.
4. Ask whether the user has additional Google accounts for `agy` (separate quota pools). Record account **labels** only (never credentials or OAuth tokens) and each account's live `agy models` list (`logout -> login` to switch; never back up/swap the token file).
5. Do not dispatch a coding task here; readable `agy models` proves credentials are alive.

### 2. Channel `gemini-web` (only if `"gemini-web"` in `selected_channels`)

1. Open `https://gemini.google.com/` in Muse's cloud browser (never local Chrome; see `docs/google-pack/browser-google.md`).
2. Verify sign-in to the intended Google account (add extra account in the cloud browser default profile via avatar / `/u/<n>` if channels use different accounts). If signed out: use credentials from the chat password card to sign in inside the cloud browser; stop and ask the user to assist with 2FA or click any first-time onboarding / consent prompt themselves after you explain clearly what it grants.
3. Inspect the live mode/model selector and per-mode thinking levels (do not hardcode or copy tiers across platforms; record locked/paywalled models as locked). Do not change the user's default selection.
4. Confirm the currently selected model is unlocked and **not** a Flash model (if Flash or locked, stop and ask the user to switch before testing, or record as `not_tested`). Send one minimal foreground test message (e.g. `"Reply OK"`, no recurring timer; minimal test does not ask for model/tier and must not spend money). Record live inventory, account label, billing mode (`subscription_quota` / `observed`), and test result.

### 3. Channel `ai-studio` (only if `"ai-studio"` in `selected_channels`)

1. Open `https://aistudio.google.com/prompts/new_chat` in Muse's cloud browser (never local Chrome).
2. Complete cloud sign-in (chat password card + user 2FA + user-clicked onboarding/consent screens) if needed.
3. **Record billing mode (`observed` vs `declared`):** Inspect the API key status on screen and confirm with the user which mode they use (`subscription_quota` = `No API key selected`, `own_api_key` with key label only, or `paid_project` with project label only — NEVER store API key secrets!). Tag `billing_provenance` as `observed` when verified directly in the UI or `declared` when stated by the user. Never newly link a paid key or enable billing.
4. Inspect the live mainstream chat model menu (exclude Image/Video/Music/Embedding/Robotics and Flash), per-model thinking levels, and Run-settings defaults.
5. **Conditional System instructions check:** Inspect the Playground **System instructions** panel:
   - **Empty:** Write the exact chat-only text from Step 5 of `skills/call-ai-studio/SKILL.md` directly and verify persistence.
   - **Matches:** Keep as-is.
   - **Custom text present:** Explain what is currently there and ask before overwriting; never overwrite silently.
6. Confirm the currently selected model is an available non-Flash chat model under the recorded billing mode (never incur new charges!), send one minimal foreground test message (`"Reply OK"`, no timer), and record the result.

### 4. Write cloud `models.md` via `google-pack/call_init_runner.py` & report

Pass the collected observations JSON to `google-pack/call_init_runner.py --state <install-state.json> --models <cloud-models.md> --observations-json <obs.json>` so `models.md` (schema v2, timestamped, secret-free) is written atomically alongside cloud `config.json` (preserving any previous `models.md` on error).

Report every selected channel individually in plain language (ready / blocked / not tested, billing mode, and any remaining user action). Never claim a blocked channel passed.

## Account and sign-in fallbacks

- **2-Step Verification / passkey:** Ask the user to confirm via phone prompt / Google Prompt (or **Try another way** if cross-device passkey Bluetooth proximity is unavailable in the cloud browser). Never create a passkey on a cloud VM and never ask for passwords or backup codes in chat.
- **Sign-in blocked / unusual activity / verification loop / "browser may not be secure":** Stop immediately without repeating retries; never use stealth/user-agent workarounds. Report the screen and let the user clear trust checks on their normal device or mark the channel `blocked`.
- **Workspace / school SSO or admin restriction:** Never work around admin policies; offer a personal account or mark the channel disabled.

## Self-check / acceptance

- `install-state.json` checked first; unselected channels stayed `not_selected` and untouched.
- `google-pack/call_init_pc.py` (when `agy` selected) and `google-pack/call_init_runner.py` actually ran; cloud `models.md` (schema v2) landed next to cloud `config.json` with check timestamp, per-channel status, account labels (zero secrets), live model inventory, and billing mode tagged `observed`/`declared`.
- Minimal foreground tests completed on non-Flash, non-paid models (or blocked channels clearly reported without blocking other channels).
