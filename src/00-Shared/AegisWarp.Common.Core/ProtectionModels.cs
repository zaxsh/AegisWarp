namespace AegisWarp.Common.Core;

public enum OperatingMode
{
    SmartHybrid = 0,
    ZeroVpnIpAccelerator = 1,
    FullAnycastPrivacy = 2,
}

public enum TransportProtocol
{
    Auto = 0,
    DpiBypass = 1,
    WireGuardUdp = 2,
    ObfuscatedUdp = 3,
    MasqueHttp3 = 4,
    StealthTls = 5,
    CustomConfig = 6,
}

public enum TunnelStatus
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

public enum KillSwitchMode
{
    Off = 0,
    Dynamic = 1,
    Permanent = 2,
}

public enum SplitTunnelMode
{
    Disabled = 0,
    Exclude = 1,
    Include = 2,
}

public enum NetShieldLevel
{
    Off = 0,
    MalwareAndPhishing = 1,
    MalwareAdsAndTrackers = 2,
    MalwareAdsTrackersAndAdult = 3,
}

public enum RoutingEngineKind
{
    Direct = 0,
    DpiBypass = 1,
    AnycastTunnel = 2,
    BlockedByNetShield = 3,
}

public enum DomainRouteOverride
{
    Auto = 0,
    Direct = 1,
    DpiBypass = 2,
    AnycastTunnel = 3,
}

public enum ProtectionError
{
    None = 0,
    BaseFilteringEngineUnavailable = 1,
    AdapterInitializationFailed = 2,
    EndpointProbeFailed = 3,
    TransportBlocked = 4,
    DnsConfigurationFailed = 5,
    FirewallApplyFailed = 6,
    UnauthorizedClientProcess = 7,
    StaleNetworkStateDetected = 8,
    Unknown = 99,
}

public readonly record struct NetworkTraffic(ulong BytesDownloaded, ulong BytesUploaded, DateTime UtcTimestamp);

public readonly record struct Result<T>(bool IsSuccess, T? Value, ProtectionError Error, string? ErrorMessage)
{
    public static Result<T> Ok(T value) => new(true, value, ProtectionError.None, null);
    public static Result<T> Fail(ProtectionError error, string message) => new(false, default, error, message);
}
