param(
    [switch]$StartNow
)

$ErrorActionPreference = "Stop"

$IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $IsAdmin) {
    throw "Install-AegisWarpService.ps1 must be run from an elevated Administrator PowerShell prompt."
}

$Root = Split-Path -Parent $PSScriptRoot
$AppExe = Join-Path $Root "App\AegisWarp.exe"

if (-not (Test-Path $AppExe)) {
    throw "AegisWarp.exe not found at '$AppExe'."
}

$ServiceName = "AegisWarpService"
$Existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($Existing) {
    if ($Existing.Status -ne "Stopped") {
        Stop-Service -Name $ServiceName -Force
    }
    sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Milliseconds 500
}

# Clean up any legacy side-by-side package folders now that the old service binary is unlocked
$LegacyPackageDirs = Get-ChildItem -Path (Join-Path $Root "out\package") -Directory -Filter "AegisWarp-v*" -ErrorAction SilentlyContinue
foreach ($dir in $LegacyPackageDirs) {
    try {
        Remove-Item -Path $dir.FullName -Recurse -Force -ErrorAction Stop
        Write-Host "Removed legacy package folder: $($dir.FullName)" -ForegroundColor DarkGray
    } catch {
        Write-Warning "Could not remove legacy folder '$($dir.FullName)': $($_.Exception.Message)"
    }
}

Write-Host "Registering Windows Service '$ServiceName' -> `"$AppExe`" --service" -ForegroundColor Cyan
sc.exe create $ServiceName binPath= "`"$AppExe`" --service" start= auto DisplayName= "AegisWarp Protection Service" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "sc.exe create failed with exit code $LASTEXITCODE." }

sc.exe description $ServiceName "AegisWarp clean-room hybrid DPI-bypass, encrypted DNS, and WireGuard/Stealth protection controller." | Out-Null

# Register crash-safe boot NRPT recovery task
Write-Host "Registering boot NRPT Watchdog scheduled task 'AegisWarpNrptRecovery'..." -ForegroundColor Cyan
schtasks.exe /Create /TN "AegisWarpNrptRecovery" /TR "`"$AppExe`" --watchdog --force" /SC ONSTART /RU SYSTEM /RL HIGHEST /F | Out-Host
if ($LASTEXITCODE -ne 0) { throw "schtasks /Create failed with exit code $LASTEXITCODE." }

if ($StartNow) {
    Start-Service -Name $ServiceName
    Write-Host "Service '$ServiceName' started." -ForegroundColor Green
}
else {
    Write-Host "Installation complete. Start with: Start-Service $ServiceName" -ForegroundColor Green
}
