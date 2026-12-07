using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.Client.Logic.Contracts;

public sealed record ProtectionStateChangedMessage(
    TunnelStatus Status,
    OperatingMode Mode,
    TransportProtocol ActiveProtocol,
    bool NetworkBlocked,
    string? EndpointIp,
    int EndpointPort,
    int LocalProxyPort = 0,
    ProtectionError Error = ProtectionError.None,
    string? ErrorMessage = null,
    int ReconnectAttempt = 0,
    DateTime? ReconnectNextAttemptUtc = null);

public sealed record DomainRoutedMessage(DomainRoutingDecision Decision);

public sealed record NetShieldStatsUpdatedMessage(NetShieldStats Stats, string? LastBlockedDomain = null);

public sealed record WifiStatusUpdatedMessage(WifiSecuritySnapshot Snapshot);

public sealed record EndpointProbeUpdatedMessage(
    string EndpointIp,
    int Port,
    TransportProtocol Protocol,
    double RttMs,
    double PacketLossPercent,
    bool HandshakeSucceeded);

public sealed record NetworkTrafficUpdatedMessage(NetworkTraffic Traffic);

public sealed record SettingsChangedMessage(AegisSettings Settings);

public sealed record ServiceConnectionStateChangedMessage(bool IsConnected, bool IsKernelServiceMode, string StatusDetail);

public sealed record TelemetryMetricsUpdatedMessage(
    double RttMs,
    double JitterMs,
    double PacketLossPercent,
    ulong RxBytesPerSec,
    ulong TxBytesPerSec,
    DateTime UtcTimestamp);

public interface IUiDispatcher
{
    void Enqueue(Action action);
}

public interface IProtectionServiceGateway
{
    Task ConnectAsync(AegisSettings settings, string? customTunnelConfig = null, CancellationToken ct = default);
    Task DisconnectAsync(bool keepPermanentKillSwitch, CancellationToken ct = default);
    Task SetOperatingModeAsync(OperatingMode mode, CancellationToken ct = default);
    Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default);
    Task SetDomainOverrideAsync(string domain, DomainRouteOverride routeOverride, CancellationToken ct = default);
    Task ClearDomainRouteCacheAsync(CancellationToken ct = default);
    Task UpdateBlocklistsAsync(CancellationToken ct = default);
    Task<NetworkTraffic> GetNetworkTrafficAsync(CancellationToken ct = default);
    Task RestoreNetworkAsync(bool removePermanentKillSwitch, CancellationToken ct = default);
}

public interface IProtectionOrchestrator
{
    TunnelStatus CurrentStatus { get; }
    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task SetOperatingModeAsync(OperatingMode mode, CancellationToken ct = default);
    Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default);
    Task UpdateBlocklistsAsync(CancellationToken ct = default);
    Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default);
    Task RestoreNetworkAsync(CancellationToken ct = default);
}

public interface ISettingsStore
{
    AegisSettings Current { get; }
    Task LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AegisSettings settings, CancellationToken ct = default);
}

public interface IProfilesManager
{
    IReadOnlyList<ConnectionProfile> GetProfiles();
    Task SaveCustomProfileAsync(ConnectionProfile profile, CancellationToken ct = default);
    Task DeleteCustomProfileAsync(string profileId, CancellationToken ct = default);
}

public interface IDomainInspectorService
{
    IReadOnlyList<DomainRoutingDecision> RecentDecisions { get; }
    Task OverrideDomainAsync(string domain, DomainRouteOverride routeOverride, CancellationToken ct = default);
    Task ReportSiteBlockedVpnAsync(string domain, CancellationToken ct = default);
    Task ClearCacheAsync(CancellationToken ct = default);
}

public interface IServiceConnectionManager : IAsyncDisposable
{
    bool IsConnectedToService { get; }
    bool IsKernelServiceMode { get; }
    Task EnsureConnectedAsync(CancellationToken ct = default);
    Task ReconnectAsync(CancellationToken ct = default);
}

public interface IUnsecuredWifiGuard
{
    Task StartMonitoringAsync(CancellationToken ct = default);
    Task StopMonitoringAsync(CancellationToken ct = default);
}
