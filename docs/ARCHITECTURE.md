# AegisWarp Architecture Decision Record (`docs/ARCHITECTURE.md`)

> **Status:** Accepted (Phase 0 Baseline)  
> **Scope:** Clean-room, 100% free, accountless, zero-telemetry Windows network acceleration, anti-censorship, and local-first privacy suite (`AegisWarp.*`).  
> **Reference Boundary:** Informed strictly as a systems-design reference by the static architectural dossier in `C:\Users\fih\Desktop\Proton-VPN-RE\`. Zero proprietary binaries, drivers, certificates, keys, trademarks, or `ProtonVPN.*` namespaces are reused or contacted.

---

## ADR-000 — Reference Dossier Adoption vs. Discard/Replacement Matrix

| Subsystem / Pattern | Decision | Rationale & Clean-Room Implementation in AegisWarp |
|---|---|---|
| **Privilege Separation Inside One Executable** | **Adopted** | The unprivileged `Medium`-integrity GUI/CLI process (`AegisWarp.exe`) communicates over an authenticated Named Pipe with the `LocalSystem` service process, which is the **same binary** started as `AegisWarp.exe --service`. WFP, NRPT and tunnel ownership stay in the privileged process; no separate controller or data-plane executable exists. |
| **9-Layer Zero-Cycle Solution DAG + Quartet Pattern** | **Adopted** | Strict topological layering (`00-Shared` through `08-Hosts` + `09-Native`) with `.Contracts` / Implementation / `.EntityMapping` / Autofac `*.Installers` separation and automated CI cycle detection (`cycle_count = 0`). |
| **Code-First gRPC over Windows Named Pipes + Peer-PID Auth** | **Adopted** | `protobuf-net.Grpc` over HTTP/2 over ephemeral Named Pipes published in `HKLM\SOFTWARE\AegisWarp\gRPC\PipeName`, `PipeSecurity` (`S-1-5-11` ReadWrite + `LocalSystem` FullControl), and `NamedPipeAuthorizationMiddleware` checking `GetNamedPipeClientProcessId`, image path directory parity, and version parity (`401 Unauthorized` + version headers on mismatch). |
| **`Stateless` FSM + Side Effects Pipeline + `RetryId`** | **Adopted** | `Stateless` FSM drives deterministic connection/failover lifecycles, firing `ProtectionStateSideEffects` (WFP Kill Switch, Split Tunneling, IPv6 protection, NRPT) and enforcing idempotency via `IRetryableEntity`. |
| **Hardened Native DLL Loading & Export Cross-Verification** | **Adopted** | `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_DEFAULT_DIRS)` + `NativeLibrary.SetDllImportResolver` probing base, `Resources\`, and `x64\`, paired with automated CI PE export verification (`0` missing symbols). |
| **3-Tier WFP Kill Switch + NRPT + Crash Recovery** | **Adopted** | Dynamic (`1001`) and Permanent (`1000`) WFP sessions (`fwpuclnt.dll`) with BFE health pre-check, RFC1918 LAN allow rules, `NetworkInterfacePolicyLease` RAII Weak Host restoration, `ServerRoutes.json` journal, NRPT (`DnsPolicyConfig`), and two recovery modes of the single executable: `AegisWarp.exe --watchdog` (`--pid` / boot `--force`) and `AegisWarp.exe --restore-internet`. |
| **WinUI 3 + Autofac `*.Installers` + `WeakReferenceMessenger`** | **Adopted** | Unpackaged WinUI 3 shell, single-instance Win32 mutex/event activation, `EventMessageReceiverActivationModule` auto-subscription, `H.NotifyIcon.WinUI` tray, `SettingsConflictResolver`, `wlanapi.dll` unsecured Wi-Fi monitor, and installed app/browser auto-discovery. |
| **Account, Auth, Subscriptions & Telemetry** | **Discarded** | Zero SRP-6a (`proton_srp_cffi`), FIDO2/WebAuthn login, accounts, subscription/plan OID checks, upsell carousels, announcements, server-side `RestrictionList`, obfuscated `GuestHoleServers.json`, Sentry crash uploads, `StatisticalEvents`, Proton REST/SPKI pinning/`protonpro.xyz`, `LocalAgent.dll`, and legacy OpenVPN/TAP/`TlsVerify`. |
| **All-or-Nothing Commercial VPN Routing** | **Replaced** | Replaced by **Hybrid 3-Engine Architecture** (Engine A residential-IP DPI-bypass + Engine B accountless Anycast/Stealth tunnel + Engine C self-healing smart traffic orchestrator) to eliminate "Please disable your VPN" warnings while keeping zero unreachable sites. |
| **Commercial Fleet / Server Discovery** | **Replaced** | Replaced by **Accountless Cloudflare WARP Anonymous Anycast Registration** + **Smart Anycast Endpoint Prober** + **Obfuscated UDP (AmneziaWG)** + **MASQUE (HTTP/3)** + **Stealth uTLS TCP/443** + optional BYO `ITunnelTransport`. |
| **Server-Side NetShield** | **Replaced** | Replaced by **100% Local NetShield** embedded inside the local encrypted DNS proxy (`< 1 ms` Radix/Suffix Trie over hash-verified HaGeZi/OISD/URLHaus/AdGuard DNS lists). |
| **Unsigned Custom Kernel Callout Blocker** | **Replaced** | Replaced by `ISplitTunnelBackend` using **stock-Windows WHQL-signed drivers** (`wintun.sys`, `wireguard.sys`, optional WHQL/EV-signed `WinDivert64.sys`) + user-mode WFP + route/TUN split tunneling so MVP runs on stock Windows with Secure Boot/HVCI enabled. |
| **Disk-Persisted Traffic / Diagnostic Logs** | **Replaced** | Strictly in-memory bounded ring-buffer logging with IP/token redaction by default; zero persistent traffic logs on disk. |
| **Traffic Statistics Display (ping / ↓↑ speed / session totals)** | **Re-implemented** | Clean-room rebuild of the reference counter pipeline: one monotonic service counter is the only source of truth, per-second rates are derived from consecutive samples, EWMA-smoothed (`0.4`), and graphed in a fixed 120-sample in-memory kbps buffer with zero persistence. |

---

## ADR-001 — Single-Executable Process Topology & 9-Layer Zero-Cycle Solution DAG

### One Executable, Six Modes

AegisWarp ships exactly **one** executable: `App\AegisWarp.exe` (project `src\08-Hosts\AegisWarp.Client`; `WinExe`, self-contained `net8.0-windows10.0.22621.0` x64, unpackaged WinUI 3). The helper executables named in earlier revisions (`AegisWarp.Service.exe`, `AegisWarp.Cli.exe`, `AegisWarp.TunnelWorker.exe`, `AegisWarp.NrptWatchdog.exe`, `AegisWarp.RestoreInternet.exe`) do not exist. Each is a command-line mode selected by `Program.Main` before any WinUI type is touched; `src\08-Hosts\AegisWarp.Service` is a **library** hosted by the same executable in `--service` mode.

| Mode | Command line | Identity / session | Responsibility |
|---|---|---|---|
| **Desktop** | (no arguments) | Interactive user, Medium integrity | WinUI 3 shell + tray; owns the user's HKCU WinINET proxy |
| **Service** | `--service` | `LocalSystem`, SCM service `AegisWarpService` | Named-pipe gRPC server, `Stateless` FSM, DNS/NetShield, WFP kill switch, tunnel driver |
| **CLI** | `--cli <command>` | Interactive user | Headless status/connect/disconnect/diagnostics harness |
| **Watchdog** | `--watchdog [--pid <pid>] [--force]` | `LocalSystem` (boot task) | Purges AegisWarp NRPT rules after service death |
| **Restore** | `--restore-internet` | Elevated operator | Strips AegisWarp WFP providers/filters, NRPT rules, routes and proxy |
| **Tunnel worker** | `--tunnel-worker` | `LocalSystem` | **Scaffold only** — an empty generic host; no tunnel, no data plane (see below) |

### Process & Trust Boundary Topology

```mermaid
flowchart TD
    subgraph UserSession["User Desktop Session (Medium Integrity)"]
        Gui["AegisWarp.exe — GUI + tray<br/>WinUI 3 · HKCU proxy coordinator"]
        Cli["AegisWarp.exe --cli<br/>Headless control & diagnostics"]
    end

    subgraph IPC["Authenticated Local IPC"]
        Pipe["Named Pipe (HTTP/2 + protobuf-net.Grpc)<br/>HKLM\\SOFTWARE\\AegisWarp\\gRPC\\PipeName<br/>ACL: S-1-5-11 ReadWrite · same-directory AegisWarp.exe · version parity"]
    end

    subgraph SystemSession["LocalSystem Processes (same binary, different mode)"]
        Svc["AegisWarp.exe --service<br/>SCM: AegisWarpService<br/>Kestrel gRPC · Stateless FSM · DNS · WFP"]
        Watch["AegisWarp.exe --watchdog<br/>ONSTART task: AegisWarpNrptRecovery"]
        Restore["AegisWarp.exe --restore-internet<br/>elevated operator reset"]
        Worker["AegisWarp.exe --tunnel-worker<br/>scaffold only — no data plane"]
    end

    subgraph Native["Native Components Loaded In-Process"]
        Cxx["AegisWarp.IPFilter.dll (C++/WFP)<br/>AegisWarp.NetworkUtil.dll (C++/IP Helper)"]
        Wg["wireguard.dll (WireGuardNT, stock signed)"]
        Staged["aegis_dpi_engine.dll (Rust) · aegis_tunnel_core (Go)<br/>staged for a future data plane — NOT wired (no LibraryImport)"]
    end

    subgraph Kernel["Windows Kernel"]
        BFE["Windows BFE / WFP + Dnscache NRPT"]
    end

    Gui <-->|"gRPC + peer authorization"| Pipe
    Cli <-->|"gRPC + peer authorization"| Pipe
    Pipe <--> Svc
    Svc --> Cxx
    Svc --> Wg
    Cxx --> BFE
    Svc --> BFE
    Watch -->|"purges NRPT rules"| BFE
    Restore -->|"strips WFP + NRPT + routes"| BFE
```

### Native Components — What the Shipped Process Actually Loads

| Component | Language & build | Loaded by | Status |
|---|---|---|---|
| `AegisWarp.IPFilter.dll` | C++20 / CMake (`scripts\build-native.ps1`) | `AegisWarp.NetworkFilter` (`LibraryImport`) in the service | **Shipped and active** |
| `AegisWarp.NetworkUtil.dll` | C++20 / CMake | `AegisWarp.OperatingSystems` (`NetworkUtilNative`) | **Shipped and active** |
| `wireguard.dll` (WireGuardNT) | Stock, signed driver API | `AegisWarp.Engines.Tunnel` (`WireGuardNtNative.TryLoad`) | Optional; active only when the driver is installed |
| `aegis_dpi_engine.dll` | Rust (`cargo build --release`) | No managed `LibraryImport` call site | Built and staged in `App\`; **not wired** |
| `aegis_tunnel_core` | Go module | No C-shared build, no managed call site | `go vet` / `go test` only; **not shipped** |

Consequence: the DPI-bypass engine and the WireGuard/MASQUE/Stealth transports are currently implemented in **managed C#** (`TransparentDpiBypassProxy`, `TunnelTransports`). The Rust and Go components are staged for a future native data plane and must not be described as active engines.

### Tunnel-Worker Scope

`--tunnel-worker` is a reserved coordination mode, not a functioning data plane. `TunnelWorkerModeRunner` initializes native bootstrap and then runs an **empty** generic host registered under the service name `AegisWarp TunnelWorker`. It creates no Wintun adapter, reads no WireGuard keys, exposes no IPC endpoint, and carries no traffic; no installer or scheduled task registers it with the SCM. The real Engine B data plane runs inside `AegisWarp.exe --service`.

Follow-up (out of scope for the 0.1.x line): either implement the isolated worker (Wintun adapter ownership, key material hand-off over the existing authenticated pipe, supervisor restart policy) or remove the mode so `--help` and the docs cannot over-promise it.

### 9-Layer Directed Acyclic Graph (`cycle_count = 0`)

```mermaid
flowchart BT
    L0["Layer 0: 00-Shared (8 projects)<br/>Common.Core, Common.Installers, Logging.*, Serialization.*, EntityMapping.*"]
    L1["Layer 1: 01-OS (4 projects)<br/>Native, NetworkFilter, OperatingSystems.Contracts, OperatingSystems"]
    L2["Layer 2: 02-CryptoDnsNetShield (4 projects)<br/>Crypto.Contracts, Crypto, Dns.Contracts, Dns"]
    L3["Layer 3: 03-Configuration (2 projects)<br/>Configurations.Contracts, Configurations"]
    L4["Layer 4: 04-ProcessCommunication (5 projects)<br/>ProcessCommunication.{Contracts, Common, EntityMapping, Service, Client}"]
    L5["Layer 5: 05-Engines (4 projects)<br/>Engines.Contracts, Engines.DpiBypass, Engines.Tunnel, Engines.SmartRouter"]
    L6["Layer 6: 06-ClientLogic (3 projects)<br/>Client.EventMessaging, Client.Logic.Contracts, Client.Logic"]
    L7["Layer 7: 07-ClientUI (1 project)<br/>Client.Core"]
    L8["Layer 8: 08-Hosts (2 projects)<br/>Client (single executable host) + Service (library hosted by --service)"]

    L1 --> L0
    L2 --> L1
    L2 --> L0
    L3 --> L0
    L4 --> L3
    L4 --> L2
    L4 --> L1
    L4 --> L0
    L5 --> L3
    L5 --> L2
    L5 --> L1
    L5 --> L0
    L6 --> L5
    L6 --> L4
    L6 --> L3
    L6 --> L2
    L6 --> L1
    L6 --> L0
    L7 --> L6
    L7 --> L5
    L7 --> L3
    L7 --> L2
    L7 --> L0
    L8 --> L7
    L8 --> L6
    L8 --> L5
    L8 --> L4
    L8 --> L3
    L8 --> L2
    L8 --> L1
    L8 --> L0
```

### Solution Project Inventory & Dependency Rules

| Layer | Folder | Projects | Strict DAG Rule |
|---|---|---|---|
| **0** | `src/00-Shared/` | `Common.Core`, `Common.Installers`, `Logging.Contracts`, `Logging`, `Serialization.Contracts`, `Serialization.Json`, `EntityMapping.Contracts`, `EntityMapping` | Only references within Layer 0; `*.Contracts` & `Common.Core` have zero project refs (except `Logging.Contracts -> Common.Core`). |
| **1** | `src/01-OS/` | `Native`, `NetworkFilter`, `OperatingSystems.Contracts`, `OperatingSystems` | References Layers `0..1` only. |
| **2** | `src/02-CryptoDnsNetShield/` | `Crypto.Contracts`, `Crypto`, `Dns.Contracts`, `Dns` | References Layers `0..2` only. |
| **3** | `src/03-Configuration/` | `Configurations.Contracts`, `Configurations` | References Layers `0..3` only. |
| **4** | `src/04-ProcessCommunication/` | `ProcessCommunication.{Contracts, Common, EntityMapping, Service, Client}` | `Contracts` has **0 project refs**; impls reference Layers `0..4`. |
| **5** | `src/05-Engines/` | `Engines.Contracts`, `Engines.DpiBypass`, `Engines.Tunnel`, `Engines.SmartRouter` | References Layers `0..5` only (never UI or ProcessCommunication). |
| **6** | `src/06-ClientLogic/` | `Client.EventMessaging`, `Client.Logic.Contracts`, `Client.Logic` | References Layers `0..6` only; no WinUI dependency. |
| **7** | `src/07-ClientUI/` | `Client.Core` | ViewModels & navigators; references Layers `0..7`. |
| **8** | `src/08-Hosts/` | `Client` (executable host), `Service` (library) | Only `AegisWarp.Client` produces an executable; it emits the single `App\AegisWarp.exe`. `Service` is hosted by that same executable in `--service` mode and references Layers `0..7` only. |
| **9** | `src/09-Native/` | `AegisWarp.IPFilter`, `AegisWarp.NetworkUtil`, `aegis_tunnel_core`, `aegis_dpi_engine` | C++20 (loaded via `LibraryImport` — shipped) / Go / Rust staged, **not wired** (no `LibraryImport` yet, see ADR-001/ADR-008). |

---

## ADR-002 — Named-Pipe gRPC IPC Contracts & Peer-Process Authorization

1. **Transport & Discovery:** Kestrel HTTP/2 listener bound to ephemeral pipe `AegisWarp-<random>` (`HKLM\SOFTWARE\AegisWarp\gRPC\PipeName`), created atomically when `AegisWarp.exe --service` starts and deleted on shutdown.
2. **Pipe ACLs:** `PipeSecurity` grants `ReadWrite` to `S-1-5-11` (Authenticated Users) and `FullControl` to `LocalSystem`.
3. **Middleware Verification (`NamedPipeAuthorizationMiddleware`):**
   - Extracts underlying `NamedPipeServerStream` handle and calls `kernel32!GetNamedPipeClientProcessId`.
   - Resolves connecting PID full executable path via `QueryFullProcessImageNameW`.
   - Requires the peer to run from the **same directory** as the service (`Environment.ProcessPath`) or to be the exact service image path, and accepts only the file name `AegisWarp.exe`; the client and service versions must be identical (`FileVersionInfo`). There is no separate installed service binary to compare against.
   - Rejects unauthorized binaries with `HTTP 401 Unauthorized` plus diagnostic headers: `ClientProcessPath`, `ServiceProcessPath`, `InstalledServicePath`, `ClientProcessVersion`, `ServiceProcessVersion`, `InstalledServiceVersion`.
4. **Contracts (`AegisWarp.ProcessCommunication.Contracts`):**
   - `IAegisControlService`: `ConnectAsync`, `DisconnectAsync`, `SetOperatingModeAsync`, `ApplySettingsAsync`, `SetDomainOverrideAsync`, `ClearDomainRouteCacheAsync`, `UpdateBlocklistsAsync`, `GetNetworkTrafficAsync`, `RepeatStateAsync`, `RestoreNetworkAsync`.
   - `IAegisStreamService`: `StreamProtectionStateAsync`, `StreamTelemetryMetricsAsync`, `StreamNetShieldStatsAsync`, `StreamDomainRouteEventsAsync`, `StreamEndpointProbeResultsAsync`.
   - All `Connect` / `Disconnect` / `Restore` payloads implement `IRetryableEntity` (`Guid RetryId`) with explicit `[ProtoContract]` / `[ProtoMember(N)]` tags.

---

## ADR-003 — Hybrid 3-Engine Architecture & Self-Healing Orchestrator State Machine

### 3 Operating Modes
1. **Smart Hybrid (Default):**
   - Clean traffic defaults to **Direct + Engine A (Local Encrypted DNS + NetShield + DPI-Bypass)** — preserving native residential ISP IP (`~0 ms` tunnel overhead, zero datacenter ASN flags).
   - Residential-IP-sensitive categories (banking, e-government, payment gateways, anti-cheat gaming, major streaming, CAPTCHA-heavy portals) are explicitly pinned to **Direct + Engine A**.
   - IP-blocked domains/CIDRs, throttled peering paths where Anycast lowers RTT/loss, and user-included privacy apps route via **Engine B (Nearest Anycast Tunnel)**.
2. **Zero-VPN-IP Accelerator:** Engine A only (Encrypted DoH/DoQ/ECH + Local NetShield + DPI-Bypass + TCP/UDP tuning). Guaranteed 100% native residential ISP IP.
3. **Full Anycast Privacy:** All system traffic routes through Engine B with full WFP Kill Switch (self-permit for the tunnel host at weight 16 and permits for the OS DNS resolvers **and** the user's custom DNS servers at weight 10) + IPv6 protection, honoring user Split-Tunnel Exclusions. The NRPT catch-all lock is applied **only** when the user configures custom DNS servers: NRPT cannot carry a port and the in-app DNS proxy listens on `127.0.0.1:5354`, so an unconditional `127.0.0.1` catch-all would break every lookup.

### Self-Healing Escalation & De-escalation Flow
- **Trigger 1 (ISP Block / DPI on Direct):** TCP `RST` injection, TLS handshake timeout/reset, DNS `NXDOMAIN`/poisoned non-public IP, or SYN blackhole on Direct -> escalate domain to **Engine A (DPI-Bypass)** -> if still unreachable (IP blackhole), escalate to **Engine B (Anycast WireGuardNT)** -> if UDP blocked, escalate to **Obfuscated UDP / MASQUE / Stealth uTLS TCP/443**.
- **Trigger 2 (Anti-VPN / Captcha Block on Tunnel):** Detects HTTP 403/429/anti-bot block signatures or user 1-click *"Site says disable VPN?"* override -> pins domain to **Direct + Engine A** (or rotates Anycast endpoint if user requests privacy mode).
- **Local Cache:** Persisted locally in SQLite (`Microsoft.Data.Sqlite`) with TTL, hit counters, and instant 1-click override (`Auto` / `Direct` / `DpiBypass` / `AnycastTunnel`). Zero browsing history synced to cloud; cache can be wiped in 1 click.

### Service `Stateless` Finite State Machine

```mermaid
stateDiagram-v2
    [*] --> Disconnected
    Disconnected --> Probing : ConnectRequested
    Probing --> Connecting : ProbeSucceeded
    Probing --> Disconnected : ProbeFailed / DisconnectRequested
    Connecting --> Connected : TunnelEstablished
    Connecting --> Failover : TransportBlocked
    Connecting --> Disconnected : ConnectionError / DisconnectRequested
    Connected --> Degraded : RouteDegradedDetected
    Connected --> Disconnecting : DisconnectRequested
    Degraded --> Failover : FailoverTriggered
    Degraded --> Connected : HealthRecovered
    Degraded --> Disconnecting : DisconnectRequested
    Failover --> Connected : BackupTransportConnected
    Failover --> Disconnected : AllTransportsFailed / DisconnectRequested
    Disconnecting --> Disconnected : CleanupCompleted
    Disconnected --> RecoveryRequired : StaleFirewallDetected
    RecoveryRequired --> Disconnected : NetworkRestored
```

### FSM Concurrency — Monotonic Operation Version

Every state-mutating operation on `ProtectionStateMachine` runs under `_transitionGate` and bumps a monotonic
`_operationVersion` counter while holding it. An operation that must release the gate and resume later
re-validates the counter it captured.

`SetOperatingModeAsync` is the motivating case: it updates the settings/snapshot under the gate, releases the
gate, and then re-establishes the session (a mode change swaps the whole protection path, so relabelling the
snapshot is not enough). Between the release and the re-acquisition an intervening `RequestDisconnectAsync`
or a newer mode switch can land. Before the guard, that stale reconnect overrode the newer request — the user
asked to disconnect and the machine silently reconnected. Now the captured version is re-checked (together with
the current mode) immediately before the new session starts, and a superseded request is dropped with a log
line instead of overriding the newer operation.

`ProtectionStateSideEffects` runs synchronously/deterministically on transitions to apply/tear down:
1. `IWfpFirewallEngine` (Dynamic/Permanent Kill Switch, LAN allow, Endpoint permit, custom-DNS resolver permits).
2. `ISplitTunnelBackend` (App/IP/Domain exclusions or inclusions).
3. `INrptManager` + `NrptWatchdog` (DNS lock).
4. `INetworkInterfacePolicyLease` (IPv6 protection & Weak Host Send/Receive RAII restoration).

`ApplyAsync` returns the snapshot the caller must adopt. It only differs from the input when a requested
protection could not be enforced: when the kill switch is requested but the WFP session cannot be opened
(missing elevation in Standalone User Mode), the returned snapshot carries
`Status=Degraded` + `Error=FirewallApplyFailed` so the session can never report a healthy, fully
protected `Connected` state it does not actually have.

#### WFP Kill Switch Rule Ordering

| Weight | Rule | Purpose |
| ---: | --- | --- |
| 16 | `AddAppRule` Permit — tunnel host process | The in-app privacy proxy is the only working data path, so the host process must keep its egress. |
| 15 | Loopback / DHCP permit | Local DNS proxy + interface configuration. |
| 14 | RFC1918 / APIPA / multicast permit (optional LAN) | LAN and broadcast traffic. |
| 13 | Endpoint permit (anycast relay / custom endpoint) | The tunnel endpoint itself. |
| 10 | **DNS resolver permit — TCP 53 and UDP 53** | Keeps the Windows DNS Client service (and the NRPT-directed custom resolvers) alive. Covers *both* the NIC DNS addresses and `AegisSettings.CustomDnsServers`. Omitted for IPv6 when `Ipv6LeakProtection` is on, because it would outrank the IPv6 connect block (weight 2). |
| 8 | `BlockOutsideDnsV4` / `BlockOutsideDnsV6` — port 53, any protocol | DNS leak block. |
| 2 | IPv6 connect/recv-accept block (when `Ipv6LeakProtection`) | IPv6 leak block. |
| 1 | Catch-all connect block | Everything else. |

Two invariants are enforced by unit tests:

1. **Resolver permits are narrow.** They are `port=53` with `protocol=TCP(6)` and `protocol=UDP(17)`. A
   port/protocol-any permit for a well-known resolver (`1.1.1.1`, `8.8.8.8`) would also allow a blocked
   application to reach that resolver on port 443, silently bypassing the catch-all block.
2. **IPv6 leak protection wins.** No IPv6 resolver permit is emitted while `blockIpv6Leaks` is true.

#### Automatic Reconnect (bounded retry of user-initiated connects)

`ProtectionStateMachine.RunConnectWithAutoReconnectAsync` wraps the connection sequence:
when a **user-initiated** connect fails (probe, connect, or failover ending disconnected),
the machine retries it automatically, bounded by the settings below, instead of staying
disconnected. Operational verification notes are in `docs\OPERATIONS.md` §4.1.

| Setting | Default | Range (clamped) | Meaning |
|---|---|---|---|
| `AutoReconnect` | `true` | — | Master switch; `false` = single attempt, no retry |
| `AutoReconnectMaxAttempts` | `5` | `0`–`20` | **Additional** attempts after the first failure; `0` disables retries |
| `AutoReconnectDelaySeconds` | `5` | `0`–`60` | Base delay before the first retry; doubled per attempt, capped at 60 s |

Semantics enforced by `RunConnectWithAutoReconnectAsync` and its tests:

- **Only while the user wants a connection.** The loop runs only while
  `_connectionDesired` is set and the snapshot is `Disconnected`; a manual
  `RequestDisconnectAsync` / `RestoreNetworkAsync` clears the desire, cancels the pending
  wait (the delay is linked to both the caller and session tokens), and bumps the
  operation version, so a stale retry can never resurrect a session the user closed.
- **Fresh budget per connect.** `_reconnectAttempt` is reset at the start of every
  user-initiated connect sequence (and on success); it is not reset inside the loop.
- **Each retry gets a fresh session token.** `BeginConnectionCoreAsync` replaces the
  session `CancellationTokenSource` and cancels the previous token, so the retry must
  continue with the token it returns — reusing the cancelled token would stop the probe
  immediately (a bug the regression tests caught).
- **Exhaustion is terminal, not looping.** After `AutoReconnectMaxAttempts` retries the
  machine logs `Automatic reconnect exhausted …` and stays `Disconnected` until the next
  explicit connect. CLI equivalents: `--no-auto-reconnect`, `--auto-reconnect-attempts`,
  `--auto-reconnect-delay` on `connect` (see README).

#### Network-Change Re-Apply

A Full Tunnel lock enumerates resolvers at apply time. Moving between networks or renewing a DHCP lease
hands out different servers, so `FullTunnelNetworkGuard` (an `IHostedService` in the service host)
subscribes to `NetworkChange.NetworkAddressChanged`, debounces bursts to ~2 s, and calls
`IProtectionStateMachine.ReapplySideEffectsAsync()` while a Full Anycast Privacy session with the kill
switch active is established. `ReapplySideEffectsAsync` re-runs the side effects under the transition gate
without changing FSM state, and is a no-op while Disconnected/Disconnecting/RecoveryRequired.

#### Permanent Filter Cleanup

Permanent WFP filters are removed whenever the lock stops applying: a mode switch away from
Full Anycast Privacy, or disabling the kill switch in that mode. Previously only the dynamic filters were
removed on those paths, which left the permanent filters blocking every direct connection with nothing
left enforcing them.

---

## ADR-004 — Accountless WARP Anonymous Registration, Anycast Endpoint Prober & Accelerator

1. **Key Custody:** Locally generated ephemeral X25519 keypair protected via Windows DPAPI (`DataProtectionScope.LocalMachine` for service / `CurrentUser` for UI) inside directories locked with SDDL `O:SYG:SYD:P(A;;FA;;;SY)(A;;SD;;;BA)`. Zero accounts, zero user tokens, zero PII.
2. **Anonymous Device Provisioning:** Registers ephemeral public key against Cloudflare WARP anonymous registration API via DoH/ECH-resolved bootstrap endpoint (with optional user-supplied/BYO WireGuard, AmneziaWG, or MASQUE profile via `ITunnelTransport`).
3. **Anycast Endpoint Prober (`IAnycastEndpointProber`):**
   - Continuously scans nearby Anycast CIDR ranges (`162.159.192.0/24`, `162.159.193.0/24`, `162.159.195.0/24`, `188.114.96.0/24`–`188.114.99.0/24`) across WARP ports (`2408`, `500`, `1701`, `4500`, `443`, `894`, `987`) measuring **RTT, jitter, packet loss, and handshake success**.
   - Maintains a pre-warmed secondary candidate for sub-second failover.
4. **Transport Stack & Kernel Tuning (`ITunnelTransport`):**
   - Primary: **WireGuardNT** (`wireguard.sys`/`wireguard.dll`) or **Wintun** (`wintun.sys`/`wintun.dll`) with **PMTUD** (`1280–1420`), `UdpSendBufferBytes = 2 MiB`, `UdpReceiveBufferBytes = 4 MiB`, `WintunRingBufferBytes = 4 MiB`.
   - Fallback chain: **WireGuardNT (UDP)** -> **Obfuscated UDP (AmneziaWG junk/header randomization)** -> **MASQUE (HTTP/3 over QUIC)** -> **Stealth TCP/443 (`refraction-networking/utls`)**.

---

## ADR-005 — DPI-Bypass Packet Strategy (Engine A)

Engine A operates **without changing the user's residential IP**:
1. **Local Encrypted DNS + ECH + Local NetShield (`AegisWarp.Dns`; the Rust `aegis_dpi_engine` is staged but not wired — see ADR-008):**
   - Listens on loopback (`127.0.0.1:53` / configurable port), resolves via parallel DoH (`RFC 8484`), DoQ (`RFC 9250`), and DoT (`RFC 7858`) with `HTTPS` SVCB / Encrypted Client Hello (ECH) support, poisoned/non-public IP filtering, and `< 1 ms` Radix/Suffix Trie NetShield blocking (`Off`, `Malware & Phishing`, `Malware + Ads + Trackers`, optional `Adult/Gambling`).
2. **Packet-Level & Proxy DPI Circumvention (`IDpiBypassEngine` / `IDpiPacketEngine`):**
   - **TLS ClientHello SNI Fragmentation:** Splits ClientHello before/inside the SNI extension across multiple TCP segments (`split-pos=1..2`, disorder/out-of-order optional).
   - **Auto-Calibrated Low-TTL Fake Packets:** Estimates hop distance to target (`TTL` probing) and injects decoy TLS ClientHello / HTTP payloads with `TTL = hop_to_dpi - 1` so the middlebox parses the decoy while the destination drops it.
   - **HTTP Host Header Desync:** Case/spacing/split Host header obfuscation for plain HTTP fallback.
   - **QUIC Initial Obfuscation:** Padding/fragmentation or selective QUIC-to-TCP/TLS fallback when ISP throttles/blocks QUIC Initials.
   - **Driverless vs. Raw Packet Backend:** Supports both a zero-driver local transparent SOCKS/HTTP/TLS split-proxy path AND an optional WHQL/EV-signed `WinDivert64.sys` raw packet desync backend behind `IDpiPacketEngine`.

---

## ADR-006 — Driver-Signing Compatibility, WFP Kill Switch, Split Tunneling & Crash Recovery

1. **Stock Windows Compatibility (Secure Boot & HVCI Safe):**
   - MVP uses **zero unsigned kernel drivers**. Only upstream WHQL-signed `wintun.sys`, `wireguard.sys`, and optional WHQL/EV-signed `WinDivert64.sys` are loaded.
   - `ISplitTunnelBackend` defaults to user-mode WFP ALE filters (`fwpuclnt.dll`) + per-app local transparent proxy / TUN routing + `/32` & `/128` host routes (`iphlpapi.dll`), with an optional future EV-signed WDK callout driver pluggable behind `ISplitTunnelBackend`.
2. **WFP Kill Switch (`AegisWarp.NetworkFilter` -> `AegisWarp.IPFilter.dll`):**
   - BFE service running check prior to tunnel activation.
   - Dynamic session (weight `1001`) auto-releases if `AegisWarp.Service` terminates; Permanent session (weight `1000`) persists across reboots when explicitly enabled.
   - Explicit permit rules for RFC1918 private LAN (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`), loopback, DHCP, mDNS (`224.0.0.251`), active tunnel endpoint IPs, and IPv6 NDP/DHCPv6 or deterministic IPv6 leak blocking.
   - Resolver permits are scoped to **TCP/UDP 53** and cover both NIC-assigned and user-configured custom DNS servers; the custom set is passed through `ApplyKillSwitchAsync(..., permitDnsServers, ...)` from `AegisSettings.CustomDnsServers` so an NRPT-directed custom resolver is not blacked out by the port-53 block.
   - IPv6 resolver permits are suppressed while IPv6 leak protection is enabled.
   - Permanent filters are torn down as soon as the Full Tunnel lock stops applying (mode switch or kill switch off).
3. **4-Layer Crash Recovery Guarantee:**
   - **Layer 1 (In-Process RAII):** `NetworkInterfacePolicyLease` restores Weak Host Send/Receive; `ServerRoutes.json` route journal reconciles on startup/shutdown.
   - **Layer 2 (OS Kernel Auto-Cleanup):** Dynamic WFP session auto-drops filters on handle close/process death.
   - **Layer 3 (Out-of-Process Watchdog):** `AegisWarp.exe --watchdog --pid <ServicePID>` waits on the service process and purges `AegisWarp` NRPT rules immediately on crash. `Install-AegisWarpService.ps1` registers an `ONSTART` scheduled task `AegisWarpNrptRecovery` that runs `--watchdog --force`; the running service does **not** spawn the PID-attached watcher itself.
   - **Layer 4 (Manual Emergency Tool):** `AegisWarp.exe --restore-internet` (and the 1-click UI button) deterministically strips all `AegisWarp` WFP providers/sublayers/filters, NRPT entries, residual static routes and the user proxy.

---

## ADR-007 — Privacy, Zero-Log Threat Model & Outbound Network Call Ledger

### Threat Model Highlights
- **Unprivileged UI Compromise / Rogue Local Process:** Mitigated by `PipeSecurity` + `NamedPipeAuthorizationMiddleware` peer-PID executable path verification; rogue binaries receive `401 Unauthorized`.
- **DLL Hijacking in Privileged Service:** Mitigated by `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_DEFAULT_DIRS)` and explicit `Resources\` / `x64\` probing.
- **Traffic / DNS Leaks on Disconnect or Crash:** Mitigated by Dynamic/Permanent WFP Kill Switch, NRPT lock, IPv6 leak rules, and `NrptWatchdog` + `RestoreInternet`.
- **Browsing History Exposure:** Zero cloud telemetry; DNS query/blocked-domain inspector logs live in bounded in-memory ring buffers unless the user explicitly enables temporary diagnostics. Domain route cache stores only domain->engine override/TTL locally in SQLite with 1-click wipe.

### Complete Outbound Network Call Ledger (Zero Hidden Calls)

| Outbound Call | Destination / Protocol | When Triggered | User Control |
|---|---|---|---|
| **Encrypted DNS Bootstrap / Queries** | User-selected or default DoH/DoQ/DoT (`1.1.1.1`, `9.9.9.9`, `8.8.8.8`, `dns.nextdns.io`) | Local DNS resolution & ECH config lookup | Fully configurable Custom DNS |
| **WARP Anonymous Device Registration** | Cloudflare WARP client registration API (HTTPS over DoH/ECH) | First Engine B activation or manual key rotation | Only when Engine B / Smart Hybrid tunnel enabled |
| **Anycast Endpoint RTT Probing** | Nearby Anycast CIDR UDP/TCP probes | Pre-connect & background health checks | Interval/mode configurable; disabled in Zero-VPN-IP mode |
| **Tunnel Data Plane** | Selected Anycast edge or user-imported BYO relay | Tunneled flows only | Mode selector + Split Tunnel + Domain Overrides |
| **NetShield Blocklist Refresh** | Public open-source lists (HaGeZi, OISD, URLHaus, AdGuard DNS, ShadowWhisperer Tracking) with SHA-256 verification | Periodic opt-in refresh or manual "Update Lists" | Toggleable auto-update / manual offline use |

---

## ADR-008 — Native FFI Boundaries & CI Export-Verification Matrix

This table mirrors the actually-loaded components listed in ADR-001; it is the
authoritative statement of what the shipped `App\AegisWarp.exe` P/Invokes. The Rust and
Go components are **built and tested but not wired** — no managed code binds to them yet.

| Native Binary | Language / ABI | Managed Consumer | Core Responsibility |
|---|---|---|---|
| `Resources\AegisWarp.IPFilter.dll` | C++20 (`cdecl`, `fwpuclnt.lib`) | `AegisWarp.NetworkFilter` (`LibraryImport`) | WFP sessions, transactions, providers, sublayers, dynamic/permanent kill-switch & DNS/LAN/IPv6 filters |
| `Resources\AegisWarp.NetworkUtil.dll` | C++20 (`cdecl`, `iphlpapi.lib`) | `AegisWarp.OperatingSystems` (`LibraryImport`) | Best interface lookup, IPv6 enable/disable, adapter metrics, Weak Host policy helpers |
| `wireguard.dll` (WireGuardNT) | Stock, signed driver API | `AegisWarp.Engines.Tunnel` (`WireGuardNtNative.TryLoad`) | WireGuardNT kernel tunnel when the driver is installed (optional) |
| `aegis_dpi_engine.dll` | Rust (`cdylib`, `extern "C"`) | **None** — no `LibraryImport` call site | Built and staged in `App\` (currently via `cargo test`); the DPI-bypass / encrypted-DNS data plane is implemented in managed C# (`TransparentDpiBypassProxy`) and the Rust engine is staged for a future native data plane |
| `aegis_tunnel_core` | Go module | **None** — no C-shared build, no `LibraryImport` call site | `go vet` / `go test` only; not shipped. The WireGuard / AmneziaWG-obfuscated / MASQUE / Stealth transports are implemented in managed C# (`TunnelTransports`) inside `AegisWarp.exe --service` |

Every `[DllImport]` / `[LibraryImport]` targeting an AegisWarp or shipped native DLL is verified by an automated PE export table check in CI (`0` missing exports).

---

## ADR-009 — Connection Statistics Pipeline (Ping / Jitter / Loss / Throughput)

### Single Source of Truth
- The service exposes one monotonic byte counter per direction (`GetNetworkTrafficAsync` / `NetworkTrafficUpdatedMessage`). The UI takes the totals **verbatim** from that counter and never accumulates deltas itself, so a dropped, duplicated, or out-of-order sample cannot desynchronize the displayed session totals.
- Rates are derived only from consecutive counter samples: `(bytes[i] - bytes[i-1]) / (t[i] - t[i-1])`. Elapsed time outside `[0.05 s, 10.0 s]` is treated as a stall and the rate for that interval is reported as zero instead of a spurious spike.
- Counter regression (service restart / interface reseat) **rebases**: the new counter becomes the baseline, no negative traffic is added to the session totals, and the rate falls back to zero until the next valid interval.
- Latency, jitter, and packet loss come from the service's endpoint probes (`TelemetryMetricsUpdatedMessage`, `EndpointProbeUpdatedMessage`). A zero RTT means "no live measurement" and is rendered as `--`, never as a fabricated latency.

### Smoothing & History Bounds
| Parameter | Value | Purpose |
|---|---|---|
| `RateSmoothingFactor` | `0.4` | EWMA on the derived rate: reacts to a burst within one poll but does not make the sparkline flicker |
| History capacity | `120` samples | 2 minutes at the 1 s scheduler cadence |
| `StaleCounterSeconds` | `5 s` | A silent counter stream decays the displayed speed to zero while the graph and session totals remain |
| `MinSampleSeconds` / `MaxSampleSeconds` | `0.05` / `10.0` | Rejects clock skew and suspended-machine gaps |

### Ownership & Privacy
- `ConnectionStatisticsTracker` (`AegisWarp.Client.Core`) owns every number; `DashboardViewModel.ApplyStatistics` is the only member that writes the telemetry labels. UI updates are marshalled through `IUiDispatcher.Enqueue` and the graph redraw is triggered by `SparklineUpdated`.
- Fixed-size arrays only: no collections that grow with session length, no disk writes, no telemetry upload. History is discarded on disconnect (`Stop`), session totals are reset on the next connect (`Start`).
- Speeds are formatted `B/s` → `KB/s` → `MB/s` and totals `B` → `KB` → `MB` → `GB` from a single formatter so the panel and the summary line can never disagree.
