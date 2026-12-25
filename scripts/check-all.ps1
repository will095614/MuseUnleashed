<#
.SYNOPSIS
  Thin PowerShell wrapper for scripts/check-all.py with native PowerShell
  fallback diagnostics when Python or the venv is missing or broken.
#>
[CmdletBinding()]
param(
    [string]$InstallRoot = '',
    [string]$ConfigPath = '',
    [string]$InstallStatePath = '',
    [int]$KernelWarnAbove = 10,
    [switch]$Json,
    [switch]$SkipHiddenAudit
)

$ErrorActionPreference = 'Continue'
if (-not $InstallRoot) { $InstallRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path }
$InstallRoot = [System.IO.Path]::GetFullPath($InstallRoot)
$PyScript = Join-Path $PSScriptRoot 'check-all.py'
$VenvPy = Join-Path $InstallRoot 'jupyter-env\Scripts\python.exe'

function Test-WorkingPython([string]$Candidate) {
    if (-not $Candidate) { return $false }
    try {
        $null = & $Candidate -c "import sys, json" 2>$null
        return ($LASTEXITCODE -eq 0)
    } catch {
        return $false
    }
}

$pyExe = $null
if ((Test-Path -LiteralPath $VenvPy) -and (Test-WorkingPython $VenvPy)) {
    $pyExe = $VenvPy
} else {
    $cmdPy = Get-Command python -ErrorAction SilentlyContinue
    if ($cmdPy -and $cmdPy.Source -notmatch 'WindowsApps' -and (Test-WorkingPython $cmdPy.Source)) {
        $pyExe = $cmdPy.Source
    } elseif ((Get-Command py -ErrorAction SilentlyContinue) -and (Test-WorkingPython 'py')) {
        $pyExe = 'py'
    }
}

if ($pyExe -and (Test-Path -LiteralPath $PyScript)) {
    $pyArgs = @($PyScript, '--install-root', $InstallRoot, '--kernel-warn-above', "$KernelWarnAbove")
    if ($ConfigPath) { $pyArgs += @('--config', $ConfigPath) }
    if ($InstallStatePath) { $pyArgs += @('--install-state', $InstallStatePath) }
    if ($Json) { $pyArgs += '--json' }
    if ($SkipHiddenAudit) { $pyArgs += '--skip-hidden-audit' }
    & $pyExe @pyArgs
    exit $LASTEXITCODE
}

# Native PowerShell minimal fallback when Python/venv is missing or broken.
$segments = @()
$anyFail = $false
function Add-FallbackSeg([string]$Name, [string]$State, [string]$Detail) {
    if ($State -eq 'FAIL') { $script:anyFail = $true }
    $script:segments += [ordered]@{ name = $Name; state = $State; detail = $Detail }
    if (-not $Json) { Write-Host "[$State] $Name - $Detail" }
}

Add-FallbackSeg 'Python/venv' 'FAIL' "Python or jupyter-env missing ($VenvPy). Re-run MuseUnleashed-Setup.exe and select Repair."

$tsExe = if (Test-Path 'C:\Program Files\Tailscale\tailscale.exe') { 'C:\Program Files\Tailscale\tailscale.exe' } else { (Get-Command tailscale -ErrorAction SilentlyContinue).Source }
if (-not $tsExe) {
    Add-FallbackSeg 'Tailscale' 'FAIL' 'tailscale.exe not found'
} else {
    try {
        $ts = (& $tsExe status --json 2>$null | Out-String) | ConvertFrom-Json
        if ($ts.BackendState -eq 'Running' -and $ts.Self.Online -eq $true) {
            Add-FallbackSeg 'Tailscale' 'PASS' 'client up (native fallback)'
        } else {
            Add-FallbackSeg 'Tailscale' 'FAIL' "BackendState=$($ts.BackendState), Online=$($ts.Self.Online)"
        }
    } catch {
        Add-FallbackSeg 'Tailscale' 'FAIL' "tailscale status failed: $_"
    }
}

$trayProc = Get-Process -Name 'MuseBridgeTray' -ErrorAction SilentlyContinue
$missingTasks = @()
foreach ($t in @('MuseBridge-Login', 'MuseBridge-Watchdog')) {
    $null = schtasks.exe /query /tn $t 2>$null
    if ($LASTEXITCODE -ne 0) { $missingTasks += $t }
}
$fwMissing = @()
foreach ($r in @('MuseBridge-Allow-Tailnet', 'MuseBridge-Block-LAN', 'MuseBridge-Block-Public')) {
    $found = Get-NetFirewallRule -DisplayName $r -ErrorAction SilentlyContinue | Where-Object { "$($_.Enabled)" -eq 'True' }
    if (-not $found) { $fwMissing += $r }
}
if ($trayProc -and $missingTasks.Count -eq 0 -and $fwMissing.Count -eq 0) {
    Add-FallbackSeg 'Tray' 'PASS' 'MuseBridgeTray running, core tasks and 3 firewall rules enabled (native fallback; Python check still required)'
} else {
    $errs = @()
    if (-not $trayProc) { $errs += 'MuseBridgeTray not running' }
    if ($missingTasks.Count -gt 0) { $errs += "missing tasks: $($missingTasks -join ', ')" }
    if ($fwMissing.Count -gt 0) { $errs += "missing/disabled firewall: $($fwMissing -join ', ')" }
    Add-FallbackSeg 'Tray' 'FAIL' ($errs -join '; ')
}

if ($Json) {
    [ordered]@{
        schema_version = 1
        overall = 'FAIL'
        native_fallback = $true
        segments = $segments
    } | ConvertTo-Json -Depth 4
} else {
    Write-Host ''
    Write-Host 'Result: FAIL (native fallback mode because Python/venv is unavailable - re-run MuseUnleashed-Setup.exe -> Update or Repair).'
}
exit 1
