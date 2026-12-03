$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

$UserDotNet = Join-Path $env:USERPROFILE ".dotnet"
if (Test-Path (Join-Path $UserDotNet "dotnet.exe")) {
    $env:DOTNET_ROOT = $UserDotNet
    $env:DOTNET_MULTILEVEL_LOOKUP = "0"
    $env:PATH = "$UserDotNet;$env:PATH"
}

$TestProj = Join-Path $RepoRoot "tests\AegisWarp.Architecture.Tests\AegisWarp.Architecture.Tests.csproj"
dotnet test $TestProj -p:Platform=x64 --verbosity normal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
