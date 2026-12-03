# Build, Test & Packaging Guide

## Prerequisites

- **OS:** Windows 10/11 x64 (`net8.0-windows10.0.22621.0`)
- **.NET SDK:** `.NET 8.0 SDK` (`8.0.428` or matching `global.json` feature band)
- **Native C++:** Visual Studio 2022 Build Tools (MSVC `x64`), Windows SDK `10.0.22621+` / `10.0.26100`, CMake `3.24+`
- **Rust:** Stable toolchain (`cargo` / `rustc`) for `src/09-Native/aegis_dpi_engine`
- **Go:** Go `1.22+` (`1.27.4` verified) for `src/09-Native/aegis_tunnel_core`

> Note: If `.NET 8 SDK` is installed user-locally under `%USERPROFILE%\.dotnet`, all scripts in `scripts/` automatically configure `DOTNET_ROOT`, `DOTNET_MULTILEVEL_LOOKUP=0`, and `PATH`.

---

## Single-Command Workflows

### 1. Build Native Libraries Only (`x64|Release`)
```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-native.ps1 -Configuration Release
```
Outputs staged to:
- `out/native/x64/Resources/AegisWarp.IPFilter.dll` (18 WFP C exports)
- `out/native/x64/Resources/AegisWarp.NetworkUtil.dll` (6 IP Helper C exports)
- `out/native/x64/aegis_dpi_engine.dll` (Rust packet desync FFI)

### 2. Full Solution Build (`AegisWarp.sln`)
```powershell
powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -Configuration Debug
# Or Release:
powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -Configuration Release
```
Builds all managed layers (`00-Shared` through `08-Hosts`) and test suites strictly targeting `x64` with `TreatWarningsAsErrors=true`.

### 3. Verify Architecture, Security, Engines & Client Suites
```powershell
powershell -ExecutionPolicy Bypass -File scripts\test.ps1 -Configuration Debug
```
Runs:
- `tests/AegisWarp.Architecture.Tests` (DAG layer/cycle invariants, clean-room & zero-telemetry audit)
- `tests/AegisWarp.Service.Tests` (Stateless FSM, real Named-Pipe `401` peer verification, gRPC streams, CLI)
- `tests/AegisWarp.Engines.Tests` (Encrypted DNS + ECH, DPI-Bypass, Anycast probing/failover, Smart Router + SQLite cache)
- `tests/AegisWarp.Security.Tests` (Native export checks, 3-tier WFP kill switch, Split Tunneling, 100k Radix NetShield benchmark, `taskkill /F` `NrptWatchdog`, `RestoreInternet.exe`)
- `tests/AegisWarp.Client.Tests` (Autofac composition, settings conflict resolution, profiles, unsecured Wi-Fi guard, ViewModels)
- `cargo test` in `src/09-Native/aegis_dpi_engine`
- `go vet ./...` and `go test ./...` in `src/09-Native/aegis_tunnel_core`

### 4. Side-by-Side Release Packaging & Service Installation
```powershell
powershell -ExecutionPolicy Bypass -File scripts\package.ps1 -Version 0.1.0 -Configuration Release
```
Produces:
- `out/package/AegisWarp-v0.1.0-win-x64/` (side-by-side `v0.1.0/Client/`, `v0.1.0/Service/`, `RestoreInternet/`, `scripts/`, `SHA256SUMS.txt`)
- `out/package/AegisWarp-v0.1.0-win-x64.zip`

From an elevated Administrator PowerShell prompt inside the extracted release folder:
```powershell
.\scripts\Install-AegisWarpService.ps1 -Version 0.1.0 -StartNow
```
To cleanly uninstall and restore all host network state:
```powershell
.\scripts\Uninstall-AegisWarpService.ps1 -RestoreInternet
```
