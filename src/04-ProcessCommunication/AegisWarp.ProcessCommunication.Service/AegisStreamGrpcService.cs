using AegisWarp.ProcessCommunication.Contracts;
using ProtoBuf.Grpc;

namespace AegisWarp.ProcessCommunication.Service;

public sealed class AegisStreamGrpcService(
    BroadcastStreamHub<ProtectionStateIpcEntity> stateHub,
    BroadcastStreamHub<TelemetryMetricsIpcEntity> telemetryHub,
    BroadcastStreamHub<NetShieldStatsIpcEntity> netShieldHub,
    BroadcastStreamHub<DomainRouteEventIpcEntity> domainEventsHub,
    BroadcastStreamHub<EndpointProbeSummaryIpcEntity> probeHub) : IAegisStreamService
{
    public IAsyncEnumerable<ProtectionStateIpcEntity> StreamProtectionStateAsync(CallContext context = default) =>
        stateHub.SubscribeAsync(replayLatest: true, context.CancellationToken);

    public IAsyncEnumerable<TelemetryMetricsIpcEntity> StreamTelemetryMetricsAsync(CallContext context = default) =>
        telemetryHub.SubscribeAsync(replayLatest: true, context.CancellationToken);

    public IAsyncEnumerable<NetShieldStatsIpcEntity> StreamNetShieldStatsAsync(CallContext context = default) =>
        netShieldHub.SubscribeAsync(replayLatest: true, context.CancellationToken);

    public IAsyncEnumerable<DomainRouteEventIpcEntity> StreamDomainRouteEventsAsync(CallContext context = default) =>
        domainEventsHub.SubscribeAsync(replayLatest: false, context.CancellationToken);

    public IAsyncEnumerable<EndpointProbeSummaryIpcEntity> StreamEndpointProbeResultsAsync(CallContext context = default) =>
        probeHub.SubscribeAsync(replayLatest: false, context.CancellationToken);
}
