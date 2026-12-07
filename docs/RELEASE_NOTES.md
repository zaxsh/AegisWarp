# AegisWarp v0.1.3 — Release Notes (local preparation)

**Status:** prepared and verified in the repository. **Not tagged and not published**; no GitHub
release, tag, installer asset or existing release asset was created or modified.

**Version metadata:** `Directory.Build.props` → `Version 0.1.3`, `AssemblyVersion 0.1.3.0`,
`FileVersion 0.1.3.0`. `App\AegisWarp.exe` reports `FileVersion 0.1.3.0`.

## Highlights

### Documentation now matches the single-executable architecture
- `docs\ARCHITECTURE.md` ADR-001 rewritten: one `App\AegisWarp.exe` with six modes
  (GUI, `--service`, `--cli`, `--watchdog`, `--restore-internet`, `--tunnel-worker`), a new
  trust-boundary diagram separating Medium-integrity user processes from the `LocalSystem` service,
  and the `08-Hosts` inventory corrected to 2 projects.
- The native component table now states what actually ships and is loaded: `AegisWarp.IPFilter.dll`
  and `AegisWarp.NetworkUtil.dll`. `aegis_dpi_engine` (Rust) is staged but unwired;
  `aegis_tunnel_core` (Go) is test-only.
- `docs\SECURITY.md`, `docs\BUILD.md` and `README.md` updated to match: same-directory peer
  authorization, `--watchdog`/`--restore-internet` instead of helper executables, single-App
  package layout, and the managed system-proxy lifecycle.

### Windows service recovery is registered and verified
- `scripts\Install-AegisWarpService.ps1` now registers SCM recovery actions
  (restart after 5 s / 15 s / 60 s, 24 h reset, non-crash failures enabled) and verifies the
  `FailureActions` registry block it wrote.
- The script pins the service to the executable shipped next to it and **fails** if the SCM
  `BINARY_PATH_NAME` does not read exactly `"<exe>" --service`, removing the repository-vs-installed
  copy ambiguity. It waits out `SERVICE_MARKED_FOR_DELETE` on reinstall.
- `scripts\Uninstall-AegisWarpService.ps1` mirrors the lifecycle and can purge WFP/NRPT state
  with `-RestoreInternet`.

### Continuous integration
- Added `.github/workflows/ci.yml`: on push/PR to `main`, a Windows runner with .NET 8 (from
  `global.json`), stable Rust and Go 1.24 runs Release build → Release tests → architecture
  verification → final Release rebuild. No workflow has executed on GitHub yet.

### Kill switch and user proxy hardening
- The kill switch already failed closed and cleaned permanent filters; the behavior is now
  documented with its automated coverage and a manual elevated validation procedure in
  `docs\OPERATIONS.md`.
- `ClientSystemProxyCoordinator` applies `127.0.0.1:<port>` only while the service connection is up
  and the session is `Connected`/`Degraded`/`Failover` with a non-zero port. Every other state
  (`Probing`, `Connecting`, `RecoveryRequired`, `Disconnecting`, `Disconnected`), service loss,
  error paths and app shutdown revert it. Covered by 9 new regression tests.

### Tunnel-worker scope is explicit
- `--tunnel-worker` prints a stderr notice and `--tunnel-worker --help` explains that it is an
  empty host scaffold with no WireGuard/Wintun data plane. `AegisWarp.exe --help` lists all six
  modes. Follow-up work is tracked in ADR-001.

### Packaging
- `scripts\package.ps1` now derives the version from `Directory.Build.props` (no hard-coded
  `0.1.0`), validates the three-part version, and refuses to package if the built
  `App\AegisWarp.exe` reports a different `FileVersion`. The installer scripts use the same
  default.
- The archive contains exactly one `.exe` (`App\AegisWarp.exe`) and a `SHA256SUMS.txt` covering
  every `.exe`, `.dll` and `.ps1`.

## Verification (executed locally, 2026-12-07)

| Check | Result |
|---|---|
| `scripts\build.ps1 -Configuration Release` | 0 warnings, 0 errors, `App\AegisWarp.exe` updated |
| `scripts\test.ps1 -Configuration Release` | .NET **123/123** (Architecture 8, Client 31, Engines 28, Security 20, Service 36); Rust **3/3**; `go vet` + `go test` pass |
| `scripts\verify-architecture.ps1` | 8/8 passed (DAG, clean-room/telemetry rules) |
| `scripts\package.ps1 -Configuration Release` | packaged `0.1.3`, 445 checksum entries |
| Package checksum audit | 445/445 entries verified, 0 mismatches |
| Final build | Release (package rebuilt Release last) |

## Artifact

- `out\package\AegisWarp-v0.1.3-win-x64.zip`
- Size: **63,558,213 bytes**
- SHA-256: `4b0232cc8f088ea646338959b90747563eba408162c8a26f3207285086bf9da1`
- Inner manifest: `SHA256SUMS.txt` (445 entries)

`installer\build-installer.ps1` / `build-universal-setup.ps1` were not run for 0.1.3, so no
`-Setup.exe` / `-Portable.zip` / `SHA256SUMS-v0.1.3.txt` exists yet.

## Known limitations and open items

- Release assets are **unsigned**; no certificate or timestamp configuration exists in the repo.
  Signing steps and the required certificate are documented in `docs\OPERATIONS.md`.
- The live elevated WFP/DNS checks of `docs\OPERATIONS.md` were **not executed** in this
  preparation; they remain the release gate for kernel-level claims.
- The boot task `AegisWarpNrptRecovery` is registered by the install script but requires elevation;
  it was not created on the development machine during this preparation.
- Publishing (tag, GitHub release, asset upload) is intentionally left for an explicit approval step.
