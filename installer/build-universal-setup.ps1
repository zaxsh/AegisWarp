<#
.SYNOPSIS
Builds the universal, offline-capable AegisWarp release assets:

  * AegisWarp-v<version>-Setup.exe            (one-click setup + bundled prerequisites)
  * AegisWarp-v<version>-win-x64-Portable.zip (no installer, no prerequisites)
  * SHA256SUMS-v<version>.txt                 (checksums for every asset)

.DESCRIPTION
The setup is a self-extracting 7-Zip (SFX) package built around the single
self-contained App\AegisWarp.exe payload. It adds everything a clean Windows
10/11 PC needs so that "it just works" without a network connection:

  * Windows App SDK 1.8 runtime  -> prereqs\WindowsAppRuntimeInstall-x64.exe
  * Visual C++ 2015-2022 x64 CRT -> application-local vcruntime140*.dll in App\
  * install.cmd / bootstrap.ps1  -> prerequisite check + interactive setup menu

Nothing in the product itself is modified; the script only stages and packages.
Requires 7-Zip (7z.exe) on the build machine. The small self-extraction stub
(7zSD.sfx) is downloaded once into out\installer\tools and cached there.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File installer\build-universal-setup.ps1
(the version defaults to Directory.Build.props; pass -Version to override)
#>
[CmdletBinding()]
param(
[string]$Version = '',
[ValidateSet('Debug', 'Release')]
[string]$Configuration = 'Release',
[string]$SourceZip = '',
[string]$OutDir = '',
[string]$PrereqInstaller = '',
[string]$PrereqUrl = 'https://aka.ms/windowsappsdk/1.8/latest/windowsappruntimeinstall-x64.exe',
[string]$SfxSourceUrl = 'https://www.7-zip.org/a/7z920_extra.7z',
[switch]$SkipPackage,
[switch]$SkipPrereq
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
$sys = Join-Path $env:SystemRoot ('System32\' + $name)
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
Write-Host 'Downloading Windows App SDK runtime installer ...' -ForegroundColor Cyan
$tmp = Join-Path $env:TEMP ('WindowsAppRuntimeInstall-' + [System.Guid]::NewGuid().ToString('N') + '.exe')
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
# 6. Self-extracting setup (7-Zip SFX: sfx stub + config + payload archive)
# ---------------------------------------------------------------------------

$SevenZip = $null
$candidate = Get-Command 7z.exe -ErrorAction SilentlyContinue
if ($candidate) {
$SevenZip = $candidate.Source
} elseif (Test-Path -LiteralPath (Join-Path $env:ProgramFiles '7-Zip\7z.exe')) {
$SevenZip = Join-Path $env:ProgramFiles '7-Zip\7z.exe'
}
if (-not $SevenZip) {
throw '7z.exe was not found. Install 7-Zip (https://www.7-zip.org/) and re-run this script.'
}

$ToolsDir = Join-Path $RepoRoot 'out\installer\tools'
New-Item -ItemType Directory -Path $ToolsDir -Force | Out-Null
$SfxStub = Join-Path $ToolsDir '7zSD.sfx'

if (-not (Test-Path -LiteralPath $SfxStub)) {
Write-Host 'Downloading 7-Zip SFX stub (7zSD.sfx) ...' -ForegroundColor Cyan
$extraPkg = Join-Path $env:TEMP ('7zextra-' + [System.Guid]::NewGuid().ToString('N') + '.7z')
$extraDir = Join-Path $ToolsDir 'sfx-extra'
try {
$curl = Get-Command curl.exe -ErrorAction SilentlyContinue
if ($curl) {
& $curl.Source -L --fail --silent --show-error --retry 3 --connect-timeout 30 -o $extraPkg $SfxSourceUrl
if ($LASTEXITCODE -ne 0) { throw "curl.exe exited with $LASTEXITCODE" }
} else {
Invoke-WebRequest -Uri $SfxSourceUrl -OutFile $extraPkg -UseBasicParsing
}
if (Test-Path -LiteralPath $extraDir) { Remove-Item -LiteralPath $extraDir -Recurse -Force }
& $SevenZip x $extraPkg ('-o' + $extraDir) -y | Out-Null
if ($LASTEXITCODE -ne 0) { throw "7z.exe could not extract the SFX stub package ($LASTEXITCODE)." }
$found = Get-ChildItem -LiteralPath $extraDir -Recurse -Filter '7zSD.sfx' -File | Select-Object -First 1
if (-not $found) { throw 'The downloaded 7-Zip Extra package did not contain 7zSD.sfx.' }
Copy-Item -LiteralPath $found.FullName -Destination $SfxStub -Force
} finally {
if (Test-Path -LiteralPath $extraPkg) { Remove-Item -LiteralPath $extraPkg -Force -ErrorAction SilentlyContinue }
if (Test-Path -LiteralPath $extraDir) { Remove-Item -LiteralPath $extraDir -Recurse -Force -ErrorAction SilentlyContinue }
}
}

$SetupExe = Join-Path $OutDir ("AegisWarp-v{0}-Setup.exe" -f $Version)
if (Test-Path -LiteralPath $SetupExe) { Remove-Item -LiteralPath $SetupExe -Force }

$PayloadArchive = Join-Path $RepoRoot 'out\installer\setup-payload.7z'
if (Test-Path -LiteralPath $PayloadArchive) { Remove-Item -LiteralPath $PayloadArchive -Force }

Write-Host 'Compressing payload (7z/LZMA2) ...' -ForegroundColor Cyan
Push-Location $StageRoot
try {
& $SevenZip a -t7z $PayloadArchive '*' '-mx=5' '-mmt=on' '-y' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "7z.exe failed to create the payload archive ($LASTEXITCODE)." }
} finally {
Pop-Location
}
if (-not (Test-Path -LiteralPath $PayloadArchive)) {
throw 'Payload archive was not created.'
}

$configLines = @(
';!@Install@!UTF-8!',
('Title="AegisWarp ' + $Version + ' Setup"'),
'RunProgram="install.cmd"',
'GUIMode="2"',
';!@InstallEnd@!'
)
$ConfigPath = Join-Path $RepoRoot 'out\installer\setup-config.txt'
[System.IO.File]::WriteAllLines($ConfigPath, $configLines, (New-Object System.Text.UTF8Encoding($false)))

Write-Host 'Assembling self-extracting Setup.exe ...' -ForegroundColor Cyan
$outStream = [System.IO.File]::Create($SetupExe)
try {
foreach ($part in @($SfxStub, $ConfigPath, $PayloadArchive)) {
$inStream = [System.IO.File]::OpenRead($part)
try { $inStream.CopyTo($outStream) } finally { $inStream.Dispose() }
}
} finally {
$outStream.Dispose()
}
Remove-Item -LiteralPath $PayloadArchive -Force -ErrorAction SilentlyContinue

if (-not (Test-Path -LiteralPath $SetupExe)) {
throw "Self-extracting setup was not produced at '$SetupExe'."
}
$setupMb = (Get-Item -LiteralPath $SetupExe).Length / 1MB
Write-Host ("Setup.exe built ({0:N1} MB)." -f $setupMb) -ForegroundColor Cyan

# ---------------------------------------------------------------------------
# 7. Checksums
# ---------------------------------------------------------------------------

Write-Host 'Generating SHA256SUMS ...' -ForegroundColor Cyan
$assets = @($SetupExe, $PortableZip) | Where-Object { Test-Path -LiteralPath $_ }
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
