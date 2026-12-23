# Optional Google Pack — Quota Routing (quota-routing)

> **Optional module (Google Pack):** Applies only when `google_pack_enabled: true` in `install-state.json`. Never route to any channel not listed in `selected_channels` and marked `enabled` in cloud `models.md`.

Core principle: **Each enabled channel's quota is consumed independently and never mixed; enabled channels and live models are recorded by `call-init` in cloud `models.md`; ask for account (for `agy`) + model + tier before dispatching, listing options directly from `models.md` (skipping only fields already specified for that run).**

## Division across enabled channels

| Pool | Tasks handled | Quota consumed |
|---|---|---|
| **Muse** (core) | Planning, verification, reporting, and default everyday local PC work via Jupyter (`skills/muse-pc/SKILL.md`) | Muse subscription |
| **`agy` pool** (optional) | Coding tasks the user explicitly chooses to dispatch to `agy` | Selected `agy` Google account pool |
| **Web Gemini** (optional) | Tasks the user chooses for web Gemini (quick Q&A, non-local tasks, or vision/image understanding) | Web Gemini quota |
| **AI Studio Playground** (optional) | Pure text conversations (no app building, no local PC files) | Billing mode recorded in `models.md` (`observed` or `declared`; never auto-spent) |

## Decision tree

```text
Task arrives
  │
  ├─ User chose to dispatch this coding task to agy? (Only if "agy" selected in install-state.json)
  │     → call-agy (docs/google-pack/call-agy.md)
  │     Verify enabled in models.md -> run `agy login --status` headless -> report active account ->
  │     ask account + model/tier from models.md -> wait for full task list -> headless WMI + 5-min loop
  │
  ├─ User chose web Gemini (Q&A, non-local, or vision/image)? (Only if "gemini-web" selected)
  │     → call-gemini-web (docs/google-pack/call-gemini-web.md)
  │     Verify enabled in models.md -> ask mode/model + per-mode thinking level (none for Auto) ->
  │     transfer PC images via Jupyter first -> verify selectors every send -> 5-min loop for long runs
  │
  ├─ User chose AI Studio Playground (pure text conversation, no local files)? (Only if "ai-studio" selected)
  │     → call-ai-studio (skills/call-ai-studio/SKILL.md)
  │     Verify enabled in models.md -> verify billing mode matches models.md ->
  │     ask mainstream chat model + per-model thinking level -> verify Step 5 System instructions -> 5-min loop
  │
  └─ Default (planning, verification, reporting, everyday local PC work, anything not dispatched)
        → Muse handles directly via skills/muse-pc/SKILL.md (strictly headless).
          Muse does NOT judge task difficulty and has NO compute-escalation rule.
          Never proactively push dispatching to agy.
```

## Platform tier separation (never copy tiers across platforms)

Read cloud `models.md` (written by `google-pack/call_init_runner.py`, same directory as `config.json`) before asking and list live options directly from it. If `models.md` is missing or stale, remind the user to re-run `call-init` rather than guessing from doc examples.

- **Default routing preference (user may override):** strength order `Carbon > Neon > Helium > Hydrogen > Flash`; within `agy`, `Neon xhigh` ranks above `Orchestrator Neon`. **Do not use Flash models for dispatch.**
- **`agy -p`:** The tier is the model ID itself (e.g., `gemini-4-neon-xhigh`, `gemini-pro-orchestrator-neon`); never add `--effort`.
- **Web Gemini:** Mode/model + per-mode thinking level from `models.md` (`Auto` has no thinking choice; Carbon selectable only when unlocked).
- **AI Studio Playground:** Mainstream chat models only (no Image/Video/Music/Embedding/Robotics/Flash) + per-model thinking level from `models.md`; `Paid`/Carbon selectable only if recorded available under the user's billing setup. Never newly link a paid API key or spend automatically.

## Periodic progress monitoring rule

- **Regular / long dispatched tasks:** Use Muse's built-in **5-minute recurring timer** sending plain-language progress updates, and **clear the timer immediately** when done, failed, stalled, quota-blocked, or killed.
- **Simple test or short tasks:** Run in foreground without a timer.

## Multi-account `agy` & login expiration rules

- Multiple `agy` Google accounts are recorded by **label only** in `models.md` (never credentials or OAuth tokens). Before every `agy` dispatch, run `agy login --status` headless, report the active account, and switch via `agy logout` -> `agy login --no-browser` (verified 2026-12-21; never back up/swap the token file).
- If web Gemini or AI Studio sessions expire in the cloud browser, sign back in inside the cloud browser using chat password card credentials (+ user 2FA) or re-run `call-init` — never switch unprompted to local Chrome.
- If account labels on screen differ from `models.md`, stop and warn the user before dispatching.
