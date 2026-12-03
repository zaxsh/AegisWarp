using AegisWarp.ProcessCommunication.Contracts;

namespace AegisWarp.ProcessCommunication.Service;

public interface IAegisControlHandler
{
    Task ConnectAsync(ConnectRequestIpcEntity request, CancellationToken ct);
    Task DisconnectAsync(DisconnectRequestIpcEntity request, CancellationToken ct);
    Task SetOperatingModeAsync(SetOperatingModeRequestIpcEntity request, CancellationToken ct);
    Task ApplySettingsAsync(MainSettingsIpcEntity settings, CancellationToken ct);
    Task SetDomainOverrideAsync(DomainOverrideRequestIpcEntity request, CancellationToken ct);
    Task ClearDomainRouteCacheAsync(CancellationToken ct);
    Task UpdateBlocklistsAsync(CancellationToken ct);
    Task<NetworkTrafficIpcEntity> GetNetworkTrafficAsync(CancellationToken ct);
    Task RepeatStateAsync(CancellationToken ct);
    Task RestoreNetworkAsync(RestoreNetworkRequestIpcEntity request, CancellationToken ct);
}
