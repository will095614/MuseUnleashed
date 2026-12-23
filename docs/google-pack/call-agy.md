# Optional Google Pack — Dispatching to agy (call-agy)

> **Optional module (Google Pack):** Requires `google_pack_enabled: true` and `"agy"` in `selected_channels` in cloud `install-state.json`, plus `agy` marked `enabled` in cloud `models.md`.

## When to dispatch

**Dispatching is always the user's choice.** Muse does not judge task difficulty, and there is no compute-escalation rule: whether a coding task goes to `agy` is decided by the user based on the output quality they want. Default local PC work stays with Muse via local Jupyter (`skills/muse-pc/SKILL.md`).

- **Optional installation on PC:** `irm https://antigravity.google/cli/install.ps1 | iex` (installs to `%LOCALAPPDATA%\agy\bin`), reopen PowerShell, verify `agy --version`, sign in once, and verify `agy models`.
- **Honest sandbox boundary:** Even when MuseUnleashed runs in Sandbox mode, `agy` executes as your signed-in Windows user and is **not** confined to `SandboxDir`.

## Pre-check, active account, and model/tier

1. Confirm `"agy"` is selected in `install-state.json` and `enabled` in cloud `models.md` (re-run `call-init` if missing or stale).
2. Run `agy login --status` strictly headless (`creationflags=subprocess.CREATE_NO_WINDOW`). Report the active account and ask which recorded account from `models.md` to use (skipping only if already specified for this run, still verifying `--status`).
3. Ask for model/tier listing exact live options from `models.md` (skipping only if already specified and eligible). The tier is the model ID itself; **never add `--effort`** to tiered or orchestrator model IDs, never copy web Gemini or AI Studio thinking levels, and never use Flash models. Default preference (overridable): `Carbon > Neon > Helium > Hydrogen > Flash`; within `agy`, `Neon xhigh > Orchestrator Neon`.
4. Wait for the user to confirm the complete task list before dispatching.

## Headless WMI wrapper & BOM-safe EXIT specification

Write the complete prompt (redacting bridge passwords, cloud config, OAuth tokens, and unrelated private data; never commit prompt/report files) to a unique file (e.g., `_prompt-<task>.md`) in `<workspace-path>`, verify `Length > 0`, delete any previous `EXIT-<task>.txt`, and launch strictly headless via WMI (`ShowWindow = [uint16]0` + `-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass`; outer kernel call with `CREATE_NO_WINDOW`):

```powershell
# _agy_wrapper.ps1: run agy -p, write log and EXIT status file
$ErrorActionPreference = 'Continue'
Set-Location '<workspace-path>'
$agyExe = if ($env:LOCALAPPDATA) { Join-Path $env:LOCALAPPDATA 'agy\bin\agy.exe' } else { '' }
if (-not $agyExe -or -not (Test-Path -LiteralPath $agyExe)) {
    $settingsPath = '<InstallRoot>\MuseBridge\Tray\MuseBridgeTray.settings.json'
    if (Test-Path -LiteralPath $settingsPath) {
        $userProfile = ((Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8).TrimStart([char]0xFEFF) | ConvertFrom-Json).UserProfile
        if ($userProfile) { $agyExe = Join-Path $userProfile 'AppData\Local\agy\bin\agy.exe' }
    }
}
if (-not $agyExe -or -not (Test-Path -LiteralPath $agyExe)) {
    "ERROR: agy.exe not found at $agyExe" | Out-File -FilePath '<workspace-path>\agy-<task>.log' -Encoding utf8
    "RC=127" | Out-File -FilePath '<workspace-path>\EXIT-<task>.txt' -Encoding utf8
    Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz' | Out-File -FilePath '<workspace-path>\EXIT-<task>.txt' -Encoding utf8 -Append
    exit 127
}
$LASTEXITCODE = -1
& $agyExe -p 'Read _prompt-<task>.md in <workspace-path> and follow it exactly.' --model <model-id> *>&1 | Out-File -FilePath '<workspace-path>\agy-<task>.log' -Encoding utf8
"RC=$LASTEXITCODE" | Out-File -FilePath '<workspace-path>\EXIT-<task>.txt' -Encoding utf8
Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz' | Out-File -FilePath '<workspace-path>\EXIT-<task>.txt' -Encoding utf8 -Append
```

```powershell
$si = New-CimInstance -ClassName Win32_ProcessStartup -Property @{ ShowWindow = [uint16]0 } -ClientOnly
$res = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = 'powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "<workspace-path>\_agy_wrapper.ps1"'; ProcessStartupInformation = $si }
```

- Single-line `-p` ONLY (multiline `-p` exits `2`; stdin does not work; CLI and IDE conversations are separate so `--conversation <IDE id>` returns `not_found`).
- PowerShell 5.1 `Out-File -Encoding utf8` writes a UTF-8 BOM: always decode `EXIT-<task>.txt` with `utf-8-sig` (or strip `\ufeff`) before checking `RC=0`.
- Monitor regular/long dispatches with a 5-minute recurring timer (hard cap 60 min; hung tasks killed via headless `taskkill /PID <PID> /T /F`), and clear the timer immediately on finish/failure/kill.
- Verify real deliverables (log free of denials/empty output, actual diffs and tests), never trusting `RC=0` alone. Never pass `--dangerously-skip-permissions`.

## Multiple `agy` accounts (`logout -> login`)

Because `agy` stores one active session at a time, switching accounts uses `agy logout` followed by `agy login --no-browser` (NEVER back up or swap the OAuth token file):

1. Keep one `JupyterKernel` open across the sign-in turns (always call `k.close()` in `finally`). Launch `proc = subprocess.Popen([agy_exe, "login", "--no-browser"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, creationflags=subprocess.CREATE_NO_WINDOW)` and read stdout until the sign-in URL appears.
2. Open the URL in Muse's cloud browser, sign in with chat password card credentials (user assists if 2FA appears), and feed the callback authorization code + `\n` to `proc.stdin` in the second `execute()` turn, waiting for exit code `0`. *(Verified end-to-end on 2026-12-21; 2FA did not trigger in that test and requires user cooperation when shown.)*
3. Re-check `agy login --status` and `agy models`, updating `models.md` if that account's inventory changed.
