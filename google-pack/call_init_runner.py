#!/usr/bin/env python3
"""Optional Google Pack - Stage 2 (Cloud-side) generalized channel initializer.

Orchestrates channel initialization from Muse's cloud workspace:
  1. Reads ``install-state.json`` to confirm which optional packs and channels
     the user selected (never probes or activates unselected channels).
  2. For PC-local channels (currently ``google/agy``), executes Stage 1
     (``google-pack/call_init_pc.py``) on the Windows PC via ``jupyter/kernel.py``
     (strictly headless, auto-deleting its own kernel).
  3. For cloud-browser channels (``google/gemini-web``, ``google/ai-studio``,
     or future providers registered in ``PROVIDERS``), accepts structured
     observations collected by Muse in the cloud browser (account label,
     live model inventory, billing mode with provenance ``observed`` or
     ``declared``, minimal foreground test result, and Run-settings defaults).
  4. Keeps single-channel failures isolated: a blocked channel is marked
     ``blocked`` / ``not_tested`` without blocking other channels.
  5. Rejects Flash models in minimal tests and validates billing provenance.
  6. Atomically writes schema-versioned ``models.md`` (``schema_version: 2``)
     alongside cloud ``config.json``, preserving any existing ``models.md``
     on write failure.
"""
import argparse
import datetime
import json
import os
import sys

MODELS_MD_SCHEMA_VERSION = 2
VALID_BILLING_MODES = ("subscription_quota", "own_api_key", "paid_project", "unknown")
VALID_BILLING_PROVENANCE = ("observed", "declared")

# Extensible provider registry: Google is provider #1; additional providers can
# register channels here without changing the core bridge or models.md schema.
PROVIDERS = {
    "google": {
        "display_name": "Google Pack (Optional)",
        "channels": {
            "agy": {"surface": "pc_cli", "display_name": "agy (Antigravity CLI)"},
            "gemini-web": {"surface": "cloud_browser", "display_name": "Web Gemini"},
            "ai-studio": {"surface": "cloud_browser", "display_name": "AI Studio Playground"},
        },
    },
}


def is_flash_model(model_name):
    """Return True if a model name represents a Flash model (banned for dispatch/init test)."""
    return "flash" in str(model_name or "").strip().lower()


def load_install_state(state_path):
    """Load install-state.json; returns default disabled state if absent."""
    if not state_path or not os.path.isfile(state_path):
        return {
            "schema_version": 1,
            "google_pack_asked": False,
            "google_pack_enabled": False,
            "selected_channels": [],
        }
    with open(state_path, "r", encoding="utf-8-sig") as f:
        data = json.load(f)
    if not isinstance(data, dict):
        raise ValueError("install-state.json must be a JSON object")
    sv = data.get("schema_version", 1)
    if sv != 1:
        raise ValueError("unsupported install-state.json schema_version: %r" % (sv,))
    return data


def save_install_state(state_path, state):
    """Atomically write install-state.json (schema v1)."""
    state = dict(state)
    state["schema_version"] = 1
    state["updated_at_utc"] = (
        datetime.datetime.now(datetime.timezone.utc).isoformat().replace("+00:00", "Z")
    )
    parent = os.path.dirname(os.path.abspath(state_path))
    if parent:
        os.makedirs(parent, exist_ok=True)
    tmp = state_path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        json.dump(state, f, indent=2)
        f.write("\n")
    os.replace(tmp, state_path)
    return state


def run_pc_agy_stage(repo_root, config_path=None, settings_path=None):
    """Execute Stage 1 (call_init_pc.py) on the Windows PC via jupyter/kernel.py."""
    jupyter_dir = os.path.join(os.path.abspath(repo_root), "jupyter")
    if jupyter_dir not in sys.path:
        sys.path.insert(0, jupyter_dir)
    import driver
    import kernel

    pc_script_path = os.path.join(os.path.abspath(repo_root), "google-pack", "call_init_pc.py")
    with open(pc_script_path, "r", encoding="utf-8") as f:
        pc_src = f.read()

    cfg = driver.load_config(config_path)
    code = (
        "import json\n"
        "_ns = {}\n"
        "exec(%r, _ns)\n"
        "print(json.dumps(_ns['probe_agy'](settings_path=%r)))\n"
        % (pc_src, settings_path)
    )
    with kernel.JupyterKernel(config=cfg) as k:
        out, err, timed_out = k.execute(code, timeout=60)
    if timed_out:
        return {
            "status": "blocked",
            "error": "PC agy probe timed out",
        }
    lines = [ln.strip() for ln in (out or "").splitlines() if ln.strip()]
    if not lines:
        return {
            "status": "blocked",
            "error": "PC agy probe error: %s" % ((err or "").strip() or "empty stdout"),
        }
    try:
        parsed = json.loads(lines[-1])
    except Exception as exc:
        return {
            "status": "blocked",
            "error": "PC agy probe invalid JSON: %s" % exc,
        }
    if not isinstance(parsed, dict):
        return {
            "status": "blocked",
            "error": "PC agy probe returned non-object JSON",
        }
    return parsed


def validate_channel_record(channel_id, record):
    """Validate and normalize one channel record before writing models.md."""
    rec = dict(record or {})
    status = str(rec.get("status") or "not_tested").strip().lower()
    allowed_statuses = ("enabled", "blocked", "not_selected", "not_tested", "needs_login")
    if status not in allowed_statuses:
        raise ValueError("channel %s: invalid status %r" % (channel_id, status))
    rec["status"] = status

    billing_mode = str(rec.get("billing_mode") or "unknown").strip().lower()
    if billing_mode not in VALID_BILLING_MODES:
        raise ValueError("channel %s: invalid billing_mode %r" % (channel_id, billing_mode))
    rec["billing_mode"] = billing_mode

    provenance = str(rec.get("billing_provenance") or "declared").strip().lower()
    if provenance not in VALID_BILLING_PROVENANCE:
        raise ValueError(
            "channel %s: invalid billing_provenance %r (expected observed or declared)"
            % (channel_id, provenance)
        )
    rec["billing_provenance"] = provenance

    test_model = rec.get("test_model")
    if test_model and is_flash_model(test_model):
        raise ValueError(
            "channel %s: minimal test must not use Flash model %r"
            % (channel_id, test_model)
        )
    if rec.get("paid_key_newly_linked"):
        raise ValueError(
            "channel %s: refusing record that newly linked a paid API key without consent"
            % channel_id
        )

    rec.setdefault("account_labels", [])
    rec.setdefault("models", [])
    rec.setdefault("locked_models", [])
    rec.setdefault("test_result", "not_run")
    rec.setdefault("remaining_action", "None")
    return rec


def render_models_md(inventory):
    """Render schema-versioned cloud models.md (human + Muse readable, zero secrets)."""
    checked_at = inventory.get("checked_at_utc") or (
        datetime.datetime.now(datetime.timezone.utc).isoformat().replace("+00:00", "Z")
    )
    lines = [
        "# Channel Model Inventory (models.md)",
        "",
        "<!-- museunleashed-models-schema: %d -->" % MODELS_MD_SCHEMA_VERSION,
        "",
        "- **Schema version:** `%d`" % MODELS_MD_SCHEMA_VERSION,
        "- **Checked at (UTC):** `%s`" % checked_at,
        "- **Google Pack enabled:** `%s`" % ("true" if inventory.get("google_pack_enabled") else "false"),
        "- **Selected channels:** `%s`" % (", ".join(inventory.get("selected_channels") or []) or "none"),
        "- **Secret policy:** Account labels and billing mode labels only. No passwords, OAuth tokens, or API keys are stored here.",
        "",
        "## Channel Summary",
        "",
        "| Provider | Channel | Status | Account Label(s) | Billing Mode (Provenance) | Minimal Test | Remaining Action |",
        "|---|---|---|---|---|---|---|",
    ]
    channels = inventory.get("channels") or {}
    for key, rec in channels.items():
        provider = rec.get("provider", "google")
        accts = ", ".join(rec.get("account_labels") or []) or "-"
        billing = "%s (%s)" % (rec.get("billing_mode", "unknown"), rec.get("billing_provenance", "declared"))
        if rec.get("billing_label"):
            billing += " [%s]" % rec["billing_label"]
        lines.append(
            "| %s | %s | %s | %s | %s | %s | %s |"
            % (
                provider,
                key,
                rec.get("status", "not_tested"),
                accts,
                billing,
                rec.get("test_result", "not_run"),
                rec.get("remaining_action", "None"),
            )
        )

    lines.append("")
    lines.append("## Per-Channel Live Inventory")
    lines.append("")
    for key, rec in channels.items():
        lines.append("### %s" % key)
        lines.append("")
        lines.append("- **Status:** `%s`" % rec.get("status", "not_tested"))
        if rec.get("version"):
            lines.append("- **CLI Version:** `%s`" % rec["version"])
        if rec.get("account_labels"):
            lines.append("- **Account label(s):** %s" % ", ".join("`%s`" % a for a in rec["account_labels"]))
        if rec.get("tier_label"):
            lines.append("- **Subscription tier label seen:** `%s`" % rec["tier_label"])
        lines.append(
            "- **Billing mode:** `%s` (`%s`)"
            % (rec.get("billing_mode", "unknown"), rec.get("billing_provenance", "declared"))
        )
        if rec.get("billing_label"):
            lines.append("- **Billing key/project label:** `%s`" % rec["billing_label"])
        if rec.get("run_settings_defaults"):
            lines.append("- **Run-settings defaults:** `%s`" % json.dumps(rec["run_settings_defaults"], sort_keys=True))
        if rec.get("system_instructions_status"):
            lines.append("- **System instructions:** `%s`" % rec["system_instructions_status"])
        if rec.get("models"):
            lines.append("- **Selectable models (live check):**")
            for m in rec["models"]:
                lines.append("  - `%s`" % m)
        else:
            lines.append("- **Selectable models (live check):** none recorded")
        if rec.get("locked_models"):
            lines.append("- **Locked / paywalled models:** %s" % ", ".join("`%s`" % m for m in rec["locked_models"]))
        if rec.get("error"):
            lines.append("- **Last error / block reason:** %s" % rec["error"])
        lines.append("")

    lines.append("## Default Routing Preference (User May Override)")
    lines.append("")
    lines.append("- Strength order: `Carbon > Neon > Helium > Hydrogen > Flash` (do not use Flash models for dispatch).")
    lines.append("- Within `agy`: `Neon xhigh` ranks above `Orchestrator Neon`.")
    lines.append("- Never route to a channel marked `not_selected`, `blocked`, or `not_tested`.")
    lines.append("")
    return "\n".join(lines)


def write_models_md_atomic(models_path, inventory):
    """Write models.md atomically; existing models.md stays intact on error."""
    content = render_models_md(inventory)
    parent = os.path.dirname(os.path.abspath(models_path))
    if parent:
        os.makedirs(parent, exist_ok=True)
    tmp = models_path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        f.write(content)
    os.replace(tmp, models_path)
    return models_path


def run_call_init(
    state_path,
    models_path,
    observations=None,
    pc_probe_fn=None,
):
    """Execute Stage 2 channel initialization respecting install-state.json.

    Single-channel failures never abort other channels; unselected channels are
    explicitly marked ``not_selected`` and skipped.
    """
    state = load_install_state(state_path)
    google_enabled = bool(state.get("google_pack_enabled"))
    selected = set(state.get("selected_channels") or [])
    observations = dict(observations or {})
    checked_at = datetime.datetime.now(datetime.timezone.utc).isoformat().replace("+00:00", "Z")

    channel_results = {}
    for ch_id in PROVIDERS["google"]["channels"]:
        if not google_enabled or ch_id not in selected:
            channel_results[ch_id] = validate_channel_record(ch_id, {
                "provider": "google",
                "status": "not_selected",
                "billing_mode": "unknown",
                "billing_provenance": "declared",
                "test_result": "skipped (channel not selected)",
                "remaining_action": "Enable in install-state.json or MuseUnleashed Setup to use",
            })
            continue

        if ch_id == "agy":
            obs = dict(observations.get("agy") or {})
            if pc_probe_fn is not None:
                try:
                    pc_res = pc_probe_fn()
                except Exception as e:
                    pc_res = {"status": "blocked", "error": str(e)}
            else:
                pc_res = obs
            st = pc_res.get("status", "not_tested")
            if st == "not_installed":
                st = "blocked"
            elif st == "empty_models":
                st = "blocked"
            labels = list(obs.get("account_labels") or [])
            if pc_res.get("active_account_label") and pc_res["active_account_label"] not in labels:
                labels.insert(0, pc_res["active_account_label"])
            rec = {
                "provider": "google",
                "status": st if st in ("enabled", "blocked", "needs_login", "not_tested") else "blocked",
                "version": pc_res.get("version"),
                "account_labels": labels,
                "models": list(pc_res.get("models") or []),
                "locked_models": list(obs.get("locked_models") or []),
                "billing_mode": obs.get("billing_mode", "subscription_quota"),
                "billing_provenance": obs.get("billing_provenance", "declared"),
                "tier_label": obs.get("tier_label"),
                "test_result": "agy --version & agy models readable" if st == "enabled" else (pc_res.get("error") or st),
                "error": pc_res.get("error"),
                "remaining_action": "None" if st == "enabled" else "Install/sign in agy on PC and re-run call-init",
            }
            channel_results[ch_id] = validate_channel_record(ch_id, rec)
        else:
            obs = dict(observations.get(ch_id) or {})
            if not obs:
                obs = {
                    "provider": "google",
                    "status": "not_tested",
                    "billing_mode": "unknown",
                    "billing_provenance": "declared",
                    "test_result": "pending cloud browser login and minimal test",
                    "remaining_action": "Complete cloud browser check via call-init",
                }
            else:
                obs.setdefault("provider", "google")
            channel_results[ch_id] = validate_channel_record(ch_id, obs)

    inventory = {
        "schema_version": MODELS_MD_SCHEMA_VERSION,
        "checked_at_utc": checked_at,
        "google_pack_enabled": google_enabled,
        "selected_channels": sorted(selected) if google_enabled else [],
        "channels": channel_results,
    }
    if google_enabled:
        write_models_md_atomic(models_path, inventory)
    return inventory


def main():
    parser = argparse.ArgumentParser(
        description="Stage 2 (Cloud-side) MuseUnleashed call-init orchestrator."
    )
    parser.add_argument("--state", required=True, help="Path to cloud install-state.json.")
    parser.add_argument("--models", required=True, help="Output path for cloud models.md.")
    parser.add_argument(
        "--observations-json",
        default=None,
        help="Optional JSON file containing cloud-browser observations for selected channels.",
    )
    parser.add_argument(
        "--probe-pc-agy",
        action="store_true",
        help="Run Stage 1 call_init_pc.py on the Windows PC via jupyter/kernel.py when agy is selected.",
    )
    parser.add_argument("--config", default=None, help="Path to cloud jupyter/config.json.")
    parser.add_argument("--pc-settings", default=None, help="Optional PC MuseBridgeTray.settings.json path.")
    args = parser.parse_args()

    obs = {}
    if args.observations_json:
        with open(args.observations_json, "r", encoding="utf-8-sig") as f:
            obs = json.load(f)

    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    probe_fn = None
    if args.probe_pc_agy:
        probe_fn = lambda: run_pc_agy_stage(
            repo_root, config_path=args.config, settings_path=args.pc_settings
        )

    inv = run_call_init(
        state_path=args.state,
        models_path=args.models,
        observations=obs,
        pc_probe_fn=probe_fn,
    )
    print(json.dumps(inv, indent=2))


if __name__ == "__main__":
    main()
