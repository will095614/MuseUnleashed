# Optional Google Pack (google-pack)

> **Optional module:** The Google Pack is **completely optional**. If you decline it, the core MuseUnleashed bridge (`muse-pc` + `update-all`) works with zero Google accounts, zero Google subscriptions, and zero prompts asking again.

## What is included

Four optional skills (`skills/call-init`, `skills/call-agy`, `skills/call-gemini-web`, `skills/call-ai-studio`), a two-stage initializer (`google-pack/call_init_pc.py` + `google-pack/call_init_runner.py`), and three dispatch channels you can enable individually:

- **`agy` (Antigravity CLI):** Local PC coding dispatch (`docs/google-pack/call-agy.md`).
- **`gemini-web` (Web Gemini):** Cloud browser Q&A and image/vision dispatch (`docs/google-pack/call-gemini-web.md`).
- **`ai-studio` (AI Studio Playground):** Cloud browser pure text conversation (`skills/call-ai-studio/SKILL.md`).

## How opt-in, partial selection, and changes work

1. **Asked once in Muse chat:** After Core Cloud Handoff succeeds, Muse asks you once whether you want the optional Google Pack and which channels to enable, writing the answer to cloud `install-state.json` and syncing it to `<InstallRoot>\MuseBridge\Tray\install-state.json` on your PC.
2. **Partial selection honored strictly:** If you enable only `gemini-web`, Muse will never probe or route to `agy` or `ai-studio` (and `check-all.py` keeps `agy CLI` as `SKIP`).
3. **Add or remove channels anytime:** Ask Muse in chat to update `install-state.json`, or re-run `MuseUnleashed-Setup.exe` -> **Advanced options** -> **Optional Google add-ons** and ask Muse to sync.

## Important honest disclosures & risk boundaries

- **Region, account type, and Terms of Service:** Availability of `agy`, web Gemini, and AI Studio Playground varies by region, Google account type (personal vs Google Workspace/school admin policies), and Google's Terms of Service. Automated browser sign-ins can occasionally trigger Google account security challenges or rate limits. If Google blocks a sign-in or an admin policy restricts a service, **stop and report** — never circumvent security checks or policies.
- **Minimal init tests consume a tiny amount of quota:** During `call-init`, sending `"Reply OK"` on web Gemini or AI Studio uses one minimal turn from your recorded quota (never Flash and never incurring new paid charges; `agy` uses `agy models` and consumes zero coding quota).
- **Sandbox mode identity truth for `agy`:** In Sandbox mode, `agy` runs locally as your signed-in Windows user (Limited token) and is **not** locked inside `SandboxDir`.
- **Dispatch data boundaries:** Prompt files and dispatch reports never include your Jupyter bridge password, cloud `config.json`, OAuth tokens, or unrelated private files, and are gitignored (`_prompt*.md`, `REVIEW*.md`). Quota alarms and free-tier Hydrogen API tricks are intentionally excluded from this repository.
- **Other providers:** Most default dispatch rules today cover Google plans; `google-pack/call_init_runner.py` uses an extensible provider registry so other providers can be added over time.

## Uninstalling / cleaning up optional Google Pack credentials & settings

Core PC uninstall (`MuseUnleashed-Setup.exe` -> **Uninstall**) does **not** automatically delete external Google Pack credentials or browser storage. If you enabled the optional Google Pack and want a complete cleanup:

- **Disable pack state:** Run `MuseUnleashed-Setup.exe` -> **Advanced options** -> **Optional Google add-ons** to turn off all channels (or edit/delete cloud `install-state.json` and `models.md`).
- **`agy` CLI OAuth credentials (Windows PC):** Run `agy logout` in a local terminal for any signed-in account and remove local `agy` CLI configuration/credentials if you no longer use Antigravity CLI.
- **Web Gemini & AI Studio cloud browser sessions:** Sign out of Google accounts inside Muse's cloud browser and clear site cookies if desired.
- **AI Studio Playground custom System instructions:** Open AI Studio Playground in the cloud browser and clear/delete any custom System instructions previously entered there.

## Documents in this optional pack

- [docs/google-pack/quota-routing.md](quota-routing.md) — Decision tree, tier separation, and pre-dispatch checklist
- [docs/google-pack/call-agy.md](call-agy.md) — `agy -p` headless WMI wrapper, EXIT checks, and multi-account `logout -> login`
- [docs/google-pack/call-gemini-web.md](call-gemini-web.md) — Web Gemini selector verification and PC image transfer
- [docs/google-pack/browser-google.md](browser-google.md) — Cloud browser multi-account handling for Google channels
