# Operations & Release Runbook

This document records how the shipped `App\AegisWarp.exe` is installed, how the Windows service
is recovered, which parts of the kill switch are covered by automated tests, and what must still be
verified by hand with elevation. It reflects the code in this repository, not older designs that
described separate helper executables.

---

## 1. Single Executable, Six Modes

| Mode | Command | Identity | Notes |
|---|---|---|---|
| Desktop | `AegisWarp.exe` | signed-in user | WinUI 3 + tray; applies the HKCU WinINET proxy |
| Service | `AegisWarp.exe --service` | `LocalSystem` | SCM name `AegisWarpService`; owns WFP/NRPT/DNS/tunnel |
| CLI | `AegisWarp.exe --cli <command>` | signed-in user | `--cli --help` lists commands |
| Watchdog | `AegisWarp.exe --watchdog [--pid <pid>] [--force]` | `LocalSystem` | purges AegisWarp NRPT rules |
| Restore | `AegisWarp.exe --restore-internet` | elevated operator | strips WFP/NRPT/routes/proxy |
| Tunnel worker | `AegisWarp.exe --tunnel-worker` | `LocalSystem` | **scaffold only**; empty host, no data plane |

`AegisWarp.exe --help` prints the same table.

---

## 2. Service Registration and SCM Recovery

Install (elevated):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Install-AegisWarpService.ps1 -StartNow
```

The script registers the executable that sits next to it (`$PSScriptRoot\..\App\AegisWarp.exe`),
so the working directory decides whether the repository build or the installed copy is registered.
After `sc.exe create` it reads the SCM registration back and aborts unless the image path is exactly
`"<that exe>" --service`. It also waits for `SERVICE_MARKED_FOR_DELETE` to clear on reinstall.

Recovery policy written by the script:

| SCM setting | Value |
|---|---|
| First failure | restart, 5 000 ms |
| Second failure | restart, 15 000 ms |
| Third failure | restart, 60 000 ms |
| Reset period | 86 400 s |
| Non-crash failures | enabled (`failureflag = 1`) |

Verify (elevated or read-only):

```powershell
Get-Service AegisWarpService | Format-List Name,Status,StartType
sc.exe qc AegisWarpService
sc.exe qfailure AegisWarpService
(Get-CimInstance Win32_Service -Filter "Name='AegisWarpService'").PathName
Get-ScheduledTask -TaskName AegisWarpNrptRecovery | Format-List TaskName,State
```

Expected: `PathName` is the intended `AegisWarp.exe` plus `--service`; `qfailure` lists the three
restart actions; the ONSTART task exists. Note that `sc.exe` output is localized, which is why the
installer verifies the raw `FailureActions` registry block instead of parsing console text.

Failure simulation (lab VM only; intentionally kills the service):

```powershell
$pid = (Get-CimInstance Win32_Service -Filter "Name='AegisWarpService'").ProcessId
taskkill /F /PID $pid
# Expect the SCM to restart the service after 5 s, then 15 s, then 60 s for repeated kills.
```

Uninstall and clean the host:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Uninstall-AegisWarpService.ps1 -RestoreInternet
```

> Not executed as part of the 0.1.3 preparation: service registration, recovery actions and the
> boot task require an elevated prompt. The scripts were syntax-checked, but the live SCM state on
> the development machine was only read, never modified.

---

## 3. Kill Switch and DNS Leak Protection

### 3.1 Automated coverage (no elevation required)

The automated tests exercise the policy layer against recording fakes; they prove the intended
filter graph, not that the kernel accepted it.

| Test | What it proves |
|---|---|
| `WfpKillSwitchAndLeakTests.KillSwitch_FailsSafely_WhenBfeServiceIsStopped` | BFE down ⇒ `InvalidOperationException`, no WFP session created (no silent fail-open) |
| `WfpKillSwitchAndLeakTests.DynamicAndPermanentKillSwitch_UseThreeTierWeightsAndLeakRules` | dynamic `1001` / permanent `1000` / resolver `10` / outside-DNS `8` weights and leak rules |
| `WfpKillSwitchAndLeakTests.ResolverPermits_DoNotOpenNonDnsPortsToResolverAddresses` | resolver permits exist only for TCP/UDP 53, never protocol-any |
| `WfpKillSwitchAndLeakTests.Ipv6LeakProtection_SkipsResolverV6PermitsButKeepsThemWhenDisabled` | no IPv6 resolver permits while IPv6 leak protection is on |
| `WfpKillSwitchAndLeakTests.CustomDnsServers_ArePermittedOnDnsPortUnderKillSwitch` | custom DNS servers are included in the port-53 permits |
| `ProtectionStateMachineTests.KillSwitchWithoutElevation_DoesNotReportAProtectedConnectedSession` | elevation/WFP failure yields `Degraded` + `FirewallApplyFailed`, never a healthy `Connected` |
| `ProtectionStateMachineTests.ModeSwitchAwayFromFullTunnel_ClearsStalePermanentKillSwitchFilters` | leaving Full Anycast Privacy removes permanent filters |
| `ProtectionStateMachineTests.DisablingKillSwitchInFullTunnel_AlsoClearsPermanentFilters` | disabling the kill switch removes permanent filters |
| `ProtectionStateMachineTests.FullTunnelWithCustomDns_PassesCustomServersToKillSwitchPermits` | custom DNS servers reach the kill-switch permits |

`ClientSystemProxyCoordinatorTests` covers the user proxy lifetime separately.

### 3.2 Manual elevated validation (not executed here)

Run from an elevated prompt on a test machine with the service installed and running. These steps
change live WFP/NRPT state; they are deliberately not automated.

1. Confirm prerequisites:
   ```powershell
   Get-Service BFE,AegisWarpService | Format-Table Name,Status
   ```
2. Connect in Full Anycast Privacy with the dynamic kill switch:
   ```powershell
   .\App\AegisWarp.exe --cli connect --mode FullAnycastPrivacy --killswitch Dynamic --timeout 60
   ```
   Expect `State=Connected` and `Error=0`.
3. Dump WFP state and confirm AegisWarp objects exist:
   ```powershell
   netsh wfp show state file="$env:TEMP\aegiswfp.xml"
   Select-String -Path "$env:TEMP\aegiswfp.xml" -Pattern 'AegisWarp' | Select-Object -First 20
   ```
   In the XML, verify the resolver permits are constrained to remote port 53 and protocols TCP/UDP;
   there must be no protocol-any permit for a resolver address.
4. Verify DNS still resolves and direct tunneling is blocked:
   ```powershell
   Resolve-DnsName example.com
   Test-NetConnection 1.1.1.1 -Port 443   # expected to fail while the tunnel lock is active
   ```
5. Enable IPv6 leak protection in the app, reconnect, and re-dump WFP: no IPv6 resolver permit
   (weight 10) may remain.
6. Leave Full mode, then disable the kill switch while still in Full mode:
   ```powershell
   .\App\AegisWarp.exe --cli mode SmartHybrid
   Get-DnsClientNrptPolicy    # AegisWarp_CatchAll must be gone
   ```
   Re-dump WFP and confirm no AegisWarp permanent filters remain; repeat for
   `--cli connect --mode FullAnycastPrivacy --killswitch Off`.
7. Exercise the failure path: run the GUI without the service (standalone user mode). The UI must
   report `Degraded` with `FirewallApplyFailed`, not `Connected`.
8. Restore everything:
   ```powershell
   .\App\AegisWarp.exe --restore-internet
   Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' ProxyEnable,ProxyServer
   ```

Still untested in this repository state: the kernel accepting the filters, the real DNS resolver
permits surviving a live network change, and recovery after a hard power loss. Treat the steps
above as the release gate for those claims.

---

## 4. User Proxy Verification

While a protected session is active, the GUI or `--cli connect` writes
`127.0.0.1:<LocalProxyPort>` into `HKCU\...\Internet Settings` (`ProxyEnable = 1`).
The coordinator reverts it on every non-protected state (`Disconnecting`, `Disconnected`,
`Probing`, `Connecting`, `RecoveryRequired`), on a zero port, on service loss and on shutdown.

```powershell
Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' ProxyEnable,ProxyServer
```

`--keep-system-proxy` opts out of the automatic revert for `--cli connect`; `--no-system-proxy`
skips writing it at all.

### 4.1 Automatic Reconnect (bounded retry)

A user-initiated `connect` that fails (probe, connect, or failover) is retried
automatically — see the settings table in `README.md` and the FSM semantics in
`docs\ARCHITECTURE.md` ADR-003. Quick checklist:

- Defaults: `AutoReconnect=true`, **unlimited** attempts (`AutoReconnectMaxAttempts=0`),
  fixed **15 s** interval (no backoff). CLI: `--no-auto-reconnect`,
  `--auto-reconnect-attempts <0=unlimited|1-20>`, `--auto-reconnect-delay <0-60>`.
- While a retry is pending the Dashboard Network card shows `Retry #N · next in Xs`
  (under the Ethernet/Wi-Fi line, app open only) and `--cli status` prints
  `Reconnect=N RetryIn=Xs`; the countdown is published by the FSM snapshot
  (`ReconnectAttempt` / `ReconnectNextAttemptUtc`).
- Automated coverage (no elevation): `ProtectionStateMachineTests` auto-reconnect tests
  (flaky probe recovers, disabled = single attempt, attempt cap, unlimited-until-connected,
  pending-retry snapshot countdown, disconnect during the wait cancels, no resurrection
  after manual disconnect) plus the settings-mapper round-trip/clamp test and the
  dashboard retry-line test.
- Live verification is **still open**: the retry loop must be exercised with a real drop
  (e.g. kill the endpoint or block the probe path) before it can be called verified.
  A client-process crash is out of scope — `AutoConnectOnLaunch` covers the next launch.

---

## 5. Release Checklist

1. `Directory.Build.props` version (`Version`, `AssemblyVersion`, `FileVersion`) is the intended one.
2. `scripts\build.ps1 -Configuration Release` — zero warnings, zero errors.
3. `scripts\test.ps1 -Configuration Release` — managed, Rust and Go suites green.
4. `scripts\verify-architecture.ps1` — then rebuild Release again.
5. `scripts\package.ps1 -Configuration Release` — the version comes from the props file and the
   script refuses to package if `App\AegisWarp.exe` reports a different `FileVersion`.
6. Record the SHA-256 of the ZIP and of `SHA256SUMS.txt`; publish only after explicit approval.
7. Tag and GitHub release are **not** created by these scripts. Never move an existing tag or
   overwrite release assets.

### Signing status (as of 0.1.3 preparation)

- No code-signing certificate, PFX, password or timestamp configuration exists in the repository.
- `AegisWarp.exe` and the installer assets are currently **unsigned**. Windows SmartScreen will
  warn on first run.
- Required follow-up: acquire an OV or EV code-signing certificate, sign `App\AegisWarp.exe` and
  `AegisWarp-v<version>-Setup.exe` with `signtool sign /fd SHA256 /tr <RFC3161 URL> /td SHA256`,
  timestamp every signature, and verify with `signtool verify /pa /all`. Keep the certificate and
  password outside the repository (CI secret or hardware token).

### Deterministic build readiness

`Directory.Build.props` sets `Deterministic=true`. No `ContinuousIntegrationBuild`, SourceLink or
embedded PDB settings are configured, so rebuilds are reproducible only in the sense of deterministic
compilation, not bit-for-bit reproducible packaging. Do not claim byte-identical artifacts.

---

## 6. Known Limitations

- `--tunnel-worker` is an empty host scaffold; it carries no traffic and is not registered anywhere.
- `aegis_dpi_engine.dll` (Rust) is built and staged but no managed code loads it; DPI bypass is the
  managed `TransparentDpiBypassProxy`.
- `aegis_tunnel_core` (Go) has test coverage only; no C-shared DLL is built and no managed call site exists.
- The running service does not spawn `--watchdog --pid <pid>`; only the ONSTART task runs `--force`.
- `--service` still binds Kestrel to a named pipe with the peer-authorization middleware; the pipe
  ACL remains `S-1-5-11` ReadWrite (see `docs\SECURITY.md`).
