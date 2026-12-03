param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$NoRestore,
    [switch]$SkipNative
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

$UserDotNet = Join-Path $env:USERPROFILE ".dotnet"
if (Test-Path (Join-Path $UserDotNet "dotnet.exe")) {
    $env:DOTNET_ROOT = $UserDotNet
    $env:DOTNET_MULTILEVEL_LOOKUP = "0"
    $env:PATH = "$UserDotNet;$env:PATH"
}

$CargoBin = Join-Path $env:USERPROFILE ".cargo\bin"
if (Test-Path $CargoBin) {
    $env:PATH = "$CargoBin;$env:PATH"
}

$AppExe = Join-Path $RepoRoot "App\AegisWarp.exe"
$RunningFromApp = Get-Process -Name "AegisWarp" -ErrorAction SilentlyContinue | Where-Object {
    try {
        $_.MainModule -and [string]::Equals($_.MainModule.FileName, $AppExe, [System.StringComparison]::OrdinalIgnoreCase)
    } catch {
        $false
    }
}
if ($RunningFromApp) {
    $Svc = Get-Service -Name "AegisWarpService" -ErrorAction SilentlyContinue
    $SvcWmi = Get-CimInstance Win32_Service -Filter "Name='AegisWarpService'" -ErrorAction SilentlyContinue
    if ($Svc -and $Svc.Status -eq "Running" -and $SvcWmi -and $SvcWmi.PathName -like "*$AppExe*") {
        throw "AegisWarpService is currently running from '$AppExe'. Stop the service from an elevated PowerShell prompt ('Stop-Service AegisWarpService') before rebuilding."
    }

    Write-Host "Stopping running user-mode AegisWarp process(es) so App\AegisWarp.exe can be updated..." -ForegroundColor Yellow
    foreach ($proc in $RunningFromApp) {
        try {
            Stop-Process -Id $proc.Id -Force -ErrorAction Stop
        } catch {
            throw "Failed to stop running AegisWarp process (PID $($proc.Id)) locking '$AppExe'. Stop AegisWarp or AegisWarpService (run elevated if needed) and retry. Details: $($_.Exception.Message)"
        }
    }
    Start-Sleep -Milliseconds 300
}

if (-not $SkipNative) {
    & (Join-Path $PSScriptRoot "build-native.ps1") -Configuration "Release"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "Using dotnet: $(Get-Command dotnet | Select-Object -ExpandProperty Source)"
dotnet --version

$SlnPath = Join-Path $RepoRoot "AegisWarp.sln"
if (-not $NoRestore) {
    Write-Host "Restoring $SlnPath..."
    dotnet restore $SlnPath -p:Platform=x64
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "Building $SlnPath ($Configuration|x64)..."
dotnet build $SlnPath -c $Configuration -p:Platform=x64 --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not (Test-Path $AppExe)) {
    throw "Expected unified executable was not produced at '$AppExe'."
}

Write-Host "Build completed with 0 errors and 0 warnings."
Write-Host "Unified executable updated -> $AppExe" -ForegroundColor Green
