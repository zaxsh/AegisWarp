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
    Task ReapplySideEffectsAsync(CancellationToken ct = default);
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

    // Automatic reconnect bookkeeping. `_connectionDesired` is set by an explicit
    // connect request and cleared by any explicit disconnect/restore, so the retry
    // loop can never resurrect a session the user just closed. `_reconnectAttempt`
    // counts attempts within the current user-initiated connect sequence and is
    // reset by every new explicit connect.
    private bool _connectionDesired;
    private int _reconnectAttempt;
    private const int MaxAutoReconnectAttemptsCeiling = 20;
    private const int MaxAutoReconnectDelaySecondsCeiling = 60;

    // Monotonic counter bumped by every state-mutating operation while the transition
    // gate is held. An operation that releases the gate and then resumes (for example
    // the session re-establishment after a mode switch) re-validates the counter it
    // captured: if another operation landed in the meantime, this one is stale and must
    // not override the newer request.
    private long _operationVersion;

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
            sessionToken = await BeginConnectionCoreAsync(settings, ct);
        }
        finally
        {
            _transitionGate.Release();
        }

        await RunConnectWithAutoReconnectAsync(settings, sessionToken, ct);
    }

    /// <summary>
    /// Performs the gate-held part of a connect request. The caller must hold
    /// <see cref="_transitionGate"/>; it returns the cancellation token that identifies
    /// this session attempt.
    /// </summary>
    private async Task<CancellationToken> BeginConnectionCoreAsync(AegisSettings settings, CancellationToken ct)
    {
        _operationVersion++;

        if (_snapshot.Status != TunnelStatus.Disconnected)
        {
            await DisconnectCoreAsync(keepPermanentKillSwitch: false, ct);
        }

        _settings = settings;
        _keepPermanentKillSwitch = false;
        _connectionDesired = true;
        // NOTE: _reconnectAttempt is intentionally NOT reset here. The auto-reconnect
        // loop reuses this method for every retry and owns the counter; resetting it
        // here would make the attempt limit unreachable.
        _sessionCts?.Cancel();
        _sessionCts?.Dispose();
        _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken sessionToken = _sessionCts.Token;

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
            ReconnectAttempt = _reconnectAttempt,
            ReconnectNextAttemptUtc = null,
        };

        // FireAndApplyAsync publishes Probing; do not publish here as well or
        // stream subscribers would see Probing twice.
        await FireAndApplyAsync(ProtectionTrigger.ConnectRequested, CancellationToken.None);
        return sessionToken;
    }

    /// <summary>
    /// Runs one probe/connect/failover attempt. Returns <c>true</c> only when a protected
    /// session was actually established (Connected, or Degraded because a requested kill
    /// switch could not be enforced without elevation). Caller (the auto-reconnect loop)
    /// treats <c>false</c> as "the attempt failed; retry if desired and allowed".
    /// </summary>
    private async Task<bool> RunConnectionSequenceAsync(AegisSettings settings, CancellationToken sessionToken, CancellationToken ct)
    {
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

                return false;
            }

            await _transitionGate.WaitAsync(sessionToken);
            try
            {
                if (_snapshot.Status != TunnelStatus.Probing)
                {
                    return _snapshot.Status is TunnelStatus.Connected or TunnelStatus.Degraded;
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

                return _snapshot.Status is TunnelStatus.Connected or TunnelStatus.Degraded;
            }

            if (connect.TransportBlocked)
            {
                return await RunFailoverSequenceAsync(settings, probe, sessionToken);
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

            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.Info("FSM", "Connection sequence canceled by disconnect request.");
            return false;
        }
        catch (OperationCanceledException)
        {
            await RequestDisconnectAsync(keepPermanentKillSwitch: false, CancellationToken.None);
            return false;
        }
        catch (Exception ex)
        {
            _logger.Error("FSM", "Unhandled error during connection.", ex);
            await _transitionGate.WaitAsync(CancellationToken.None);
            try
            {
                if (_snapshot.Status != TunnelStatus.Disconnected)
                {
                    try
                    {
                        await _driver.DisconnectAsync(CancellationToken.None);
                    }
                    catch
                    {
                    }

                    ProtectionError errorKind = ex.Message.Contains("WFP", StringComparison.OrdinalIgnoreCase)
                        || ex.Message.Contains("BFE", StringComparison.OrdinalIgnoreCase)
                        ? ProtectionError.FirewallApplyFailed
                        : ProtectionError.Unknown;

                    _snapshot = _snapshot with
                    {
                        Error = errorKind,
                        ErrorMessage = ex.Message,
                        EndpointIp = null,
                        EndpointPort = 0,
                        NegotiatedMtu = 0,
                        LocalProxyPort = 0,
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

            return false;
        }
    }

    /// <summary>
    /// Drives the initial attempt plus the automatic-reconnect retries for a
    /// user-initiated connect. Retries only happen while the user still wants a
    /// connection (<see cref="_connectionDesired"/>, cleared by disconnect/restore) and
    /// the settings allow them. The wait between attempts is a fixed interval and
    /// is cancellable through both the caller's token and the session token, so an
    /// explicit disconnect interrupts a pending retry immediately. A max-attempts
    /// setting of 0 means unlimited retries; a positive value bounds the loop.
    /// </summary>
    private async Task RunConnectWithAutoReconnectAsync(AegisSettings settings, CancellationToken sessionToken, CancellationToken ct)
    {
        // A fresh user-initiated connect sequence always starts with a clean retry budget.
        _reconnectAttempt = 0;

        if (await RunConnectionSequenceAsync(settings, sessionToken, ct))
        {
            // The successful sequence already published Connected with the counter at
            // its pre-reset value (0 on a first-try success, where the snapshot was
            // also reset). Do not publish again just to zero the fields: clients that
            // assert exact transition sequences would see a duplicate Connected.
            _reconnectAttempt = 0;
            _snapshot = _snapshot with { ReconnectAttempt = 0, ReconnectNextAttemptUtc = null };
            return;
        }

        int maxAttempts = Math.Clamp(settings.AutoReconnectMaxAttempts, 0, MaxAutoReconnectAttemptsCeiling);
        int delaySeconds = Math.Clamp(settings.AutoReconnectDelaySeconds, 0, MaxAutoReconnectDelaySecondsCeiling);
        if (!settings.AutoReconnect)
        {
            return;
        }

        while (true)
        {
            // Capture the operation version once, before the first wait. External
            // operations (disconnect, mode switch, restore) bump it and must abort the
            // loop; our own retry attempts also bump it inside BeginConnectionCoreAsync,
            // so each attempt re-captures it after the gate-held revalidation below.
            long observedVersion;
            await _transitionGate.WaitAsync(CancellationToken.None);
            try
            {
                observedVersion = _operationVersion;
                if (!_connectionDesired || _snapshot.Status != TunnelStatus.Disconnected)
                {
                    return;
                }
            }
            finally
            {
                _transitionGate.Release();
            }

            if (ct.IsCancellationRequested || sessionToken.IsCancellationRequested)
            {
                return;
            }

            if (maxAttempts > 0 && _reconnectAttempt >= maxAttempts)
            {
                _logger.Info("FSM", $"Automatic reconnect exhausted after {maxAttempts} attempt(s); remaining disconnected until the next explicit connect.");
                return;
            }

            _reconnectAttempt++;
            TimeSpan delay = TimeSpan.FromSeconds(delaySeconds);
            DateTime? nextAttemptUtc = delay > TimeSpan.Zero ? DateTime.UtcNow.Add(delay) : null;
            if (maxAttempts > 0)
            {
                _logger.Info("FSM", $"Automatic reconnect attempt {_reconnectAttempt}/{maxAttempts} in {delay.TotalSeconds:0.#} s.");
            }
            else
            {
                _logger.Info("FSM", $"Automatic reconnect attempt {_reconnectAttempt} (unlimited) in {delay.TotalSeconds:0.#} s.");
            }

            // Publish the retry counter and countdown so clients (dashboard Network
            // card / CLI) can show attempt # and seconds until the next try.
            await _transitionGate.WaitAsync(CancellationToken.None);
            try
            {
                _snapshot = _snapshot with
                {
                    ReconnectAttempt = _reconnectAttempt,
                    ReconnectNextAttemptUtc = nextAttemptUtc,
                };
                PublishCurrentState();
            }
            finally
            {
                _transitionGate.Release();
            }

            if (delay > TimeSpan.Zero)
            {
                try
                {
                    using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct, sessionToken);
                    await Task.Delay(delay, delayCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            // Clear the countdown without publishing: the retry's own
            // BeginConnectionCoreAsync publishes Probing next (with the countdown
            // already null from the snapshot reset there), so publishing here would
            // only duplicate the previous Disconnected state to stream subscribers.
            await _transitionGate.WaitAsync(CancellationToken.None);
            try
            {
                _snapshot = _snapshot with { ReconnectNextAttemptUtc = null };
            }
            finally
            {
                _transitionGate.Release();
            }

            if (ct.IsCancellationRequested || sessionToken.IsCancellationRequested)
            {
                return;
            }

            // Re-enter the gate: a disconnect or mode change that landed during the wait
            // bumped the operation version (or cleared the desired flag), in which case
            // this stale retry must not start a new probe.
            CancellationToken attemptToken;
            await _transitionGate.WaitAsync(CancellationToken.None);
            try
            {
                if (!_connectionDesired || _operationVersion != observedVersion)
                {
                    return;
                }

                // BeginConnectionCoreAsync replaces _sessionCts (and cancels the previous
                // token), so the retry must continue with the token it returns; reusing
                // the cancelled sessionToken would make the next probe observe a
                // cancelled token and the loop would stop after a single retry.
                attemptToken = await BeginConnectionCoreAsync(settings, CancellationToken.None);
                sessionToken = attemptToken;
            }
            finally
            {
                _transitionGate.Release();
            }

            if (await RunConnectionSequenceAsync(settings, attemptToken, ct))
            {
                // As above: the successful sequence published Connected already; zero
                // the snapshot fields without re-publishing a duplicate Connected.
                _reconnectAttempt = 0;
                _snapshot = _snapshot with { ReconnectAttempt = 0, ReconnectNextAttemptUtc = null };
                return;
            }
        }
    }

    public async Task RequestDisconnectAsync(bool keepPermanentKillSwitch = false, CancellationToken ct = default)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            _operationVersion++;
            // An explicit disconnect cancels any pending automatic-reconnect wait and
            // must never be overridden by a stale retry.
            _connectionDesired = false;
            _reconnectAttempt = 0;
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
        long observedVersion;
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
            observedVersion = ++_operationVersion;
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

        CancellationToken sessionToken;
        await _transitionGate.WaitAsync(CancellationToken.None);
        try
        {
            // The gate was released above, so a disconnect or a newer mode switch could
            // have landed in that window. Honouring the stale request would tear the
            // fresh one down (or reconnect a session the user just closed), so the
            // captured operation version is re-validated before the new session starts.
            if (_operationVersion != observedVersion || _settings.Mode != mode || _snapshot.Mode != mode)
            {
                _logger.Info("FSM", $"Operating mode change to {mode} was superseded by a newer operation; skipping the session re-establishment.");
                return;
            }

            sessionToken = await BeginConnectionCoreAsync(updated, CancellationToken.None);
        }
        finally
        {
            _transitionGate.Release();
        }

        await RunConnectWithAutoReconnectAsync(updated, sessionToken, CancellationToken.None);
    }

    /// <summary>
    /// Re-runs the kernel side effects for the current snapshot without changing any FSM
    /// state. Used when the environment changes underneath an established session (for
    /// example a new network hands out different DNS servers) so the kill switch keeps
    /// permitting the resolvers that are actually in use.
    /// </summary>
    public async Task ReapplySideEffectsAsync(CancellationToken ct = default)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            _operationVersion++;
            await ReapplySideEffectsCoreAsync(ct);
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    private async Task ReapplySideEffectsCoreAsync(CancellationToken ct)
    {
        if (_snapshot.Status is TunnelStatus.Disconnected or TunnelStatus.Disconnecting or TunnelStatus.RecoveryRequired)
        {
            return;
        }

        _snapshot = await _sideEffects.ApplyAsync(_snapshot, _settings, _keepPermanentKillSwitch, ct);
        PublishCurrentState();
    }

    public async Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _transitionGate.WaitAsync(ct);
        try
        {
            _operationVersion++;
            _settings = settings;
            _snapshot = _snapshot with { Mode = settings.Mode };
            await _driver.ApplySettingsAsync(settings, ct);
            if (_snapshot.Status == TunnelStatus.Connected)
            {
                await ReapplySideEffectsCoreAsync(ct);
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
            _operationVersion++;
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
            _operationVersion++;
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
            _operationVersion++;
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
            _operationVersion++;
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
            _operationVersion++;
            // Restore is an explicit "go back to a clean, unprotected state" request:
            // it must cancel any pending automatic-reconnect retry.
            _connectionDesired = false;
            _reconnectAttempt = 0;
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
            _operationVersion++;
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
            ReconnectAttempt = snapshot.ReconnectAttempt,
            ReconnectNextAttemptUtc = snapshot.ReconnectNextAttemptUtc,
        });
    }

    /// <summary>
    /// Runs the backup-transport failover after a transport block. Returns <c>true</c>
    /// when the backup session was established (Connected/Degraded).
    /// </summary>
    private async Task<bool> RunFailoverSequenceAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
    {
        await _transitionGate.WaitAsync(ct);
        try
        {
            if (_snapshot.Status != TunnelStatus.Connecting)
            {
                return _snapshot.Status is TunnelStatus.Connected or TunnelStatus.Degraded;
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
                return _snapshot.Status is TunnelStatus.Connected or TunnelStatus.Degraded;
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
                return _snapshot.Status is TunnelStatus.Connected or TunnelStatus.Degraded;
            }

            _snapshot = _snapshot with
            {
                Error = outcome.Error,
                ErrorMessage = outcome.ErrorMessage,
            };
            await FireAndApplyAsync(ProtectionTrigger.AllTransportsFailed, CancellationToken.None);
            await DisconnectCleanupCoreAsync(CancellationToken.None);
            return false;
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
                ReconnectAttempt = 0,
                ReconnectNextAttemptUtc = null,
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
            ReconnectAttempt = 0,
            ReconnectNextAttemptUtc = null,
        };
        await FireAndApplyAsync(ProtectionTrigger.CleanupCompleted, ct);
    }

    private async Task FireAndApplyAsync(ProtectionTrigger trigger, CancellationToken ct)
    {
        await _fsm.FireAsync(trigger);

        // The side effects may downgrade the snapshot when a requested protection could
        // not be enforced (for example the kill switch needs an elevated Kernel Service);
        // the returned snapshot is adopted instead of silently reporting success.
        _snapshot = await _sideEffects.ApplyAsync(_snapshot, _settings, _keepPermanentKillSwitch, ct);
        PublishCurrentState();
    }

    public void Dispose()
    {
        _sessionCts?.Cancel();
        _sessionCts?.Dispose();
        _transitionGate.Dispose();
    }
}
