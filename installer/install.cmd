@echo off
setlocal EnableExtensions
rem ---------------------------------------------------------------------------
rem AegisWarp universal setup launcher.
rem Windows 10 19041+ / Windows 11, 64-bit (x64 or ARM64 with x64 emulation).
rem
rem This is the entry point used by AegisWarp-v<version>-Setup.exe. It installs
rem the bundled prerequisites (Windows App SDK 1.8 runtime, Visual C++ runtime)
rem and then opens the interactive setup menu.
rem
rem setup.cmd - interactive menu (no prerequisites check)
rem install.cmd - recommended: prerequisites check + interactive menu
rem install.cmd -Action Install -Scope User -Silent -DesktopShortcut
rem install.cmd -Action Portable -InstallDir "D:\Tools\AegisWarp" -Silent
rem install.cmd -Action Uninstall -Silent
rem ---------------------------------------------------------------------------
set "SETUP_DIR=%~dp0"
set "PSH=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PSH%" set "PSH=%SystemRoot%\SysWOW64\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PSH%" set "PSH=powershell.exe"

set "LOGFILE=%TEMP%\AegisWarp-install.log"
set "SILENT=0"
for %%A in (%*) do (
  if /I "%%~A"=="-Silent" set "SILENT=1"
)

if "%SILENT%"=="1" (
  "%PSH%" -NoProfile -ExecutionPolicy Bypass -File "%SETUP_DIR%bootstrap.ps1" %* > "%LOGFILE%" 2>&1
) else (
  "%PSH%" -NoProfile -ExecutionPolicy Bypass -File "%SETUP_DIR%bootstrap.ps1" %*
)
set "ERR=%ERRORLEVEL%"
if not "%ERR%"=="0" (
  echo.
  echo Setup failed with exit code %ERR%.
  if "%SILENT%"=="1" (
    echo Details: "%LOGFILE%"
  ) else (
    pause
  )
)
endlocal & exit /b %ERR%
