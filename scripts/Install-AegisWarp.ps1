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

function Test-DirWritable([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    try {
        $probe = Join-Path $Path ('.__aw_probe_{0}.tmp' -f ([Guid]::NewGuid().ToString('N').Substring(0, 8)))
        [System.IO.File]::WriteAllText($probe, 'probe')
        Remove-Item -LiteralPath $probe -Force
        return $true
    }
    catch { return $false }
}

# Windows Search finds installed applications only through their Start Menu
# shortcut. Write the per-user entry and, when the machine-wide Start Menu is
# writable (elevated), the all-users entry so the app is discoverable for every
# account on this computer.
$UserStartMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$CommonStartMenuDir = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs"
$StartMenuDirs = @($UserStartMenuDir)
if (Test-DirWritable $CommonStartMenuDir) { $StartMenuDirs += $CommonStartMenuDir }
New-Item -ItemType Directory -Path $UserStartMenuDir -Force | Out-Null

foreach ($StartMenuDir in $StartMenuDirs) {
    $StartMenuShortcut = Join-Path $StartMenuDir "AegisWarp.lnk"
    $sc = $WshShell.CreateShortcut($StartMenuShortcut)
    $sc.TargetPath = $AppExe
    $sc.WorkingDirectory = $WorkingDir
    if (Test-Path $IconPath) { $sc.IconLocation = "$IconPath,0" }
    $sc.Description = "AegisWarp — Zero-Telemetry Hybrid Accelerator & Privacy Suite"
    $sc.Save()
    Write-Host "Created Start Menu shortcut: $StartMenuShortcut -> $AppExe" -ForegroundColor Green
}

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
