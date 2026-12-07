# Build, Test & Packaging Guide

## Prerequisites

- **OS:** Windows 10/11 x64 (`net8.0-windows10.0.22621.0`)
- **.NET SDK:** .NET 8.0 SDK matching `global.json` (`8.0.100`, `rollForward: latestFeature`; `8.0.428` is the verified local feature band)
- **Native C++:** Visual Studio 2022 Build Tools (MSVC `x64`), Windows SDK `10.0.22621+` / `10.0.26100`, CMake `3.24+`
- **Rust:** Stable toolchain (`cargo` / `rustc`) for `src/09-Native/aegis_dpi_engine`
- **Go:** Go `1.24+` for `src/09-Native/aegis_tunnel_core` (CI pins `1.24.x`; `1.27.4` verified locally)

> Note: If the .NET 8 SDK is installed user-locally under `%USERPROFILE%\.dotnet`, all scripts in `scripts/` automatically configure `DOTNET_ROOT`, `DOTNET_MULTILEVEL_LOOKUP=0`, and `PATH`.

---

## Single-Command Workflows

### 1. Build Native Libraries Only (`x64|Release`)
```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-native.ps1 -Configuration Release
```
Outputs staged to:
- `out/native/x64/Resources/AegisWarp.IPFilter.dll` (18 WFP C exports)
- `out/native/x64/Resources/AegisWarp.NetworkUtil.dll` (6 IP Helper C exports)
- `out/native/x64/aegis_dpi_engine.dll` (Rust DPI engine — built and staged, not yet loaded by managed code)

### 2. Full Solution Build (`AegisWarp.sln`)
```powershell
powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -Configuration Release
```
Builds all managed layers (`00-Shared` through `08-Hosts`) and the test suites strictly targeting `x64` with `TreatWarningsAsErrors=true`, then publishes the single self-contained `App\AegisWarp.exe`.

### 3. Verify Architecture, Security, Engines & Client Suites
```powershell
powershell -ExecutionPolicy Bypass -File scripts\test.ps1 -Configuration Release
powershell -ExecutionPolicy Bypass -File scripts\verify-architecture.ps1
```
`test.ps1` runs:
- `tests/AegisWarp.Architecture.Tests` (DAG layer/cycle invariants, clean-room & zero-telemetry audit)
- `tests/AegisWarp.Service.Tests` (Stateless FSM, real Named-Pipe `401` peer verification, gRPC streams, CLI)
- `tests/AegisWarp.Engines.Tests` (Encrypted DNS + ECH, DPI-Bypass, Anycast probing/failover, Smart Router + SQLite cache)
- `tests/AegisWarp.Security.Tests` (native exports, 3-tier WFP kill switch, Split Tunneling, 100k Radix NetShield benchmark, `taskkill /F` NRPT watchdog, `--restore-internet`)
- `tests/AegisWarp.Client.Tests` (Autofac composition, settings, profiles, unsecured Wi-Fi guard, ViewModels, user proxy coordinator)
- `cargo test` in `src/09-Native/aegis_dpi_engine`
- `go vet ./...` and `go test ./...` in `src/09-Native/aegis_tunnel_core`

`verify-architecture.ps1` builds the architecture test project in **Debug**; always run the Release build afterwards so `App\` ends up with shipping bits.

### 4. Package the Single-Executable Layout
```powershell
powershell -ExecutionPolicy Bypass -File scripts\package.ps1 -Configuration Release
```
The version is read from `Directory.Build.props` (currently `0.1.3`); pass `-Version` only to override it deliberately. The script verifies that `App\AegisWarp.exe` reports a matching `FileVersion` before staging.

Produces:
- `out/package/AegisWarp-v0.1.3-win-x64.zip`
  - `App\AegisWarp.exe` plus the self-contained runtime (`*.dll`, `*.json`, native resources)
  - `scripts\Install-AegisWarp.ps1`, `scripts\Install-AegisWarpService.ps1`, `scripts\Uninstall-AegisWarpService.ps1`
  - `Launch-AegisWarp.cmd`, `README.md`, optional `Extension\`
  - `SHA256SUMS.txt` (SHA-256 for every `.exe`, `.dll` and `.ps1`)
- No side-by-side `Client\`/`Service\` folders and no second `.exe`: every mode is the same `AegisWarp.exe`.

Verify an extracted package:
```powershell
Get-Content .\SHA256SUMS.txt | ForEach-Object {
    $hash, $rel = $_ -split '  ', 2
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $rel).Hash.ToLowerInvariant() -ne $hash) { throw "Checksum mismatch: $rel" }
}
"All SHA-256 checks passed."
```

### 5. Install / Uninstall the Windows Service (elevated)
```powershell
# From an elevated prompt in the extracted release folder:
.\scripts\Install-AegisWarpService.ps1 -StartNow

# Clean uninstall, then purge all WFP/NRPT/route/proxy state:
.\scripts\Uninstall-AegisWarpService.ps1 -RestoreInternet
```

The install script registers the copy **shipped next to it** (`$PSScriptRoot\..\App\AegisWarp.exe`). Running it from the repository therefore registers the repository build; running it from the extracted/installed folder registers the installed copy. After `sc.exe create` the script reads the registration back and refuses to continue unless `BINARY_PATH_NAME` is exactly `"<that exe>" --service`.

Service recovery is registered with the SCM:

| Setting | Value |
|---|---|
| First failure | restart after **5 s** |
| Second failure | restart after **15 s** |
| Third failure | restart after **60 s** |
| Failure counter reset | **86 400 s** (24 h) |
| Non-crash failures | enabled (`sc.exe failureflag 1`) |

After the third failed restart the service stays stopped until the reset period elapses, so a permanently broken build cannot restart forever. The script also waits out `SERVICE_MARKED_FOR_DELETE` on reinstall and verifies the `FailureActions` registry block it wrote. Inspect the live configuration with:

```powershell
sc.exe qc AegisWarpService
sc.exe qfailure AegisWarpService
```

> The boot task `AegisWarpNrptRecovery` runs `AegisWarp.exe --watchdog --force` at `ONSTART` as `LocalSystem`. The running service does **not** spawn a PID-attached watchdog; `--watchdog --pid <pid>` is available for manual or supervisor use.

### 6. Continuous Integration
`.github/workflows/ci.yml` runs on every push to `main` and every pull request:

1. Windows runner, .NET SDK from `global.json`, Rust stable, Go `1.24.x`.
2. `scripts\build.ps1 -Configuration Release` (fails on any warning).
3. `scripts\test.ps1 -Configuration Release` (managed + Rust + Go).
4. `scripts\verify-architecture.ps1`.
5. `scripts\build.ps1 -Configuration Release` again, so the job ends with shipping Release bits.

### 7. Release Assets and Signing
- `scripts\package.ps1` creates the portable ZIP and inner `SHA256SUMS.txt`.
- `installer\build-installer.ps1` and `installer\build-universal-setup.ps1` wrap that ZIP into `AegisWarp-v<version>-Setup.exe` / `-Portable.zip` and write `SHA256SUMS-v<version>.txt`; both now default to the `Directory.Build.props` version. The embedded `setup.ps1` reads the product version from the payload `App\AegisWarp.exe` `FileVersion` (falling back to `Directory.Build.props` when run from the source tree), so the registry `DisplayVersion` and `version.txt` cannot drift from the installed binary.
- No code-signing certificate is configured in the repository. Release builds are currently **unsigned**; see `docs\OPERATIONS.md` for the signing and release checklist.
