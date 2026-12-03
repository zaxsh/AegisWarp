param(
    [switch]$InstallService,
    [switch]$DesktopShortcut,
    [switch]$NoRootShortcut
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$AppExe = Join-Path $Root "App\AegisWarp.exe"
$IconPath = Join-Path $Root "App\Assets\aegiswarp.ico"

if (-not (Test-Path $AppExe)) {
    throw "AegisWarp.exe not found at '$AppExe'. Build the solution first using scripts\build.ps1."
}

$WshShell = New-Object -ComObject WScript.Shell
$WorkingDir = Split-Path -Parent $AppExe

$StartMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$StartMenuShortcut = Join-Path $StartMenuDir "AegisWarp.lnk"
$sc = $WshShell.CreateShortcut($StartMenuShortcut)
$sc.TargetPath = $AppExe
$sc.WorkingDirectory = $WorkingDir
if (Test-Path $IconPath) { $sc.IconLocation = "$IconPath,0" }
$sc.Description = "AegisWarp — Zero-Telemetry Hybrid Accelerator & Privacy Suite"
$sc.Save()
Write-Host "Created Start Menu shortcut: $StartMenuShortcut -> $AppExe" -ForegroundColor Green

if (-not $NoRootShortcut) {
    $RootShortcut = Join-Path $Root "AegisWarp.lnk"
    $rsc = $WshShell.CreateShortcut($RootShortcut)
    $rsc.TargetPath = $AppExe
    $rsc.WorkingDirectory = $WorkingDir
    if (Test-Path $IconPath) { $rsc.IconLocation = "$IconPath,0" }
    $rsc.Description = "Launch AegisWarp"
    $rsc.Save()
    Write-Host "Created root shortcut: $RootShortcut -> $AppExe" -ForegroundColor Green
}

if ($DesktopShortcut) {
    $DesktopPath = [Environment]::GetFolderPath("Desktop")
    $DesktopLnk = Join-Path $DesktopPath "AegisWarp.lnk"
    $dsc = $WshShell.CreateShortcut($DesktopLnk)
    $dsc.TargetPath = $AppExe
    $dsc.WorkingDirectory = $WorkingDir
    if (Test-Path $IconPath) { $dsc.IconLocation = "$IconPath,0" }
    $dsc.Description = "AegisWarp — Zero-Telemetry Hybrid Accelerator & Privacy Suite"
    $dsc.Save()
    Write-Host "Created Desktop shortcut: $DesktopLnk -> $AppExe" -ForegroundColor Green
}

if ($InstallService) {
    & (Join-Path $PSScriptRoot "Install-AegisWarpService.ps1") -StartNow
}
