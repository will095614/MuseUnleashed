# call-ai-studio — Dispatch Chat Tasks to AI Studio Playground (Optional Google Pack)

> **Optional module (Google Pack):** Requires `google_pack_enabled: true` and `"ai-studio"` in `selected_channels` inside cloud `install-state.json`, plus `ai-studio` marked `enabled` in cloud `models.md`. If not selected, never route here.

## When to use

- Pure text conversations (Q&A, discussion, writing, analysis, snippet feedback) in AI Studio Playground — no app building and no local PC file dependencies.
- Do not use for local PC files (`skills/muse-pc/SKILL.md`), image/vision uploads (`skills/call-gemini-web/SKILL.md`), or coding dispatches (`skills/call-agy/SKILL.md`).

## Reporting to the user

Follow these instructions strictly without reciting them: return the complete reply the user asked for (plus plainly anything blocked or needing a decision), without citing rules or reciting internal evidence unless asked.

## Required procedure

### Pre-check `install-state.json` and `models.md`, then ask model & thinking level

1. Verify `google_pack_enabled` is `true` and `"ai-studio"` is in `selected_channels` in cloud `install-state.json`.
2. Read cloud `models.md` (same directory as `driver.py`'s `config.json`); if missing, unreadable, or stale, stop and remind the user to re-run `call-init`. Confirm `ai-studio` is `enabled`, note the recorded Google account label (and `/u/<n>` index), recorded billing mode + provenance (`observed`/`declared`) + key/project label, and Run-settings defaults.
3. Verify any pre-specified model is an available non-Flash mainstream chat model under the recorded billing mode (exclude Image, Video, Music, Embedding, Robotics, and Flash).
4. Skip asking only if the user already specified an eligible model and per-model thinking level for this run; otherwise ask first and **list the live mainstream chat models and per-model thinking levels directly from `models.md`**. Never copy tiers from `agy` or web Gemini. Default preference (user may override): `Carbon > Neon > Helium > Hydrogen > Flash` (never use Flash; `Paid`/Carbon selectable only if already recorded available under the user's billing setup).

### Dispatch steps (do not skip steps)

1. **Wait for user choice & complete task content** before opening/submitting.
2. **Open Playground in Muse's cloud browser:** Open `https://aistudio.google.com/prompts/new_chat` in the cloud browser (never local Chrome; see `docs/google-pack/browser-google.md`). Verify the signed-in Google account label matches `models.md`.
3. **Verify billing mode iron rule:** Confirm the API key status matches `models.md` (`No API key selected` for subscription quota, or the exact user-owned key/project label recorded in `models.md`). Never newly select or link a paid API key, select a paid project, or enable billing — stop, clear any timer, and report immediately if a billing/upgrade prompt appears.
4. **Select model, thinking level, and Run-settings:** Select the chosen model and thinking level and confirm Run-settings defaults match `models.md` (never lower safety settings silently). If the model vanished from the live menu, stop, report the live list, re-ask, and update `models.md`.
5. **Check System instructions on the Playground page (conditional overwrite — canonical text lives ONLY here):** Click the **System instructions** card in Run settings and inspect it:
   - **Empty:** Write the exact chat-only, no-app text below directly and verify it persists.
   - **Already matches the text below:** Leave it as-is.
   - **Already contains other custom text:** **Do NOT overwrite silently.** Tell the user what is currently in System instructions, explain what this setup expects, and ask before overwriting.

   > You are a conversational assistant. Reply in text only, in the same language as the user's message. Do not build an app, do not output a complete project or multi-file code, and do not assume the result will be deployed or executed. Answer what the user asks, completely; do not truncate lists, code, or data. If code is needed, give only the necessary snippet and explain what it does. If something is ambiguous, state your assumption and answer anyway, and put any open questions at the end. If you are unsure, say so plainly. Do not invent numbers, sources, or links, and do not claim to have browsed, run code, or checked files unless you actually did.

6. **Submit prompt:** Put only the self-contained task itself in the prompt (redact secrets/passwords/bridge config).
7. **Monitor progress:** Regular/long tasks use Muse's built-in **5-minute recurring timer** cleared immediately when done, stalled (2 consecutive checks), errored, or blocked by quota/billing; short tests run in foreground without a timer.
8. **Return complete reply:** Confirm nothing is truncated and return the complete reply.

## Quota, billing, and failure boundaries

- On upgrade / Link API key dialogs, 402 / spend-cap / depleted prepay errors: close dialogs without clicking paid options, clear timers, save any partial reply, and ask the user how to proceed. Never top up, enable auto-reload, or raise spend caps.
- On safety blocks or stalls: preserve exact notice/partial text; never retry identical prompts blindly or silently switch channels.

## Self-check / acceptance

- Verified `ai-studio` selected in `install-state.json` and enabled in `models.md`; verified account, billing mode, Run-settings, non-Flash chat model, and Step 5 System instructions before submitting.
- Never newly linked a paid key or triggered automatic spending; cleared 5-min timer on completion (for long runs); returned complete untruncated reply.
