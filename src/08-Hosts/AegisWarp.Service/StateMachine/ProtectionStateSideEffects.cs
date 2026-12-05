using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.NetworkFilter;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.Service.StateMachine;

public interface IProtectionStateSideEffects
{
    Task ApplyAsync(ProtectionSnapshot snapshot, AegisSettings settings, bool keepPermanentKillSwitch, CancellationToken ct);
}

public sealed class ProtectionStateSideEffects(
    IWfpFirewallEngine firewall,
    ISplitTunnelBackend splitTunnel,
    INrptManager nrpt,
    IAegisLogger logger) : IProtectionStateSideEffects
{
    public async Task ApplyAsync(
        ProtectionSnapshot snapshot,
        AegisSettings settings,
        bool keepPermanentKillSwitch,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(settings);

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
                    }
                    break;

                case TunnelStatus.Disconnecting or TunnelStatus.Disconnected:
                    await nrpt.RemoveDnsLockAsync(ct);
                    await splitTunnel.ClearAsync(ct);
                    await firewall.RemoveDynamicFiltersAsync(ct);
                    if (!keepPermanentKillSwitch && snapshot.Status == TunnelStatus.Disconnected && !snapshot.NetworkBlocked)
                    {
                        await firewall.RemovePermanentFiltersAsync(ct);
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
            ct);
    }

    private static string[] ResolveTunnelHostPaths()
    {
        // The in-app privacy proxy (the only working data path) runs in this host,
        // so the kill switch has to let this executable reach the internet.
        string? processPath = Environment.ProcessPath;
        return string.IsNullOrWhiteSpace(processPath) ? [] : [processPath];
    }

    private static bool IsElevationRequiredException(Exception ex)
        => ex is UnauthorizedAccessException or System.Security.SecurityException
           || (ex is InvalidOperationException ioe && ioe.Message.Contains("0x00000005", StringComparison.OrdinalIgnoreCase));
}
