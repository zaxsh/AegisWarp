param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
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

$SlnPath = Join-Path $RepoRoot "AegisWarp.sln"

Write-Host "Running .NET tests..."
dotnet test $SlnPath -c $Configuration -p:Platform=x64 --no-build --verbosity normal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$RustDir = Join-Path $RepoRoot "src\09-Native\aegis_dpi_engine"
if (Test-Path (Join-Path $RustDir "Cargo.toml")) {
    Write-Host "Running cargo test on aegis_dpi_engine..."
    Push-Location $RustDir
    try {
        cargo test
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } finally {
        Pop-Location
    }
}

$GoDir = Join-Path $RepoRoot "src\09-Native\aegis_tunnel_core"
if (Test-Path (Join-Path $GoDir "go.mod")) {
    Write-Host "Running go vet and go test on aegis_tunnel_core..."
    Push-Location $GoDir
    try {
        go vet ./...
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        go test ./...
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } finally {
        Pop-Location
    }
}

Write-Host "All tests and native checks passed."
