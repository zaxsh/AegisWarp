using AegisWarp.ProcessCommunication.Contracts;
using ProtoBuf.Grpc;

namespace AegisWarp.ProcessCommunication.Service;

public sealed class AegisControlGrpcService(
    IAegisControlHandler handler,
    IControllerRetryManager retryManager) : IAegisControlService
{
    public async Task ConnectAsync(ConnectRequestIpcEntity request, CallContext context = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!retryManager.TryClaim(request.RetryId))
        {
            return;
        }

        await handler.ConnectAsync(request, context.CancellationToken);
    }

    public async Task DisconnectAsync(DisconnectRequestIpcEntity request, CallContext context = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!retryManager.TryClaim(request.RetryId))
        {
            return;
        }

        await handler.DisconnectAsync(request, context.CancellationToken);
    }

    public Task SetOperatingModeAsync(SetOperatingModeRequestIpcEntity request, CallContext context = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return handler.SetOperatingModeAsync(request, context.CancellationToken);
    }

    public Task ApplySettingsAsync(MainSettingsIpcEntity settings, CallContext context = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return handler.ApplySettingsAsync(settings, context.CancellationToken);
    }

    public Task SetDomainOverrideAsync(DomainOverrideRequestIpcEntity request, CallContext context = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return handler.SetDomainOverrideAsync(request, context.CancellationToken);
    }

    public Task ClearDomainRouteCacheAsync(CallContext context = default) =>
        handler.ClearDomainRouteCacheAsync(context.CancellationToken);

    public Task UpdateBlocklistsAsync(CallContext context = default) =>
        handler.UpdateBlocklistsAsync(context.CancellationToken);

    public Task<NetworkTrafficIpcEntity> GetNetworkTrafficAsync(CallContext context = default) =>
        handler.GetNetworkTrafficAsync(context.CancellationToken);

    public Task RepeatStateAsync(CallContext context = default) =>
        handler.RepeatStateAsync(context.CancellationToken);

    public async Task RestoreNetworkAsync(RestoreNetworkRequestIpcEntity request, CallContext context = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!retryManager.TryClaim(request.RetryId))
        {
            return;
        }

        await handler.RestoreNetworkAsync(request, context.CancellationToken);
    }
}
