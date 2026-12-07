param(
    [switch]$RestoreInternet
)

$ErrorActionPreference = "Stop"

$IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $IsAdmin) {
    throw "Uninstall-AegisWarpService.ps1 must be run from an elevated Administrator PowerShell prompt."
}

$Root = Split-Path -Parent $PSScriptRoot
$ServiceName = "AegisWarpService"

$Registered = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction SilentlyContinue
if ($Registered) {
    Write-Host "Removing service '$ServiceName' registered as: $($Registered.PathName)" -ForegroundColor DarkGray
}

$Existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($Existing) {
    if ($Existing.Status -ne "Stopped") {
        Stop-Service -Name $ServiceName -Force
    }
    sc.exe delete $ServiceName | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "sc.exe delete failed with exit code $LASTEXITCODE." }

    # Wait for the SCM delete to settle so a follow-up install does not hit 1072.
    $DeleteDeadline = (Get-Date).AddSeconds(20)
    while ((Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) -and (Get-Date) -lt $DeleteDeadline) {
        Start-Sleep -Milliseconds 250
    }
    if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
        throw "Service '$ServiceName' is still marked for deletion. Reboot or wait for the service to finish stopping, then rerun this script."
    }
}

schtasks.exe /Delete /TN "AegisWarpNrptRecovery" /F 2>$null | Out-Null

$AppExe = Join-Path $Root "App\AegisWarp.exe"
if ($RestoreInternet -and (Test-Path $AppExe)) {
    Write-Host "Running AegisWarp.exe --restore-internet to purge all WFP/NRPT/route artifacts..." -ForegroundColor Cyan
    & $AppExe --restore-internet | Out-Host
}

Write-Host "AegisWarp service and boot recovery task removed cleanly." -ForegroundColor Green
