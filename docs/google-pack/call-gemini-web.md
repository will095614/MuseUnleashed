# Optional Google Pack — Dispatching to Web Gemini (call-gemini-web)

> **Optional module (Google Pack):** Requires `google_pack_enabled: true` and `"gemini-web"` in `selected_channels` in cloud `install-state.json`, plus `gemini-web` marked `enabled` in cloud `models.md`.

## Dispatch procedure

1. **Pre-check `install-state.json` & `models.md`:** Confirm `gemini-web` is selected and `enabled`, note the recorded Google account label (and `/u/<n>` index if applicable), and verify `models.md` is current.
2. **Ask mode/model + thinking level (list options directly from `models.md`):** Skip asking only if the user already specified an eligible unlocked non-Flash option for this run (`Auto` has no thinking choice). Never copy tiers from `agy` or AI Studio, never use Flash models, and never second-guess whether a task is "too hard" for web Gemini.
3. **Transfer PC images safely (if needed):** Fetch PC images into Muse's cloud workspace via `driver.api_download_file()` (enforcing size cap and SHA-256 verification), verify non-zero valid image bytes, and upload inside the cloud browser. Never pass raw Windows paths as text or upload screenshots containing secrets.
4. **Verify live account & UI selectors:** Open `https://gemini.google.com/` in Muse's cloud browser (never local Chrome; see [browser-google.md](browser-google.md)). Confirm the active account matches `models.md` and re-verify model + thinking-level selectors before every send (new chats reset them).
5. **Monitor & report:** Use Muse's 5-minute recurring timer for long runs and clear it immediately on completion, error, two consecutive stalled checks, or quota/paywall dialog (short tests run in foreground without a timer). Scroll to confirm the reply is untruncated before returning it.

## Failure & paywall routes

- **Paywall / upgrade / quota dialog:** Dismiss without clicking any paid/upgrade button, clear active timers, save any partial reply, and ask the user whether to switch models, wait, or use another enabled channel. Never silently switch channels or re-send blindly (re-sending can double-charge quota).
- **Wrong account / vanished model / safety block:** Stop, preserve exact notices/partial output, and ask the user. Never alter safety settings without approval.
