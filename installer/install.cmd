@echo off
setlocal
rem ---------------------------------------------------------------------------
rem AegisWarp universal setup launcher.
rem Windows 10 19041+ / Windows 11, 64-bit (x64 or ARM64 with x64 emulation).
rem
rem This is the entry point used by AegisWarp-v<version>-Setup.exe. It installs
rem the bundled prerequisites (Windows App SDK 1.8 runtime, Visual C++ runtime)
rem and then opens the interactive setup menu.
rem
rem setup.cmd     - interactive menu (no prerequisites check)
rem install.cmd   - recommended: prerequisites check + interactive menu
rem install.cmd -Action Install -Scope User -Silent -DesktopShortcut
rem install.cmd -Action Portable -InstallDir "D:\Tools\AegisWarp" -Silent
rem install.cmd -Action Uninstall -Silent
rem ---------------------------------------------------------------------------
set "SETUP_DIR=%~dp0"
set "PSH=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PSH%" set "PSH=%SystemRoot%\SysWOW64\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PSH%" set "PSH=powershell.exe"

"%PSH%" -NoProfile -ExecutionPolicy Bypass -File "%SETUP_DIR%bootstrap.ps1" %*
set "ERR=%ERRORLEVEL%"
if not "%ERR%"=="0" (
echo.
echo Setup failed with exit code %ERR%.
pause
)
endlocal & exit /b %ERR%
