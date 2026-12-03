using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.Client.Logic;

public sealed class UnsecuredWifiGuard(
    IWifiSecurityMonitor wifiMonitor,
    ISettingsStore settingsStore,
    IProtectionOrchestrator orchestrator,
    IEventMessageSender messageSender,
    IAegisLogger logger) : IUnsecuredWifiGuard, IDisposable
{
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private string? _lastAutoProtectedSsid;

    public Task StartMonitoringAsync(CancellationToken ct = default)
    {
        if (_cts is not null)
        {
            return Task.CompletedTask;
        }

        wifiMonitor.WifiSecurityChanged += OnWifiSecurityChanged;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        EvaluateSnapshot(wifiMonitor.GetCurrentStatus());
        _pollTask = Task.Run(() => PollLoopAsync(_cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopMonitoringAsync(CancellationToken ct = default)
    {
        wifiMonitor.WifiSecurityChanged -= OnWifiSecurityChanged;
        if (_cts is not null)
        {
            _cts.Cancel();
            if (_pollTask is not null)
            {
                try
                {
                    await _pollTask.WaitAsync(TimeSpan.FromSeconds(1), ct);
                }
                catch (Exception)
                {
                }
            }
            _cts.Dispose();
            _cts = null;
            _pollTask = null;
        }
    }

    public void Dispose()
    {
        wifiMonitor.WifiSecurityChanged -= OnWifiSecurityChanged;
        _cts?.Cancel();
        _cts?.Dispose();
    }

    public void EvaluateSnapshot(WifiSecuritySnapshot snapshot)
    {
        messageSender.Send(new WifiStatusUpdatedMessage(snapshot));

        if (!snapshot.IsConnected || !snapshot.IsUnsecured)
        {
            _lastAutoProtectedSsid = null;
            return;
        }

        if (!settingsStore.Current.AutoProtectUnsecuredWifi)
        {
            return;
        }

        if (orchestrator.CurrentStatus is TunnelStatus.Connected or TunnelStatus.Connecting or TunnelStatus.Probing)
        {
            return;
        }

        if (string.Equals(_lastAutoProtectedSsid, snapshot.Ssid, StringComparison.Ordinal))
        {
            return;
        }

        _lastAutoProtectedSsid = snapshot.Ssid;
        logger.Warn("WifiGuard", $"Unsecured Wi-Fi detected (SSID='{snapshot.Ssid}', Auth={snapshot.AuthAlgorithm}). Auto-engaging protection.");
        _ = Task.Run(async () =>
        {
            try
            {
                await orchestrator.ConnectAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.Warn("WifiGuard", $"Auto-protect on unsecured Wi-Fi deferred: {ex.Message}");
            }
        });
    }

    private void OnWifiSecurityChanged(object? sender, WifiSecuritySnapshot snapshot)
        => EvaluateSnapshot(snapshot);

    private async Task PollLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                EvaluateSnapshot(wifiMonitor.GetCurrentStatus());
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
