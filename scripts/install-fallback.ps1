<#
.SYNOPSIS
  Fallback installer script for MuseUnleashed (used via scripts/install-fallback.bat
  when unsigned MuseUnleashed-Setup.exe is blocked by SmartScreen or organization policy).

.DESCRIPTION
  Reads specs/install-manifest.json and executes the same mechanical steps and
  security invariants as MuseUnleashed-Setup.exe (interactive-user resolution,
  path validation, isolated JupyterConfig, locked 36-char random password,
  strict ACLs, firewall-before-Jupyter, scheduled tasks, Start Menu shortcut,
  and scripts/check-all.py verification). Never disables Defender, SmartScreen,
  or Windows security policies.
  Degraded UX compared to MuseUnleashed-Setup.exe: interactive console prompts
  instead of WinForms GUI, and file-attachment handoff fallback.
#>
[CmdletBinding()]
param(
    [ValidateSet('full', 'sandbox', '')]
    [string]$Mode = '',
    [string]$InstallRoot = '',
    [string]$SandboxDir = '',
    [ValidateRange(1024, 65535)]
    [int]$Port = 8888,
    [switch]$SkipBootTask,
    [switch]$RotatePassword,
    [switch]$Uninstall,
    [switch]$PreflightOnly
)

$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion.Major -le 5) {
    $ps51Mods = @(
        (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\Modules'),
        (Join-Path $env:ProgramFiles 'WindowsPowerShell\Modules')
    )
    if ($env:PSModulePath) {
        $ps51Mods += @($env:PSModulePath -split ';' | Where-Object { $_ -and $_ -like '*WindowsPowerShell*' })
    }
    $env:PSModulePath = ($ps51Mods | Select-Object -Unique) -join ';'
}

# Windows PowerShell treats every message that a program writes to its error stream as an error, and with
# "Stop" above that ends this script, even when the message is discarded. Programs that may only be warning
# about something, or may not find what they should delete, run through this function.
function Invoke-Quiet([scriptblock]$Command) {
    $ErrorActionPreference = 'Continue'
    & $Command 2>$null
}

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$ManifestPath = Join-Path $RepoRoot 'specs\install-manifest.json'
if (-not (Test-Path -LiteralPath $ManifestPath)) {
    throw "specs/install-manifest.json not found at $ManifestPath"
}
$manifest = (Get-Content -LiteralPath $ManifestPath -Raw -Encoding UTF8) | ConvertFrom-Json

# Architecture preflight (block Arm64/x86 before changing anything)
$arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
if ($arch -match 'ARM64' -or -not [Environment]::Is64BitOperatingSystem) {
    Write-Host "[FAIL] Unsupported architecture ($arch). MuseUnleashed currently supports Windows 10/11 x64 only."
    exit 1
}

# Policy preflight (never override MachinePolicy/UserPolicy)
$polList = Get-ExecutionPolicy -List
foreach ($entry in $polList) {
    if (($entry.Scope -eq 'MachinePolicy' -or $entry.Scope -eq 'UserPolicy') -and ($entry.ExecutionPolicy -eq 'Restricted' -or $entry.ExecutionPolicy -eq 'AllSigned')) {
        Write-Host "[FAIL] Windows Group Policy ($($entry.Scope)=$($entry.ExecutionPolicy)) blocks script execution on this PC. MuseUnleashed never overrides managed policy."
        exit 1
    }
}

# Official Meta Muse app check (informational only)
$officialApp = Get-AppxPackage -Name $manifest.support.official_muse_appx_name -ErrorAction SilentlyContinue | Select-Object -First 1
if ($officialApp) {
    Write-Host "[INFO] Official Meta Muse Windows app detected (version $($officialApp.Version)) - coexisting cleanly."
} else {
    Write-Host "[INFO] Official Meta Muse Windows app not detected (optional - web/mobile handoff still works)."
}

if ($PreflightOnly) {
    Write-Host "[PASS] Fallback preflight completed (manifest schema $($manifest.manifest_schema_version), project $($manifest.project.name))."
    exit 0
}

# Require administrator privileges
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($id)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "[FAIL] Please run scripts\install-fallback.bat as Administrator (even for Sandbox mode, tasks/firewall require one-time elevation)."
    exit 1
}

# Does a program belong to this Python environment? One that only has a file from there open, such as an
# editor, does not. An environment runs the Python it was made from, so the command tells where that belongs.
function Test-RunsFrom([string]$Venv, $Process) {
    $inside = $Venv.TrimEnd('\') + '\'
    $anyCase = [StringComparison]::OrdinalIgnoreCase
    return "$($Process.ExecutablePath)".StartsWith($inside, $anyCase) -or
        ($Process.Name -like 'python*' -and "$($Process.CommandLine)".IndexOf($inside, $anyCase) -ge 0)
}

# Stops the app first, because it would start Jupyter again.
function Stop-Bridge([string]$Venv) {
    Get-Process -Name 'MuseBridgeTray' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object { Test-RunsFrom $Venv $_ } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}

# Accounts of this PC go by their plain name; Windows needs the domain of all others for scheduled tasks.
function Get-AccountName([string]$Domain, [string]$User) {
    if (-not $Domain -or $Domain -eq $env:COMPUTERNAME) { return $User }
    return "$Domain\$User"
}

# Resolve actual interactive desktop user (even when elevated under a separate admin account). The desktop of
# this session tells; other sessions belong to other people who are signed in at the same time.
$InteractiveUser = Get-AccountName $env:USERDOMAIN $env:USERNAME
$InteractiveUserSid = $id.User.Value
$InteractiveUserProfile = $env:USERPROFILE
try {
    $session = [System.Diagnostics.Process]::GetCurrentProcess().SessionId
    $explorers = Get-CimInstance Win32_Process -Filter "Name='explorer.exe' AND SessionId=$session" -ErrorAction SilentlyContinue
    foreach ($exp in @($explorers)) {
        $sidRes = Invoke-CimMethod -InputObject $exp -MethodName GetOwnerSid -ErrorAction SilentlyContinue
        $ownRes = Invoke-CimMethod -InputObject $exp -MethodName GetOwner -ErrorAction SilentlyContinue
        if ($sidRes -and $sidRes.Sid -match '^S-1-(5-21|12-1)-') {
            $regPath = "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$($sidRes.Sid)"
            $prof = (Get-ItemProperty -LiteralPath $regPath -Name ProfileImagePath -ErrorAction SilentlyContinue).ProfileImagePath
            if ($prof -and (Test-Path -LiteralPath $prof)) {
                $InteractiveUserSid = $sidRes.Sid
                if ($ownRes -and $ownRes.User) { $InteractiveUser = Get-AccountName $ownRes.Domain $ownRes.User }
                $InteractiveUserProfile = $prof
                break
            }
        }
    }
} catch { }

function Test-SameOrParent([string]$ParentCand, [string]$ChildPath) {
    $p = [System.IO.Path]::GetFullPath($ParentCand).TrimEnd('\')
    $c = [System.IO.Path]::GetFullPath($ChildPath).TrimEnd('\')
    return ($c.Equals($p, [StringComparison]::OrdinalIgnoreCase) -or $c.StartsWith($p + '\', [StringComparison]::OrdinalIgnoreCase))
}

function Set-StrictDirectoryAcl([string]$DirPath, [string[]]$FullSids, [string[]]$ModifySids, [string[]]$ReadExecSids, [string[]]$ReadSids) {
    # Brand-new protected DirectorySecurity strips BOTH inherited and stale explicit ACEs.
    $ds = New-Object System.Security.AccessControl.DirectorySecurity
    $ds.SetAccessRuleProtection($true, $false)
    $inh = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    $prop = [System.Security.AccessControl.PropagationFlags]::None
    $allow = [System.Security.AccessControl.AccessControlType]::Allow
    foreach ($s in @($FullSids)) {
        if ($s) { $ds.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier($s)), 'FullControl', $inh, $prop, $allow))) }
    }
    foreach ($s in @($ModifySids)) {
        if ($s) { $ds.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier($s)), ([System.Security.AccessControl.FileSystemRights]::Modify -bor [System.Security.AccessControl.FileSystemRights]::Synchronize), $inh, $prop, $allow))) }
    }
    foreach ($s in @($ReadExecSids)) {
        if ($s) { $ds.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier($s)), ([System.Security.AccessControl.FileSystemRights]::ReadAndExecute -bor [System.Security.AccessControl.FileSystemRights]::Synchronize), $inh, $prop, $allow))) }
    }
    foreach ($s in @($ReadSids)) {
        if ($s) { $ds.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier($s)), ([System.Security.AccessControl.FileSystemRights]::Read -bor [System.Security.AccessControl.FileSystemRights]::Synchronize), $inh, $prop, $allow))) }
    }
    $ds.SetOwner((New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544'))) # Owners can undo permissions.
    [System.IO.Directory]::SetAccessControl($DirPath, $ds)
}

function Set-StrictFileAcl([string]$FilePath, [string[]]$FullSids, [string[]]$ModifySids, [string[]]$ReadSids) {
    $fs = New-Object System.Security.AccessControl.FileSecurity
    $fs.SetAccessRuleProtection($true, $false)
    $allow = [System.Security.AccessControl.AccessControlType]::Allow
    foreach ($s in @($FullSids)) {
        if ($s) { $fs.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier($s)), 'FullControl', $allow))) }
    }
    foreach ($s in @($ModifySids)) {
        if ($s) { $fs.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier($s)), ([System.Security.AccessControl.FileSystemRights]::Modify -bor [System.Security.AccessControl.FileSystemRights]::Synchronize), $allow))) }
    }
    foreach ($s in @($ReadSids)) {
        if ($s) { $fs.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier($s)), ([System.Security.AccessControl.FileSystemRights]::Read -bor [System.Security.AccessControl.FileSystemRights]::Synchronize), $allow))) }
    }
    $fs.SetOwner((New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')))
    [System.IO.File]::SetAccessControl($FilePath, $fs)
}

# Returns the first file or folder that belongs to neither the system, nor administrators, nor this user.
function Find-ForeignItem([string]$Root, [string]$Workspace, [string[]]$TrustedSids) {
    $folders = New-Object System.Collections.Generic.Stack[string]
    $folders.Push($Root)
    while ($folders.Count -gt 0) {
        $folder = $folders.Pop()
        foreach ($item in @($folder) + @([System.IO.Directory]::GetFiles($folder))) {
            $owner = [System.IO.File]::GetAccessControl($item, 'Owner').GetOwner([System.Security.Principal.SecurityIdentifier])
            if (-not $owner -or $TrustedSids -notcontains $owner.Value) { return $item }
        }
        foreach ($sub in [System.IO.Directory]::GetDirectories($folder)) {
            if ($sub -eq $Workspace) { continue }
            if ([System.IO.File]::GetAttributes($sub) -band [System.IO.FileAttributes]::ReparsePoint) { continue }
            $folders.Push($sub)
        }
    }
}

function Assert-SafeInstallPaths([string]$Root, [string]$ModeVal, [string]$SbDir, [string]$UserProf) {
    $fullRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd('\')
    if ($fullRoot.Length -le 3) { throw "Install folder cannot be a drive root ($fullRoot)." }
    $banned = @(
        [Environment]::GetFolderPath('Windows'),
        [Environment]::GetFolderPath('ProgramFiles'),
        [Environment]::GetFolderPath('ProgramFilesX86'),
        [Environment]::GetFolderPath('CommonApplicationData'),
        'C:\Users\Public'
    )
    foreach ($bp in $banned) {
        if ($bp -and (Test-SameOrParent $bp $fullRoot)) {
            throw "Unsafe install path ($fullRoot): cannot install inside system or public shared folder $bp."
        }
    }
    if ($UserProf -and $fullRoot.Equals([System.IO.Path]::GetFullPath($UserProf).TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) {
        throw "Install folder cannot be your user profile root directly; choose a dedicated subfolder."
    }
    if ($ModeVal -eq 'sandbox') {
        $fullSb = [System.IO.Path]::GetFullPath($SbDir).TrimEnd('\')
        if ($fullSb.Length -le 3) { throw "SandboxDir cannot be a drive root." }
        $td = Join-Path $fullRoot 'MuseBridge\Tray'
        $cd = Join-Path $fullRoot 'MuseBridge\JupyterConfig'
        $ld = Join-Path $fullRoot 'MuseBridge\CommandLog'
        if ((Test-SameOrParent $fullSb $td) -or (Test-SameOrParent $fullSb $cd) -or (Test-SameOrParent $fullSb $ld)) {
            throw "Unsafe SandboxDir: must NOT contain MuseBridge\Tray, MuseBridge\JupyterConfig, or MuseBridge\CommandLog."
        }
    }
}

if (-not $InstallRoot) {
    $InstallRoot = $RepoRoot
}
$InstallRoot = [System.IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')

if ($Uninstall) {
    Write-Host "Removing MuseBridge scheduled tasks..."
    foreach ($t in @('MuseBridge-Login', 'MuseBridge-Boot', 'MuseBridge-Watchdog')) {
        Invoke-Quiet { schtasks.exe /delete /tn $t /f } | Out-Null
    }
    Stop-Bridge (Join-Path $InstallRoot 'jupyter-env')
    foreach ($r in @('MuseBridge-Allow-Tailnet', 'MuseBridge-Block-LAN', 'MuseBridge-Block-Public', 'MuseBridge-Handoff-Temp')) {
        Remove-NetFirewallRule -DisplayName $r -ErrorAction SilentlyContinue
    }
    if ($InteractiveUserProfile) {
        $smDir = Join-Path $InteractiveUserProfile 'AppData\Roaming\Microsoft\Windows\Start Menu\Programs\MuseUnleashed'
        if (Test-Path -LiteralPath $smDir) { Remove-Item -LiteralPath $smDir -Recurse -Force -ErrorAction SilentlyContinue }
        $legacyStartup = Join-Path $InteractiveUserProfile 'AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\MuseBridge.lnk'
        if (Test-Path -LiteralPath $legacyStartup) { Remove-Item -LiteralPath $legacyStartup -Force -ErrorAction SilentlyContinue }
    }
    Write-Host "[PASS] Scheduled tasks, running bridge processes, firewall rules, and Start Menu shortcut removed."
    Write-Host "Note: Local data, SandboxDir, backups, cloud copies, and Tailscale admin device record were kept; remove them manually if desired."
    exit 0
}

if (-not $Mode) {
    Write-Host ''
    Write-Host 'Choose mode (setup will not choose for you):'
    Write-Host '  [1] full    - Administrator kernel, Highest tasks, default root C:\'
    Write-Host '  [2] sandbox - Limited non-elevated kernel/tasks, locked SandboxDir (not a filesystem jail)'
    $pick = Read-Host 'Enter 1 (full) or 2 (sandbox)'
    if ($pick -eq '1' -or $pick -eq 'full') { $Mode = 'full' }
    elseif ($pick -eq '2' -or $pick -eq 'sandbox') { $Mode = 'sandbox' }
    else { Write-Host '[FAIL] Invalid selection.'; exit 1 }
}

if (-not $SandboxDir) { $SandboxDir = Join-Path $InstallRoot 'workspace' }
Assert-SafeInstallPaths -Root $InstallRoot -ModeVal $Mode -SbDir $SandboxDir -UserProf $InteractiveUserProfile

$TrayDir = Join-Path $InstallRoot 'MuseBridge\Tray'
$ConfigDir = Join-Path $InstallRoot 'MuseBridge\JupyterConfig'
$VenvDir = Join-Path $InstallRoot 'jupyter-env'
$pwFile = Join-Path $TrayDir 'jupyter-password.txt'
$isoJson = Join-Path $ConfigDir 'jupyter_server_config.json'
# The older MuseForWindows kept the password of its Jupyter in a folder of its own, and before that in the user's.
$oldPlaces = @(Join-Path $TrayDir 'jupyter-home\config\jupyter_server_config.json')
if ($InteractiveUserProfile) { $oldPlaces += Join-Path $InteractiveUserProfile '.jupyter\jupyter_server_config.json' }
$legacyJupJson = "$($oldPlaces | Where-Object { (Test-Path -LiteralPath $_) -and (Select-String -LiteralPath $_ -Pattern '"(argon2|sha1|sha256|sha512):' -Quiet) } | Select-Object -First 1)"
$isExistingInstall = (Test-Path -LiteralPath (Join-Path $TrayDir 'MuseBridgeTray.settings.json')) -or (Test-Path -LiteralPath $isoJson) -or (Test-Path -LiteralPath $pwFile) -or (Test-Path -LiteralPath (Join-Path $InstallRoot 'jupyter\config.json'))
if (-not $isExistingInstall) {
    # On many PCs every Windows account may change new folders under C:\. Programs from this folder run as
    # administrator below, so refuse files from other accounts and close the folder first.
    New-Item -ItemType Directory -Force -Path $InstallRoot | Out-Null
    $trusted = @('S-1-5-18', 'S-1-5-32-544', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464',
        [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value, $InteractiveUserSid)
    foreach ($look in 'before closing it', 'after closing it') {
        $foreign = Find-ForeignItem -Root $InstallRoot -Workspace $SandboxDir -TrustedSids $trusted
        if ($foreign) {
            Write-Host "[FAIL] The install folder contains files from another Windows account: $foreign"
            Write-Host 'Delete them or use another folder, then run this script again.'
            exit 1
        }
        if ([System.IO.Directory]::GetAccessControl($InstallRoot, 'Access').AreAccessRulesProtected) { continue }
        $modify = if ($Mode -eq 'sandbox' -and $InteractiveUserSid) { @($InteractiveUserSid) } else { @() }
        $read = if ($Mode -eq 'sandbox') { @() } else { @('S-1-5-32-545') }
        Set-StrictDirectoryAcl -DirPath $InstallRoot -FullSids @('S-1-5-18', 'S-1-5-32-544') -ModifySids $modify -ReadExecSids $read -ReadSids @()
    }
}
New-Item -ItemType Directory -Force -Path $TrayDir | Out-Null
New-Item -ItemType Directory -Force -Path $ConfigDir | Out-Null
if ($Mode -eq 'sandbox') { New-Item -ItemType Directory -Force -Path $SandboxDir | Out-Null }

# Step 1: Native Python 3.11+ (prefer C:\Program Files and interactive user's profile; never Anaconda/WindowsApps)
$pyExe = ''
$pyCands = @()
$pyBases = @('C:\Program Files')
if ($InteractiveUserProfile) {
    $pyBases += (Join-Path $InteractiveUserProfile 'AppData\Local\Programs\Python')
}
foreach ($base in $pyBases) {
    if ($base -and (Test-Path -LiteralPath $base)) {
        Get-ChildItem -LiteralPath $base -Directory -Filter 'Python3*' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending | ForEach-Object {
                $e = Join-Path $_.FullName 'python.exe'
                if (Test-Path -LiteralPath $e) { $pyCands += $e }
            }
    }
}
try {
    $cand = (Invoke-Quiet { py.exe -3 -c "import sys; print(sys.executable if sys.version_info >= (3,11) else '')" } | Out-String).Trim()
    if ($cand -and (Test-Path -LiteralPath $cand)) {
        if ($cand -notmatch '^C:\\Users\\' -or $cand.StartsWith($InteractiveUserProfile + '\', [StringComparison]::OrdinalIgnoreCase)) {
            $pyCands += $cand
        }
    }
} catch { }
foreach ($c in ($pyCands | Select-Object -Unique)) {
    if ($c -match 'anaconda|miniconda|WindowsApps') { continue }
    $ok = (Invoke-Quiet { & $c -c "import sys; print(1 if sys.version_info >= (3,11) else 0)" } | Out-String).Trim()
    if ($ok -eq '1') { $pyExe = $c; break }
}
if (-not $pyExe) {
    Write-Host '[FAIL] Native Python 3.11+ not found. Install from https://www.python.org/downloads/ (recommended: Install for all users) and re-run.'
    exit 1
}
Write-Host "[PASS] Step 1 Python: $pyExe"

# Step 2: Tailscale
$tsExe = if (Test-Path 'C:\Program Files\Tailscale\tailscale.exe') { 'C:\Program Files\Tailscale\tailscale.exe' } else { (Get-Command tailscale -ErrorAction SilentlyContinue).Source }
if (-not $tsExe) {
    Write-Host '[FAIL] Tailscale not found. Install from https://tailscale.com/download, sign in, and re-run.'
    exit 1
}
Invoke-Quiet { sc.exe config Tailscale start= auto } | Out-Null
Invoke-Quiet { sc.exe start Tailscale } | Out-Null
Invoke-Quiet { & $tsExe set --unattended=true } | Out-Null
$tsIp = Invoke-Quiet { & $tsExe ip -4 } | Select-Object -First 1
if ($tsIp) { $tsIp = $tsIp.Trim() }
if (-not $tsIp -or $tsIp -notmatch '^100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.') {
    Write-Host '[FAIL] Tailscale is not connected or has no 100.64.0.0/10 IPv4 address. Sign in to Tailscale and re-run.'
    exit 1
}
Write-Host "[PASS] Step 2 Tailscale: $tsIp"

# Step 3: Isolated venv + JupyterLab + native kernelspec
$venvPy = Join-Path $VenvDir 'Scripts\python.exe'
if (-not (Test-Path -LiteralPath $venvPy)) {
    & $pyExe -m venv $VenvDir
    if ($LASTEXITCODE -ne 0) { throw 'venv creation failed' }
}
& $venvPy -m pip install --quiet --upgrade pip
& $venvPy -m pip install --quiet 'jupyterlab>=4' ipykernel
if ($LASTEXITCODE -ne 0) { throw 'pip install jupyterlab ipykernel failed' }
& $venvPy -m ipykernel install --prefix $VenvDir --name python3
if ($LASTEXITCODE -ne 0) { throw 'ipykernel install failed' }
Write-Host '[PASS] Step 3 venv and native kernelspec ready.'

# Step 4: Locked 36-char random password (rejection-sampled, ACL locked before writing) + isolated JupyterConfig
$OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$builder = Join-Path $ConfigDir 'build_jupyter_config.py'

function Set-PasswordFileStrictAcl([string]$Path, [string]$Sid, [switch]$CreateIfMissing) {
    if ($CreateIfMissing -and -not (Test-Path -LiteralPath $Path)) {
        [System.IO.File]::WriteAllText($Path, '', (New-Object System.Text.UTF8Encoding($false)))
    }
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $mod = if ($Sid) { @($Sid) } else { @() }
    Set-StrictFileAcl -FilePath $Path -FullSids @('S-1-5-18', 'S-1-5-32-544') -ModifySids $mod -ReadSids @()
}

# An upgrade of the older project: keep its settings before anything below changes them. The last step moves
# everything there that only the older version used.
$oldSettings = $null
$settingsFile = Join-Path $TrayDir 'MuseBridgeTray.settings.json'
if (Test-Path -LiteralPath $settingsFile) {
    try { $oldSettings = (Get-Content -LiteralPath $settingsFile -Raw -Encoding UTF8).TrimStart([char]0xFEFF) | ConvertFrom-Json } catch { }
}
$isOldVersion = $oldSettings -and -not $oldSettings.PSObject.Properties['SchemaVersion']
$oldBackup = "$InstallRoot-backup-$((Get-Date).ToString('yyyyMMdd-HHmmss'))"
if ($isOldVersion) {
    if (Test-Path -LiteralPath $oldBackup) { throw "$oldBackup already exists" }
    New-Item -ItemType Directory -Path $oldBackup | Out-Null
    Set-StrictDirectoryAcl -DirPath $oldBackup -FullSids @('S-1-5-18', 'S-1-5-32-544') -ModifySids @($InteractiveUserSid) -ReadExecSids @() -ReadSids @()
    foreach ($rel in 'MuseBridge\Tray\MuseBridgeTray.settings.json', 'MuseBridge\Tray\MuseBridgeTray.exe', 'MuseBridge\Tray\jupyter-password.txt', 'jupyter\config.json') {
        $from = Join-Path $InstallRoot $rel
        if (Test-Path -LiteralPath $from) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent (Join-Path $oldBackup $rel)) | Out-Null
            Copy-Item -LiteralPath $from -Destination (Join-Path $oldBackup $rel)
        }
    }
    Remove-Item -LiteralPath (Join-Path $TrayDir 'failure_budget.json') -Force -ErrorAction SilentlyContinue
    Write-Host "[INFO] Upgrading the older project. Its settings are kept in $oldBackup"
}

$hasLegacyJson = [bool]($legacyJupJson -and (Test-Path -LiteralPath $legacyJupJson))
$hasIso = Test-Path -LiteralPath $isoJson
$hasPwFile = Test-Path -LiteralPath $pwFile

if ($RotatePassword -or -not $isExistingInstall) {
    $rng = [System.Security.Cryptography.RNGCryptoServiceProvider]::Create()
    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#%^&*-_=+'
    $limit = [int]([math]::Floor(256 / $alphabet.Length) * $alphabet.Length)
    $chars = New-Object char[] 36
    $idx = 0
    $buf = New-Object byte[] 72
    while ($idx -lt 36) {
        $rng.GetBytes($buf)
        foreach ($b in $buf) {
            if ($idx -lt 36 -and $b -lt $limit) { $chars[$idx++] = $alphabet[$b % $alphabet.Length] }
        }
    }
    $pw = -join $chars
    Set-PasswordFileStrictAcl -Path $pwFile -Sid $InteractiveUserSid -CreateIfMissing
    [System.IO.File]::WriteAllText($pwFile, $pw + "`n", (New-Object System.Text.UTF8Encoding($false)))
    $pw | & $venvPy $builder --config-dir $ConfigDir --mode $Mode --password-stdin
    if ($LASTEXITCODE -ne 0) { throw 'build_jupyter_config.py failed' }
    & $venvPy $builder --config-dir $ConfigDir --mode $Mode --verify-password-file $pwFile
    if ($LASTEXITCODE -ne 0) { throw 'Password hash verification failed' }
    Write-Host '[PASS] Step 4 generated 36-char locked password and verified isolated JupyterConfig.'
} elseif ($hasPwFile) {
    $existingPw = (Get-Content -LiteralPath $pwFile -Raw -Encoding UTF8).TrimStart([char]0xFEFF).Trim()
    if (-not $existingPw) { throw 'Existing jupyter-password.txt is empty; re-run explicitly with -RotatePassword.' }
    Set-PasswordFileStrictAcl -Path $pwFile -Sid $InteractiveUserSid
    if ($hasIso) {
        if ($hasLegacyJson) {
            & $venvPy $builder --config-dir $ConfigDir --mode $Mode --preserve-hash --import-hash-from $legacyJupJson
        } else {
            & $venvPy $builder --config-dir $ConfigDir --mode $Mode --preserve-hash
        }
        if ($LASTEXITCODE -ne 0) {
            Write-Host '[WARN] Isolated jupyter_server_config.json lacked a valid hash; rebuilding hash from preserved jupyter-password.txt.'
            $existingPw | & $venvPy $builder --config-dir $ConfigDir --mode $Mode --password-stdin --allow-legacy-short
            if ($LASTEXITCODE -ne 0) { throw 'build_jupyter_config.py failed hashing preserved password' }
        }
    } elseif ($hasLegacyJson) {
        & $venvPy $builder --config-dir $ConfigDir --mode $Mode --import-hash-from $legacyJupJson
        if ($LASTEXITCODE -ne 0) {
            $existingPw | & $venvPy $builder --config-dir $ConfigDir --mode $Mode --password-stdin --allow-legacy-short
            if ($LASTEXITCODE -ne 0) { throw 'build_jupyter_config.py failed hashing preserved password' }
        }
    } else {
        $existingPw | & $venvPy $builder --config-dir $ConfigDir --mode $Mode --password-stdin --allow-legacy-short
        if ($LASTEXITCODE -ne 0) { throw 'build_jupyter_config.py failed' }
    }
    & $venvPy $builder --config-dir $ConfigDir --mode $Mode --verify-password-file $pwFile
    if ($LASTEXITCODE -ne 0) { throw 'Password hash verification failed' }
    if ($existingPw.Length -lt 32) {
        Write-Host '[WARN] Preserved existing legacy password (<32 chars) - NOT installer-locked. Cloud login stays connected; re-run with -RotatePassword anytime to upgrade to a 36-char locked password.'
    } else {
        Write-Host '[PASS] Step 4 preserved existing locked password and verified isolated JupyterConfig.'
    }
} else {
    # Existing install where user deleted PC plaintext jupyter-password.txt (or legacy install storing only hash)
    # NEVER silently generate a new password and break cloud login!
    if ($hasIso) {
        if ($hasLegacyJson) {
            & $venvPy $builder --config-dir $ConfigDir --mode $Mode --preserve-hash --import-hash-from $legacyJupJson
        } else {
            & $venvPy $builder --config-dir $ConfigDir --mode $Mode --preserve-hash
        }
        if ($LASTEXITCODE -ne 0) { throw 'Failed to preserve existing hash in isolated JupyterConfig; re-run with -RotatePassword explicitly.' }
    } elseif ($hasLegacyJson) {
        & $venvPy $builder --config-dir $ConfigDir --mode $Mode --import-hash-from $legacyJupJson
        if ($LASTEXITCODE -ne 0) { throw 'No valid Jupyter password hash found in legacy ~/.jupyter/jupyter_server_config.json; re-run with -RotatePassword explicitly.' }
    } else {
        throw 'No existing Jupyter password hash found and PC jupyter-password.txt is absent. Refusing to silently generate a new password that could disconnect cloud Muse. Re-run with -RotatePassword explicitly.'
    }
    Write-Host '[PASS] Step 4 preserved existing Jupyter password hash while PC plaintext jupyter-password.txt is absent (cloud remains connected; use -RotatePassword to generate a new 36-char locked password).'
}

$pcCfg = [ordered]@{
    schema_version = 2
    host = $tsIp
    password_file = $pwFile
    ports = @($Port)
    device_name = $env:COMPUTERNAME
    mode = $Mode
    updated_at_utc = (Get-Date).ToUniversalTime().ToString('o')
}
[System.IO.File]::WriteAllText((Join-Path $InstallRoot 'jupyter\config.json'), ($pcCfg | ConvertTo-Json) + "`n", (New-Object System.Text.UTF8Encoding($false)))

# Step 5: Stop existing bridge, compile Tray, merge settings v2 (preserving custom keys), Start Menu shortcut, strict ACLs
Stop-Bridge $VenvDir
Start-Sleep -Seconds 1

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw "csc.exe not found at $csc" }
$trayExe = Join-Path $TrayDir 'MuseBridgeTray.exe'
$iconIco = Join-Path $InstallRoot 'assets\muse-unleashed-icon.ico'
$iconPng = Join-Path $InstallRoot 'assets\muse-unleashed-icon.png'
$trayCscArgs = @(
    '/nologo', '/target:winexe', '/codepage:65001',
    "/win32manifest:$(Join-Path $InstallRoot 'MuseBridge\MuseBridgeTray.manifest')",
    "/out:$trayExe",
    '/reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Windows.Forms.dll',
    '/reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Drawing.dll',
    '/reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll',
    '/reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Management.dll'
)
if (Test-Path -LiteralPath $iconIco) {
    $trayCscArgs += "/win32icon:$iconIco"
    $trayCscArgs += "/resource:$iconIco,MuseBridgeTray.app-icon.ico"
}
if (Test-Path -LiteralPath $iconPng) {
    $trayCscArgs += "/resource:$iconPng,MuseBridgeTray.app-icon.png"
}
$trayCscArgs += @(
    (Join-Path $InstallRoot 'MuseBridge\MuseBridgeTray.cs'),
    (Join-Path $InstallRoot 'MuseBridge\TrayStrings.cs'),
    (Join-Path $InstallRoot 'MuseBridge\TextMask.cs'),
    (Join-Path $InstallRoot 'MuseBridge\WinTools.cs'),
    (Join-Path $InstallRoot 'MuseBridge\UiTheme.cs'),
    (Join-Path $InstallRoot 'MuseBridge\UiLayout.cs'),
    (Join-Path $InstallRoot 'MuseBridge\UiControls.cs'),
    (Join-Path $InstallRoot 'MuseBridge\CommandHistory.cs'),
    (Join-Path $InstallRoot 'MuseBridge\PairingServer.cs'),
    (Join-Path $InstallRoot 'MuseBridge\CompanionForm.cs')
)
& $csc @trayCscArgs
if ($LASTEXITCODE -ne 0) { throw "Tray compile failed (exit $LASTEXITCODE)" }

$settingsPath = Join-Path $TrayDir 'MuseBridgeTray.settings.json'
$settingsObj = [ordered]@{}
if (Test-Path -LiteralPath $settingsPath) {
    try {
        $prev = (Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8).TrimStart([char]0xFEFF) | ConvertFrom-Json
        foreach ($prop in $prev.PSObject.Properties) { $settingsObj[$prop.Name] = $prop.Value }
    } catch { $settingsObj = [ordered]@{} }
}
$settingsObj['SchemaVersion'] = 2
$settingsObj['UserProfile'] = $InteractiveUserProfile
$settingsObj['Mode'] = $Mode
$settingsObj['Port'] = $Port
$settingsObj['HasBootTask'] = (-not $SkipBootTask)
if ($isOldVersion) { $settingsObj.Remove('JupyterExe') } # It could point to a Jupyter that nobody maintains any more.
$settingsObj['JupyterConfigDir'] = $ConfigDir
if ($Mode -eq 'sandbox') { $settingsObj['SandboxDir'] = $SandboxDir }
# The app shows this version, and Setup compares it to decide whether an update is needed.
$commit = if (Get-Command git.exe -ErrorAction SilentlyContinue) { Invoke-Quiet { git.exe -C $InstallRoot rev-parse --short=12 HEAD } | Select-Object -First 1 }
$settingsObj['BuildCommit'] = if ($commit) { "$commit".Trim() } else { 'local-source' }
[System.IO.File]::WriteAllText($settingsPath, ($settingsObj | ConvertTo-Json) + "`n", (New-Object System.Text.UTF8Encoding($false)))

if ($InteractiveUserProfile) {
    $smDir = Join-Path $InteractiveUserProfile 'AppData\Roaming\Microsoft\Windows\Start Menu\Programs\MuseUnleashed'
    New-Item -ItemType Directory -Force -Path $smDir | Out-Null
    $lnkPath = Join-Path $smDir 'Start MuseUnleashed.lnk'
    $ws = New-Object -ComObject WScript.Shell
    $sc = $ws.CreateShortcut($lnkPath)
    $sc.TargetPath = $trayExe
    $sc.Arguments = '--show'
    $sc.WorkingDirectory = $TrayDir
    $sc.Description = 'Start MuseUnleashed Tray (MuseBridge)'
    $sc.Save()
    $lnkBytes = [System.IO.File]::ReadAllBytes($lnkPath)
    if ($lnkBytes.Length -ge 0x4C -and $lnkBytes[0] -eq 0x4C) {
        if ($Mode -eq 'full') {
            $lnkBytes[0x15] = [byte]($lnkBytes[0x15] -bor 0x20)
        } else {
            $lnkBytes[0x15] = [byte]($lnkBytes[0x15] -band 0xDF)
        }
        [System.IO.File]::WriteAllBytes($lnkPath, $lnkBytes)
    }
}

$adminSids = @('S-1-5-18', 'S-1-5-32-544')
$userOnly = if ($InteractiveUserSid) { @($InteractiveUserSid) } else { @() }
# Commands can contain private details, so the history folder is as closed as JupyterConfig.
# command_log.py records nothing until this folder exists.
$CommandLogDir = Join-Path (Split-Path -Parent $ConfigDir) 'CommandLog'
New-Item -ItemType Directory -Force -Path $CommandLogDir | Out-Null
foreach ($d in @($InstallRoot, $TrayDir, $ConfigDir, $VenvDir, $CommandLogDir)) {
    if (-not (Test-Path -LiteralPath $d)) { continue }
    $isConfigDir = @($ConfigDir, $CommandLogDir) -contains $d
    if ($Mode -eq 'sandbox') {
        Set-StrictDirectoryAcl -DirPath $d -FullSids $adminSids -ModifySids $userOnly -ReadExecSids @() -ReadSids @()
    } elseif ($isConfigDir) {
        Set-StrictDirectoryAcl -DirPath $d -FullSids $adminSids -ModifySids @() -ReadExecSids @() -ReadSids $userOnly
    } else {
        Set-StrictDirectoryAcl -DirPath $d -FullSids $adminSids -ModifySids @() -ReadExecSids @('S-1-5-32-545') -ReadSids @()
    }
}
foreach ($cfgName in @('jupyter_server_config.json', 'jupyter_server_config.py')) {
    $cfgFile = Join-Path $ConfigDir $cfgName
    if (Test-Path -LiteralPath $cfgFile) {
        if ($Mode -eq 'sandbox') {
            Set-StrictFileAcl -FilePath $cfgFile -FullSids $adminSids -ModifySids $userOnly -ReadSids @()
        } else {
            Set-StrictFileAcl -FilePath $cfgFile -FullSids $adminSids -ModifySids @() -ReadSids $userOnly
        }
    }
}
if (Test-Path -LiteralPath $pwFile) {
    Set-PasswordFileStrictAcl -Path $pwFile -Sid $InteractiveUserSid
}
Write-Host '[PASS] Step 5 Tray compiled, settings v2 merged, Start Menu shortcut created, strict ACLs applied.'

# Step 6: Firewall rules (before Jupyter listens)
Remove-NetFirewallRule -DisplayName 'MuseBridge-Allow-Tailnet' -ErrorAction SilentlyContinue
New-NetFirewallRule -DisplayName 'MuseBridge-Allow-Tailnet' -Direction Inbound -LocalPort $Port -Protocol TCP -RemoteAddress '100.64.0.0/10','127.0.0.1' -Action Allow | Out-Null
Remove-NetFirewallRule -DisplayName 'MuseBridge-Block-LAN' -ErrorAction SilentlyContinue
New-NetFirewallRule -DisplayName 'MuseBridge-Block-LAN' -Direction Inbound -LocalPort $Port -Protocol TCP -RemoteAddress '10.0.0.0/8','172.16.0.0/12','192.168.0.0/16' -Action Block | Out-Null
Remove-NetFirewallRule -DisplayName 'MuseBridge-Block-Public' -ErrorAction SilentlyContinue
New-NetFirewallRule -DisplayName 'MuseBridge-Block-Public' -Direction Inbound -LocalPort $Port -Protocol TCP -RemoteAddress Any -Action Block -Profile Public | Out-Null
Write-Host "[PASS] Step 6 Firewall rules active on port $Port."

# Step 7: Scheduled tasks (registered for resolved interactive user)
$runLevel = if ($Mode -eq 'sandbox') { 'Limited' } else { 'Highest' }
$tSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
$t1 = New-ScheduledTaskTrigger -AtLogOn; $t1.Delay = 'PT30S'
Register-ScheduledTask -TaskName 'MuseBridge-Login' -Action (New-ScheduledTaskAction -Execute $trayExe) -Trigger $t1 -Principal (New-ScheduledTaskPrincipal -UserId $InteractiveUser -LogonType Interactive -RunLevel $runLevel) -Settings $tSettings -Force | Out-Null
if (-not $SkipBootTask) {
    Register-ScheduledTask -TaskName 'MuseBridge-Boot' -Action (New-ScheduledTaskAction -Execute $trayExe -Argument '--headless') -Trigger (New-ScheduledTaskTrigger -AtStartup) -Principal (New-ScheduledTaskPrincipal -UserId $InteractiveUser -LogonType S4U -RunLevel $runLevel) -Settings $tSettings -Force | Out-Null
} else {
    Unregister-ScheduledTask -TaskName 'MuseBridge-Boot' -Confirm:$false -ErrorAction SilentlyContinue
}
Register-ScheduledTask -TaskName 'MuseBridge-Watchdog' -Action (New-ScheduledTaskAction -Execute $trayExe -Argument '--watchdog') -Trigger (New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 1)) -Principal (New-ScheduledTaskPrincipal -UserId $InteractiveUser -LogonType S4U -RunLevel $runLevel) -Settings $tSettings -Force | Out-Null
Write-Host "[PASS] Step 7 Scheduled tasks registered (RunLevel=$runLevel, User=$InteractiveUser)."

# Step 8: Start Tray, wait for Jupyter /login, and verify via check-all.py
& schtasks.exe /run /tn 'MuseBridge-Login' | Out-Null
$ready = $false
for ($i = 0; $i -lt 30; $i++) {
    Start-Sleep -Seconds 2
    try {
        $resp = Invoke-WebRequest -Uri "http://${tsIp}:${Port}/login" -UseBasicParsing -TimeoutSec 3 -ErrorAction Stop
        if ($resp.StatusCode -eq 200) { $ready = $true; break }
    } catch { }
}
if (-not $ready) {
    Write-Host "[FAIL] Timed out waiting for Jupyter to answer on http://${tsIp}:${Port}/login."
    exit 1
}
& $venvPy (Join-Path $InstallRoot 'scripts\check-all.py') --install-root $InstallRoot
if ($LASTEXITCODE -ne 0) {
    Write-Host '[FAIL] check-all.py reported failures above.'
    exit 1
}
if ($isOldVersion) {
    & $venvPy (Join-Path $InstallRoot 'scripts\retire-old-version.py') --install-root $InstallRoot --backup $oldBackup --user-profile $InteractiveUserProfile --user-sid $InteractiveUserSid
}

Write-Host ''
Write-Host '[PASS] PC mechanical installation verified!'
if (Test-Path -LiteralPath $pwFile) {
    Write-Host "Next step (Core Cloud Handoff fallback): attach $pwFile directly in Muse chat (NEVER paste the password text) and share your Tailscale IP ($tsIp, port $Port, mode $Mode)."
} else {
    Write-Host "Existing password hash preserved (PC jupyter-password.txt absent; cloud remains connected). Tailscale IP: $tsIp, port $Port, mode $Mode. Run with -RotatePassword anytime if you need to re-handoff a new password."
}
exit 0
