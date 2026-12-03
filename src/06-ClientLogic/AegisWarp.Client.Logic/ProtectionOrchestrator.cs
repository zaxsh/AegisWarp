using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging.Contracts;

namespace AegisWarp.Client.Logic;

public sealed class ProtectionOrchestrator(
    IProtectionServiceGateway gateway,
    ISettingsStore settingsStore,
    IAegisLogger logger) : IProtectionOrchestrator, IEventMessageReceiver<ProtectionStateChangedMessage>
{
    private volatile TunnelStatus _currentStatus = TunnelStatus.Disconnected;

    public TunnelStatus CurrentStatus => _currentStatus;

    public void Receive(ProtectionStateChangedMessage message)
    {
        _currentStatus = message.Status;
    }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await settingsStore.LoadAsync(ct);
        AegisSettings settings = settingsStore.Current;
        logger.Info("Orchestrator", $"Connecting (Mode={settings.Mode}, Protocol={settings.PreferredProtocol}).");
        await gateway.ConnectAsync(settings, customTunnelConfig: null, ct);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        bool keepPermKs = settingsStore.Current.KillSwitch == KillSwitchMode.Permanent;
        logger.Info("Orchestrator", $"Disconnecting (KeepPermanentKillSwitch={keepPermKs}).");
        await gateway.DisconnectAsync(keepPermKs, ct);
    }

    public async Task SetOperatingModeAsync(OperatingMode mode, CancellationToken ct = default)
    {
        AegisSettings updated = settingsStore.Current with { Mode = mode };
        await settingsStore.SaveAsync(updated, ct);
        await gateway.SetOperatingModeAsync(mode, ct);
    }

    public async Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await settingsStore.SaveAsync(settings, ct);
        await gateway.ApplySettingsAsync(settingsStore.Current, ct);
    }

    public Task UpdateBlocklistsAsync(CancellationToken ct = default)
        => gateway.UpdateBlocklistsAsync(ct);

    public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default)
        => gateway.GetNetworkTrafficAsync(ct);

    public Task RestoreNetworkAsync(CancellationToken ct = default)
        => gateway.RestoreNetworkAsync(removePermanentKillSwitch: true, ct);
}
