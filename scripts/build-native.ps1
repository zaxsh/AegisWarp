param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$CargoBin = Join-Path $env:USERPROFILE ".cargo\bin"
if (Test-Path $CargoBin) {
    $env:PATH = "$CargoBin;$env:PATH"
}

$OutX64 = Join-Path $RepoRoot "out\native\x64"
$OutResources = Join-Path $OutX64 "Resources"
New-Item -ItemType Directory -Path $OutX64 -Force | Out-Null
New-Item -ItemType Directory -Path $OutResources -Force | Out-Null

function Build-CMakeSharedLibrary {
    param(
        [string]$SourceDir,
        [string]$BuildDir,
        [string]$DllName,
        [string]$DestinationDir
    )

    Write-Host "Building $DllName ($Configuration|x64)..." -ForegroundColor Cyan
    cmake -S $SourceDir -B $BuildDir -A x64 | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "CMake configure failed for $DllName"
    }

    cmake --build $BuildDir --config $Configuration | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "CMake build failed for $DllName"
    }

    $BuiltDll = Join-Path $BuildDir "$Configuration\$DllName"
    if (-not (Test-Path $BuiltDll)) {
        throw "Expected built DLL not found: $BuiltDll"
    }

    Copy-Item -Path $BuiltDll -Destination (Join-Path $DestinationDir $DllName) -Force
    $BuiltPdb = [System.IO.Path]::ChangeExtension($BuiltDll, ".pdb")
    if (Test-Path $BuiltPdb) {
        Copy-Item -Path $BuiltPdb -Destination (Join-Path $DestinationDir ([System.IO.Path]::GetFileName($BuiltPdb))) -Force
    }
}

$BuildRoot = Join-Path $RepoRoot "out\native\build"
Build-CMakeSharedLibrary `
    -SourceDir (Join-Path $RepoRoot "src\09-Native\AegisWarp.IPFilter") `
    -BuildDir (Join-Path $BuildRoot "ipfilter") `
    -DllName "AegisWarp.IPFilter.dll" `
    -DestinationDir $OutResources

Build-CMakeSharedLibrary `
    -SourceDir (Join-Path $RepoRoot "src\09-Native\AegisWarp.NetworkUtil") `
    -BuildDir (Join-Path $BuildRoot "networkutil") `
    -DllName "AegisWarp.NetworkUtil.dll" `
    -DestinationDir $OutResources

Write-Host "Building Rust DPI engine (aegis_dpi_engine)..." -ForegroundColor Cyan
$RustDir = Join-Path $RepoRoot "src\09-Native\aegis_dpi_engine"
Push-Location $RustDir
try {
    if ($Configuration -eq "Release") {
        cargo build --release | Out-Host
    }
    else {
        cargo build | Out-Host
    }
    if ($LASTEXITCODE -ne 0) {
        throw "cargo build failed for aegis_dpi_engine"
    }
}
finally {
    Pop-Location
}

$CargoProfile = if ($Configuration -eq "Release") { "release" } else { "debug" }
$RustDll = Join-Path $RustDir "target\$CargoProfile\aegis_dpi_engine.dll"
if (-not (Test-Path $RustDll)) {
    throw "Expected Rust DLL not found: $RustDll"
}
Copy-Item -Path $RustDll -Destination (Join-Path $OutX64 "aegis_dpi_engine.dll") -Force

Write-Host "Native build completed successfully -> $OutX64" -ForegroundColor Green
