using System.Diagnostics;
using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegisWarp.Client.Core;

public sealed partial class DashboardViewModel : ViewModelBase,
    IDisposable,
    IEventMessageReceiver<ProtectionStateChangedMessage>,
    IEventMessageReceiver<NetShieldStatsUpdatedMessage>,
    IEventMessageReceiver<EndpointProbeUpdatedMessage>,
    IEventMessageReceiver<NetworkTrafficUpdatedMessage>,
    IEventMessageReceiver<TelemetryMetricsUpdatedMessage>,
    IEventMessageReceiver<WifiStatusUpdatedMessage>,
    IEventMessageReceiver<ServiceConnectionStateChangedMessage>
{
    private readonly IProtectionOrchestrator _orchestrator;
    private readonly IServiceConnectionManager _connectionManager;
    private readonly IUiDispatcher _dispatcher;
    private readonly ConnectionStatisticsTracker _statistics = new();

    private DateTime? _connectedSinceUtc;
    private EndpointProbeUpdatedMessage? _pendingConnectProbe;
    private CancellationTokenSource? _timerCts;

    [ObservableProperty]
    private TunnelStatus _status = TunnelStatus.Disconnected;

    [ObservableProperty]
    private OperatingMode _mode = OperatingMode.SmartHybrid;

    [ObservableProperty]
    private TransportProtocol _activeProtocol = TransportProtocol.Auto;

    [ObservableProperty]
    private bool _networkBlocked;

    [ObservableProperty]
    private bool _serviceConnected;

    [ObservableProperty]
    private bool _isKernelServiceMode;

    [ObservableProperty]
    private string _privilegeModeBadge = "Connecting";

    [ObservableProperty]
    private string _serviceStatusSummary = "Starting...";

    [ObservableProperty]
    private string _statusBadgeText = "DISCONNECTED";

    [ObservableProperty]
    private string _primaryActionText = "Connect";

    [ObservableProperty]
    private string _modeHint = "Native IP for banks & games; tunnel blocked sites";

    [ObservableProperty]
    private string _activeProtocolLabel = "Auto";

    [ObservableProperty]
    private string _endpointSummary = "Ready";

    [ObservableProperty]
    private string _latencyText = "-- ms";

    [ObservableProperty]
    private string _sessionDurationText = "00:00:00";

    [ObservableProperty]
    private string _downloadSpeedText = "0 B/s";

    [ObservableProperty]
    private string _uploadSpeedText = "0 B/s";

    [ObservableProperty]
    private long _netShieldTotalBlocked;

    [ObservableProperty]
    private string _netShieldBreakdown = "0 malware · 0 ads · 0 trackers";

    [ObservableProperty]
    private string _trafficSummary = "↓ 0 B  ↑ 0 B";

    [ObservableProperty]
    private string _totalDownloadText = "↓ 0 B";

    [ObservableProperty]
    private string _totalUploadText = "↑ 0 B";

    [ObservableProperty]
    private string _peakSpeedText = "peak ↓ -- · ↑ --";

    [ObservableProperty]
    private string _pingText = "-- ms";

    [ObservableProperty]
    private string _jitterText = "jitter -- ms";

    [ObservableProperty]
    private string _packetLossText = "loss --";

    [ObservableProperty]
    private string _wifiSecuritySummary = "Checking...";

    [ObservableProperty]
    private string _reconnectStatusText = string.Empty;

    [ObservableProperty]
    private bool _hasReconnectStatus;

    private int _reconnectAttempt;
    private DateTime? _reconnectNextAttemptUtc;

    [ObservableProperty]
    private string _lastFeedbackMessage = string.Empty;

    public DashboardViewModel(
        IProtectionOrchestrator orchestrator,
        IServiceConnectionManager connectionManager,
        IUiDispatcher dispatcher)
    {
        _orchestrator = orchestrator;
        _connectionManager = connectionManager;
        _dispatcher = dispatcher;

        _timerCts = new CancellationTokenSource();
        _ = RunSessionClockLoopAsync(_timerCts.Token);
    }

    public event EventHandler? SparklineUpdated;

    public ReadOnlySpan<double> DownloadHistoryKbps => _statistics.RxHistoryKbps;
    public ReadOnlySpan<double> UploadHistoryKbps => _statistics.TxHistoryKbps;

    public bool IsConnected => Status is TunnelStatus.Connected or TunnelStatus.Degraded;
    public bool CanUpgradeToKernelService => ServiceConnected && !IsKernelServiceMode;
    public bool IsSmartHybridMode => Mode == OperatingMode.SmartHybrid;
    public bool IsZeroVpnIpMode => Mode == OperatingMode.ZeroVpnIpAccelerator;
    public bool IsFullAnycastMode => Mode == OperatingMode.FullAnycastPrivacy;
    public bool HasFeedback => !string.IsNullOrWhiteSpace(LastFeedbackMessage);

    partial void OnLastFeedbackMessageChanged(string value)
        => OnPropertyChanged(nameof(HasFeedback));

    public void Receive(ProtectionStateChangedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            bool wasConnected = IsConnected;
            Status = message.Status;
            Mode = message.Mode;
            ActiveProtocol = message.ActiveProtocol;
            NetworkBlocked = message.NetworkBlocked;
            _reconnectAttempt = message.ReconnectAttempt;
            _reconnectNextAttemptUtc = message.ReconnectNextAttemptUtc;
            RefreshReconnectStatusText(DateTime.UtcNow);

            if (IsConnected && !wasConnected)
            {
                _connectedSinceUtc = DateTime.UtcNow;
                _statistics.Start(_connectedSinceUtc.Value);
                if (_pendingConnectProbe is { HandshakeSucceeded: true, RttMs: > 0 } pending)
                {
                    _statistics.ApplyProbe(pending.RttMs, pending.PacketLossPercent, _connectedSinceUtc.Value);
                }

                _pendingConnectProbe = null;
                ApplyStatistics(_statistics.Snapshot(_connectedSinceUtc.Value));
                SparklineUpdated?.Invoke(this, EventArgs.Empty);
            }
            else if (!IsConnected)
            {
                if (message.Status == TunnelStatus.Disconnected)
                {
                    _pendingConnectProbe = null;
                }

                _connectedSinceUtc = null;
                _statistics.Stop();
                ApplyStatistics(ConnectionStatistics.Empty);
                SessionDurationText = "00:00:00";
                SparklineUpdated?.Invoke(this, EventArgs.Empty);
            }

            StatusBadgeText = message.Status switch
            {
                TunnelStatus.Connected => "PROTECTED",
                TunnelStatus.Probing => "SCANNING",
                TunnelStatus.Connecting => "CONNECTING",
                TunnelStatus.Failover => "FAILOVER",
                TunnelStatus.Degraded => "DEGRADED",
                TunnelStatus.Disconnecting => "DISCONNECTING",
                TunnelStatus.RecoveryRequired => "RECOVERY",
                _ => message.NetworkBlocked ? "LOCKED" : "DISCONNECTED",
            };

            PrimaryActionText = IsConnected ? "Disconnect" : "Connect";
            ModeHint = FormatModeHint(message.Mode);
            ActiveProtocolLabel = message.ActiveProtocol.ToString();
            if (!string.IsNullOrWhiteSpace(message.EndpointIp))
            {
                EndpointSummary = $"{message.EndpointIp}:{message.EndpointPort}";
            }

            NotifyModePropertiesChanged();
            OnPropertyChanged(nameof(IsConnected));

            if (!string.IsNullOrWhiteSpace(message.ErrorMessage)
                && message.Status is TunnelStatus.Disconnected or TunnelStatus.Degraded or TunnelStatus.RecoveryRequired)
            {
                LastFeedbackMessage = message.ErrorMessage;
            }
            else if (message.Status == TunnelStatus.Connected && message.Error == ProtectionError.None)
            {
                LastFeedbackMessage = string.Empty;
            }
        });
    }

    public void Receive(NetShieldStatsUpdatedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            NetShieldTotalBlocked = message.Stats.MalwareBlocked
                                    + message.Stats.AdsBlocked
                                    + message.Stats.TrackersBlocked
                                    + message.Stats.AdultBlocked;
            NetShieldBreakdown = $"{message.Stats.MalwareBlocked} malware · {message.Stats.AdsBlocked} ads · {message.Stats.TrackersBlocked} trackers";
        });
    }

    public void Receive(EndpointProbeUpdatedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            // The live probe is the freshest latency source; route it through the tracker so
            // ping and packet loss share one code path with the slower telemetry samples.
            // Statistics only describe a live tunnel, so a probe that lands while the card
            // reads DISCONNECTED updates the endpoint label but not the counters.
            if (IsConnected)
            {
                ConnectionStatistics snapshot = _statistics.ApplyProbe(
                    message.HandshakeSucceeded ? message.RttMs : 0.0,
                    message.PacketLossPercent,
                    DateTime.UtcNow);

                ApplyStatistics(snapshot);
            }
            else if (Status is TunnelStatus.Probing or TunnelStatus.Connecting)
            {
                _pendingConnectProbe = message;
            }

            EndpointSummary = message.HandshakeSucceeded
                ? $"{message.EndpointIp}:{message.Port} · {message.RttMs:F0} ms"
                : $"{message.EndpointIp}:{message.Port}";
        });
    }

    public void Receive(NetworkTrafficUpdatedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            // Counters only describe the live tunnel: a sample that lands after Disconnect
            // must not resurrect the session totals or start a new timer.
            if (!IsConnected)
            {
                return;
            }

            // Proton-RE reference (07-client-ui, NtTrafficManager/WintunTrafficManager): the
            // service counter is the single source of truth for the session totals. The
            // per-second rate is derived from consecutive samples, smoothed and graphed by
            // the tracker so the UI can never drift away from what the service measured.
            ConnectionStatistics snapshot = _statistics.ApplyCounters(
                message.Traffic.BytesDownloaded,
                message.Traffic.BytesUploaded,
                message.Traffic.UtcTimestamp);

            ApplyStatistics(snapshot);
            SparklineUpdated?.Invoke(this, EventArgs.Empty);
        });
    }

    public void Receive(TelemetryMetricsUpdatedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            // The service re-probes the endpoint every few seconds so the ping, jitter and
            // packet loss stay live. A zero RTT means no live measurement; the tracker turns
            // it into a placeholder instead of showing a fabricated latency. Speeds and
            // totals are owned by the traffic counter samples, not by this stream.
            if (!IsConnected)
            {
                return;
            }

            ConnectionStatistics snapshot = _statistics.ApplyMetrics(
                message.RttMs,
                message.JitterMs,
                message.PacketLossPercent,
                message.UtcTimestamp);

            ApplyStatistics(snapshot);
        });
    }

    public void Receive(WifiStatusUpdatedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            if (!message.Snapshot.IsConnected)
            {
                WifiSecuritySummary = "Ethernet";
                return;
            }

            WifiSecuritySummary = message.Snapshot.IsUnsecured
                ? $"{message.Snapshot.Ssid} (Unsecured)"
                : message.Snapshot.Ssid;
        });
    }

    public void Receive(ServiceConnectionStateChangedMessage message)
    {
        _dispatcher.Enqueue(() =>
        {
            ServiceConnected = message.IsConnected;
            IsKernelServiceMode = message.IsKernelServiceMode;
            ServiceStatusSummary = message.StatusDetail;
            PrivilegeModeBadge = !message.IsConnected
                ? "Offline"
                : message.IsKernelServiceMode
                    ? "Service"
                    : "Standalone";
            OnPropertyChanged(nameof(CanUpgradeToKernelService));
        });
    }

    [RelayCommand]
    public async Task ToggleProtectionAsync()
    {
        try
        {
            await _connectionManager.EnsureConnectedAsync();
            LastFeedbackMessage = string.Empty;
            if (IsConnected || Status is TunnelStatus.Connecting or TunnelStatus.Probing)
            {
                await _orchestrator.DisconnectAsync();
            }
            else
            {
                await _orchestrator.ConnectAsync();
            }
        }
        catch (Exception ex)
        {
            LastFeedbackMessage = ex.Message;
        }
    }

    [RelayCommand]
    public Task SetSmartHybridAsync() => SwitchModeSafeAsync(OperatingMode.SmartHybrid);

    [RelayCommand]
    public Task SetZeroVpnIpAsync() => SwitchModeSafeAsync(OperatingMode.ZeroVpnIpAccelerator);

    [RelayCommand]
    public Task SetFullAnycastAsync() => SwitchModeSafeAsync(OperatingMode.FullAnycastPrivacy);

    [RelayCommand]
    public async Task RestoreInternetAsync()
    {
        try
        {
            await _orchestrator.RestoreNetworkAsync();
            LastFeedbackMessage = "Network restored.";
        }
        catch (Exception ex)
        {
            LastFeedbackMessage = ex.Message;
        }
    }

    [RelayCommand]
    public void InstallKernelService()
    {
        try
        {
            string? scriptPath = FindInstallServiceScript();
            if (scriptPath is null)
            {
                LastFeedbackMessage = "Install-AegisWarpService.ps1 not found.";
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-ExecutionPolicy Bypass -File \"{scriptPath}\" -StartNow",
                Verb = "runas",
                UseShellExecute = true,
            });
            LastFeedbackMessage = "Requested administrator elevation to install service.";
        }
        catch (Exception ex)
        {
            LastFeedbackMessage = $"Service installation failed: {ex.Message}";
        }
    }

    public void Dispose()
    {
        _timerCts?.Cancel();
        _timerCts?.Dispose();
    }

    private async Task SwitchModeSafeAsync(OperatingMode targetMode)
    {
        try
        {
            await _orchestrator.SetOperatingModeAsync(targetMode);
            Mode = targetMode;
            ModeHint = FormatModeHint(targetMode);
            NotifyModePropertiesChanged();
            LastFeedbackMessage = string.Empty;
        }
        catch (Exception ex)
        {
            LastFeedbackMessage = ex.Message;
        }
    }

    private void NotifyModePropertiesChanged()
    {
        OnPropertyChanged(nameof(IsSmartHybridMode));
        OnPropertyChanged(nameof(IsZeroVpnIpMode));
        OnPropertyChanged(nameof(IsFullAnycastMode));
    }

    // Retry summary for the Network card, directly under the Ethernet/Wi-Fi line. The
    // attempt count and the seconds left until the next automatic reconnect come from
    // the service snapshot; the 1 s session-clock tick refreshes the countdown, and
    // the line is hidden whenever no retry is pending (connected, manually
    // disconnected, or auto-reconnect disabled).
    private void RefreshReconnectStatusText(DateTime nowUtc)
    {
        if (_reconnectAttempt <= 0)
        {
            ReconnectStatusText = string.Empty;
            HasReconnectStatus = false;
            return;
        }

        if (_reconnectNextAttemptUtc is { } next)
        {
            double remaining = (next - nowUtc).TotalSeconds;
            int seconds = remaining > 0 ? (int)Math.Ceiling(remaining) : 0;
            ReconnectStatusText = $"Retry #{_reconnectAttempt} · next in {seconds}s";
        }
        else
        {
            ReconnectStatusText = $"Retry #{_reconnectAttempt}";
        }

        HasReconnectStatus = true;
    }

    // Single funnel for every telemetry-driven label, so the dashboard can never show a
    // number that did not come through ConnectionStatisticsTracker.
    private void ApplyStatistics(ConnectionStatistics stats)
    {
        bool hasLatency = stats.RttMs > 0;

        DownloadSpeedText = FormatRate(stats.RxBytesPerSec);
        UploadSpeedText = FormatRate(stats.TxBytesPerSec);
        TotalDownloadText = $"↓ {FormatBytes(stats.SessionRxBytes)}";
        TotalUploadText = $"↑ {FormatBytes(stats.SessionTxBytes)}";
        TrafficSummary = $"{TotalDownloadText}  {TotalUploadText}";
        PeakSpeedText = stats.PeakRxBytesPerSec > 0 || stats.PeakTxBytesPerSec > 0
            ? $"peak ↓ {FormatRate(stats.PeakRxBytesPerSec)} · ↑ {FormatRate(stats.PeakTxBytesPerSec)}"
            : "peak ↓ -- · ↑ --";

        PingText = hasLatency ? $"{stats.RttMs:F0} ms" : "-- ms";
        LatencyText = hasLatency ? $"{stats.RttMs:F1} ms" : "-- ms";
        JitterText = hasLatency ? $"jitter {stats.JitterMs:F1} ms" : "jitter -- ms";
        PacketLossText = hasLatency ? $"loss {stats.PacketLossPercent:F1}%" : "loss --";
    }

    private static string FormatBytes(ulong bytes)
    {
        const double kb = 1024.0;
        const double mb = kb * 1024.0;
        const double gb = mb * 1024.0;
        return bytes >= gb
            ? $"{bytes / gb:F2} GB"
            : bytes >= mb
            ? $"{bytes / mb:F2} MB"
            : bytes >= kb
            ? $"{bytes / kb:F1} KB"
            : $"{bytes} B";
    }

    private async Task RunSessionClockLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                bool hasSessionClock = _connectedSinceUtc.HasValue;
                bool hasRetryCountdown = _reconnectAttempt > 0;
                if (hasSessionClock || hasRetryCountdown)
                {
                    _dispatcher.Enqueue(() =>
                    {
                        DateTime now = DateTime.UtcNow;

                        if (hasRetryCountdown)
                        {
                            RefreshReconnectStatusText(now);
                        }

                        if (!IsConnected || !_connectedSinceUtc.HasValue)
                        {
                            return;
                        }

                        TimeSpan elapsed = now - _connectedSinceUtc.Value;
                        SessionDurationText = elapsed.ToString(@"hh\:mm\:ss");
                        ApplyStatistics(_statistics.Snapshot(now));
                    });
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal static string? FindInstallServiceScript()
    {
        string baseDir = AppContext.BaseDirectory;
        string? parent = Directory.GetParent(baseDir.TrimEnd(Path.DirectorySeparatorChar))?.FullName;
        string[] candidates =
        [
            Path.Combine(baseDir, "scripts", "Install-AegisWarpService.ps1"),
            parent is not null ? Path.Combine(parent, "scripts", "Install-AegisWarpService.ps1") : string.Empty,
        ];
        return candidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
    }

    private static string FormatRate(double bytesPerSec)
    {
        const double kb = 1024.0;
        const double mb = kb * 1024.0;
        return bytesPerSec >= mb
            ? $"{bytesPerSec / mb:F2} MB/s"
            : bytesPerSec >= kb
            ? $"{bytesPerSec / kb:F1} KB/s"
            : $"{bytesPerSec:F0} B/s";
    }

    private static string FormatModeHint(OperatingMode mode) => mode switch
    {
        OperatingMode.SmartHybrid => "Native IP for banks & games; tunnel blocked sites",
        OperatingMode.ZeroVpnIpAccelerator => "Local DPI-bypass & encrypted DNS only",
        OperatingMode.FullAnycastPrivacy => "Route all traffic through Anycast with kill switch",
        _ => mode.ToString(),
    };
}
