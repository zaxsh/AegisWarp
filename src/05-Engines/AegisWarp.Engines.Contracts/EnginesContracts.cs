using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Crypto.Contracts;

namespace AegisWarp.Engines.Contracts;

public enum ConnectionAnomalyKind
{
    None = 0,
    TcpResetInjected = 1,
    TlsHandshakeTimeout = 2,
    DnsPoisonedOrNxDomain = 3,
    SynBlackhole = 4,
    AntiVpnBlockDetected = 5,
    UdpThrottledOrBlocked = 6,
}

public sealed record TunnelEndpoint(
    string IpAddress,
    int Port,
    TransportProtocol Protocol,
    string? ServerPublicKeyBase64 = null,
    string? ObfuscationParametersJson = null);

public sealed record EndpointProbeResult(
    TunnelEndpoint Endpoint,
    double RttMs,
    double JitterMs,
    double PacketLossPercent,
    bool HandshakeSucceeded,
    double CompositeScore);

public sealed record ConnectionAnomalySignal(
    string Domain,
    ConnectionAnomalyKind Kind,
    RoutingEngineKind CurrentEngine,
    DateTime UtcTimestamp);

public sealed record DomainRoutingDecision(
    string Domain,
    RoutingEngineKind Engine,
    string Reason,
    bool IsUserOverride,
    DateTime UtcTimestamp,
    DateTime? ExpiresAtUtc = null);

public interface IDpiPacketEngine
{
    string BackendName { get; }
    bool IsActive { get; }
    Task StartAsync(AegisSettings settings, CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
}

public interface IDpiBypassEngine
{
    bool IsRunning { get; }
    Task StartAsync(AegisSettings settings, CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
}

public interface IAnycastProvisioner
{
    Task<TunnelEndpoint> ProvisionAnonymousEndpointAsync(X25519KeyPair clientKeys, CancellationToken ct = default);
}

public interface IAnycastEndpointProber
{
    Task<IReadOnlyList<EndpointProbeResult>> ProbeAsync(IReadOnlyList<TunnelEndpoint> candidates, CancellationToken ct = default);
}

public interface ITunnelTransport
{
    TransportProtocol Protocol { get; }
    Task ConnectAsync(TunnelEndpoint endpoint, X25519KeyPair clientKeys, TunnelTuningConfig tuning, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default);
}

public interface ITunnelOrchestrator
{
    Task<EndpointProbeResult> ConnectAsync(AegisSettings settings, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default);
}

public interface IDomainRouteCache
{
    Task<DomainRoutingDecision?> GetAsync(string domain, CancellationToken ct = default);
    Task UpsertAsync(DomainRoutingDecision decision, CancellationToken ct = default);
    Task SetUserOverrideAsync(string domain, DomainRouteOverride routeOverride, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);
}

public interface ISmartRoutingEngine
{
    Task<DomainRoutingDecision> EvaluateDomainAsync(string domain, OperatingMode mode, CancellationToken ct = default);
    Task<DomainRoutingDecision> ReportAnomalyAsync(ConnectionAnomalySignal signal, OperatingMode mode, CancellationToken ct = default);
}
