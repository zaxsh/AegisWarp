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
                        string[] endpoints = string.IsNullOrWhiteSpace(snapshot.EndpointIp) ? [] : [snapshot.EndpointIp];
                        await firewall.ApplyKillSwitchAsync(
                            settings.KillSwitch,
                            settings.AllowLanAccess,
                            blockOutsideDns: true,
                            settings.Ipv6LeakProtection,
                            endpoints,
                            ct);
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
                        IReadOnlyList<string> dnsServers = settings.CustomDnsServers.Count > 0
                            ? settings.CustomDnsServers
                            : ["127.0.0.1"];
                        await nrpt.ApplyDnsLockAsync(dnsServers, ct);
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

    private static bool IsElevationRequiredException(Exception ex)
        => ex is UnauthorizedAccessException or System.Security.SecurityException
           || (ex is InvalidOperationException ioe && ioe.Message.Contains("0x00000005", StringComparison.OrdinalIgnoreCase));
}
