# AegisWarp Security, Privacy & Clean-Room Architecture

## 1. Privilege Separation & IPC Hardening
- **Single Executable, Two Privilege Levels:** `App\AegisWarp.exe` runs as an unprivileged Medium-integrity GUI/CLI and, with `--service`, as a `LocalSystem` SCM service. There is no separate `AegisWarp.Service.exe`; the privileged process is the same binary started by the service manager.
- **Medium-Integrity Desktop Shell:** Renders UI, holds zero raw kernel handles, and issues control commands over a local Windows Named Pipe.
- **LocalSystem Service Mode:** Owns WFP sessions, NRPT DNS policies, tunnel adapters, and the C++ native helpers loaded from `Resources\`.
- **Ephemeral Named Pipe Publication:** Random per-run pipe names published strictly in `HKLM`, secured with `PipeSecurity` ACL (`S-1-5-11` Authenticated Users RW).
- **Peer Executable & Version Parity Middleware:** Every HTTP/2 gRPC Named Pipe request inspects the connecting client's OS PID via `GetNamedPipeClientProcessId` + `QueryFullProcessImageNameW`. The peer must be `AegisWarp.exe` in the service's own directory (or its exact image path) and report the same file version; otherwise it receives `HTTP 401` with diagnostic headers before reaching gRPC handlers.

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
- **Automated Crash Recovery (modes of the same executable):**
  - `AegisWarp.exe --watchdog --pid <servicePid>` waits on service termination (`taskkill /F` / crash) and immediately deletes AegisWarp NRPT rules. Zero external DLL/NuGet dependencies. The running service does not spawn this watcher; it is available for manual/supervisor use.
  - Boot Scheduled Task `AegisWarpNrptRecovery` executes `AegisWarp.exe --watchdog --force` at `ONSTART` (registered by `scripts\Install-AegisWarpService.ps1`).
  - `AegisWarp.exe --restore-internet` invokes `AegisIpFilterRemoveAllObjects`, purges NRPT rules, deletes persisted route journals (`ServerRoutes.json`), and clears the user proxy, with one click or command.

## 3a. User-Context System Proxy

The `LocalSystem` service cannot write the interactive user's WinINET proxy into `HKCU`, so browser traffic
would ignore `127.0.0.1:<port>` (`ProxyEnable = 0`). The **user-context** process owns that setting instead:

- The GUI/tray client (`ClientSystemProxyCoordinator`) applies `127.0.0.1:<LocalProxyPort>` only while the
  service connection is up and the session is `Connected` / `Degraded` / `Failover` with a non-zero port.
  Every other transition reverts it: `Disconnecting`, `Disconnected`, `Probing` / `Connecting` during a
  reconnect, `RecoveryRequired`, an error path, a `Connected` report without a local proxy port, and service
  loss. Shutdown (`App.ShutdownApplicationAsync`) disposes the coordinator before the host stops.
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
