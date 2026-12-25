<#
.SYNOPSIS
  Build MuseUnleashed-Setup.exe (with embedded verified same-commit payload and
  precompiled MuseBridgeTray.exe fallback), SHA256SUMS.txt, and build-info.json
  using Windows' built-in .NET Framework 4.x csc.exe (no Visual Studio needed).
#>
[CmdletBinding()]
param(
    [string]$OutDir = '',
    [string]$CommitSha = ''
)

$ErrorActionPreference = 'Stop'
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $OutDir) { $OutDir = Join-Path $RepoRoot 'dist' }
$FrameworkDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$CscExe = Join-Path $FrameworkDir 'csc.exe'

if (-not (Test-Path -LiteralPath $CscExe)) {
    throw "csc.exe not found at $CscExe (.NET Framework 4.x x64 required)."
}

if (-not $CommitSha) {
    try {
        $CommitSha = (& git -C $RepoRoot rev-parse --short=12 HEAD 2>$null | Out-String).Trim()
    } catch { }
}
if (-not $CommitSha) { $CommitSha = 'local-source' }
$BuiltUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')

$stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("museunleashed-build-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function Get-FileSha256Hex([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($fs))).Replace('-', '').ToLowerInvariant()
    } finally {
        $fs.Dispose()
        $sha.Dispose()
    }
}

try {
    # 1. Compile MuseBridgeTray.exe into staging directory (with icon & Companion App)
    $trayExeStage = Join-Path $stageDir 'MuseBridgeTray.exe'
    $iconIco = Join-Path $RepoRoot 'assets\muse-unleashed-icon.ico'
    $iconPng = Join-Path $RepoRoot 'assets\muse-unleashed-icon.png'
    $trayFiles = @(
        (Join-Path $RepoRoot 'MuseBridge\MuseBridgeTray.cs'),
        (Join-Path $RepoRoot 'MuseBridge\TrayStrings.cs'),
        (Join-Path $RepoRoot 'MuseBridge\TextMask.cs'),
        (Join-Path $RepoRoot 'MuseBridge\WinTools.cs'),
        (Join-Path $RepoRoot 'MuseBridge\UiTheme.cs'),
        (Join-Path $RepoRoot 'MuseBridge\UiLayout.cs'),
        (Join-Path $RepoRoot 'MuseBridge\UiControls.cs'),
        (Join-Path $RepoRoot 'MuseBridge\CommandHistory.cs'),
        (Join-Path $RepoRoot 'MuseBridge\PairingServer.cs'),
        (Join-Path $RepoRoot 'MuseBridge\CompanionForm.cs')
    )
    $trayArgs = @(
        '/nologo', '/target:winexe', '/codepage:65001',
        "/win32manifest:$(Join-Path $RepoRoot 'MuseBridge\MuseBridgeTray.manifest')",
        "/out:$trayExeStage",
        "/reference:$FrameworkDir\System.Windows.Forms.dll",
        "/reference:$FrameworkDir\System.Drawing.dll",
        "/reference:$FrameworkDir\System.Web.Extensions.dll",
        "/reference:$FrameworkDir\System.Management.dll"
    )
    if (Test-Path -LiteralPath $iconIco) {
        $trayArgs += "/win32icon:$iconIco"
        $trayArgs += "/resource:$iconIco,MuseBridgeTray.app-icon.ico"
    }
    if (Test-Path -LiteralPath $iconPng) {
        $trayArgs += "/resource:$iconPng,MuseBridgeTray.app-icon.png"
    }
    $trayArgs += $trayFiles
    & $CscExe @trayArgs
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $trayExeStage)) {
        throw "Failed to compile MuseBridgeTray.exe (csc exit $LASTEXITCODE)."
    }

    # 2. Collect same-commit tracked repo files (never bundle untracked files, secrets, tests, or .github)
    $bundleFiles = @()
    $useGit = Test-Path -LiteralPath (Join-Path $RepoRoot '.git')
    if ($useGit) {
        $tracked = @(& git -C $RepoRoot ls-files)
        foreach ($rel in $tracked) {
            if (-not $rel) { continue }
            $norm = $rel.Replace('\', '/')
            if ($norm.StartsWith('.github/') -or $norm.StartsWith('tests/') -or $norm.StartsWith('installer/')) { continue }
            $abs = Join-Path $RepoRoot ($norm.Replace('/', '\'))
            if (Test-Path -LiteralPath $abs -PathType Leaf) {
                $bundleFiles += [pscustomobject]@{ Rel = $norm; Abs = $abs }
            }
        }
    }
    # Also include any newly added repo payload files in expected directories when building before git add
    $payloadDirs = @('MuseBridge', 'assets', 'docs', 'examples', 'google-pack', 'jupyter', 'scripts', 'skills', 'specs')
    $rootFiles = @('LICENSE', 'README.md', 'SECURITY.md', '.gitignore', '.gitattributes')
    $seen = @{}
    foreach ($bf in $bundleFiles) { $seen[$bf.Rel.ToLowerInvariant()] = $true }
    foreach ($rf in $rootFiles) {
        $abs = Join-Path $RepoRoot $rf
        if ((Test-Path -LiteralPath $abs -PathType Leaf) -and -not $seen.ContainsKey($rf.ToLowerInvariant())) {
            $bundleFiles += [pscustomobject]@{ Rel = $rf; Abs = $abs }
            $seen[$rf.ToLowerInvariant()] = $true
        }
    }
    foreach ($pd in $payloadDirs) {
        $dirAbs = Join-Path $RepoRoot $pd
        if (-not (Test-Path -LiteralPath $dirAbs -PathType Container)) { continue }
        foreach ($fi in Get-ChildItem -LiteralPath $dirAbs -Recurse -File) {
            $rel = $fi.FullName.Substring($RepoRoot.Length + 1).Replace('\', '/')
            $baseName = $fi.Name
            if ($rel -match '(^|/)(Tray|CommandLog|__pycache__|jupyter-env|workspace|dist|build|bin|obj)(/|$)') { continue }
            if ($baseName -match '(?i)(password|passwd|token|api[_-]?key|secret)') { continue }
            if ($rel -match '(?i)(^|/)(config\.json|jupyter_server_config\.(json|py)|build-commit\.txt|install-(state|report|journal)\.json|models\.md|failure_budget\.json|wmi-task-status\.json|watchdog_.*\.txt|heartbeat.*\.txt|EXIT.*\.txt|RunLocalMuse\.bat)$') { continue }
            if ($baseName -match '(?i)(\.settings\.json|\.local\.json|\.exe|\.msi|\.log(\.\d+)?|\.flag|\.pyc|\.tmp|\.bak|\.pem|\.key|\.pfx|\.p12)$') { continue }
            if ($baseName -match '^(?i)(_prompt|_review_prompt|_run_|REVIEW)') { continue }
            if (-not $seen.ContainsKey($rel.ToLowerInvariant())) {
                $bundleFiles += [pscustomobject]@{ Rel = $rel; Abs = $fi.FullName }
                $seen[$rel.ToLowerInvariant()] = $true
            }
        }
    }

    # 3. Assemble payload.zip with SHA-256 payload-manifest.json + embedded MuseBridgeTray.exe fallback
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $payloadZipPath = Join-Path $stageDir 'payload.zip'
    $manifestHashes = [ordered]@{}

    $zip = [System.IO.Compression.ZipFile]::Open($payloadZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($bf in ($bundleFiles | Sort-Object Rel)) {
            $hash = Get-FileSha256Hex $bf.Abs
            $manifestHashes[$bf.Rel] = $hash
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $bf.Abs, $bf.Rel, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
        $trayHash = Get-FileSha256Hex $trayExeStage
        $manifestHashes['_embedded/MuseBridgeTray.exe'] = $trayHash
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $trayExeStage, '_embedded/MuseBridgeTray.exe', [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null

        $manifestObj = [ordered]@{
            schema_version = 1
            commit = $CommitSha
            built_utc = $BuiltUtc
            files = $manifestHashes
        }
        $manifestJson = ($manifestObj | ConvertTo-Json -Depth 4)
        $entry = $zip.CreateEntry('payload-manifest.json', [System.IO.Compression.CompressionLevel]::Optimal)
        $sw = New-Object System.IO.StreamWriter($entry.Open(), (New-Object System.Text.UTF8Encoding($false)))
        try { $sw.Write($manifestJson) } finally { $sw.Dispose() }
    } finally {
        $zip.Dispose()
    }

    # 4. Generate temp BuildInfo.cs with exact commit SHA (never mutating tracked installer/BuildInfo.cs)
    $genBuildInfo = Join-Path $stageDir 'BuildInfo.generated.cs'
    $buildInfoSrc = @"
namespace MuseUnleashedSetup
{
    static class BuildInfo
    {
        public const string CommitSha = "$CommitSha";
        public const string BuiltUtc = "$BuiltUtc";
        public const string RepoUrl = "https://github.com/will095614/MuseUnleashed";
        public const string ReleaseUrl = "https://github.com/will095614/MuseUnleashed/releases/tag/latest";
    }
}
"@
    [System.IO.File]::WriteAllText($genBuildInfo, $buildInfoSrc, (New-Object System.Text.UTF8Encoding($true)))

    # 5. Compile MuseUnleashed-Setup.exe with embedded payload resource and DPI+Admin manifest
    $setupExeOut = Join-Path $OutDir 'MuseUnleashed-Setup.exe'
    $installerDir = Join-Path $RepoRoot 'installer'
    $csFiles = @(
        $genBuildInfo,
        (Join-Path $installerDir 'UiStrings.cs'),
        (Join-Path $RepoRoot 'MuseBridge\TextMask.cs'),
        (Join-Path $RepoRoot 'MuseBridge\WinTools.cs'),
        (Join-Path $RepoRoot 'MuseBridge\UiTheme.cs'),
        (Join-Path $RepoRoot 'MuseBridge\UiLayout.cs'),
        (Join-Path $RepoRoot 'MuseBridge\UiControls.cs'),
        (Join-Path $RepoRoot 'MuseBridge\PairingServer.cs'),
        (Join-Path $installerDir 'Preflight.cs'),
        (Join-Path $installerDir 'InstallEngine.cs'),
        (Join-Path $installerDir 'WizardForm.cs'),
        (Join-Path $installerDir 'Program.cs')
    )
    $setupArgs = @(
        '/nologo', '/target:winexe', '/codepage:65001',
        "/win32manifest:$(Join-Path $installerDir 'App.manifest')",
        "/resource:$payloadZipPath,MuseUnleashed.payload.zip",
        "/out:$setupExeOut",
        "/reference:$FrameworkDir\System.Windows.Forms.dll",
        "/reference:$FrameworkDir\System.Drawing.dll",
        "/reference:$FrameworkDir\System.Web.Extensions.dll",
        "/reference:$FrameworkDir\System.Management.dll",
        "/reference:$FrameworkDir\System.IO.Compression.dll",
        "/reference:$FrameworkDir\System.IO.Compression.FileSystem.dll"
    )
    if (Test-Path -LiteralPath $iconIco) {
        $setupArgs += "/win32icon:$iconIco"
        $setupArgs += "/resource:$iconIco,MuseUnleashed.app-icon.ico"
    }
    if (Test-Path -LiteralPath $iconPng) {
        $setupArgs += "/resource:$iconPng,MuseUnleashed.app-icon.png"
    }
    $setupArgs += $csFiles

    & $CscExe @setupArgs
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $setupExeOut)) {
        throw "Failed to compile MuseUnleashed-Setup.exe (csc exit $LASTEXITCODE)."
    }

    # 6. Write SHA256SUMS.txt and build-info.json
    $setupHash = Get-FileSha256Hex $setupExeOut
    $setupSize = (Get-Item -LiteralPath $setupExeOut).Length

    $shaPath = Join-Path $OutDir 'SHA256SUMS.txt'
    [System.IO.File]::WriteAllText($shaPath, "$setupHash  MuseUnleashed-Setup.exe`n", (New-Object System.Text.UTF8Encoding($false)))

    $buildInfoOut = Join-Path $OutDir 'build-info.json'
    $infoObj = [ordered]@{
        project = 'MuseUnleashed'
        commit = $CommitSha
        built_utc = $BuiltUtc
        repo_url = 'https://github.com/will095614/MuseUnleashed'
        release_tag = 'latest'
        payload_file_count = $manifestHashes.Count
        artifacts = @(
            [ordered]@{
                name = 'MuseUnleashed-Setup.exe'
                sha256 = $setupHash
                bytes = $setupSize
            }
        )
    }
    [System.IO.File]::WriteAllText($buildInfoOut, ($infoObj | ConvertTo-Json -Depth 4) + "`n", (New-Object System.Text.UTF8Encoding($false)))

    Write-Host "Built MuseUnleashed-Setup.exe ($setupSize bytes, commit $CommitSha)"
    Write-Host "SHA256: $setupHash"
    Write-Host "Output: $OutDir"
} finally {
    if (Test-Path -LiteralPath $stageDir) {
        Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
