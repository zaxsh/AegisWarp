@echo off
setlocal
rem ---------------------------------------------------------------------------
rem  AegisWarp universal setup launcher (Windows 10 19041+ / Windows 11, x64)
rem  Double-click this file, or run it from a command prompt:
rem      setup.cmd
rem      setup.cmd -Action Install -Scope User -Silent
rem ---------------------------------------------------------------------------
set "SETUP_DIR=%~dp0"
set "PSH=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PSH%" set "PSH=%SystemRoot%\SysWOW64\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PSH%" set "PSH=powershell.exe"

"%PSH%" -NoProfile -ExecutionPolicy Bypass -File "%SETUP_DIR%setup.ps1" %*
set "ERR=%ERRORLEVEL%"
if not "%ERR%"=="0" (
  echo.
  echo Setup failed with exit code %ERR%.
  pause
)
endlocal & exit /b %ERR%