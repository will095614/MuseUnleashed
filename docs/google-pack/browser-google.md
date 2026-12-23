# Optional Google Pack — Cloud Browser Multi-Account Guide (browser-google)

> **Optional module (Google Pack):** Covers Google account handling inside Muse's cloud browser for `gemini-web` and `ai-studio`. Core cloud browser preferences and Tailscale admin console rules live in [docs/browser.md](../browser.md).

## Google account handling in Muse's cloud browser

- Sign-in state for both web Gemini (`https://gemini.google.com/`) and AI Studio Playground (`https://aistudio.google.com/prompts/new_chat`) lives in Muse's cloud browser default profile — never open the user's local Chrome as a fallback for cloud login issues.
- **Different Google accounts per channel:** If web Gemini and AI Studio use different Google accounts, sign into the second account inside the same cloud browser default profile (Google account avatar -> **Add another account**), record each channel's account label and `/u/<n>` URL index in cloud `models.md` (never credentials), and verify the displayed account label matches `models.md` before every dispatch.
- **Login walls & consent:** Credentials are entered only via the chat password card; Muse signs in inside the cloud browser while the user assists with 2FA (prefer phone prompt / Google Prompt) and clicks any permission or onboarding consent screen themselves after Muse explains what it grants.
- **Recovery:** If cloud cookies expire or a tab crashes, recover inside the cloud browser or re-run `call-init` for the affected channel; if Google shows an unusual-activity / "browser may not be secure" block, stop immediately without retrying repeatedly or using user-agent workarounds.
