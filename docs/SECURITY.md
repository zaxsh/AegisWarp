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
  - **Resolver permits are TCP/UDP 53 only** and cover the NIC-assigned DNS servers **and** `CustomDnsServers` (`ApplyKillSwitchAsync(..., permitDnsServers, ...)`). A protocol-any resolver permit would let a blocked application use `1.1.1.1:443` / `8.8.8.8:443` as an unrestricted bypass of the catch-all block, so the permits stay address-and-port specific.
  - **IPv6 resolver permits are suppressed** while IPv6 leak protection is on: a `weight = 10` IPv6 permit would outrank the `weight = 2` IPv6 connect/recv-accept block and reopen the leak.
  - **The lock is re-applied on network change** (`NetworkChange.NetworkAddressChanged`, debounced) so a new network's DNS servers are permitted before the port-53 block can black out resolution.
  - **Permanent filters are removed** as soon as the Full Tunnel lock stops applying (mode switch or kill switch off), so protection can never be left in a state that blocks direct traffic with nothing enforcing it.
- **No Silent Fail-Open:** when the kill switch is requested but the WFP session cannot be opened (for example a GUI running in Standalone User Mode without elevation), `ProtectionStateSideEffects.ApplyAsync` returns a snapshot with `Status = Degraded` and `Error = FirewallApplyFailed`. A session never reports a healthy, fully protected `Connected` state it cannot actually enforce.
- **Automated Crash Recovery:**
  - `AegisWarp.NrptWatchdog.exe --pid <servicePid>` waits on service termination (`taskkill /F` / crash) and immediately deletes AegisWarp NRPT rules. Zero external DLL/NuGet dependencies.
  - Boot Scheduled Task `AegisWarpNrptRecovery` executes `AegisWarp.NrptWatchdog.exe --force` at `ONSTART`.
  - Standalone `AegisWarp.RestoreInternet.exe` invokes `AegisIpFilterRemoveAllObjects`, purges NRPT rules, and deletes persisted route journals (`ServerRoutes.json`) with one click or command.

## 3a. User-Context System Proxy

The `LocalSystem` service cannot write the interactive user's WinINET proxy into `HKCU`, so browser traffic
would ignore `127.0.0.1:<port>` (`ProxyEnable = 0`). The **user-context** process owns that setting instead:

- The GUI/tray client (`ClientSystemProxyCoordinator`) applies `127.0.0.1:<LocalProxyPort>` on
  `Connected` / `Degraded` / `Failover`, reverts it on `Disconnected`, when the service connection drops, and
  on shutdown (`App.ShutdownApplicationAsync` disposes it before the host stops).
- `--cli connect` applies the same setting for its own lifetime and reverts it when the command exits;
  `--keep-system-proxy` leaves it in place and `--no-system-proxy` opts out.
- `WindowsSystemProxyManager.IsRunningAsLocalSystem()` keeps the service from ever writing `HKCU` itself, and
  a backup of the original proxy values is kept in `%LOCALAPPDATA%\AegisWarp\proxy_backup.json` for restore.
- `--restore-internet` remains the last-resort reset (WFP filters, NRPT locks, routes, proxy).

## 4. Zero-Telemetry, Zero-Log & Clean-Room Verification
Automated CI assertions in `tests/AegisWarp.Architecture.Tests/CleanRoomComplianceTests.cs` verify:
- **Zero Telemetry SDKs:** No Sentry, ApplicationInsights, AppCenter, OpenTelemetry, Mixpanel, Segment, or Firebase packages exist in `Directory.Packages.props` or any `.csproj`.
- **Zero Persistent Disk Traffic Logs:** `AegisWarp.Logging` uses strictly bounded RAM ring buffers with secret/token redaction (`[REDACTED]`) and zero disk-write APIs (`File.Write`, `FileStream`, `StreamWriter`).
- **Zero Accounts or Monetization:** Zero login, registration, subscription, paywall, or upsell code anywhere in the codebase.
- **Strict Stock Windows Driver Strategy:** Zero custom unsigned kernel drivers required; uses signed OS/upstream components (`fwpuclnt.dll`, `iphlpapi.dll`, WHQL Wintun/WireGuardNT).
