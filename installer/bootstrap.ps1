#Requires -Version 5.1
<#
.SYNOPSIS
AegisWarp universal setup bootstrap: verifies the machine, installs the bundled
prerequisites (Windows App SDK 1.8 runtime + Visual C++ 2015-2022 x64 runtime)
and then hands over to the interactive setup.ps1.

.DESCRIPTION
* Runs on Windows 10 (19041+) and Windows 11, 64-bit OS (x64 or ARM64 with x64 emulation).
* Works offline: every prerequisite ships inside the setup payload (prereqs\).
* Installs prerequisites with a UAC prompt only when they are missing, then
  continues non-elevated so the per-user install stays in the right profile.
* Forwards every remaining argument to setup.ps1 unchanged.

.EXAMPLE
install.cmd
(interactive menu)

.EXAMPLE
install.cmd -Action Install -Scope User -Silent -DesktopShortcut -SkipPrereqs
(unattended install; -SkipPrereqs only when the runtimes are already deployed)
#>
[CmdletBinding()]
param(
[switch]$PrereqsOnly,
[switch]$SkipPrereqs,
[Parameter(ValueFromRemainingArguments = $true)]
[object[]]$Rest
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# Constants / localisation
# ---------------------------------------------------------------------------

$Script:BootstrapVersion = '1.0.0'
$Script:Root = $PSScriptRoot
$Script:MinBuild = 19041
$Script:IsTr = ($PSUICulture -and $PSUICulture.ToLowerInvariant().StartsWith('tr'))

$Forward = New-Object System.Collections.Generic.List[string]
if ($null -ne $Rest) {
foreach ($a in $Rest) { $Forward.Add([string]$a) }
}
$Script:Silent = ($Forward -contains '-Silent') -or ($Forward -contains '/S')

function Get-Text {
if ($Script:IsTr) {
return @{
Banner = 'AegisWarp Kurulumu - evrensel baslatici v{0}'
BannerSub = 'Windows 10 (surum 19041+) / Windows 11, 64-bit. Hesapsiz, telemetrisiz, ucretsiz.'
Checking = 'Gerekli bilesenler denetleniyor...'
OsBad = 'Bu Windows surumu desteklenmiyor. Windows 10 (surum 19041+) veya Windows 11 (64-bit) gerekir.'
OsArchBad = '32-bit Windows desteklenmiyor. 64-bit Windows 10 / Windows 11 gerekir.'
AdminOk = 'Yonetici yetkisi var.'
AdminNo = 'Yonetici yetkisi yok (kullanici kurulumu icin sorun degil).'
RuntimeOk = 'Windows App SDK 1.8 calisma zamani kurulu.'
RuntimeMissing = 'Windows App SDK 1.8 calisma zamani bulunamadi; paketle gelen kurulum baslatiliyor...'
RuntimeInstallOk = 'Windows App SDK 1.8 calisma zamani kuruldu.'
RuntimeInstallFail = 'Windows App SDK 1.8 calisma zamani kurulamadi.'
RuntimeNoPayload = 'Pakette Windows App SDK kurulum dosyasi yok. Arayuz ilk acilista bunu indirmeyi onerebilir.'
RuntimeNeedAdmin = 'Calisma zamani kurulumu icin yonetici izni istendi (UAC). Reddedilirse arayuz ilk acilista indirme onerir.'
VcOk = 'Visual C++ 2015-2022 x64 calisma zamani hazir (uygulama klasorunde).'
VcWarn = 'Visual C++ 2015-2022 x64 calisma zamani bulunamadi; ag motoru baslamayabilir.'
Unknown = 'Durum okunamadi, denetim atlandi.'
SetupMissing = 'Kurulum betigi bulunamadi: setup.ps1'
PrereqSkip = 'On kosul denetimi atlandi (-SkipPrereqs).'
PressEnter = 'Cikmak icin Enter...'
Done = 'On kosullar tamam. Kurulum aciliyor...'
ErrLine = 'HATA: {0}'
}
}

return @{
Banner = 'AegisWarp Setup - universal bootstrap v{0}'
BannerSub = 'Windows 10 (build 19041+) / Windows 11, 64-bit. Accountless, zero-telemetry, free.'
Checking = 'Checking required components...'
OsBad = 'This Windows version is not supported. Windows 10 (build 19041+) or Windows 11 (64-bit) is required.'
OsArchBad = '32-bit Windows is not supported. A 64-bit Windows 10 / Windows 11 is required.'
AdminOk = 'Running elevated.'
AdminNo = 'Not elevated (fine for a per-user install).'
RuntimeOk = 'Windows App SDK 1.8 runtime is installed.'
RuntimeMissing = 'Windows App SDK 1.8 runtime is missing; starting the bundled installer...'
RuntimeInstallOk = 'Windows App SDK 1.8 runtime installed.'
RuntimeInstallFail = 'Windows App SDK 1.8 runtime could not be installed.'
RuntimeNoPayload = 'The payload has no Windows App SDK installer. The UI will offer to download it on first launch.'
RuntimeNeedAdmin = 'Administrator consent was requested (UAC) to install the runtime. If declined, the UI will offer a download on first launch.'
VcOk = 'Visual C++ 2015-2022 x64 runtime is ready (application-local).'
VcWarn = 'Visual C++ 2015-2022 x64 runtime was not found; the network engine may fail to start.'
Unknown = 'State could not be read, check skipped.'
SetupMissing = 'Setup script not found: setup.ps1'
PrereqSkip = 'Prerequisite check skipped (-SkipPrereqs).'
PressEnter = 'Press Enter to close...'
Done = 'Prerequisites ready. Starting setup...'
ErrLine = 'ERROR: {0}'
}
}

$T = Get-Text

# ---------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------

function Write-Step([string]$Text) { Write-Host "==> $Text" -ForegroundColor Cyan }
function Write-Ok([string]$Text) { Write-Host "    $Text" -ForegroundColor Green }
function Write-Warn3([string]$Text) { Write-Host "    $Text" -ForegroundColor Yellow }
function Write-Note([string]$Text) { Write-Host "    $Text" -ForegroundColor DarkGray }

function Test-Admin {
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-OsBuild {
try {
$key = Get-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction SilentlyContinue
if ($key) {
$prop = $key.PSObject.Properties['CurrentBuildNumber']
if ($prop -and $prop.Value) {
$build = 0
if ([int]::TryParse([string]$prop.Value, [ref]$build)) { return $build }
}
}
} catch { }
return [Environment]::OSVersion.Version.Build
}

function Get-WinAppRuntimeState {
try {
if (-not (Get-Command Get-AppxPackage -ErrorAction SilentlyContinue)) { return 'unknown' }
$pkgs = @(Get-AppxPackage -Name 'Microsoft.WindowsAppRuntime.1.8*' -ErrorAction SilentlyContinue)
if ($pkgs.Count -eq 0) { return 'missing' }
$usable = @($pkgs | Where-Object { ("$($_.Architecture)" -eq 'X64') -or ("$($_.Architecture)" -eq 'Neutral') })
if ($usable.Count -eq 0) { return 'missing' }
return 'installed'
} catch {
return 'unknown'
}
}

function Install-WinAppRuntime {
$installer = Join-Path $Script:Root 'prereqs\WindowsAppRuntimeInstall-x64.exe'
if (-not (Test-Path -LiteralPath $installer)) { return 'nopayload' }

$argList = @('--quiet', '--force')
$proc = $null
try {
$proc = Start-Process -FilePath $installer -ArgumentList $argList -Wait -PassThru -NoNewWindow
} catch {
Write-Note $T.RuntimeNeedAdmin
}
if ($proc -and $proc.ExitCode -eq 0) { return 'ok' }

if (-not (Test-Admin)) {
try {
$proc = Start-Process -FilePath $installer -ArgumentList $argList -Wait -PassThru -Verb RunAs
} catch {
return 'denied'
}
if ($proc -and $proc.ExitCode -eq 0) { return 'ok' }
}
return 'failed'
}

function Test-VcRuntime {
foreach ($name in @('vcruntime140.dll', 'vcruntime140_1.dll')) {
if (Test-Path -LiteralPath (Join-Path $Script:Root ("App\{0}" -f $name))) { return $true }
}
$system = Join-Path $env:SystemRoot 'System32\vcruntime140.dll'
if (Test-Path -LiteralPath $system) { return $true }
return $false
}

function Exit-With([int]$Code, [string]$Message) {
if ($Message) { Write-Warn3 $Message }
if (-not $Script:Silent) { Read-Host $T.PressEnter | Out-Null }
exit $Code
}

# ---------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------

try {
Write-Host ''
Write-Host ($T.Banner -f $Script:BootstrapVersion) -ForegroundColor Green
Write-Note $T.BannerSub
Write-Host ''

Write-Step $T.Checking

# 64-bit only (the payload is win-x64; ARM64 runs it through x64 emulation).
if (-not [Environment]::Is64BitOperatingSystem) {
Exit-With 4 $T.OsArchBad
}
if ((Get-OsBuild) -lt $Script:MinBuild) {
Exit-With 4 $T.OsBad
}

$isAdmin = Test-Admin
Write-Note $(if ($isAdmin) { $T.AdminOk } else { $T.AdminNo })

if (-not $SkipPrereqs) {
# Windows App SDK: required by the WinUI 3 desktop client.
$runtime = Get-WinAppRuntimeState
switch ($runtime) {
'installed' { Write-Ok $T.RuntimeOk }
'missing' {
Write-Warn3 $T.RuntimeMissing
$result = Install-WinAppRuntime
switch ($result) {
'ok' { Write-Ok $T.RuntimeInstallOk }
'nopayload' { Write-Warn3 $T.RuntimeNoPayload }
'denied' { Write-Warn3 $T.RuntimeNeedAdmin }
default { Write-Warn3 $T.RuntimeInstallFail }
}
}
default { Write-Note $T.Unknown }
}

if (Test-VcRuntime) { Write-Ok $T.VcOk } else { Write-Warn3 $T.VcWarn }
} else {
Write-Note $T.PrereqSkip
}

if ($PrereqsOnly) {
Write-Host ''
Write-Ok $T.Done
exit 0
}

$setup = Join-Path $Script:Root 'setup.ps1'
if (-not (Test-Path -LiteralPath $setup)) {
Exit-With 5 $T.SetupMissing
}

Write-Host ''
Write-Host $T.Done -ForegroundColor Cyan
Write-Host ''

# Forward the raw argument list through a native PowerShell invocation so that
# named parameters (-Action Install, -Silent, ...) bind correctly inside setup.ps1.
$setupArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $setup)
foreach ($a in $Forward) { $setupArgs += $a }

& $PSHOME\powershell.exe @setupArgs
exit $LASTEXITCODE
} catch {
Write-Host ''
Write-Warn3 ($T.ErrLine -f $_.Exception.Message)
if (-not $Script:Silent) { Read-Host $T.PressEnter | Out-Null }
exit 1
}
