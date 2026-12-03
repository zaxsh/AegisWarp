param(
    [string]$Version = "0.1.0",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

& (Join-Path $PSScriptRoot "build.ps1") -Configuration $Configuration
if ($LASTEXITCODE -ne 0) { throw "Solution build failed." }

& (Join-Path $PSScriptRoot "test.ps1") -Configuration $Configuration
if ($LASTEXITCODE -ne 0) { throw "Verification tests failed." }

$AppSource = Join-Path $RepoRoot "App"
$AppExe = Join-Path $AppSource "AegisWarp.exe"
if (-not (Test-Path $AppExe)) {
    throw "Expected unified executable at '$AppExe'."
}

$PackageDir = Join-Path $RepoRoot "out\package"
New-Item -ItemType Directory -Path $PackageDir -Force | Out-Null
$ZipPath = Join-Path $PackageDir "AegisWarp-v$Version-win-x64.zip"
if (Test-Path $ZipPath) { Remove-Item -Path $ZipPath -Force }

$StageRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AegisWarp-stage-" + [System.Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $StageRoot -Force | Out-Null

try {
    $AppStage = Join-Path $StageRoot "App"
    $ScriptsStage = Join-Path $StageRoot "scripts"
    New-Item -ItemType Directory -Path $AppStage, $ScriptsStage -Force | Out-Null

    Write-Host "Staging unified App layout v$Version -> $StageRoot" -ForegroundColor Cyan
    Copy-Item -Path (Join-Path $AppSource "*") -Destination $AppStage -Recurse -Force

    # Remove extra .exe artifacts if any exist in staging
    Get-ChildItem -Path $AppStage -Recurse -Filter "*.exe" | Where-Object { $_.Name -ne "AegisWarp.exe" } | Remove-Item -Force

    @"
@echo off
start "" "%~dp0App\AegisWarp.exe"
"@ | Set-Content -Path (Join-Path $StageRoot "Launch-AegisWarp.cmd") -Encoding ASCII

    Copy-Item -Path (Join-Path $PSScriptRoot "Install-AegisWarp.ps1") -Destination $ScriptsStage -Force
    Copy-Item -Path (Join-Path $PSScriptRoot "Install-AegisWarpService.ps1") -Destination $ScriptsStage -Force
    Copy-Item -Path (Join-Path $PSScriptRoot "Uninstall-AegisWarpService.ps1") -Destination $ScriptsStage -Force
    Copy-Item -Path (Join-Path $RepoRoot "README.md") -Destination $StageRoot -Force

    $ExtSrc = Join-Path $RepoRoot "extensions\aegiswarp-youtube-shield"
    if (Test-Path $ExtSrc) {
        $ExtDst = Join-Path $StageRoot "Extension\aegiswarp-youtube-shield"
        New-Item -ItemType Directory -Path $ExtDst -Force | Out-Null
        Copy-Item -Path (Join-Path $ExtSrc "*") -Destination $ExtDst -Recurse -Force
    }

    Write-Host "Generating SHA256SUMS.txt..." -ForegroundColor Cyan
    $ChecksumFile = Join-Path $StageRoot "SHA256SUMS.txt"
    $Checksums = Get-ChildItem -Path $StageRoot -Recurse -File |
        Where-Object { $_.Extension -in @(".exe", ".dll", ".ps1") } |
        Sort-Object FullName |
        ForEach-Object {
            $hash = (Get-FileHash -Path $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            $rel = $_.FullName.Substring($StageRoot.Length + 1).Replace('\', '/')
            "$hash  $rel"
        }
    [System.IO.File]::WriteAllLines($ChecksumFile, $Checksums)

    Write-Host "Creating archive $ZipPath..." -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $StageRoot "*") -DestinationPath $ZipPath -Force

    Write-Host "Packaged AegisWarp v$Version cleanly -> $ZipPath ($($Checksums.Count) checksum entries)." -ForegroundColor Green
}
finally {
    if (Test-Path $StageRoot) {
        Remove-Item -Path $StageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
