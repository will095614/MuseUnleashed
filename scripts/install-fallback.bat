@echo off
chcp 65001 >nul
setlocal
rem MuseUnleashed Fallback Installer (scripts\install-fallback.bat)
rem Use this only if unsigned MuseUnleashed-Setup.exe is blocked by SmartScreen or policy.
rem Distinct from retired RunLocalMuse.bat; never disables Defender, SmartScreen, or Group Policy.
set "SCRIPT_DIR=%~dp0"
rem Ensure Windows PowerShell 5.1 loads its own modules even when launched from pwsh (PowerShell 7+)
set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules;%ProgramFiles%\WindowsPowerShell\Modules"
title MuseUnleashed Fallback Installer
echo =========================================================
echo  MuseUnleashed Fallback Installer (Source Mode)
echo  Unofficial community patch - not affiliated with Meta
echo =========================================================
echo.
rem Read-only check: distinguish Managed Group Policy (MachinePolicy / UserPolicy)
rem from stock consumer Windows default ExecutionPolicy before running the .ps1 script.
set "GPO_BLOCK="
for /f "usebackq delims=" %%P in (`powershell.exe -NoProfile -NonInteractive -WindowStyle Hidden -Command "foreach ($e in Get-ExecutionPolicy -List) { $s = [string]$e.Scope; $p = [string]$e.ExecutionPolicy; if ($s -eq 'MachinePolicy' -or $s -eq 'UserPolicy') { if ($p -eq 'Restricted' -or $p -eq 'AllSigned') { Write-Output ($s + '=' + $p) } } }"`) do set "GPO_BLOCK=%%P"
if defined GPO_BLOCK goto :gpo_blocked

powershell.exe -NoProfile -File "%SCRIPT_DIR%install-fallback.ps1" %*
set "RC=%ERRORLEVEL%"
echo.
if not "%RC%"=="0" goto :failed

echo [PASS] Fallback installer completed.
if not defined MUSE_NO_PAUSE pause
endlocal
exit /b 0

:gpo_blocked
echo [FAIL] Managed Windows Group Policy blocks PowerShell script execution (%GPO_BLOCK%).
echo MuseUnleashed never overrides managed Group Policy.
echo Contact your administrator or build MuseUnleashed-Setup.exe locally with csc.exe if permitted by your organization.
echo.
if not defined MUSE_NO_PAUSE pause
endlocal
exit /b 1

:failed
set "EFF_POL="
for /f "usebackq delims=" %%E in (`powershell.exe -NoProfile -NonInteractive -WindowStyle Hidden -Command "Get-ExecutionPolicy"`) do set "EFF_POL=%%E"
if /i "%EFF_POL%"=="Restricted" goto :consumer_policy
if /i "%EFF_POL%"=="AllSigned" goto :consumer_policy

echo [FAIL] Fallback installer exited with code %RC%.
echo Review the error message above. If Windows blocked a downloaded script under RemoteSigned, run:
echo   Unblock-File scripts\install-fallback.ps1
echo Or build MuseUnleashed-Setup.exe locally from source with csc.exe (.\scripts\build-installer.ps1).
echo.
if not defined MUSE_NO_PAUSE pause
endlocal & exit /b %RC%

:consumer_policy
echo [FAIL] Fallback installer exited with code %RC% while Windows PowerShell ExecutionPolicy is "%EFF_POL%".
echo Note: No managed Group Policy (MachinePolicy/UserPolicy) was detected; this is typically stock consumer Windows' default ExecutionPolicy.
echo This launcher never passes -ExecutionPolicy Bypass silently. To proceed safely in your own Administrator PowerShell window:
echo   1. Inspect scripts\install-fallback.ps1, then unblock it if downloaded from the web:
echo        Unblock-File scripts\install-fallback.ps1
echo   2. Allow local scripts for ONLY that single PowerShell session and run the installer:
echo        Set-ExecutionPolicy -Scope Process RemoteSigned
echo        .\scripts\install-fallback.ps1
echo   3. Or build MuseUnleashed-Setup.exe locally from source in that same RemoteSigned PowerShell session (using Windows' built-in csc.exe):
echo        .\scripts\build-installer.ps1
echo.
if not defined MUSE_NO_PAUSE pause
endlocal & exit /b %RC%
