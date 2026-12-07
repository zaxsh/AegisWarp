using AegisWarp.Common.Core;

namespace AegisWarp.Service.StateMachine;

public enum ProtectionTrigger
{
    ConnectRequested = 0,
    ProbeSucceeded = 1,
    ProbeFailed = 2,
    TunnelEstablished = 3,
    TransportBlocked = 4,
    RouteDegradedDetected = 5,
    HealthRecovered = 6,
    FailoverTriggered = 7,
    BackupTransportConnected = 8,
    AllTransportsFailed = 9,
    DisconnectRequested = 10,
    CleanupCompleted = 11,
    ConnectionError = 12,
    StaleFirewallDetected = 13,
    NetworkRestored = 14,
}

public sealed record ProtectionSnapshot(
    TunnelStatus Status,
    OperatingMode Mode,
    TransportProtocol ActiveProtocol,
    ProtectionError Error,
    string? ErrorMessage,
    bool NetworkBlocked,
    string? EndpointIp,
    int EndpointPort,
    int NegotiatedMtu,
    int LocalProxyPort = 0,
    int ReconnectAttempt = 0,
    DateTime? ReconnectNextAttemptUtc = null)
{
    public static ProtectionSnapshot Initial { get; } = new(
        TunnelStatus.Disconnected,
        OperatingMode.SmartHybrid,
        TransportProtocol.Auto,
        ProtectionError.None,
        ErrorMessage: null,
        NetworkBlocked: false,
        EndpointIp: null,
        EndpointPort: 0,
        NegotiatedMtu: 0,
        LocalProxyPort: 0);
}
