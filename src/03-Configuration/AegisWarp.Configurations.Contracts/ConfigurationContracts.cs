using AegisWarp.Common.Core;

namespace AegisWarp.Configurations.Contracts;

public sealed record TunnelTuningConfig(
    int MinMtu = 1280,
    int MaxMtu = 1420,
    int UdpSendBufferBytes = 2 * 1024 * 1024,
    int UdpReceiveBufferBytes = 4 * 1024 * 1024,
    int WintunRingBufferBytes = 4 * 1024 * 1024,
    int ProbeTimeoutMs = 2500);

public sealed record AegisSettings
{
    public OperatingMode Mode { get; init; } = OperatingMode.SmartHybrid;
    public TransportProtocol PreferredProtocol { get; init; } = TransportProtocol.Auto;
    public NetShieldLevel NetShield { get; init; } = NetShieldLevel.MalwareAdsAndTrackers;
    public KillSwitchMode KillSwitch { get; init; } = KillSwitchMode.Dynamic;
    public SplitTunnelMode SplitTunnel { get; init; } = SplitTunnelMode.Disabled;
    public IReadOnlyList<string> SplitTunnelAppPaths { get; init; } = [];
    public IReadOnlyList<string> SplitTunnelIps { get; init; } = [];
    public IReadOnlyList<string> SplitTunnelDomains { get; init; } = [];
    public IReadOnlyList<string> CustomDnsServers { get; init; } = [];
    public bool AllowLanAccess { get; init; } = true;
    public bool Ipv6LeakProtection { get; init; } = true;
    public bool ModerateNat { get; init; } = true;
    public bool AutoConnectOnLaunch { get; init; }

    /// <summary>
    /// When enabled, a <i>user-initiated</i> connection that fails (probe/connect/failover)
    /// is retried automatically with exponential backoff instead of staying disconnected.
    /// A manual disconnect always cancels the retry loop. Defaults to enabled.
    /// </summary>
    public bool AutoReconnect { get; init; } = true;

    /// <summary>
    /// Maximum automatic reconnect attempts after a failed connect sequence.
    /// Values are clamped to [0, 20] by the state machine; 0 disables retries entirely.
    /// </summary>
    public int AutoReconnectMaxAttempts { get; init; } = 5;

    /// <summary>
    /// Base delay (seconds) before the first automatic reconnect attempt; subsequent
    /// attempts double the delay up to a 60 second ceiling. Clamped to [0, 60] by the
    /// state machine; 0 means "retry immediately" (used by tests).
    /// </summary>
    public int AutoReconnectDelaySeconds { get; init; } = 5;

    public bool AutoProtectUnsecuredWifi { get; init; } = true;
    public bool DisableWeakHostSetting { get; init; } = true;
    public bool EnableDpiBypass { get; init; } = true;
}

public sealed record ConnectionProfile(
    string Id,
    string Name,
    string Description,
    bool IsBuiltIn,
    AegisSettings Settings);

public sealed record SettingsConflict(string Code, string Title, string Description);

public interface IAegisConfiguration
{
    TunnelTuningConfig TunnelTuning { get; }
    int LocalDnsProxyPort { get; }
    int LocalSmartProxyPort { get; }
    int MaxInMemoryLogEntries { get; }
}

public interface ISettingsConflictResolver
{
    IReadOnlyList<SettingsConflict> DetectConflicts(AegisSettings settings);
    AegisSettings ResolveConflicts(AegisSettings settings);
}
