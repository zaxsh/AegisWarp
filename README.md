# AegisWarp

**AegisWarp** is a clean-room, 100% free, accountless, zero-telemetry Windows 10/11 network acceleration, anti-censorship, and local-first privacy suite built on .NET 8 (WinUI 3), native C++20/Win32 (`fwpuclnt`/`iphlpapi`), Rust, and Go.

---

## Key Capabilities (100% Built-In & Free)

- **Zero Accounts, Zero Subscriptions, Zero Telemetry:** No login flows, no paywalls, no analytics SDKs, no crash uploaders, and no persistent traffic logs on disk.
- **3-Engine Adaptive Architecture:**
  1. **Engine A — Residential-IP Preserving DPI-Bypass & Encrypted DNS:** Local DoH/DoQ/DoT resolver with ECH (`HTTPS` Type 65) support, bogon/poisoned-IP filtering, TLS ClientHello SNI splitting, auto-TTL desync, HTTP Host desync, and QUIC Initial padding (`aegis_dpi_engine`).
  2. **Engine B — Free Accountless Anycast & Stealth Tunnels:** WireGuardNT / Wintun over anonymous X25519 DPAPI-sealed provisioning, Obfuscated UDP (AmneziaWG-style), MASQUE HTTP/3, Stealth TLS 1.3 (`uTLS` on TCP/443), and BYO config extensibility (`aegis_tunnel_core`).
  3. **Engine C — Self-Healing Smart Router:** Preserves your native residential IP for sensitive categories (banking, e-government, payment gateways, anti-cheat gaming, streaming) while escalating blocked or throttled routes automatically and offering 1-click **"Site blocked VPN?"** rescue.
- **3-Tier Windows Filtering Platform (WFP) Kill Switch & Split Tunneling:** Dynamic session-scoped (`weight=1001`) and Permanent boot-persistent (`weight=1000`) WFP rules with BFE pre-check, DNS leak blocking (port 53 + NRPT lock), IPv6 leak blocking, LAN exemption, and driverless User-Mode WFP Split Tunneling (`AegisWarp.IPFilter.dll` & `AegisWarp.NetworkUtil.dll`).
- **Local Radix NetShield:** Reversed-label domain suffix Trie (`< 1 ms` lookup across 100k+ domains) blocking malware, phishing, ads, and trackers locally via Hosts and Adblock Plus lists with SHA-256 verification.
- **Crash-Safe Network Recovery:** Unified `App\AegisWarp.exe` supports `--watchdog` (process exit watcher + boot scheduled task) and `--restore-internet` to purge WFP filters, NRPT DNS locks, and persisted routes even after hard crashes.

---

## Operating Modes

1. **Smart Hybrid (Default):** Keeps your native residential IP on clean/sensitive traffic; escalates censored or throttled domains across DPI-Bypass -> Anycast -> Stealth.
2. **Zero-VPN-IP Accelerator:** Local Encrypted DNS + NetShield + DPI-Bypass only (`~0 ms` latency overhead, 100% residential IP).
3. **Full Anycast Privacy:** Full system tunnel through nearest Anycast edge with WFP Kill Switch (tunnel-host + system-resolver permits), IPv6 protection, split-tunnel exclusions, and an NRPT DNS lock that is applied only when custom DNS servers are set.

---

## Quick Start

```powershell
# Build native + managed x64 solution directly into App\AegisWarp.exe (Release)
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# Run full verification suite (.NET xUnit + Rust cargo test + Go vet/test)
powershell -ExecutionPolicy Bypass -File scripts\test.ps1

# Create Release x64 archive + SHA256SUMS.txt in out\package\
powershell -ExecutionPolicy Bypass -File scripts\package.ps1 -Version 0.1.0 -Configuration Release
```

`App\AegisWarp.exe` is the single unified executable for every mode:
- No arguments: WinUI 3 Desktop Client
- `--service`: Background Windows Service / supervised user-mode engine
- `--cli <command>`: Command-line control interface
- `--watchdog`: Crash-safe NRPT DNS lock recovery watchdog
- `--restore-internet`: Standalone WFP/NRPT/route/proxy reset
- `--tunnel-worker`: Standalone tunnel worker mode

See [docs/BUILD.md](docs/BUILD.md), [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), and [docs/SECURITY.md](docs/SECURITY.md) for detailed engineering documentation.

---

## AI-Assisted Development

Every action taken by AI agents on this project is recorded in [AI_WORKLOG.md](AI_WORKLOG.md). Each agent reads the rules in [AGENTS.md](AGENTS.md) before starting work, resumes from where the previous session left off, and appends a new entry to the log once its task is finished.
