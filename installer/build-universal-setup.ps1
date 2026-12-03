<#
.SYNOPSIS
Builds the universal, offline-capable AegisWarp release assets:

  * AegisWarp-v<version>-Setup.exe            (one-click setup + bundled prerequisites)
  * AegisWarp-v<version>-win-x64-Portable.zip (no installer, no prerequisites)
  * SHA256SUMS-v<version>.txt                 (checksums for every asset)

.DESCRIPTION
The setup is built around the single self-contained App\AegisWarp.exe payload and
adds everything a clean Windows 10/11 PC needs so that "it just works" without a
network connection:

  * Windows App SDK 1.8 runtime  -> prereqs\WindowsAppRuntimeInstall-x64.exe
  * Visual C++ 2015-2022 x64 CRT -> application-local vcruntime140*.dll in App\
  * install.cmd / bootstrap.ps1  -> prerequisite check + interactive setup menu

Nothing in the product itself is modified; the script only stages and packages.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File installer\build-universal-setup.ps1 -Version 0.1.0
#>
[CmdletBinding()]
param(
[string]$Version = '0.1.0',
[ValidateSet('Debug', 'Release')]
[string]$Configuration = 'Release',
[string]$SourceZip = '',
[string]$OutDir = '',
[string]$PrereqInstaller = '',
[string]$PrereqUrl = 'https://aka.ms/windowsappsdk/1.8/latest/windowsappruntimeinstall-x64.exe',
[switch]$SkipPackage,
[switch]$SkipPrereq
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$InstallerDir = $PSScriptRoot
$NewLine = [Environment]::NewLine

if ([string]::IsNullOrWhiteSpace($SourceZip)) {
$SourceZip = Join-Path $RepoRoot ("out\package\AegisWarp-v{0}-win-x64.zip" -f $Version)
}
if ([string]::IsNullOrWhiteSpace($OutDir)) {
$OutDir = Join-Path $RepoRoot 'out\package'
}
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

# ---------------------------------------------------------------------------
# 1. Product payload
# ---------------------------------------------------------------------------

if (-not (Test-Path -LiteralPath $SourceZip)) {
if ($SkipPackage) {
throw "Source package not found: $SourceZip"
}
Write-Host "Source package missing; running scripts\package.ps1 -Version $Version ..." -ForegroundColor Cyan
& (Join-Path $PSScriptRoot '..\scripts\package.ps1') -Version $Version -Configuration $Configuration
if (-not (Test-Path -LiteralPath $SourceZip)) {
throw "scripts\package.ps1 did not produce '$SourceZip'."
}
}

$StageRoot = Join-Path $RepoRoot 'out\installer\stage-universal'
if (Test-Path -LiteralPath $StageRoot) { Remove-Item -LiteralPath $StageRoot -Recurse -Force }
New-Item -ItemType Directory -Path $StageRoot -Force | Out-Null

Write-Host "Expanding $SourceZip ..." -ForegroundColor Cyan
Expand-Archive -LiteralPath $SourceZip -DestinationPath $StageRoot -Force

$AppExe = Join-Path $StageRoot 'App\AegisWarp.exe'
if (-not (Test-Path -LiteralPath $AppExe)) {
throw "Staged payload is missing App\AegisWarp.exe."
}

# ---------------------------------------------------------------------------
# 2. Universal entry points
# ---------------------------------------------------------------------------

foreach ($scriptName in @('setup.cmd', 'setup.ps1', 'Uninstall-AegisWarp.ps1', 'install.cmd', 'bootstrap.ps1')) {
$src = Join-Path $InstallerDir $scriptName
if (-not (Test-Path -LiteralPath $src)) { throw "Installer script not found: $src" }
Copy-Item -LiteralPath $src -Destination (Join-Path $StageRoot $scriptName) -Force
}

# ---------------------------------------------------------------------------
# 3. Application-local Visual C++ runtime (aegis_dpi_engine.dll imports VCRUNTIME140)
# ---------------------------------------------------------------------------

function Get-VcRuntimeFiles {
$names = @('vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll')
$result = @()

$programFilesX86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
$vsRoots = @(
(Join-Path $env:ProgramFiles 'Microsoft Visual Studio'),
(Join-Path $programFilesX86 'Microsoft Visual Studio')
) | Where-Object { $_ -and (Test-Path -LiteralPath $_) }

foreach ($root in $vsRoots) {
$redist = Join-Path $root 'Redist\MSVC'
if (-not (Test-Path -LiteralPath $redist)) {
$redist = Join-Path $root '2022\BuildTools\VC\Redist\MSVC'
}
if (Test-Path -LiteralPath $redist) {
foreach ($name in $names) {
$hit = Get-ChildItem -LiteralPath $redist -Recurse -Filter $name -File -ErrorAction SilentlyContinue |
Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1
if ($hit -and ($result -notcontains $hit.FullName)) { $result += $hit.FullName }
}
}
}
if ($result.Count -lt $names.Count) {
foreach ($name in $names) {
$sys = Join-Path $env:SystemRoot ("System32\{0}" -f $name)
if ((Test-Path -LiteralPath $sys) -and ($result -notcontains $sys)) { $result += $sys }
}
}
return $result
}

$appStage = Join-Path $StageRoot 'App'
$vcFiles = @(Get-VcRuntimeFiles)
foreach ($vc in $vcFiles) {
Copy-Item -LiteralPath $vc -Destination (Join-Path $appStage (Split-Path -Leaf $vc)) -Force
}
Write-Host ("Bundled {0} application-local VC++ runtime file(s)." -f $vcFiles.Count) -ForegroundColor Cyan

# ---------------------------------------------------------------------------
# 4. Bundled prerequisites (Windows App SDK runtime, offline install)
# ---------------------------------------------------------------------------

$PrereqDir = Join-Path $StageRoot 'prereqs'
New-Item -ItemType Directory -Path $PrereqDir -Force | Out-Null
$RuntimeInstaller = Join-Path $PrereqDir 'WindowsAppRuntimeInstall-x64.exe'

if (-not [string]::IsNullOrWhiteSpace($PrereqInstaller) -and (Test-Path -LiteralPath $PrereqInstaller)) {
Copy-Item -LiteralPath $PrereqInstaller -Destination $RuntimeInstaller -Force
}

if (-not (Test-Path -LiteralPath $RuntimeInstaller)) {
$cache = Join-Path $RepoRoot 'out\installer\prereqs\WindowsAppRuntimeInstall-x64.exe'
if (Test-Path -LiteralPath $cache) {
Copy-Item -LiteralPath $cache -Destination $RuntimeInstaller -Force
}
}

if (-not (Test-Path -LiteralPath $RuntimeInstaller)) {
if ($SkipPrereq) {
Write-Host 'Skipping prerequisite bundling (-SkipPrereq).' -ForegroundColor Yellow
} else {
Write-Host "Downloading Windows App SDK runtime installer ..." -ForegroundColor Cyan
$tmp = Join-Path $env:TEMP ("WindowsAppRuntimeInstall-" + [System.Guid]::NewGuid().ToString('N') + '.exe')
try {
$curl = Get-Command curl.exe -ErrorAction SilentlyContinue
if ($curl) {
& $curl.Source -L --fail --silent --show-error --retry 3 --connect-timeout 30 -o $tmp $PrereqUrl
if ($LASTEXITCODE -ne 0) { throw "curl.exe exited with $LASTEXITCODE" }
} else {
Invoke-WebRequest -Uri $PrereqUrl -OutFile $tmp -UseBasicParsing
}
Move-Item -LiteralPath $tmp -Destination $RuntimeInstaller -Force
} catch {
Write-Host ("Prerequisite download failed: {0}" -f $_.Exception.Message) -ForegroundColor Yellow
Write-Host 'The setup will fall back to the built-in Windows App SDK prompt on first launch.' -ForegroundColor Yellow
} finally {
if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
}
}
}

if (Test-Path -LiteralPath $RuntimeInstaller) {
$sig = Get-AuthenticodeSignature -LiteralPath $RuntimeInstaller
if ($sig.Status -ne 'Valid' -or -not $sig.SignerCertificate -or $sig.SignerCertificate.Subject -notmatch 'Microsoft') {
throw "Bundled Windows App SDK installer is not validly Microsoft-signed (status: $($sig.Status))."
}
$runtimeMb = (Get-Item -LiteralPath $RuntimeInstaller).Length / 1MB
Write-Host ("Bundled Windows App SDK runtime installer ({0:N1} MB)." -f $runtimeMb) -ForegroundColor Cyan
} else {
Remove-Item -LiteralPath $PrereqDir -Recurse -Force -ErrorAction SilentlyContinue
}

# ---------------------------------------------------------------------------
# 5. Portable archive (payload + entry points, no bundled prerequisites)
# ---------------------------------------------------------------------------

$PortableStage = Join-Path $RepoRoot 'out\installer\stage-portable'
if (Test-Path -LiteralPath $PortableStage) { Remove-Item -LiteralPath $PortableStage -Recurse -Force }
& robocopy.exe $StageRoot $PortableStage /E /XD (Join-Path $StageRoot 'prereqs') /NFL /NDL /NJH /NJS /NC /NS /NP /R:1 /W:1 | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy failed while staging the portable archive ($LASTEXITCODE)." }

$PortableZip = Join-Path $OutDir ("AegisWarp-v{0}-win-x64-Portable.zip" -f $Version)
if (Test-Path -LiteralPath $PortableZip) { Remove-Item -LiteralPath $PortableZip -Force }
Write-Host "Creating portable archive $PortableZip ..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $PortableStage '*') -DestinationPath $PortableZip -Force
Remove-Item -LiteralPath $PortableStage -Recurse -Force -ErrorAction SilentlyContinue

# ---------------------------------------------------------------------------
# 6. Self-extracting setup (IExpress ships with every Windows 10/11)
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
PostInstallCmd=
AppLaunched=cmd.exe /c install.cmd
RebootMode=N
TargetName=$SetupExe
AdminQuietInstCmd=
UserQuietInstCmd=
SourceFiles=SourceFiles
[Strings]
$($fileLines -join $NewLine)
[SourceFiles]
SourceFiles0=$StageRoot\
[SourceFiles0]
$($entryLines -join $NewLine)
"@

$sedPath = Join-Path $RepoRoot 'out\installer\setup-universal.sed'
Set-Content -LiteralPath $sedPath -Value $sed -Encoding ASCII

Write-Host 'Running IExpress ...' -ForegroundColor Cyan
$iexpressArgs = '/N /Q "' + $sedPath + '"'
$proc = Start-Process -FilePath $IExpress -ArgumentList $iexpressArgs -Wait -PassThru -NoNewWindow
if ($proc.ExitCode -ne 0) {
throw "IExpress failed with exit code $($proc.ExitCode)."
}
if (-not (Test-Path -LiteralPath $SetupExe)) {
throw "IExpress did not produce '$SetupExe'."
}

# ---------------------------------------------------------------------------
# 7. Checksums
# ---------------------------------------------------------------------------

Write-Host 'Generating SHA256SUMS ...' -ForegroundColor Cyan
$assets = @($SetupExe, $PortableZip, $SourceZip) | Where-Object { Test-Path -LiteralPath $_ }
$sums = foreach ($a in $assets) {
$hash = (Get-FileHash -LiteralPath $a -Algorithm SHA256).Hash.ToLowerInvariant()
'{0} {1}' -f $hash, (Split-Path -Leaf $a)
}
$sumPath = Join-Path $OutDir ('SHA256SUMS-v{0}.txt' -f $Version)
[System.IO.File]::WriteAllLines($sumPath, $sums)

Write-Host ''
Write-Host 'Universal release assets ready:' -ForegroundColor Green
foreach ($a in $assets) {
Write-Host (' {0} ({1:N1} MB)' -f $a, ((Get-Item -LiteralPath $a).Length / 1MB))
}
Write-Host (' {0}' -f $sumPath)
Write-Host ''
