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

$Existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($Existing) {
    if ($Existing.Status -ne "Stopped") {
        Stop-Service -Name $ServiceName -Force
    }
    sc.exe delete $ServiceName | Out-Host
}

schtasks.exe /Delete /TN "AegisWarpNrptRecovery" /F 2>$null | Out-Null

$AppExe = Join-Path $Root "App\AegisWarp.exe"
if ($RestoreInternet -and (Test-Path $AppExe)) {
    Write-Host "Running AegisWarp.exe --restore-internet to purge all WFP/NRPT/route artifacts..." -ForegroundColor Cyan
    & $AppExe --restore-internet | Out-Host
}

Write-Host "AegisWarp service and boot recovery task removed cleanly." -ForegroundColor Green
