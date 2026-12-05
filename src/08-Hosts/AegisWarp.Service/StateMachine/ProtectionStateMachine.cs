using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.ProcessCommunication.Service;
using Stateless;

namespace AegisWarp.Service.StateMachine;

public interface IProtectionStateMachine : IDisposable
{
    ProtectionSnapshot CurrentSnapshot { get; }
    AegisSettings CurrentSettings { get; }
    event EventHandler<ProtectionSnapshot>? StateChanged;

    Task RequestConnectAsync(AegisSettings settings, CancellationToken ct = default);
    Task RequestDisconnectAsync(bool keepPermanentKillSwitch = false, CancellationToken ct = default);
    Task SetOperatingModeAsync(OperatingMode mode, CancellationToken ct = default);
    Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default);
    Task ReportDegradedAsync(string? reason = null, CancellationToken ct = default);
    Task ReportHealthRecoveredAsync(CancellationToken ct = default);
    Task TriggerFailoverAsync(CancellationToken ct = default);
    Task ReportStaleFirewallAsync(CancellationToken ct = default);
    Task RestoreNetworkAsync(bool removePermanentKillSwitch = true, CancellationToken ct = default);
    Task<bool> TryFireAsync(ProtectionTrigger trigger, CancellationToken ct = default);
    void PublishCurrentState();
}

public sealed class ProtectionStateMachine : IProtectionStateMachine
{
    private readonly StateMachine<TunnelStatus, ProtectionTrigger> _fsm;
    private readonly SemaphoreSlim _transitionGate = new(1, 1);
    private readonly IProtectionEngineDriver _driver;
    private readonly IProtectionStateSideEffects _sideEffects;
    private readonly BroadcastStreamHub<ProtectionStateIpcEntity> _stateHub;
    private readonly IAegisLogger _logger;

    private CancellationTokenSource? _sessionCts;
    private ProtectionSnapshot _snapshot = ProtectionSnapshot.Initial;
    private AegisSettings _settings = new();
    private EngineProbeOutcome? _lastProbe;
    private bool _keepPermanentKillSwitch;

    public ProtectionStateMachine(
        IProtectionEngineDriver driver,
        IProtectionStateSideEffects sideEffects,
        BroadcastStreamHub<ProtectionStateIpcEntity> stateHub,
        IAegisLogger logger)
    {
        _driver = driver;
        _sideEffects = sideEffects;
        _stateHub = stateHub;
        _logger = logger;

        _fsm = new StateMachine<TunnelStatus, ProtectionTrigger>(
            () => _snapshot.Status,
            status => _snapshot = _snapshot with { Status = status });

        ConfigureStates();
        PublishCurrentState();
    }

    public ProtectionSnapshot CurrentSnapshot => _snapshot;
    public AegisSettings CurrentSettings => _settings;
    public event EventHandler<ProtectionSnapshot>? StateChanged;

    private void ConfigureStates()
    {
        _fsm.Configure(TunnelStatus.Disconnected)
            .Permit(ProtectionTrigger.ConnectRequested, TunnelStatus.Probing)
            .Permit(ProtectionTrigger.StaleFirewallDetected, TunnelStatus.RecoveryRequired);

        _fsm.Configure(TunnelStatus.Probing)
            .Permit(ProtectionTrigger.ProbeSucceeded, TunnelStatus.Connecting)
            .Permit(ProtectionTrigger.ProbeFailed, TunnelStatus.Disconnected)
            .Permit(ProtectionTrigger.ConnectionError, TunnelStatus.Disconnected)
            .Permit(ProtectionTrigger.DisconnectRequested, TunnelStatus.Disconnecting);

        _fsm.Configure(TunnelStatus.Connecting)
            .Permit(ProtectionTrigger.TunnelEstablished, TunnelStatus.Connected)
            .Permit(ProtectionTrigger.TransportBlocked, TunnelStatus.Failover)
            .Permit(ProtectionTrigger.ConnectionError, TunnelStatus.Disconnected)
            .Permit(ProtectionTrigger.DisconnectRequested, TunnelStatus.Disconnecting);

        _fsm.Configure(TunnelStatus.Connected)
            .Permit(ProtectionTrigger.RouteDegradedDetected, TunnelStatus.Degraded)
            .Permit(ProtectionTrigger.DisconnectRequested, TunnelStatus.Disconnecting)
            .Permit(ProtectionTrigger.ConnectionError, TunnelStatus.Disconnected);

        _fsm.Configure(TunnelStatus.Degraded)
            .Permit(ProtectionTrigger.HealthRecovered, TunnelStatus.Connected)
            .Permit(ProtectionTrigger.FailoverTriggered, TunnelStatus.Failover)
            .Permit(ProtectionTrigger.DisconnectRequested, TunnelStatus.Disconnecting)
            .Permit(ProtectionTrigger.ConnectionError, TunnelStatus.Disconnected);

        _fsm.Configure(TunnelStatus.Failover)
            .Permit(ProtectionTrigger.BackupTransportConnected, TunnelStatus.Connected)
            .Permit(ProtectionTrigger.AllTransportsFailed, TunnelStatus.Disconnecting)
            .Permit(ProtectionTrigger.DisconnectRequested, TunnelStatus.Disconnecting)
            .Permit(ProtectionTrigger.ConnectionError, TunnelStatus.Disconnected);

        _fsm.Configure(TunnelStatus.Disconnecting)
            .Permit(ProtectionTrigger.CleanupCompleted, TunnelStatus.Disconnected)
            .Permit(ProtectionTrigger.ConnectionError, TunnelStatus.Disconnected);

        _fsm.Configure(TunnelStatus.RecoveryRequired)
            .Permit(ProtectionTrigger.NetworkRestored, TunnelStatus.Disconnected)
            .Permit(ProtectionTrigger.DisconnectRequested, TunnelStatus.Disconnected);
    }

    public async Task RequestConnectAsync(AegisSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        CancellationToken sessionToken;
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_snapshot.Status != TunnelStatus.Disconnected)
            {
                await DisconnectCoreAsync(keepPermanentKillSwitch: false, ct);
            }

            _settings = settings;
            _keepPermanentKillSwitch = false;
            _sessionCts?.Cancel();
            _sessionCts?.Dispose();
            _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            sessionToken = _sessionCts.Token;

            _snapshot = _snapshot with
            {
                Mode = settings.Mode,
                ActiveProtocol = settings.PreferredProtocol,
                Error = ProtectionError.None,
                ErrorMessage = null,
                NetworkBlocked = settings.KillSwitch == KillSwitchMode.Permanent,
                EndpointIp = null,
                EndpointPort = 0,
                NegotiatedMtu = 0,
                LocalProxyPort = 0,
            };

            await FireAndApplyAsync(ProtectionTrigger.ConnectRequested, CancellationToken.None);
        }
        finally
        {
            _transitionGate.Release();
        }

        try
        {
            EngineProbeOutcome probe = await _driver.ProbeAsync(settings, sessionToken);
            if (!probe.Succeeded)
            {
                await _transitionGate.WaitAsync(CancellationToken.None);
                try
                {
                    if (_snapshot.Status == TunnelStatus.Probing)
                    {
                        _snapshot = _snapshot with
                        {
                            Error = probe.Error,
                            ErrorMessage = probe.ErrorMessage,
                        };
                        await FireAndApplyAsync(ProtectionTrigger.ProbeFailed, CancellationToken.None);
                    }
                }
                finally
                {
                    _transitionGate.Release();
                }

                return;
            }

            await _transitionGate.WaitAsync(sessionToken);
            try
            {
                if (_snapshot.Status != TunnelStatus.Probing)
                {
                    return;
                }

                _lastProbe = probe;
                _snapshot = _snapshot with
                {
                    EndpointIp = probe.EndpointIp,
                    EndpointPort = probe.EndpointPort,
                    ActiveProtocol = probe.SelectedProtocol,
                };
                await FireAndApplyAsync(ProtectionTrigger.ProbeSucceeded, sessionToken);
            }
            finally
            {
                _transitionGate.Release();
            }

            EngineConnectOutcome connect = await _driver.ConnectAsync(settings, probe, sessionToken);
            if (connect.Succeeded)
            {
                await _transitionGate.WaitAsync(sessionToken);
                try
                {
                    if (_snapshot.Status == TunnelStatus.Connecting)
                    {
                        _snapshot = _snapshot with
                        {
                            ActiveProtocol = connect.ActiveProtocol,
                            NegotiatedMtu = connect.NegotiatedMtu,
                            LocalProxyPort = connect.LocalProxyPort,
                            Error = ProtectionError.None,
                            ErrorMessage = null,
                        };
                        await FireAndApplyAsync(ProtectionTrigger.TunnelEstablished, sessionToken);
                    }
                }
                finally
                {
                    _transitionGate.Release();
                }

                return;
            }

            if (connect.TransportBlocked)
            {
                await RunFailoverSequenceAsync(settings, probe, sessionToken);
                return;
            }

            await _transitionGate.WaitAsync(CancellationToken.None);
            try
            {
                if (_snapshot.Status == TunnelStatus.Connecting)
                {
                    _snapshot = _snapshot with
                    {
                        Error = connect.Error,
                        ErrorMessage = connect.ErrorMessage,
                    };
                    await FireAndApplyAsync(ProtectionTrigger.ConnectionError, CancellationToken.None);
                }
            }
            finally
            {
                _transitionGate.Release();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.Info("FSM", "Connection sequence canceled by disconnect request.");
        }
        catch (OperationCanceledException)
        {
            await RequestDisconnectAsync(keepPermanentKillSwitch: false, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.Error("FSM", "Unhandled error during connection.", ex);
            await _transitionGate.WaitAsync(CancellationToken.None);
            try
            {
                if (_snapshot.Status != TunnelStatus.Disconnected)
                {
                    _snapshot = _snapshot with
                    {
                        Error = ProtectionError.Unknown,
                        ErrorMessage = ex.Message,
                    };
                    if (_fsm.CanFire(ProtectionTrigger.ConnectionError))
                    {
                        await FireAndApplyAsync(ProtectionTrigger.ConnectionError, CancellationToken.None);
                    }
                }
            }
            finally
            {
                _transitionGate.Release();
            }
        }
    }

    public async Task RequestDisconnectAsync(bool keepPermanentKillSwitch = false, CancellationToken ct = default)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            await DisconnectCoreAsync(keepPermanentKillSwitch, ct);
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public async Task SetOperatingModeAsync(OperatingMode mode, CancellationToken ct = default)
    {
        AegisSettings updated;
        bool reestablish;
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_settings.Mode == mode && _snapshot.Mode == mode)
            {
                PublishCurrentState();
                return;
            }

            updated = _settings with { Mode = mode };
            _settings = updated;
            _snapshot = _snapshot with { Mode = mode };
            reestablish = _snapshot.Status is TunnelStatus.Connected
                or TunnelStatus.Degraded
                or TunnelStatus.Probing
                or TunnelStatus.Connecting
                or TunnelStatus.Failover;
        }
        finally
        {
            _transitionGate.Release();
        }

        if (!reestablish)
        {
            PublishCurrentState();
            return;
        }

        // A mode change swaps the whole protection path (probe targets, protocol,
        // kill switch, DNS lock). Only relabelling the snapshot left the previous
        // mode's session and side effects in place, which is why "Full Tunnel"
        // appeared to do nothing. Re-establish the session with the new settings.
        _logger.Info("FSM", $"Operating mode changed to {mode}; re-establishing the protection session.");
        await RequestConnectAsync(updated, ct);
    }

    public async Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _transitionGate.WaitAsync(ct);
        try
        {
            _settings = settings;
            _snapshot = _snapshot with { Mode = settings.Mode };
            await _driver.ApplySettingsAsync(settings, ct);
            if (_snapshot.Status == TunnelStatus.Connected)
            {
                await _sideEffects.ApplyAsync(_snapshot, _settings, _keepPermanentKillSwitch, ct);
            }

            PublishCurrentState();
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public async Task ReportDegradedAsync(string? reason = null, CancellationToken ct = default)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_fsm.CanFire(ProtectionTrigger.RouteDegradedDetected))
            {
                _snapshot = _snapshot with { ErrorMessage = reason };
                await FireAndApplyAsync(ProtectionTrigger.RouteDegradedDetected, ct);
            }
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public async Task ReportHealthRecoveredAsync(CancellationToken ct = default)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_fsm.CanFire(ProtectionTrigger.HealthRecovered))
            {
                _snapshot = _snapshot with { Error = ProtectionError.None, ErrorMessage = null };
                await FireAndApplyAsync(ProtectionTrigger.HealthRecovered, ct);
            }
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public async Task TriggerFailoverAsync(CancellationToken ct = default)
    {
        EngineProbeOutcome probe;
        AegisSettings settings;
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (!_fsm.CanFire(ProtectionTrigger.FailoverTriggered))
            {
                return;
            }

            probe = _lastProbe ?? new EngineProbeOutcome(true, "162.159.192.1", 443, _snapshot.ActiveProtocol);
            settings = _settings;
            await FireAndApplyAsync(ProtectionTrigger.FailoverTriggered, ct);
        }
        finally
        {
            _transitionGate.Release();
        }

        EngineConnectOutcome outcome = await _driver.FailoverAsync(settings, probe, ct);
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_snapshot.Status != TunnelStatus.Failover)
            {
                return;
            }

            if (outcome.Succeeded)
            {
                _snapshot = _snapshot with
                {
                    ActiveProtocol = outcome.ActiveProtocol,
                    NegotiatedMtu = outcome.NegotiatedMtu,
                    Error = ProtectionError.None,
                    ErrorMessage = null,
                };
                await FireAndApplyAsync(ProtectionTrigger.BackupTransportConnected, ct);
            }
            else
            {
                _snapshot = _snapshot with
                {
                    Error = outcome.Error,
                    ErrorMessage = outcome.ErrorMessage,
                };
                await FireAndApplyAsync(ProtectionTrigger.AllTransportsFailed, ct);
                await DisconnectCleanupCoreAsync(ct);
            }
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public async Task ReportStaleFirewallAsync(CancellationToken ct = default)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_fsm.CanFire(ProtectionTrigger.StaleFirewallDetected))
            {
                _snapshot = _snapshot with
                {
                    NetworkBlocked = true,
                    Error = ProtectionError.StaleNetworkStateDetected,
                    ErrorMessage = "Stale firewall or NRPT state detected.",
                };
                await FireAndApplyAsync(ProtectionTrigger.StaleFirewallDetected, ct);
            }
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public async Task RestoreNetworkAsync(bool removePermanentKillSwitch = true, CancellationToken ct = default)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_snapshot.Status == TunnelStatus.RecoveryRequired)
            {
                _keepPermanentKillSwitch = !removePermanentKillSwitch;
                _snapshot = _snapshot with
                {
                    NetworkBlocked = !removePermanentKillSwitch && _settings.KillSwitch == KillSwitchMode.Permanent,
                    Error = ProtectionError.None,
                    ErrorMessage = null,
                };
                await FireAndApplyAsync(ProtectionTrigger.NetworkRestored, ct);
                return;
            }

            await DisconnectCoreAsync(keepPermanentKillSwitch: !removePermanentKillSwitch, ct);
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public async Task<bool> TryFireAsync(ProtectionTrigger trigger, CancellationToken ct = default)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (!_fsm.CanFire(trigger))
            {
                return false;
            }

            await FireAndApplyAsync(trigger, ct);
            return true;
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public void PublishCurrentState()
    {
        ProtectionSnapshot snapshot = _snapshot;
        StateChanged?.Invoke(this, snapshot);
        _stateHub.Publish(new ProtectionStateIpcEntity
        {
            Status = (TunnelStatusIpc)snapshot.Status,
            Mode = (OperatingModeIpc)snapshot.Mode,
            ActiveProtocol = (TransportProtocolIpc)snapshot.ActiveProtocol,
            ErrorCode = (int)snapshot.Error,
            ErrorMessage = snapshot.ErrorMessage,
            NetworkBlocked = snapshot.NetworkBlocked,
            EndpointIp = snapshot.EndpointIp,
            EndpointPort = snapshot.EndpointPort,
            NegotiatedMtu = snapshot.NegotiatedMtu,
            LocalProxyPort = snapshot.LocalProxyPort,
        });
    }

    private async Task RunFailoverSequenceAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_snapshot.Status != TunnelStatus.Connecting)
            {
                return;
            }

            await FireAndApplyAsync(ProtectionTrigger.TransportBlocked, ct);
        }
        finally
        {
            _transitionGate.Release();
        }

        EngineConnectOutcome outcome = await _driver.FailoverAsync(settings, probe, ct);
        await _transitionGate.WaitAsync(CancellationToken.None);
        try
        {
            if (_snapshot.Status != TunnelStatus.Failover)
            {
                return;
            }

            if (outcome.Succeeded)
            {
                _snapshot = _snapshot with
                {
                    ActiveProtocol = outcome.ActiveProtocol,
                    NegotiatedMtu = outcome.NegotiatedMtu,
                    Error = ProtectionError.None,
                    ErrorMessage = null,
                };
                await FireAndApplyAsync(ProtectionTrigger.BackupTransportConnected, CancellationToken.None);
            }
            else
            {
                _snapshot = _snapshot with
                {
                    Error = outcome.Error,
                    ErrorMessage = outcome.ErrorMessage,
                };
                await FireAndApplyAsync(ProtectionTrigger.AllTransportsFailed, CancellationToken.None);
                await DisconnectCleanupCoreAsync(CancellationToken.None);
            }
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    private async Task DisconnectCoreAsync(bool keepPermanentKillSwitch, CancellationToken ct)
    {
        _keepPermanentKillSwitch = keepPermanentKillSwitch;
        _sessionCts?.Cancel();

        if (_snapshot.Status == TunnelStatus.Disconnected)
        {
            _snapshot = _snapshot with
            {
                NetworkBlocked = keepPermanentKillSwitch && _settings.KillSwitch == KillSwitchMode.Permanent,
                EndpointIp = null,
                EndpointPort = 0,
                NegotiatedMtu = 0,
                LocalProxyPort = 0,
            };
            await _sideEffects.ApplyAsync(_snapshot, _settings, keepPermanentKillSwitch, ct);
            PublishCurrentState();
            return;
        }

        if (_fsm.CanFire(ProtectionTrigger.DisconnectRequested))
        {
            await FireAndApplyAsync(ProtectionTrigger.DisconnectRequested, ct);
        }

        if (_snapshot.Status == TunnelStatus.Disconnecting)
        {
            await DisconnectCleanupCoreAsync(ct);
        }
    }

    private async Task DisconnectCleanupCoreAsync(CancellationToken ct)
    {
        await _driver.DisconnectAsync(ct);
        _snapshot = _snapshot with
        {
            NetworkBlocked = _keepPermanentKillSwitch && _settings.KillSwitch == KillSwitchMode.Permanent,
            EndpointIp = null,
            EndpointPort = 0,
            NegotiatedMtu = 0,
            LocalProxyPort = 0,
        };
        await FireAndApplyAsync(ProtectionTrigger.CleanupCompleted, ct);
    }

    private async Task FireAndApplyAsync(ProtectionTrigger trigger, CancellationToken ct)
    {
        await _fsm.FireAsync(trigger);
        await _sideEffects.ApplyAsync(_snapshot, _settings, _keepPermanentKillSwitch, ct);
        PublishCurrentState();
    }

    public void Dispose()
    {
        _sessionCts?.Cancel();
        _sessionCts?.Dispose();
        _transitionGate.Dispose();
    }
}
