# AegisWarp Security, Privacy & Clean-Room Architecture

## 1. Privilege Separation & IPC Hardening
- **Medium-Integrity Desktop Shell (`AegisWarp.Client.exe`):** Renders UI, holds zero raw kernel handles, and issues control commands over a local Windows Named Pipe.
- **LocalSystem Controller Service (`AegisWarp.Service.exe`):** Owns WFP sessions, NRPT DNS policies, tunnel adapters, and native FFI engines.
- **Ephemeral Named Pipe Publication:** Random per-run pipe names published strictly in `HKLM`, secured with `PipeSecurity` ACL (`S-1-5-11` Authenticated Users RW).
- **Peer Executable & Version Parity Middleware:** Every HTTP/2 gRPC Named Pipe request inspects the connecting client's OS PID via `GetNamedPipeClientProcessId` + `QueryFullProcessImageNameW`. Unauthorized binaries/paths or version mismatches receive `HTTP 401` with diagnostic headers before reaching gRPC handlers.

## 2. Cryptographic Key & Credential Isolation
- Anonymous X25519 WireGuard provisioning stores no user identity or email.
- Private keypairs are sealed via **Windows DPAPI (`DataProtectionScope.LocalMachine` / `CurrentUser`)** inside files protected with strict SDDL `O:SYG:SYD:P(A;;FA;;;SY)(A;;SD;;;BA)`.

## 3. Kill Switch, DNS Leak Lock & Crash Recovery
- **BFE Pre-Check:** `WfpFirewallEngine` verifies Windows Base Filtering Engine (`BFE`) is running before creating WFP sessions.
- **3-Tier WFP Sublayers:**
  - Dynamic Session-Scoped (`weight = 1001`, automatically dropped by Windows kernel if service process exits unexpectedly).
  - Permanent Persistent (`weight = 1000`, survives crash/reboot until explicitly cleared or restored).
  - User-Mode Split Tunnel (`weight = 10001`, driverless App/CIDR permit/block rules).
- **DNS Leak Prevention:** Local DoH/DoQ/DoT proxy + WFP port 53 outside-DNS blocks + tunnel-host application permit (`weight = 16`) + system-resolver permits (`weight = 10`). NRPT (`DnsPolicyConfig`) catch-all rules (`AegisWarp_CatchAll`) are written **only** when custom DNS servers are configured, because NRPT entries carry no port and the in-app DNS proxy listens on `127.0.0.1:5354`.
- **Automated Crash Recovery:**
  - `AegisWarp.NrptWatchdog.exe --pid <servicePid>` waits on service termination (`taskkill /F` / crash) and immediately deletes AegisWarp NRPT rules. Zero external DLL/NuGet dependencies.
  - Boot Scheduled Task `AegisWarpNrptRecovery` executes `AegisWarp.NrptWatchdog.exe --force` at `ONSTART`.
  - Standalone `AegisWarp.RestoreInternet.exe` invokes `AegisIpFilterRemoveAllObjects`, purges NRPT rules, and deletes persisted route journals (`ServerRoutes.json`) with one click or command.

## 4. Zero-Telemetry, Zero-Log & Clean-Room Verification
Automated CI assertions in `tests/AegisWarp.Architecture.Tests/CleanRoomComplianceTests.cs` verify:
- **Zero Telemetry SDKs:** No Sentry, ApplicationInsights, AppCenter, OpenTelemetry, Mixpanel, Segment, or Firebase packages exist in `Directory.Packages.props` or any `.csproj`.
- **Zero Persistent Disk Traffic Logs:** `AegisWarp.Logging` uses strictly bounded RAM ring buffers with secret/token redaction (`[REDACTED]`) and zero disk-write APIs (`File.Write`, `FileStream`, `StreamWriter`).
- **Zero Accounts or Monetization:** Zero login, registration, subscription, paywall, or upsell code anywhere in the codebase.
- **Strict Stock Windows Driver Strategy:** Zero custom unsigned kernel drivers required; uses signed OS/upstream components (`fwpuclnt.dll`, `iphlpapi.dll`, WHQL Wintun/WireGuardNT).
