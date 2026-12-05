using AegisWarp.Common.Core;

namespace AegisWarp.NetworkFilter;

public enum WfpSessionType
{
    Dynamic = 0,
    Permanent = 1,
}

public enum WfpLayer
{
    AppFlowEstablishedV4 = 0,
    AppFlowEstablishedV6 = 1,
    AppAuthConnectV4 = 2,
    AppAuthConnectV6 = 3,
    BindRedirectV4 = 4,
    BindRedirectV6 = 5,
    AppConnectRedirectV4 = 6,
    AppConnectRedirectV6 = 7,
    OutboundIpPacketV4 = 8,
    AppAuthRecvAcceptV6 = 9,
}

public enum WfpAction
{
    Permit = 0,
    Block = 1,
}

public static class WfpProviderIdentifiers
{
    public static readonly Guid DynamicProviderId = new("4A8D9B7E-6B1C-4D25-9E4C-7C8F1A220101");
    public static readonly Guid DynamicSublayerId = new("4A8D9B7E-6B1C-4D25-9E4C-7C8F1A220102");
    public static readonly Guid PermanentProviderId = new("4A8D9B7E-6B1C-4D25-9E4C-7C8F1A220201");
    public static readonly Guid PermanentSublayerId = new("4A8D9B7E-6B1C-4D25-9E4C-7C8F1A220202");
    public static readonly Guid SplitTunnelProviderId = new("4A8D9B7E-6B1C-4D25-9E4C-7C8F1A220301");
    public static readonly Guid SplitTunnelSublayerId = new("4A8D9B7E-6B1C-4D25-9E4C-7C8F1A220302");

    public const ushort DynamicSublayerWeight = 1001;
    public const ushort PermanentSublayerWeight = 1000;
    public const ushort SplitTunnelSublayerWeight = 10001;
}

public sealed record SplitTunnelPolicy(
    SplitTunnelMode Mode,
    IReadOnlyList<string> ApplicationPaths,
    IReadOnlyList<string> IpOrCidrs,
    IReadOnlyList<string> Domains);

public interface ISplitTunnelBackend
{
    string BackendName { get; }
    bool RequiresKernelDriver { get; }
    Task ApplyAsync(SplitTunnelPolicy policy, string? tunnelInterfaceId, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);
}

public interface IWfpFirewallEngine
{
    Task ApplyKillSwitchAsync(KillSwitchMode mode, bool allowLan, bool blockOutsideDns, bool blockIpv6Leaks, IReadOnlyList<string> permitEndpoints, IReadOnlyList<string> permitApplicationPaths, IReadOnlyList<string> permitDnsServers, CancellationToken ct = default);
    Task RemoveDynamicFiltersAsync(CancellationToken ct = default);
    Task RemovePermanentFiltersAsync(CancellationToken ct = default);
}
