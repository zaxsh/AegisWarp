param(
    [switch]$StartNow
)

$ErrorActionPreference = "Stop"

$IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $IsAdmin) {
    throw "Install-AegisWarpService.ps1 must be run from an elevated Administrator PowerShell prompt."
}

# The service always binds to the single executable that ships next to this script.
# Running this script from the repository therefore registers the repository build
# (App\AegisWarp.exe) while running it from the installed folder registers the
# installed copy. That ambiguity is resolved explicitly at the end of this script,
# where the SCM-registered image path is read back and compared.
$Root = Split-Path -Parent $PSScriptRoot
$AppExe = Join-Path $Root "App\AegisWarp.exe"

if (-not (Test-Path $AppExe)) {
    throw "AegisWarp.exe not found at '$AppExe'."
}

$ServiceName = "AegisWarpService"
$ResetPeriodSeconds = 86400
$RecoveryDelaysMs = @(5000, 15000, 60000)
$QuotedExe = '"' + $AppExe + '"'

Write-Host "Service image source: '$AppExe'" -ForegroundColor DarkGray
Write-Host "Run this script from the installed folder to bind the service to the installed copy, or from the repository to bind the repository build." -ForegroundColor DarkGray

$Existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($Existing) {
    if ($Existing.Status -ne "Stopped") {
        Stop-Service -Name $ServiceName -Force
    }
    sc.exe delete $ServiceName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe delete failed with exit code $LASTEXITCODE." }

    # SCM keeps a deleted service around until the last handle is closed. Wait for
    # the delete to settle so an immediate re-create cannot fail with 1072 (marked
    # for deletion).
    $DeleteDeadline = (Get-Date).AddSeconds(20)
    while ((Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) -and (Get-Date) -lt $DeleteDeadline) {
        Start-Sleep -Milliseconds 250
    }
    if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
        throw "Service '$ServiceName' is still marked for deletion. Reboot or wait for the service to finish stopping, then rerun this script."
    }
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

Write-Host "Registering Windows Service '$ServiceName' -> $QuotedExe --service" -ForegroundColor Cyan
sc.exe create $ServiceName binPath= "$QuotedExe --service" start= auto DisplayName= "AegisWarp Protection Service" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "sc.exe create failed with exit code $LASTEXITCODE." }

sc.exe description $ServiceName "AegisWarp clean-room hybrid DPI-bypass, encrypted DNS, and WireGuard/Stealth protection controller." | Out-Null
if ($LASTEXITCODE -ne 0) { throw "sc.exe description failed with exit code $LASTEXITCODE." }

# Recovery policy: restart after 5 s, 15 s and 60 s; the failure counter resets
# after 24 h. After the third failed restart the service stays stopped, so a
# permanently broken build cannot spin forever.
Write-Host "Configuring SCM recovery actions (restart 5s/15s/60s, reset 86400s)..." -ForegroundColor Cyan
$RecoveryActions = ($RecoveryDelaysMs | ForEach-Object { "restart/$_" }) -join "/"
sc.exe failure $ServiceName reset= $ResetPeriodSeconds actions= $RecoveryActions | Out-Host
if ($LASTEXITCODE -ne 0) { throw "sc.exe failure failed with exit code $LASTEXITCODE." }

sc.exe failureflag $ServiceName 1 | Out-Host
if ($LASTEXITCODE -ne 0) { throw "sc.exe failureflag failed with exit code $LASTEXITCODE." }

# Verify the SCM registration and the recovery policy we just wrote instead of
# trusting sc.exe's localized console output.
$Registered = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction SilentlyContinue
if (-not $Registered) {
    throw "SCM does not report a service named '$ServiceName' after registration."
}

if ($Registered.PathName -notmatch '^\s*"?(?<Exe>[^"]+\.exe)"?\s+--service\s*$') {
    throw "Registered service command line is not '<AegisWarp.exe> --service': '$($Registered.PathName)'."
}

$RegisteredExe = [System.IO.Path]::GetFullPath($Matches.Exe)
$ExpectedExe = [System.IO.Path]::GetFullPath($AppExe)
if (-not [string]::Equals($RegisteredExe, $ExpectedExe, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Registered service image is '$RegisteredExe' but this script was run for '$ExpectedExe'. Refusing to leave a service pointing at an unexpected copy."
}

$ServiceKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
$ServiceProperties = Get-ItemProperty -Path $ServiceKey
$FailureBytes = [byte[]]$ServiceProperties.FailureActions
if (-not $FailureBytes -or $FailureBytes.Length -lt 16) {
    throw "SCM recovery actions were not written to '$ServiceKey' (FailureActions missing)."
}

$ActionCount = [int][System.BitConverter]::ToUInt32($FailureBytes, 12)
if ($ActionCount -ne $RecoveryDelaysMs.Count) {
    throw "Expected $($RecoveryDelaysMs.Count) recovery actions, found $ActionCount."
}

# SCM stores the FailureActions blob with a leading byte-count prefix: the first
# uint32 is the blob size, lpRebootMsg/lpCommand are zero, cActions sits at offset
# 12, and a second uint32 size prefix precedes the first action. The first real
# action therefore starts at offset 20 (observed live: 44 bytes total =
# 5-uint32 header + 3 x (type, delay) pairs).
$FirstActionOffset = 20
$RecordedDelays = @()
for ($i = 0; $i -lt $ActionCount; $i++) {
    $Offset = $FirstActionOffset + ($i * 8)
    $ActionType = [System.BitConverter]::ToUInt32($FailureBytes, $Offset)
    $DelayMs = [System.BitConverter]::ToUInt32($FailureBytes, $Offset + 4)
    if ($ActionType -ne 1) {
        throw "Recovery action $i is not a restart action (SC_ACTION_RESTART = 1, found $ActionType)."
    }
    $RecordedDelays += [int]$DelayMs
}

if (($RecordedDelays -join ",") -ne ($RecoveryDelaysMs -join ",")) {
    throw "Recovery delays do not match: recorded '$($RecordedDelays -join ",")', expected '$($RecoveryDelaysMs -join ",")'."
}

if ([int]$ServiceProperties.FailureActionsOnNonCrashFailures -ne 1) {
    throw "Recovery actions are not enabled for non-crash failures (FailureActionsOnNonCrashFailures)."
}

Write-Host "Verified service image: '$RegisteredExe' --service" -ForegroundColor Green
Write-Host "Verified recovery actions: restart at $($RecoveryDelaysMs -join ' ms, ') ms; failure counter resets after $ResetPeriodSeconds s." -ForegroundColor Green

# Register crash-safe boot NRPT recovery task
Write-Host "Registering boot NRPT Watchdog scheduled task 'AegisWarpNrptRecovery'..." -ForegroundColor Cyan
$TaskCommand = "$QuotedExe --watchdog --force"
schtasks.exe /Create /TN "AegisWarpNrptRecovery" /TR "$TaskCommand" /SC ONSTART /RU SYSTEM /RL HIGHEST /F | Out-Host
if ($LASTEXITCODE -ne 0) { throw "schtasks /Create failed with exit code $LASTEXITCODE." }

# Read the task back (XML form exposes the action command; the LIST form does not)
# and verify it points at the expected watchdog command before reporting success.
$TaskXml = & schtasks.exe /Query /TN "AegisWarpNrptRecovery" /XML 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) {
    throw "schtasks /Query failed with exit code $LASTEXITCODE after registering 'AegisWarpNrptRecovery'."
}
$TaskAction = [regex]::Match($TaskXml, '<Command>(?<Cmd>.*?)</Command>', [System.Text.RegularExpressions.RegexOptions]::Singleline)
if (-not $TaskAction.Success) {
    throw "Boot task 'AegisWarpNrptRecovery' has no action command. XML: $TaskXml"
}
$RecordedCommand = [System.Net.WebUtility]::HtmlDecode($TaskAction.Groups['Cmd'].Value.Trim()) + ' ' + [System.Net.WebUtility]::HtmlDecode(([regex]::Match($TaskXml, '<Arguments>(?<Args>.*?)</Arguments>', [System.Text.RegularExpressions.RegexOptions]::Singleline)).Groups['Args'].Value.Trim())
# schtasks stores the quoted exe path and the arguments separately, so the
# reconstructed command is quote-free; compare quote-insensitively.
$RecordedCommand = ($RecordedCommand -replace '\s+', ' ').Trim()
$ExpectedTaskCommand = ($TaskCommand -replace '"', '')
if ($RecordedCommand -ne $ExpectedTaskCommand) {
    throw "Boot task 'AegisWarpNrptRecovery' was registered but points at '$RecordedCommand' instead of '$ExpectedTaskCommand'. XML: $TaskXml"
}
Write-Host "Verified boot task: 'AegisWarpNrptRecovery' -> $RecordedCommand" -ForegroundColor Green

if ($StartNow) {
    Start-Service -Name $ServiceName
    $Started = Get-Service -Name $ServiceName
    if ($Started.Status -ne "Running") {
        throw "Service '$ServiceName' did not reach Running state (current: $($Started.Status))."
    }
    Write-Host "Service '$ServiceName' started." -ForegroundColor Green
}
else {
    Write-Host "Installation complete. Start with: Start-Service $ServiceName" -ForegroundColor Green
}
