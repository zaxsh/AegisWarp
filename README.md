# AegisWarp

**AegisWarp** is a clean-room, 100% free, accountless, zero-telemetry Windows 10/11 network acceleration, anti-censorship, and local-first privacy suite built on .NET 8 (WinUI 3), native C++20/Win32 (`fwpuclnt`/`iphlpapi`), Rust, and Go.

---

## Key Capabilities (100% Built-In & Free)

- **Zero Accounts, Zero Subscriptions, Zero Telemetry:** No login flows, no paywalls, no analytics SDKs, no crash uploaders, and no persistent traffic logs on disk.
- **3-Engine Adaptive Architecture:**
  1. **Engine A — Residential-IP Preserving DPI-Bypass & Encrypted DNS:** Local DoH/DoQ/DoT resolver with ECH (`HTTPS` Type 65) support, bogon/poisoned-IP filtering, TLS ClientHello SNI splitting, auto-TTL desync, HTTP Host desync, and QUIC Initial padding (managed `TransparentDpiBypassProxy`; the Rust `aegis_dpi_engine` is staged but not wired yet).
  2. **Engine B — Free Accountless Anycast & Stealth Tunnels:** WireGuardNT / Wintun over anonymous X25519 DPAPI-sealed provisioning, Obfuscated UDP (AmneziaWG-style), MASQUE HTTP/3, Stealth TLS 1.3 (managed `TunnelTransports`; the Go `aegis_tunnel_core` module is currently test-only and not shipped).
  3. **Engine C — Self-Healing Smart Router:** Preserves your native residential IP for sensitive categories (banking, e-government, payment gateways, anti-cheat gaming, streaming) while escalating blocked or throttled routes automatically and offering 1-click **"Site blocked VPN?"** rescue.
- **3-Tier Windows Filtering Platform (WFP) Kill Switch & Split Tunneling:** Dynamic session-scoped (`weight=1001`) and Permanent boot-persistent (`weight=1000`) WFP rules with BFE pre-check, DNS leak blocking (port 53 + NRPT lock), IPv6 leak blocking, LAN exemption, and driverless User-Mode WFP Split Tunneling (`AegisWarp.IPFilter.dll` & `AegisWarp.NetworkUtil.dll`).
  - **Resolver permits are narrowed to TCP/UDP 53** and cover *both* the DNS servers the NICs hand out **and** any custom DNS servers configured by the user. A port/protocol-any permit for a well-known resolver (`1.1.1.1`, `8.8.8.8`, `2606:4700:4700::1111`) would otherwise double as an unrestricted bypass for blocked applications on port 443.
  - **IPv6 leak protection disables the IPv6 resolver permits** entirely — they would outrank (weight 10 vs 2) the IPv6 connect block and reopen the leak they are meant to close.
  - **Network-change re-apply:** while a Full Tunnel lock is active the service subscribes to `NetworkChange.NetworkAddressChanged` and re-applies the lock, so a new Wi-Fi/Ethernet network or a renewed DHCP lease (different DNS servers) cannot black out name resolution.
  - **Permanent filters are cleaned up whenever the lock stops applying** — mode switch away from Full Anycast Privacy, or turning the kill switch off — so the session can never be left locked out with nothing enforcing it.
  - **No silent fail-open:** if the kill switch cannot be enforced (for example the client runs in Standalone User Mode without elevation), the session reports `Degraded` with `FirewallApplyFailed` instead of a healthy `Connected`.
- **Local Radix NetShield:** Reversed-label domain suffix Trie (`< 1 ms` lookup across 100k+ domains) blocking malware, phishing, ads, and trackers locally via Hosts and Adblock Plus lists with SHA-256 verification.
- **Crash-Safe Network Recovery:** Unified `App\AegisWarp.exe` supports `--watchdog` (process exit watcher + boot scheduled task) and `--restore-internet` to purge WFP filters, NRPT DNS locks, and persisted routes even after hard crashes.
- **Automatic Reconnect:** A user-initiated connection that fails (probe, connect, or failover) is retried automatically at a fixed 15 s interval until it connects or you disconnect — no attempt limit by default. It can be tuned or disabled in settings or from the CLI; a manual disconnect or network restore cancels a pending retry immediately. The Dashboard Network card shows the retry count and the seconds until the next attempt. See [Automatic Reconnect](#automatic-reconnect) below.

---

## Operating Modes

1. **Smart Hybrid (Default):** Keeps your native residential IP on clean/sensitive traffic; escalates censored or throttled domains across DPI-Bypass -> Anycast -> Stealth.
2. **Zero-VPN-IP Accelerator:** Local Encrypted DNS + NetShield + DPI-Bypass only (`~0 ms` latency overhead, 100% residential IP).
3. **Full Anycast Privacy:** Full system tunnel through nearest Anycast edge with WFP Kill Switch (tunnel-host + system/custom DNS resolver permits on TCP/UDP 53), IPv6 protection, split-tunnel exclusions, and an NRPT DNS lock that is applied only when custom DNS servers are set.

---

## User-Context System Proxy

The kernel service runs as `LocalSystem`, so it cannot write the signed-on user's WinINET proxy
into `HKCU\...\Internet Settings`. The user-context client owns that setting instead:

- The **GUI/tray client** applies `127.0.0.1:<port>` (`ProxyEnable=1`) only while the service connection is up
  and a session reports a local proxy port (`Connected` / `Degraded` / `Failover`). Every other state —
  `Disconnecting`/`Disconnected`, `Probing`/`Connecting`, `RecoveryRequired`, an error, or a zero port —
  reverts it, as does service loss and app shutdown.
- The **`--cli connect`** command does the same for its own lifetime and reverts it when the command ends;
  `--keep-system-proxy` leaves it in place and `--no-system-proxy` skips it.

`--restore-internet` remains the last-resort reset for WFP filters, NRPT locks, routes and the proxy.

---

## Automatic Reconnect

If a **user-initiated** connection fails while probing, connecting, or failing over, the
service retries it automatically instead of leaving the session disconnected:

| Setting (`AegisSettings`) | CLI flag (`connect`) | Default | Range |
|---|---|---|---|
| `AutoReconnect` | `--no-auto-reconnect` (disable) | `true` | on/off |
| `AutoReconnectMaxAttempts` | `--auto-reconnect-attempts <n>` | `5` | `0`–`20` (0 disables retries) |
| `AutoReconnectDelaySeconds` | `--auto-reconnect-delay <sec>` | `5` | `0`–`60` |

- The wait before each attempt doubles (base, 2×, 4×, …) up to a **60 s ceiling**; e.g.
  with defaults the waits are 5 s, 10 s, 20 s, 40 s, 60 s. At most the configured number
  of attempts is made, after which the session stays disconnected until the next explicit
  connect.
- A manual **disconnect** or **restore** cancels a pending retry immediately, and a
  disconnected session is never resurrected by the retry loop. The retry counter resets
  on every fresh user-initiated connect and after a successful connection.
- This covers connection setup failures of a session the user started. It is **not** a
  watchdog for a crashed client process: after the client restarts it is
  `AutoConnectOnLaunch`, not this loop, that brings a session up.

```powershell
# Connect with the defaults (unlimited retries, fixed 15 s interval)
App\AegisWarp.exe --cli connect

# One-shot: fail once, stay disconnected
App\AegisWarp.exe --cli connect --no-auto-reconnect

# Bound the retries and change the interval
App\AegisWarp.exe --cli connect --auto-reconnect-attempts 8 --auto-reconnect-delay 3
```

---

## Quick Start

```powershell
# Build native + managed x64 solution directly into App\AegisWarp.exe (Release)
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# Run full verification suite (.NET xUnit + Rust cargo test + Go vet/test)
powershell -ExecutionPolicy Bypass -File scripts\test.ps1

# Create Release x64 archive + SHA256SUMS.txt in out\package\
powershell -ExecutionPolicy Bypass -File scripts\package.ps1 -Configuration Release  # version from Directory.Build.props
```

`App\AegisWarp.exe` is the single unified executable for every mode:
- No arguments: WinUI 3 Desktop Client
- `--service`: Background Windows Service / supervised user-mode engine
- `--cli <command>`: Command-line control interface
- `--watchdog`: Crash-safe NRPT DNS lock recovery watchdog
- `--restore-internet`: Standalone WFP/NRPT/route/proxy reset
- `--tunnel-worker`: Reserved worker-host scaffold — starts an empty host, carries no traffic (the real data plane is inside `--service`)

See [docs/BUILD.md](docs/BUILD.md), [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/SECURITY.md](docs/SECURITY.md), [docs/OPERATIONS.md](docs/OPERATIONS.md) (service install, kill-switch validation, signing) and [docs/RELEASE_NOTES.md](docs/RELEASE_NOTES.md) for detailed engineering documentation.

---

## AI-Assisted Development

Every action taken by AI agents on this project is recorded in [AI_WORKLOG.md](AI_WORKLOG.md). Each agent reads the rules in [AGENTS.md](AGENTS.md) before starting work, resumes from where the previous session left off, and appends a new entry to the log once its task is finished.
AI-Assisted Development

Every action taken by AI agents on this project is recorded in [AI_WORKLOG.md](AI_WORKLOG.md). Each agent reads the rules in [AGENTS.md](AGENTS.md) before starting work, resumes from where the previous session left off, and appends a new entry to the log once its task is finished.
