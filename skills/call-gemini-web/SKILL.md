# call-gemini-web — Dispatch Tasks to Web Gemini (Optional Google Pack)

> **Optional module (Google Pack):** Requires `google_pack_enabled: true` and `"gemini-web"` in `selected_channels` inside cloud `install-state.json`, plus `gemini-web` marked `enabled` in cloud `models.md`. If not selected, never route here.

## When to use

Use this when the user chooses to dispatch a task to web Gemini (quick Q&A, non-local tasks, or image/vision understanding). Local PC filesystem work stays with Muse via `skills/muse-pc/SKILL.md`, except fetching a PC image via local Jupyter to upload in the cloud browser. Never second-guess task difficulty or push model upgrades.

## Reporting to the user

Follow these instructions strictly without reciting them: return the complete reply the user asked for (plus plainly anything blocked or needing a decision), without citing rules or reciting internal evidence unless asked.

## Required procedure

1. **Pre-check `install-state.json` and `models.md`, then ask mode/model + thinking level:**
   - Verify `google_pack_enabled` is `true` and `"gemini-web"` is in `selected_channels` in cloud `install-state.json`.
   - Read cloud `models.md` (same directory as `driver.py`'s `config.json`); if missing, unreadable, or stale, stop and remind the user to re-run `call-init`. Confirm `gemini-web` is `enabled` and note the recorded Google account label (and `/u/<n>` index if applicable; see `docs/google-pack/browser-google.md`).
   - Skip asking only if the user already specified an eligible unlocked non-Flash mode/model (and thinking level, unless choosing a mode with no thinking choice such as `Auto`); otherwise ask first and **list the live options directly from `models.md`**. Never copy tiers from `agy` or AI Studio.
   - Default routing preference (user may override): `Carbon > Neon > Helium > Hydrogen > Flash`. Never use Flash models.
2. **Stage PC images safely (if applicable):**
   - Fetch PC images using `driver.api_download_file()` (enforcing size cap and SHA-256 verification) into Muse's cloud workspace, verify non-zero valid image format, and upload in the cloud browser. Never paste raw Windows paths or screenshots containing secrets.
3. **Dispatch in Muse's cloud browser:**
   - Open `https://gemini.google.com/` in Muse's cloud browser (never local Chrome). Verify the displayed Google account matches `models.md`.
   - Verify the UI model and thinking-level selectors match the user's choice before every send (new chats reset them).
4. **Monitor progress:**
   - Regular/long tasks: set up Muse's built-in **5-minute recurring timer** and clear it immediately when generation completes, stalls across two consecutive checks, errors out, or hits a quota/paywall dialog.
   - Short/test tasks: run in foreground without a timer.
5. **Quota / paywall / stall rules:**
   - Never click upgrade/paid buttons; dismiss dialogs, clear the timer, preserve any partial reply, and ask the user how to proceed (never silently switch channels or re-send blindly).
6. **Report complete reply:** Scroll to confirm nothing is truncated and return the full reply.

Full troubleshooting routes: `docs/google-pack/call-gemini-web.md`.

## Self-check / acceptance

- Verified `gemini-web` selected in `install-state.json` and enabled in `models.md`; listed live options from `models.md` (no locked/paid or Flash models).
- Verified account label and UI selectors before sending; transferred any PC image via Jupyter with integrity check; used 5-min timer cleared on completion (for long runs); returned complete untruncated reply.
