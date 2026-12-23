<#
.SYNOPSIS
  Launch a long-running task on this PC via WMI (Win32_Process Create) and
  track it with a status file.

.DESCRIPTION
  Long tasks must NOT be started from inside a Jupyter kernel: deleting a
  kernel kills its whole detached process tree, so the task would die with
  the kernel (see jupyter/cleanup-kernels.py). WMI-launched processes are
  independent of any kernel and survive kernel cleanup.

  The script starts the process, writes a status file with the PID and
  start time, and - when -Wait is given - waits on the process handle
  until exit and records the finish time and exit code in the same status file.

  The child process inherits no console from the caller, so its own
  stdout/stderr must be redirected by the command itself (see the example);
  -LogFile is only a convenience that appends the redirection for you when
  the command is a single executable call.

  Headless rules: never run this script synchronously with -Wait from
  inside a Jupyter kernel (it blocks the kernel, and deleting the kernel
  kills the waiter). Launch "wmi-run.ps1 -Wait" itself detached via WMI
  Win32_Process Create with BOTH Win32_ProcessStartup ShowWindow = [uint16]0
  and powershell.exe -NoProfile -WindowStyle Hidden (from Python, also
  creationflags=subprocess.CREATE_NO_WINDOW). If -Command itself calls
  powershell.exe, that inner call must also carry -NoProfile -WindowStyle
  Hidden. If the child exits before its handle can be opened, the exit
  code is unknowable: the status file is marked status=error (never
  finished with a guessed exit code) and this script throws.

.PARAMETER Command
  The full command line to run, e.g. 'python <work-path>\job.py'.
  Use <work-path> style placeholders in docs; put your real path here.

.PARAMETER WorkingDirectory
  Working directory for the child process. Defaults to the current directory.

.PARAMETER StatusFile
  Path of the JSON status file. Defaults to wmi-task-status.json in the
  current directory. Fields: pid, command, working_directory, started_at_utc,
  status (running/finished/error), finished_at_utc, exit_code.

.PARAMETER LogFile
  Optional log path. When given, output is redirected to this file
  (the command is wrapped so stdout and stderr both go there).
  The command is wrapped as cmd /S /c "<command> > "<log>" 2>&1":
  /S makes cmd strip exactly the outer pair of quotes and preserve
  everything else, so inner quotes in $Command (e.g. a quoted path
  with spaces) survive intact. Without /S, cmd's quote heuristic can
  keep or drop quotes unpredictably; and without the outer quotes, a
  command starting with a quoted path breaks, because cmd then strips
  the first quote and the closing quote of the log path instead
  (verified live: a quoted exe path with spaces failed with no log).

.PARAMETER Wait
  Wait for the process to finish and update the status file with the
  finish time and exit code. Without -Wait the script returns as soon as
  the process is started.

.PARAMETER TimeoutMinutes
  With -Wait, give up waiting after this many minutes (the process keeps
  running; the status file stays at status=running). Default is 120.
  Pass 0 explicitly to wait forever.

  Secrets: never put a secret (API key, token, password) in -Command.
  The command is visible in the process list while it runs, and the
  status file records it (masked, see below) on disk. Pass secrets via
  a file with restricted ACLs or an environment variable set by the
  launcher, never as a command-line argument. As a backstop, the
  status file masks values that look like secrets (key/token/password/
  secret/auth assignments and long bearer-style strings) before
  writing; masking is best-effort, not a licence to embed secrets.
  Delete status files when the task is done; do not keep them as
  history (suggested retention: remove within 7 days).

  Reading the status file later: a PID alone is not proof the task is
  still running, because Windows reuses PIDs. Before trusting a status
  file, check that the PID still exists AND that the process start time
  matches started_at_utc (within a few minutes); a mismatch means the
  PID was recycled by an unrelated process. This script applies the
  same check itself before waiting on the process handle.

.EXAMPLE
  # Detached launch pattern (run from a kernel helper, headless): start
  # wmi-run.ps1 -Wait itself via WMI so it outlives the kernel, then poll
  # the status file. Do NOT run wmi-run.ps1 -Wait synchronously in a kernel.
  $si = New-CimInstance -ClassName Win32_ProcessStartup -Property @{ ShowWindow = [uint16]0 } -ClientOnly
  $res = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = 'powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "<MuseUnleashed>\jupyter\wmi-run.ps1" -Command "python <work-path>\job.py" -LogFile "<work-path>\job.log" -StatusFile "<work-path>\wmi-task-status.json" -Wait'; ProcessStartupInformation = $si }
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Command,

    [string]$WorkingDirectory = (Get-Location).Path,

    [string]$StatusFile = (Join-Path (Get-Location).Path 'wmi-task-status.json'),

    [string]$LogFile = '',

    [switch]$Wait,

    # 35791 min is the largest timeout whose millisecond value still
    # fits Int32: 35791 * 60 * 1000 = 2147460000 < 2147483647.
    # WaitForExit takes Int32 milliseconds; anything larger overflows.
    [ValidateRange(0, 35791)]
    [int]$TimeoutMinutes = 120
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -Path $WorkingDirectory -PathType Container)) {
    throw "WorkingDirectory does not exist: $WorkingDirectory"
}

if (-not [System.IO.Path]::IsPathRooted($StatusFile)) {
    $StatusFile = [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $StatusFile))
}

function Protect-CommandForStatus([string]$Text) {
    # Best-effort masking of secret-looking values before the command is
    # written to the status file. The real command still runs unmasked;
    # only the recorded copy is masked. Patterns: Bearer/Basic auth tokens,
    # bare or flag name=value / name:value (including env vars like
    # API_KEY=...), and --name value / -Name value for key/token/password/
    # secret/auth/credential names.
    if (-not $Text) { return $Text }
    $masked = $Text
    $masked = $masked -replace '(?i)((?:Bearer|Basic)\s+)[A-Za-z0-9._~+/=-]{8,}', '$1***'
    $masked = $masked -replace '(?i)((?:--?|\b[A-Z0-9_]*_?)(?:api[-_]?key|access[-_]?token|auth[-_]?token|token|password|passwd|secret|credential|authorization)\s*[=:]\s*)(?!(?:Bearer|Basic)\s+\*\*\*)("[^"]*"|''[^'']*''|[^\s"''&|;>]+)', '$1***'
    $masked = $masked -replace '(?i)(--?(?:api[-_]?key|access[-_]?token|auth[-_]?token|token|password|passwd|secret|credential)\s+)("[^"]*"|''[^'']*''|[^\s"''&|;>]+)', '$1***'
    return $masked
}

function Write-StatusFile([System.Collections.IDictionary]$Status) {
    # UTF-8 WITHOUT BOM: Windows PowerShell's Set-Content -Encoding UTF8
    # writes a BOM, which breaks JSON readers that expect plain UTF-8.
    $json = ($Status | ConvertTo-Json)
    [System.IO.File]::WriteAllText($StatusFile, $json, (New-Object System.Text.UTF8Encoding($false)))
}

function Get-MatchingProcess([int]$ProcessId, [string]$StartedAtUtc) {
    # Returns the process only if it is still the one we started: the PID
    # must exist AND its start time must match started_at_utc. A PID whose
    # start time does not match was recycled by an unrelated process.
    # Returns $null if the process has already exited; throws on a mismatch.
    try {
        $candidate = [System.Diagnostics.Process]::GetProcessById($ProcessId)
    } catch {
        return $null
    }
    try {
        $processStart = $candidate.StartTime.ToUniversalTime()
    } catch {
        # Exited between the lookup and the StartTime read.
        return $null
    }
    # Compare in UTC on both sides. (DateTime::Parse of a 'Z' string converts
    # to local time, so comparing its raw Ticks against StartTime converted
    # to UTC is off by the UTC offset; DateTimeOffset parses 'Z' correctly.)
    $started = [DateTimeOffset]::Parse($StartedAtUtc).UtcDateTime
    $skew = ($started - $processStart).TotalSeconds
    # The process started before we recorded started_at_utc, so skew is
    # normally a few seconds; allow up to 5 minutes for clock/scheduling lag.
    if ($skew -lt -10 -or $skew -gt 300) {
        throw "PID $ProcessId no longer matches started_at_utc $StartedAtUtc (process started $($candidate.StartTime.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))); the PID was probably recycled by an unrelated process."
    }
    return $candidate
}

if ($LogFile) {
    if ($LogFile -match '"') {
        throw "LogFile path must not contain double-quote characters: $LogFile"
    }
    if (-not [System.IO.Path]::IsPathRooted($LogFile)) {
        $LogFile = [System.IO.Path]::GetFullPath((Join-Path $WorkingDirectory $LogFile))
    }
    # cmd /S /c "..." : /S makes cmd strip exactly the outer pair of
    # quotes and preserve everything else, so inner quotes in $Command
    # (e.g. a quoted path with spaces) survive intact. Without /S, cmd's
    # quote heuristic can keep or drop quotes unpredictably; and without
    # the outer quotes, a command starting with a quoted path breaks,
    # because cmd then strips the first quote and the log path's closing
    # quote instead (verified live on the PC).
    $Command = "cmd /S /c `"$Command > `"$LogFile`" 2>&1`""
}

foreach ($p in @($StatusFile, $LogFile)) {
    if ($p) {
        $parent = Split-Path -Parent $p
        if ($parent -and -not (Test-Path -LiteralPath $parent)) {
            throw "Parent directory does not exist: $parent (for $p). Create it before launching; the child must never start without a writable status/log path."
        }
    }
}
if ($StatusFile -and (Test-Path -LiteralPath $StatusFile)) {
    # Remove the previous run's status so a poller can never mistake
    # it for this run if Create fails below.
    Remove-Item -LiteralPath $StatusFile -Force
}
$startup = New-CimInstance -ClassName Win32_ProcessStartup -Property @{ ShowWindow = [uint16]0 } -ClientOnly
$createArgs = @{
    CommandLine               = $Command
    CurrentDirectory          = $WorkingDirectory
    ProcessStartupInformation = $startup
}
$result = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments $createArgs

if ($result.ReturnValue -ne 0) {
    throw "Win32_Process Create failed with return value $($result.ReturnValue) (2=Access denied, 3=Insufficient privilege, 8=Unknown failure, 9=Path not found, 21=Invalid parameter)."
}

$processId = $result.ProcessId
$startedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')

$proc = $null
if ($Wait) {
    # Hidden-window startup (ShowWindow=0 above) and waiting via the
    # process handle below (no polling). Validate that the PID we got is
    # really our process (alive, start time matches) before trusting its handle.
    $proc = Get-MatchingProcess -ProcessId $processId -StartedAtUtc $startedAt
    if ($null -eq $proc) {
        Write-Host "PID $processId already finished before its handle could be opened; exit code is unknown, check the log file."
    } else {
        $null = $proc.Handle
    }
}

$status = [ordered]@{
    pid               = $processId
    command           = (Protect-CommandForStatus $Command)
    working_directory = $WorkingDirectory
    started_at_utc    = $startedAt
    status            = 'running'
    finished_at_utc   = $null
    exit_code         = $null
}
Write-StatusFile $status
Write-Host "Started PID $processId; status file: $StatusFile"

if (-not $Wait) {
    return
}

if ($null -eq $proc) {
    # The child exited before its handle could be opened, so its exit
    # code is unknowable. Never report this as finished/exit 0: a fast
    # failure (bad command/path) looks exactly like a fast success here.
    $status['status'] = 'error'
    $status['error'] = "PID $processId exited before its handle could be opened; exit code unknown - check the log file."
    $status['finished_at_utc'] = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    $status['exit_code'] = $null
    Write-StatusFile $status
    throw $status['error']
}

$exitCode = $null
$waitError = $null
if ($null -ne $proc) {
    try {
        # Wait on the handle captured at launch ($proc.Handle was touched
        # above, which locks the OS handle): even if the process already
        # exited and its PID was recycled, this handle still reports the
        # real exit code of the process we started. Do NOT re-look the
        # PID up here - a second lookup can throw on a recycled PID and
        # overwrite the true ExitCode with an error.
        if ($TimeoutMinutes -gt 0) {
            $exited = $proc.WaitForExit($TimeoutMinutes * 60 * 1000)
            if (-not $exited) {
                Write-Host "Timeout reached; PID $processId is still running. Status file left at running."
                return
            }
        } else {
            $proc.WaitForExit()
        }
        $exitCode = $proc.ExitCode
    }
    catch {
        $waitError = $_.Exception.Message
    }
    finally {
        $proc.Dispose()
    }
}

if ($null -ne $waitError) {
    $status['status'] = 'error'
    $status['error'] = $waitError
    $status['finished_at_utc'] = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    $status['exit_code'] = $null
    Write-StatusFile $status
    throw "Wait failed for PID ${processId}: $waitError"
}

$status['status'] = 'finished'
$status['finished_at_utc'] = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
$status['exit_code'] = $exitCode
Write-StatusFile $status
Write-Host "PID $processId finished with exit code $exitCode; status file updated: $StatusFile"
