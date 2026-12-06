using System.Net.NetworkInformation;
using System.ServiceProcess;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.NetworkFilter;
using AegisWarp.OperatingSystems.Contracts;
using Microsoft.Win32;

namespace AegisWarp.Service.StateMachine;

public interface IProtectionStateSideEffects
{
    /// <summary>
    /// Applies the kernel side effects for <paramref name="snapshot"/> and returns the
    /// snapshot the caller should adopt. The returned snapshot differs from the input only
    /// when a requested protection could not be enforced (for example the kill switch was
    /// requested but the process lacks the elevation to program WFP); the caller must not
    /// silently keep reporting a healthy, fully protected session in that case.
    /// </summary>
    Task<ProtectionSnapshot> ApplyAsync(ProtectionSnapshot snapshot, AegisSettings settings, bool keepPermanentKillSwitch, CancellationToken ct);
}

public sealed class ProtectionStateSideEffects(
    IWfpFirewallEngine firewall,
    ISplitTunnelBackend splitTunnel,
    INrptManager nrpt,
    IAegisLogger logger) : IProtectionStateSideEffects, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _appliedFullTunnelLock;

    public async Task<ProtectionSnapshot> ApplyAsync(
        ProtectionSnapshot snapshot,
        AegisSettings settings,
        bool keepPermanentKillSwitch,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(settings);

        bool killSwitchRequested = KillSwitchRequested(snapshot, settings);

        await _gate.WaitAsync(ct);
        try
        {
            ProtectionSnapshot current = snapshot;
            try
            {
                switch (snapshot.Status)
                {
                    case TunnelStatus.Connecting or TunnelStatus.Failover:
                        if (settings.KillSwitch != KillSwitchMode.Off && settings.Mode == OperatingMode.FullAnycastPrivacy)
                        {
                            await ApplyFullTunnelLockAsync(snapshot, settings, ct);
                        }
                        break;

                    case TunnelStatus.Connected:
                        var splitPolicy = new SplitTunnelPolicy(
                            settings.SplitTunnel,
                            settings.SplitTunnelAppPaths,
                            settings.SplitTunnelIps,
                            settings.SplitTunnelDomains);
                        await splitTunnel.ApplyAsync(splitPolicy, tunnelInterfaceId: null, ct);

                        if (settings.Mode == OperatingMode.FullAnycastPrivacy)
                        {
                            // Re-assert the lock on every apply so that enabling,
                            // disabling or switching mode takes effect immediately.
                            if (settings.KillSwitch != KillSwitchMode.Off)
                            {
                                await ApplyFullTunnelLockAsync(snapshot, settings, ct);
                            }
                            else
                            {
                                await firewall.RemoveDynamicFiltersAsync(ct);
                                if (_appliedFullTunnelLock && !keepPermanentKillSwitch)
                                {
                                    // Turning the kill switch off must also drop the permanent
                                    // filters, otherwise the session stays locked out of the
                                    // network with nothing left enforcing the block.
                                    await firewall.RemovePermanentFiltersAsync(ct);
                                    _appliedFullTunnelLock = false;
                                }
                            }

                            if (settings.CustomDnsServers.Count > 0)
                            {
                                await nrpt.ApplyDnsLockAsync(settings.CustomDnsServers, ct);
                            }
                            else
                            {
                                // NRPT entries carry no port, so a catch-all lock at 127.0.0.1
                                // points the OS resolver at :53 where nothing listens (the in-app
                                // DNS proxy binds 127.0.0.1:5354) and breaks all name resolution.
                                // The WFP rules applied above already block DNS leaks.
                                await nrpt.RemoveDnsLockAsync(ct);
                                logger.Info("SideEffects", "Full Tunnel has no custom DNS servers; skipping the NRPT catch-all lock because the in-app DNS proxy listens on 127.0.0.1:5354, not :53.");
                            }
                        }
                        else
                        {
                            await nrpt.RemoveDnsLockAsync(ct);
                            await firewall.RemoveDynamicFiltersAsync(ct);

                            if (_appliedFullTunnelLock && !keepPermanentKillSwitch)
                            {
                                // A previous Full Anycast Privacy session owned permanent WFP
                                // filters. Removing only the dynamic ones left them active, so
                                // every direct connection stayed blocked after the mode switch.
                                await firewall.RemovePermanentFiltersAsync(ct);
                                _appliedFullTunnelLock = false;
                            }
                        }
                        break;

                    case TunnelStatus.Disconnecting or TunnelStatus.Disconnected:
                        await nrpt.RemoveDnsLockAsync(ct);
                        await splitTunnel.ClearAsync(ct);
                        await firewall.RemoveDynamicFiltersAsync(ct);
                        if (!keepPermanentKillSwitch && snapshot.Status == TunnelStatus.Disconnected && !snapshot.NetworkBlocked)
                        {
                            await firewall.RemovePermanentFiltersAsync(ct);
                            _appliedFullTunnelLock = false;
                        }
                        break;

                    case TunnelStatus.RecoveryRequired:
                        logger.Warn("SideEffects", "Stale firewall/DNS state detected; awaiting recovery.");
                        break;
                }
            }
            catch (Exception ex) when (IsElevationRequiredException(ex))
            {
                logger.Warn("SideEffects", $"Kernel WFP/NRPT operation requires elevated Kernel Service ({ex.Message}); continuing in Standalone User Mode.");
                current = ReportUnprotectedKillSwitch(snapshot, killSwitchRequested, ex);
            }

            return current;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ApplyFullTunnelLockAsync(ProtectionSnapshot snapshot, AegisSettings settings, CancellationToken ct)
    {
        string[] endpoints = string.IsNullOrWhiteSpace(snapshot.EndpointIp) ? [] : [snapshot.EndpointIp];
        await firewall.ApplyKillSwitchAsync(
            settings.KillSwitch,
            settings.AllowLanAccess,
            blockOutsideDns: true,
            settings.Ipv6LeakProtection,
            endpoints,
            ResolveTunnelHostPaths(),
            settings.CustomDnsServers,
            ct);
        _appliedFullTunnelLock = true;
    }

    private static bool KillSwitchRequested(ProtectionSnapshot snapshot, AegisSettings settings)
        => settings.Mode == OperatingMode.FullAnycastPrivacy
            && settings.KillSwitch != KillSwitchMode.Off
            && snapshot.Status is TunnelStatus.Connecting
                or TunnelStatus.Failover
                or TunnelStatus.Connected
                or TunnelStatus.Degraded;

    /// <summary>
    /// Turns the silent fail-open into a visible one: a session that asked for a kill switch
    /// it could not enforce must be reported as degraded, not as fully protected.
    /// </summary>
    private static ProtectionSnapshot ReportUnprotectedKillSwitch(ProtectionSnapshot snapshot, bool killSwitchRequested, Exception ex)
    {
        string message = $"Kill switch could not be enforced ({ex.Message}). Traffic is not fully protected.";

        if (!killSwitchRequested)
        {
            return snapshot with { Error = ProtectionError.FirewallApplyFailed, ErrorMessage = message };
        }

        // While the tunnel is still coming up the state machine needs the status to stay
        // Connecting so it can finish the handshake; the Connected apply that follows flips
        // the session to Degraded.
        if (snapshot.Status is not (TunnelStatus.Connected or TunnelStatus.Degraded))
        {
            return snapshot with { Error = ProtectionError.FirewallApplyFailed, ErrorMessage = message };
        }

        return snapshot with
        {
            Status = TunnelStatus.Degraded,
            Error = ProtectionError.FirewallApplyFailed,
            ErrorMessage = message,
        };
    }

    private static string[] ResolveTunnelHostPaths()
    {
        // The in-app privacy proxy (the only working data path) runs in this host,
        // so the kill switch has to let this executable reach the internet.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) && Path.IsPathFullyQualified(processPath) && seen.Add(processPath))
        {
            paths.Add(processPath);
        }

        // If an external virtual tunnel adapter is already Up and carrying default routes,
        // its background Win32 service process also needs egress permission so encapsulated
        // proxy traffic and tunnel DNS can traverse the underlying NIC.
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                if (nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel && (int)nic.NetworkInterfaceType != 53)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(nic.Name))
                {
                    continue;
                }

                string[] candidateServices = [nic.Name, $"WireGuardTunnel${nic.Name}"];
                foreach (string serviceName in candidateServices)
                {
                    try
                    {
                        using var sc = new ServiceController(serviceName);
                        if (sc.Status != ServiceControllerStatus.Running)
                        {
                            continue;
                        }

                        using RegistryKey? svcKey = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}", writable: false);
                        if (svcKey is null)
                        {
                            continue;
                        }

                        if (svcKey.GetValue("Type") is int svcType && (svcType & 0x30) == 0)
                        {
                            continue;
                        }

                        string? rawImagePath = svcKey.GetValue("ImagePath") as string;
                        string? exePath = TryExtractTunnelServiceExecutable(rawImagePath);
                        if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath) && seen.Add(exePath))
                        {
                            paths.Add(exePath);
                        }
                    }
                    catch (Exception)
                    {
                        // Ignore inaccessible or non-existent candidate services.
                    }
                }
            }
        }
        catch (Exception)
        {
            // Ignore network interface enumeration failures.
        }

        return [.. paths];
    }

    internal static string? TryExtractTunnelServiceExecutable(string? rawImagePath)
    {
        if (string.IsNullOrWhiteSpace(rawImagePath))
        {
            return null;
        }

        string expanded = Environment.ExpandEnvironmentVariables(rawImagePath.Trim());
        string candidate;
        if (expanded.StartsWith('"'))
        {
            int closingQuote = expanded.IndexOf('"', 1);
            if (closingQuote <= 1)
            {
                return null;
            }

            candidate = expanded[1..closingQuote].Trim();
        }
        else
        {
            int exeIdx = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                candidate = expanded[..(exeIdx + 4)].Trim();
            }
            else
            {
                int spaceIdx = expanded.IndexOf(' ');
                candidate = (spaceIdx > 0 ? expanded[..spaceIdx] : expanded).Trim();
            }
        }

        if (!Path.IsPathFullyQualified(candidate))
        {
            return null;
        }

        string fileName = Path.GetFileName(candidate);
        if (string.Equals(fileName, "svchost.exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "AegisWarp.exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return candidate;
    }

    private static bool IsElevationRequiredException(Exception ex)
        => ex is UnauthorizedAccessException or System.Security.SecurityException
           || (ex is InvalidOperationException ioe && ioe.Message.Contains("0x00000005", StringComparison.OrdinalIgnoreCase));

    public void Dispose()
        => _gate.Dispose();
}