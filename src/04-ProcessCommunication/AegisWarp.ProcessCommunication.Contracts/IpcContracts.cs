using System.ServiceModel;
using ProtoBuf;
using ProtoBuf.Grpc;

namespace AegisWarp.ProcessCommunication.Contracts;

public interface IRetryableEntity
{
    Guid RetryId { get; set; }
}

[ServiceContract]
public interface IServiceController
{
}

[ServiceContract]
public interface IAegisControlService : IServiceController
{
    [OperationContract]
    Task ConnectAsync(ConnectRequestIpcEntity request, CallContext context = default);

    [OperationContract]
    Task DisconnectAsync(DisconnectRequestIpcEntity request, CallContext context = default);

    [OperationContract]
    Task SetOperatingModeAsync(SetOperatingModeRequestIpcEntity request, CallContext context = default);

    [OperationContract]
    Task ApplySettingsAsync(MainSettingsIpcEntity settings, CallContext context = default);

    [OperationContract]
    Task SetDomainOverrideAsync(DomainOverrideRequestIpcEntity request, CallContext context = default);

    [OperationContract]
    Task ClearDomainRouteCacheAsync(CallContext context = default);

    [OperationContract]
    Task UpdateBlocklistsAsync(CallContext context = default);

    [OperationContract]
    Task<NetworkTrafficIpcEntity> GetNetworkTrafficAsync(CallContext context = default);

    [OperationContract]
    Task RepeatStateAsync(CallContext context = default);

    [OperationContract]
    Task RestoreNetworkAsync(RestoreNetworkRequestIpcEntity request, CallContext context = default);
}

[ServiceContract]
public interface IAegisStreamService : IServiceController
{
    [OperationContract]
    IAsyncEnumerable<ProtectionStateIpcEntity> StreamProtectionStateAsync(CallContext context = default);

    [OperationContract]
    IAsyncEnumerable<TelemetryMetricsIpcEntity> StreamTelemetryMetricsAsync(CallContext context = default);

    [OperationContract]
    IAsyncEnumerable<NetShieldStatsIpcEntity> StreamNetShieldStatsAsync(CallContext context = default);

    [OperationContract]
    IAsyncEnumerable<DomainRouteEventIpcEntity> StreamDomainRouteEventsAsync(CallContext context = default);

    [OperationContract]
    IAsyncEnumerable<EndpointProbeSummaryIpcEntity> StreamEndpointProbeResultsAsync(CallContext context = default);
}

[ProtoContract]
public enum OperatingModeIpc
{
    SmartHybrid = 0,
    ZeroVpnIpAccelerator = 1,
    FullAnycastPrivacy = 2,
}

[ProtoContract]
public enum TransportProtocolIpc
{
    Auto = 0,
    DpiBypass = 1,
    WireGuardUdp = 2,
    ObfuscatedUdp = 3,
    MasqueHttp3 = 4,
    StealthTls = 5,
    CustomConfig = 6,
}

[ProtoContract]
public enum TunnelStatusIpc
{
    Disconnected = 0,
    Probing = 1,
    Connecting = 2,
    Connected = 3,
    Degraded = 4,
    Failover = 5,
    Disconnecting = 6,
    RecoveryRequired = 7,
}

[ProtoContract]
public enum KillSwitchModeIpc
{
    Off = 0,
    Dynamic = 1,
    Permanent = 2,
}

[ProtoContract]
public enum SplitTunnelModeIpc
{
    Disabled = 0,
    Exclude = 1,
    Include = 2,
}

[ProtoContract]
public enum RoutingEngineIpc
{
    Direct = 0,
    DpiBypass = 1,
    AnycastTunnel = 2,
    BlockedByNetShield = 3,
}

[ProtoContract]
public enum DomainRouteOverrideIpc
{
    Auto = 0,
    Direct = 1,
    DpiBypass = 2,
    AnycastTunnel = 3,
}

[ProtoContract]
public sealed class ConnectRequestIpcEntity : IRetryableEntity
{
    [ProtoMember(1)] public Guid RetryId { get; set; }
    [ProtoMember(2)] public MainSettingsIpcEntity Settings { get; set; } = new();
    [ProtoMember(3)] public string? CustomTunnelConfig { get; set; }
}

[ProtoContract]
public sealed class DisconnectRequestIpcEntity : IRetryableEntity
{
    [ProtoMember(1)] public Guid RetryId { get; set; }
    [ProtoMember(2)] public bool KeepPermanentKillSwitch { get; set; }
}

[ProtoContract]
public sealed class RestoreNetworkRequestIpcEntity : IRetryableEntity
{
    [ProtoMember(1)] public Guid RetryId { get; set; }
    [ProtoMember(2)] public bool RemovePermanentKillSwitch { get; set; }
}

[ProtoContract]
public sealed class SetOperatingModeRequestIpcEntity
{
    [ProtoMember(1)] public OperatingModeIpc Mode { get; set; }
}

[ProtoContract]
public sealed class MainSettingsIpcEntity
{
    [ProtoMember(1)] public OperatingModeIpc Mode { get; set; }
    [ProtoMember(2)] public TransportProtocolIpc PreferredProtocol { get; set; }
    [ProtoMember(3)] public int NetShieldLevel { get; set; }
    [ProtoMember(4)] public KillSwitchModeIpc KillSwitchMode { get; set; }
    [ProtoMember(5)] public SplitTunnelModeIpc SplitTunnelMode { get; set; }
    [ProtoMember(6)] public string[] SplitTunnelAppPaths { get; set; } = [];
    [ProtoMember(7)] public string[] SplitTunnelIps { get; set; } = [];
    [ProtoMember(8)] public string[] SplitTunnelDomains { get; set; } = [];
    [ProtoMember(9)] public string[] CustomDnsServers { get; set; } = [];
    [ProtoMember(10)] public bool AllowLanAccess { get; set; } = true;
    [ProtoMember(11)] public bool Ipv6LeakProtection { get; set; } = true;
    [ProtoMember(12)] public bool ModerateNat { get; set; } = true;
    [ProtoMember(13)] public bool DisableWeakHostSetting { get; set; } = true;
    [ProtoMember(14)] public bool EnableDpiBypass { get; set; } = true;
    [ProtoMember(15)] public bool AutoReconnect { get; set; } = true;
    [ProtoMember(16)] public int AutoReconnectMaxAttempts { get; set; } = 5;
    [ProtoMember(17)] public int AutoReconnectDelaySeconds { get; set; } = 5;
}

[ProtoContract]
public sealed class DomainOverrideRequestIpcEntity
{
    [ProtoMember(1)] public string Domain { get; set; } = string.Empty;
    [ProtoMember(2)] public DomainRouteOverrideIpc Override { get; set; }
}

[ProtoContract]
public sealed class ProtectionStateIpcEntity
{
    [ProtoMember(1)] public TunnelStatusIpc Status { get; set; }
    [ProtoMember(2)] public OperatingModeIpc Mode { get; set; }
    [ProtoMember(3)] public TransportProtocolIpc ActiveProtocol { get; set; }
    [ProtoMember(4)] public int ErrorCode { get; set; }
    [ProtoMember(5)] public string? ErrorMessage { get; set; }
    [ProtoMember(6)] public bool NetworkBlocked { get; set; }
    [ProtoMember(7)] public string? EndpointIp { get; set; }
    [ProtoMember(8)] public int EndpointPort { get; set; }
    [ProtoMember(9)] public int NegotiatedMtu { get; set; }
    [ProtoMember(10)] public int LocalProxyPort { get; set; }
    [ProtoMember(11)] public int ReconnectAttempt { get; set; }
    [ProtoMember(12)] public DateTime? ReconnectNextAttemptUtc { get; set; }
}

[ProtoContract]
public sealed class NetworkTrafficIpcEntity
{
    [ProtoMember(1)] public ulong BytesDownloaded { get; set; }
    [ProtoMember(2)] public ulong BytesUploaded { get; set; }
    [ProtoMember(3)] public DateTime UtcTimestamp { get; set; }
}

[ProtoContract]
public sealed class TelemetryMetricsIpcEntity
{
    [ProtoMember(1)] public double RttMs { get; set; }
    [ProtoMember(2)] public double JitterMs { get; set; }
    [ProtoMember(3)] public double PacketLossPercent { get; set; }
    [ProtoMember(4)] public ulong RxBytesPerSec { get; set; }
    [ProtoMember(5)] public ulong TxBytesPerSec { get; set; }
    [ProtoMember(6)] public DateTime UtcTimestamp { get; set; }
}

[ProtoContract]
public sealed class NetShieldStatsIpcEntity
{
    [ProtoMember(1)] public long MalwareBlocked { get; set; }
    [ProtoMember(2)] public long AdsBlocked { get; set; }
    [ProtoMember(3)] public long TrackersBlocked { get; set; }
    [ProtoMember(4)] public long AdultBlocked { get; set; }
    [ProtoMember(5)] public string? LastBlockedDomain { get; set; }
    [ProtoMember(6)] public DateTime UtcTimestamp { get; set; }
}

[ProtoContract]
public sealed class DomainRouteEventIpcEntity
{
    [ProtoMember(1)] public string Domain { get; set; } = string.Empty;
    [ProtoMember(2)] public RoutingEngineIpc Engine { get; set; }
    [ProtoMember(3)] public string Reason { get; set; } = string.Empty;
    [ProtoMember(4)] public bool IsUserOverride { get; set; }
    [ProtoMember(5)] public DateTime UtcTimestamp { get; set; }
}

[ProtoContract]
public sealed class EndpointProbeSummaryIpcEntity
{
    [ProtoMember(1)] public string EndpointIp { get; set; } = string.Empty;
    [ProtoMember(2)] public int Port { get; set; }
    [ProtoMember(3)] public TransportProtocolIpc Protocol { get; set; }
    [ProtoMember(4)] public double RttMs { get; set; }
    [ProtoMember(5)] public double PacketLossPercent { get; set; }
    [ProtoMember(6)] public bool HandshakeSucceeded { get; set; }
}
