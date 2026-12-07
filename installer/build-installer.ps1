<#
.SYNOPSIS
    Builds the universal AegisWarp Windows installer (AegisWarp-v<version>-Setup.exe)
    and the portable archive from the package produced by scripts\package.ps1.

.DESCRIPTION
    * Reads out\package\AegisWarp-v<version>-win-x64.zip (App payload + scripts + docs)
    * Adds the universal setup entry points (setup.cmd / setup.ps1 / Uninstall-AegisWarp.ps1)
    * Publishes AegisWarp-v<version>-win-x64-Portable.zip
    * Wraps everything into a self-extracting AegisWarp-v<version>-Setup.exe with the
      built-in Windows IExpress engine (no third-party runtime needed on target PCs)
    * Writes SHA256SUMS.txt for every release asset

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File installer\build-installer.ps1
    (the version defaults to Directory.Build.props; pass -Version to override)
#>
[CmdletBinding()]
param(
    [string]$Version = '',
    [string]$SourceZip = '',
    [string]$OutDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$InstallerDir = $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$BuildProps = Get-Content -LiteralPath (Join-Path $RepoRoot 'Directory.Build.props')
    $Version = [string]$BuildProps.Project.PropertyGroup.Version
}

if ([string]::IsNullOrWhiteSpace($SourceZip)) {
    $SourceZip = Join-Path $RepoRoot ("out\package\AegisWarp-v{0}-win-x64.zip" -f $Version)
}
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $RepoRoot 'out\package'
}

if (-not (Test-Path -LiteralPath $SourceZip)) {
    throw "Source package not found: $SourceZip. Run scripts\package.ps1 -Version $Version first."
}

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

# ---------------------------------------------------------------------------
# 1. Stage the payload
# ---------------------------------------------------------------------------

$StageRoot = Join-Path $RepoRoot 'out\installer\stage'
if (Test-Path -LiteralPath $StageRoot) { Remove-Item -LiteralPath $StageRoot -Recurse -Force }
New-Item -ItemType Directory -Path $StageRoot -Force | Out-Null

Write-Host "Staging payload from $SourceZip ..." -ForegroundColor Cyan
Expand-Archive -LiteralPath $SourceZip -DestinationPath $StageRoot -Force

foreach ($scriptName in @('setup.cmd', 'setup.ps1', 'Uninstall-AegisWarp.ps1')) {
    Copy-Item -LiteralPath (Join-Path $InstallerDir $scriptName) -Destination (Join-Path $StageRoot $scriptName) -Force
}

$AppExe = Join-Path $StageRoot 'App\AegisWarp.exe'
if (-not (Test-Path -LiteralPath $AppExe)) {
    throw "Staged payload is missing App\AegisWarp.exe."
}

# ---------------------------------------------------------------------------
# 2. Portable archive (identical payload, no installer wrapper)
# ---------------------------------------------------------------------------

$PortableZip = Join-Path $OutDir ("AegisWarp-v{0}-win-x64-Portable.zip" -f $Version)
if (Test-Path -LiteralPath $PortableZip) { Remove-Item -LiteralPath $PortableZip -Force }
Write-Host "Creating portable archive $PortableZip ..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $StageRoot '*') -DestinationPath $PortableZip -Force

# ---------------------------------------------------------------------------
# 3. Self-extracting setup (IExpress ships with every Windows 10/11)
# ---------------------------------------------------------------------------

$IExpress = Join-Path $env:SystemRoot 'System32\iexpress.exe'
if (-not (Test-Path -LiteralPath $IExpress)) {
    $IExpress = Join-Path $env:SystemRoot 'SysWOW64\iexpress.exe'
}
if (-not (Test-Path -LiteralPath $IExpress)) {
    throw 'iexpress.exe was not found on this machine; it is required to build the Setup.exe.'
}

$SetupExe = Join-Path $OutDir ("AegisWarp-v{0}-Setup.exe" -f $Version)
if (Test-Path -LiteralPath $SetupExe) { Remove-Item -LiteralPath $SetupExe -Force }

$Files = @(Get-ChildItem -LiteralPath $StageRoot -Recurse -File | Sort-Object { $_.FullName.Substring($StageRoot.Length + 1) })
Write-Host ("Building self-extracting setup with {0} files ..." -f $Files.Count) -ForegroundColor Cyan

$fileLines = New-Object System.Collections.Generic.List[string]
$entryLines = New-Object System.Collections.Generic.List[string]
$index = 0
foreach ($f in $Files) {
    $rel = $f.FullName.Substring($StageRoot.Length + 1).Replace('/', '\')
    $fileLines.Add(('FILE{0}="{1}"' -f $index, $rel))
    $entryLines.Add(('%FILE{0}%=' -f $index))
    $index++
}

$sed = @"
[Version]
Class=IEXPRESS
SED_VERSION=10
[Options]
PackagePurpose=InstallApp
UseLongFileName=1
HideAnimateAppWindow=1
ShowInstallProgramWindow=0
InstallPrompt=
FinishMessage=
PostInstallCmd=powershell.exe -NoProfile -ExecutionPolicy Bypass -File setup.ps1
RebootMode=N
TargetName=$SetupExe
AppLaunched=powershell.exe -NoProfile -ExecutionPolicy Bypass -File setup.ps1
AdminQuietInstCmd=
UserQuietInstCmd=
SourceFiles=SourceFiles
[Strings]
$($fileLines -join "`n")
[SourceFiles]
SourceFiles0=$StageRoot\
[SourceFiles0]
$($entryLines -join "`n")
"@

$sedPath = Join-Path $RepoRoot 'out\installer\setup.sed'
Set-Content -LiteralPath $sedPath -Value $sed -Encoding ASCII

Write-Host "Running IExpress ..." -ForegroundColor Cyan
$proc = Start-Process -FilePath $IExpress -ArgumentList "/N /Q `"$sedPath`"" -Wait -PassThru -NoNewWindow
if ($proc.ExitCode -ne 0) {
    throw "IExpress failed with exit code $($proc.ExitCode)."
}
if (-not (Test-Path -LiteralPath $SetupExe)) {
    throw "IExpress did not produce '$SetupExe'."
}

# ---------------------------------------------------------------------------
# 4. Checksums for the release assets
# ---------------------------------------------------------------------------

Write-Host 'Generating SHA256SUMS.txt ...' -ForegroundColor Cyan
$assets = @(
    $SetupExe,
    $PortableZip,
    $SourceZip
) | Where-Object { Test-Path -LiteralPath $_ }

$sums = foreach ($a in $assets) {
    $hash = (Get-FileHash -LiteralPath $a -Algorithm SHA256).Hash.ToLowerInvariant()
    '{0}  {1}' -f $hash, (Split-Path -Leaf $a)
}
$sumPath = Join-Path $OutDir 'SHA256SUMS.txt'
[System.IO.File]::WriteAllLines($sumPath, $sums)

Write-Host ''
Write-Host 'Release assets ready:' -ForegroundColor Green
foreach ($a in $assets) {
    Write-Host ('  {0}  ({1:N1} MB)' -f $a, ((Get-Item -LiteralPath $a).Length / 1MB))
}
Write-Host ('  {0}' -f $sumPath)
Write-Host ''
Write-Host ("Setup.exe size: {0:N1} MB" -f ((Get-Item -LiteralPath $SetupExe).Length / 1MB)) -ForegroundColor Green