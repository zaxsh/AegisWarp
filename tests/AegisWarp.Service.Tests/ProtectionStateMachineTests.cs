using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging;
using AegisWarp.Logging.Contracts;
using AegisWarp.NetworkFilter;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.ProcessCommunication.Service;
using AegisWarp.Service.StateMachine;
using Xunit;

namespace AegisWarp.Service.Tests;

public sealed class ProtectionStateMachineTests
{
    private sealed class RecordingFirewall : IWfpFirewallEngine
    {
        public List<string> Calls { get; } = [];
        public List<string> LastApplicationPaths { get; } = [];
        public List<string> LastDnsServers { get; } = [];

        public Task ApplyKillSwitchAsync(
            KillSwitchMode mode,
            bool allowLan,
            bool blockOutsideDns,
            bool blockIpv6Leaks,
            IReadOnlyList<string> permitEndpoints,
            IReadOnlyList<string> permitApplicationPaths,
            IReadOnlyList<string> permitDnsServers,
            CancellationToken ct = default)
        {
            Calls.Add($"ApplyKillSwitch:{mode}");
            LastApplicationPaths.Clear();
            LastApplicationPaths.AddRange(permitApplicationPaths);
            LastDnsServers.Clear();
            LastDnsServers.AddRange(permitDnsServers);
            return Task.CompletedTask;
        }

        public Task RemoveDynamicFiltersAsync(CancellationToken ct = default)
        {
            Calls.Add("RemoveDynamic");
            return Task.CompletedTask;
        }

        public Task RemovePermanentFiltersAsync(CancellationToken ct = default)
        {
            Calls.Add("RemovePermanent");
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingSplitTunnel : ISplitTunnelBackend
    {
        public string BackendName => "TestSplit";
        public bool RequiresKernelDriver => false;
        public List<string> Calls { get; } = [];

        public Task ApplyAsync(SplitTunnelPolicy policy, string? tunnelInterfaceId, CancellationToken ct = default)
        {
            Calls.Add($"ApplySplit:{policy.Mode}");
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken ct = default)
        {
            Calls.Add("ClearSplit");
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingNrpt : INrptManager
    {
        public List<string> Calls { get; } = [];

        public Task ApplyDnsLockAsync(IReadOnlyList<string> dnsServers, CancellationToken ct = default)
        {
            Calls.Add("ApplyNrpt");
            return Task.CompletedTask;
        }

        public Task RemoveDnsLockAsync(CancellationToken ct = default)
        {
            Calls.Add("RemoveNrpt");
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Logger that parks the calling thread inside the mode-switch message, i.e. exactly in
    /// the window where the transition gate has been released but the new session has not
    /// been started yet. Lets a test run another operation in that window deterministically.
    /// </summary>
    private sealed class ModeSwitchWindowLogger : IAegisLogger
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => _entered.Task;
        public int BlockedCalls { get; private set; }

        public void Release() => _release.TrySetResult();

        public void Log(LogLevel level, string category, string message) => BlockIfModeSwitch(category, message);
        public void Info(string category, string message) => BlockIfModeSwitch(category, message);
        public void Warn(string category, string message) { }
        public void Error(string category, string message, Exception? exception = null) { }

        private void BlockIfModeSwitch(string category, string message)
        {
            if (category != "FSM" || !message.Contains("re-establishing", StringComparison.Ordinal))
            {
                return;
            }

            BlockedCalls++;
            _entered.TrySetResult();
            _release.Task.GetAwaiter().GetResult();
        }
    }

    private sealed class ElevationFailingFirewall : IWfpFirewallEngine
    {
        public int ApplyCalls { get; private set; }

        public Task ApplyKillSwitchAsync(
            KillSwitchMode mode,
            bool allowLan,
            bool blockOutsideDns,
            bool blockIpv6Leaks,
            IReadOnlyList<string> permitEndpoints,
            IReadOnlyList<string> permitApplicationPaths,
            IReadOnlyList<string> permitDnsServers,
            CancellationToken ct = default)
        {
            ApplyCalls++;
            throw new UnauthorizedAccessException("Access denied (0x00000005) while opening the WFP session.");
        }

        public Task RemoveDynamicFiltersAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RemovePermanentFiltersAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private static (ProtectionStateMachine Fsm, List<TunnelStatus> Transitions, RecordingFirewall Firewall, RecordingSplitTunnel Split, RecordingNrpt Nrpt)
        CreateFsm(IProtectionEngineDriver? driver = null, IAegisLogger? logger = null)
    {
        var firewall = new RecordingFirewall();
        var split = new RecordingSplitTunnel();
        var nrpt = new RecordingNrpt();
        var ringLogger = new InMemoryRingLogger();
        var effectiveLogger = logger ?? ringLogger;
        var sideEffects = new ProtectionStateSideEffects(firewall, split, nrpt, effectiveLogger);
        var hub = new BroadcastStreamHub<ProtectionStateIpcEntity>();
        var fsm = new ProtectionStateMachine(driver ?? new Phase1SimulatedEngineDriver { StepDelay = TimeSpan.Zero }, sideEffects, hub, effectiveLogger);

        var transitions = new List<TunnelStatus>();
        fsm.StateChanged += (_, snapshot) => transitions.Add(snapshot.Status);
        return (fsm, transitions, firewall, split, nrpt);
    }

    private static ProtectionStateMachine CreateFsmWithFirewall(
        IWfpFirewallEngine firewall,
        IProtectionEngineDriver? driver = null,
        IAegisLogger? logger = null)
    {
        var split = new RecordingSplitTunnel();
        var nrpt = new RecordingNrpt();
        var effectiveLogger = logger ?? new InMemoryRingLogger();
        var sideEffects = new ProtectionStateSideEffects(firewall, split, nrpt, effectiveLogger);
        var hub = new BroadcastStreamHub<ProtectionStateIpcEntity>();
        return new ProtectionStateMachine(driver ?? new Phase1SimulatedEngineDriver { StepDelay = TimeSpan.Zero }, sideEffects, hub, effectiveLogger);
    }

    [Fact]
    public async Task ConnectAndDisconnect_FollowsHappyPathAndAppliesSideEffects()
    {
        var (fsm, transitions, firewall, split, nrpt) = CreateFsm();
        using var _ = fsm;

        var settings = new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Dynamic,
            SplitTunnel = SplitTunnelMode.Exclude,
            CustomDnsServers = ["1.1.1.1"],
        };

        await fsm.RequestConnectAsync(settings);

        Assert.Equal([TunnelStatus.Probing, TunnelStatus.Connecting, TunnelStatus.Connected], transitions);
        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        Assert.Equal(1420, fsm.CurrentSnapshot.NegotiatedMtu);
        Assert.Contains("ApplyKillSwitch:Dynamic", firewall.Calls);
        Assert.NotEmpty(firewall.LastApplicationPaths);
        Assert.Contains("ApplySplit:Exclude", split.Calls);
        Assert.Contains("ApplyNrpt", nrpt.Calls);

        transitions.Clear();
        await fsm.RequestDisconnectAsync();

        Assert.Equal([TunnelStatus.Disconnecting, TunnelStatus.Disconnected], transitions);
        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
        Assert.Contains("RemoveNrpt", nrpt.Calls);
        Assert.Contains("ClearSplit", split.Calls);
        Assert.Contains("RemoveDynamic", firewall.Calls);
    }

    [Fact]
    public async Task ProbeFailure_ReturnsToDisconnectedWithError()
    {
        var driver = new Phase1SimulatedEngineDriver { StepDelay = TimeSpan.Zero, SimulateProbeFailure = true };
        var (fsm, transitions, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        // Automatic reconnect is exercised by its own tests; here retries are disabled so
        // the single-attempt transition sequence can be asserted exactly.
        await fsm.RequestConnectAsync(new AegisSettings { AutoReconnect = false });

        Assert.Equal([TunnelStatus.Probing, TunnelStatus.Disconnected], transitions);
        Assert.Equal(ProtectionError.EndpointProbeFailed, fsm.CurrentSnapshot.Error);
    }

    [Fact]
    public async Task TransportBlocked_AutomaticallyFailsOverToBackupTransport()
    {
        var driver = new Phase1SimulatedEngineDriver
        {
            StepDelay = TimeSpan.Zero,
            SimulatePrimaryTransportBlocked = true,
            SimulateFailoverFailure = false,
        };
        var (fsm, transitions, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings());

        Assert.Equal([TunnelStatus.Probing, TunnelStatus.Connecting, TunnelStatus.Failover, TunnelStatus.Connected], transitions);
        Assert.Equal(TransportProtocol.StealthTls, fsm.CurrentSnapshot.ActiveProtocol);
        Assert.Equal(1280, fsm.CurrentSnapshot.NegotiatedMtu);
    }

    [Fact]
    public async Task ExhaustedFailover_TransitionsToDisconnectingAndDisconnected()
    {
        var driver = new Phase1SimulatedEngineDriver
        {
            StepDelay = TimeSpan.Zero,
            SimulatePrimaryTransportBlocked = true,
            SimulateFailoverFailure = true,
        };
        var (fsm, transitions, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        // Retries disabled: see ProbeFailure_ReturnsToDisconnectedWithError.
        await fsm.RequestConnectAsync(new AegisSettings { AutoReconnect = false });

        Assert.Equal(
            [TunnelStatus.Probing, TunnelStatus.Connecting, TunnelStatus.Failover, TunnelStatus.Disconnecting, TunnelStatus.Disconnected],
            transitions);
        Assert.Equal(ProtectionError.TransportBlocked, fsm.CurrentSnapshot.Error);
    }

    [Fact]
    public async Task DegradedState_CanRecoverOrTriggerFailover()
    {
        var (fsm, transitions, _, _, _) = CreateFsm();
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings());
        transitions.Clear();

        await fsm.ReportDegradedAsync("High jitter");
        Assert.Equal(TunnelStatus.Degraded, fsm.CurrentSnapshot.Status);

        await fsm.ReportHealthRecoveredAsync();
        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);

        await fsm.ReportDegradedAsync("Packet loss spike");
        await fsm.TriggerFailoverAsync();

        Assert.Equal(
            [TunnelStatus.Degraded, TunnelStatus.Connected, TunnelStatus.Degraded, TunnelStatus.Failover, TunnelStatus.Connected],
            transitions);
    }

    [Fact]
    public async Task StaleFirewall_EntersRecoveryRequiredAndRestoresCleanly()
    {
        var (fsm, transitions, firewall, _, _) = CreateFsm();
        using var _ = fsm;

        await fsm.ReportStaleFirewallAsync();
        Assert.Equal(TunnelStatus.RecoveryRequired, fsm.CurrentSnapshot.Status);
        Assert.True(fsm.CurrentSnapshot.NetworkBlocked);

        await fsm.RestoreNetworkAsync(removePermanentKillSwitch: true);
        Assert.Equal([TunnelStatus.RecoveryRequired, TunnelStatus.Disconnected], transitions);
        Assert.False(fsm.CurrentSnapshot.NetworkBlocked);
        Assert.Contains("RemovePermanent", firewall.Calls);
    }

    [Fact]
    public async Task DisconnectDuringSlowProbe_CancelsAndReturnsToDisconnected()
    {
        var driver = new Phase1SimulatedEngineDriver { StepDelay = TimeSpan.FromSeconds(5) };
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        Task connectTask = fsm.RequestConnectAsync(new AegisSettings());
        await Task.Delay(50);
        Assert.Equal(TunnelStatus.Probing, fsm.CurrentSnapshot.Status);

        await fsm.RequestDisconnectAsync();
        await connectTask;

        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
    }

    [Fact]
    public async Task InvalidTrigger_ReturnsFalseWithoutCorruptingState()
    {
        var (fsm, _, _, _, _) = CreateFsm();
        using var _ = fsm;

        bool result = await fsm.TryFireAsync(ProtectionTrigger.TunnelEstablished);
        Assert.False(result);
        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
    }

    [Fact]
    public void ControllerRetryManager_DeduplicatesBoundedGuids()
    {
        var manager = new ControllerRetryManager(capacity: 2);
        Guid g1 = Guid.NewGuid();
        Guid g2 = Guid.NewGuid();
        Guid g3 = Guid.NewGuid();

        Assert.True(manager.TryClaim(Guid.Empty));
        Assert.True(manager.TryClaim(Guid.Empty));
        Assert.True(manager.TryClaim(g1));
        Assert.False(manager.TryClaim(g1));
        Assert.True(manager.TryClaim(g2));
        Assert.True(manager.TryClaim(g3)); // evicts g1
        Assert.True(manager.TryClaim(g1)); // g1 evicted, allowed again
    }

    [Fact]
    public async Task ChangingOperatingModeWhileConnected_ReestablishesSessionAndEngagesModeProtection()
    {
        var (fsm, transitions, firewall, _, nrpt) = CreateFsm();
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.ZeroVpnIpAccelerator,
            KillSwitch = KillSwitchMode.Dynamic,
        });

        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        Assert.DoesNotContain("ApplyKillSwitch:Dynamic", firewall.Calls);

        transitions.Clear();
        await fsm.SetOperatingModeAsync(OperatingMode.FullAnycastPrivacy);

        Assert.Equal(OperatingMode.FullAnycastPrivacy, fsm.CurrentSnapshot.Mode);
        Assert.Equal(OperatingMode.FullAnycastPrivacy, fsm.CurrentSettings.Mode);
        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        Assert.Contains(TunnelStatus.Probing, transitions);
        Assert.Equal(TunnelStatus.Connected, transitions[^1]);
        Assert.Contains("ApplyKillSwitch:Dynamic", firewall.Calls);
        Assert.DoesNotContain("ApplyNrpt", nrpt.Calls);
    }

    [Fact]
    public async Task FullTunnelWithoutCustomDns_SkipsDeadLoopbackNrptLock()
    {
        var (fsm, _, _, _, nrpt) = CreateFsm();
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Dynamic,
        });

        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        Assert.DoesNotContain("ApplyNrpt", nrpt.Calls);
    }

    [Fact]
    public async Task FullTunnelWithCustomDns_PassesCustomServersToKillSwitchPermits()
    {
        var (fsm, _, firewall, _, _) = CreateFsm();
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Dynamic,
            CustomDnsServers = ["1.1.1.1", "2606:4700:4700::1111"],
        });

        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        Assert.Contains("ApplyKillSwitch:Dynamic", firewall.Calls);
        Assert.Equal(["1.1.1.1", "2606:4700:4700::1111"], firewall.LastDnsServers);
    }

    [Fact]
    public async Task ModeSwitchAwayFromFullTunnel_ClearsStalePermanentKillSwitchFilters()
    {
        var (fsm, _, firewall, _, _) = CreateFsm();
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Permanent,
        });

        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        Assert.Contains("ApplyKillSwitch:Permanent", firewall.Calls);
        firewall.Calls.Clear();

        // Switching the mode (through the settings path, which keeps the session up) used to
        // remove only the dynamic filters, so the permanent ones kept blocking every direct
        // connection for the rest of the session.
        await fsm.ApplySettingsAsync(new AegisSettings
        {
            Mode = OperatingMode.ZeroVpnIpAccelerator,
            KillSwitch = KillSwitchMode.Permanent,
        });

        Assert.Equal(OperatingMode.ZeroVpnIpAccelerator, fsm.CurrentSnapshot.Mode);
        Assert.Contains("RemoveDynamic", firewall.Calls);
        Assert.Contains("RemovePermanent", firewall.Calls);
    }

    [Fact]
    public async Task DisablingKillSwitchInFullTunnel_AlsoClearsPermanentFilters()
    {
        var (fsm, _, firewall, _, _) = CreateFsm();
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Permanent,
        });

        firewall.Calls.Clear();
        await fsm.ApplySettingsAsync(new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Off,
        });

        Assert.Contains("RemoveDynamic", firewall.Calls);
        Assert.Contains("RemovePermanent", firewall.Calls);
    }

    [Fact]
    public async Task KillSwitchWithoutElevation_DoesNotReportAProtectedConnectedSession()
    {
        using var fsm = CreateFsmWithFirewall(new ElevationFailingFirewall());

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Dynamic,
        });

        // The silent fail-open used to leave this reporting Connected with the kill switch on.
        Assert.Equal(TunnelStatus.Degraded, fsm.CurrentSnapshot.Status);
        Assert.Equal(ProtectionError.FirewallApplyFailed, fsm.CurrentSnapshot.Error);
        Assert.Contains("could not be enforced", fsm.CurrentSnapshot.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModeSwitchWithoutKillSwitch_StaysConnectedWhenElevationIsMissing()
    {
        using var fsm = CreateFsmWithFirewall(new ElevationFailingFirewall());

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.SmartHybrid,
            KillSwitch = KillSwitchMode.Off,
        });

        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
    }

    [Fact]
    public async Task DisconnectArrivingDuringModeSwitch_IsNotOverriddenByStaleReconnect()
    {
        var windowLogger = new ModeSwitchWindowLogger();
        var (fsm, _, _, _, _) = CreateFsm(logger: windowLogger);
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.ZeroVpnIpAccelerator,
            KillSwitch = KillSwitchMode.Dynamic,
        });
        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);

        // The state machine releases the transition gate after deciding to re-establish the
        // session and parks inside this log call, i.e. exactly in the race window.
        Task modeSwitch = Task.Run(() => fsm.SetOperatingModeAsync(OperatingMode.FullAnycastPrivacy));
        await windowLogger.Entered;

        await fsm.RequestDisconnectAsync();
        windowLogger.Release();

        await modeSwitch;

        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
        Assert.Equal(1, windowLogger.BlockedCalls);
    }

    [Fact]
    public async Task ReapplySideEffects_RerunsProtectionForEstablishedSessions()
    {
        var (fsm, _, firewall, _, _) = CreateFsm();
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Dynamic,
            CustomDnsServers = ["1.1.1.1"],
        });

        firewall.Calls.Clear();
        await fsm.ReapplySideEffectsAsync();

        Assert.Contains("ApplyKillSwitch:Dynamic", firewall.Calls);
        Assert.Equal(["1.1.1.1"], firewall.LastDnsServers);
        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
    }

    [Fact]
    public async Task ReapplySideEffects_IsIgnoredWhileDisconnected()
    {
        var (fsm, _, firewall, _, _) = CreateFsm();
        using var _ = fsm;

        await fsm.ReapplySideEffectsAsync();

        Assert.Empty(firewall.Calls);
        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
    }

    private sealed class RecordingApplyDriver : IProtectionEngineDriver
    {
        public AegisSettings? LastAppliedSettings { get; private set; }

        public Task<EngineProbeOutcome> ProbeAsync(AegisSettings settings, CancellationToken ct)
            => Task.FromResult(new EngineProbeOutcome(true, "127.0.0.1", 5354, TransportProtocol.DpiBypass));

        public Task<EngineConnectOutcome> ConnectAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
            => Task.FromResult(new EngineConnectOutcome(true, false, TransportProtocol.DpiBypass, 1420, LocalProxyPort: 10808));

        public Task<EngineConnectOutcome> FailoverAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
            => Task.FromResult(new EngineConnectOutcome(true, false, TransportProtocol.StealthTls, 1280));

        public Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct)
        {
            LastAppliedSettings = settings;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken ct) => Task.CompletedTask;

        public NetworkTraffic GetCurrentTraffic() => new(0, 0, DateTime.UtcNow);
    }

    private sealed class NonElevationWfpFailingFirewall : IWfpFirewallEngine
    {
        public Task ApplyKillSwitchAsync(
            KillSwitchMode mode,
            bool allowLan,
            bool blockOutsideDns,
            bool blockIpv6Leaks,
            IReadOnlyList<string> permitEndpoints,
            IReadOnlyList<string> permitApplicationPaths,
            IReadOnlyList<string> permitDnsServers,
            CancellationToken ct = default)
            => throw new InvalidOperationException("WFP operation 'DestroySublayerFilters' failed with Win32 status 0x80320004.");

        public Task RemoveDynamicFiltersAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RemovePermanentFiltersAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class TrackingDisconnectDriver : IProtectionEngineDriver
    {
        public int DisconnectCalls { get; private set; }

        public Task<EngineProbeOutcome> ProbeAsync(AegisSettings settings, CancellationToken ct)
            => Task.FromResult(new EngineProbeOutcome(true, "162.159.193.1", 2408, TransportProtocol.WireGuardUdp));

        public Task<EngineConnectOutcome> ConnectAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
            => Task.FromResult(new EngineConnectOutcome(true, false, TransportProtocol.WireGuardUdp, 1420, LocalProxyPort: 10808));

        public Task<EngineConnectOutcome> FailoverAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
            => Task.FromResult(new EngineConnectOutcome(true, false, TransportProtocol.StealthTls, 1280));

        public Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct) => Task.CompletedTask;

        public Task DisconnectAsync(CancellationToken ct)
        {
            DisconnectCalls++;
            return Task.CompletedTask;
        }

        public NetworkTraffic GetCurrentTraffic() => new(0, 0, DateTime.UtcNow);
    }

    /// <summary>
    /// Driver whose probe fails a configurable number of times before succeeding, used to
    /// prove the automatic-reconnect loop retries a failed user-initiated connect.
    /// </summary>
    private sealed class FlakyProbeDriver : IProtectionEngineDriver
    {
        public int ProbeCalls { get; private set; }
        public int FailuresBeforeSuccess { get; set; }

        public Task<EngineProbeOutcome> ProbeAsync(AegisSettings settings, CancellationToken ct)
        {
            ProbeCalls++;
            if (ProbeCalls <= FailuresBeforeSuccess)
            {
                return Task.FromResult(new EngineProbeOutcome(
                    Succeeded: false,
                    EndpointIp: string.Empty,
                    EndpointPort: 0,
                    SelectedProtocol: settings.PreferredProtocol,
                    Error: ProtectionError.EndpointProbeFailed,
                    ErrorMessage: "Simulated transient probe failure."));
            }

            return Task.FromResult(new EngineProbeOutcome(
                Succeeded: true,
                EndpointIp: "162.159.192.1",
                EndpointPort: 2408,
                SelectedProtocol: TransportProtocol.WireGuardUdp));
        }

        public Task<EngineConnectOutcome> ConnectAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
            => Task.FromResult(new EngineConnectOutcome(true, false, TransportProtocol.WireGuardUdp, 1420, LocalProxyPort: 10808));

        public Task<EngineConnectOutcome> FailoverAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
            => Task.FromResult(new EngineConnectOutcome(true, false, TransportProtocol.StealthTls, 1280));

        public Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct) => Task.CompletedTask;

        public Task DisconnectAsync(CancellationToken ct) => Task.CompletedTask;

        public NetworkTraffic GetCurrentTraffic() => new(0, 0, DateTime.UtcNow);
    }

    private static AegisSettings ReconnectTestSettings(bool autoReconnect = true, int maxAttempts = 5, int delaySeconds = 0) => new()
    {
        Mode = OperatingMode.SmartHybrid,
        AutoReconnect = autoReconnect,
        AutoReconnectMaxAttempts = maxAttempts,
        AutoReconnectDelaySeconds = delaySeconds,
    };

    [Fact]
    public async Task AutoReconnect_RetriesAfterFailedProbeUntilConnected()
    {
        var driver = new FlakyProbeDriver { FailuresBeforeSuccess = 2 };
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        await fsm.RequestConnectAsync(ReconnectTestSettings());

        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        Assert.Equal(3, driver.ProbeCalls);
    }

    [Fact]
    public async Task AutoReconnectDisabled_DoesNotRetryAfterFailedProbe()
    {
        var driver = new FlakyProbeDriver { FailuresBeforeSuccess = 2 };
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        await fsm.RequestConnectAsync(ReconnectTestSettings(autoReconnect: false));

        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
        Assert.Equal(1, driver.ProbeCalls);
    }

    [Fact]
    public async Task AutoReconnect_StopsAfterMaxAttempts()
    {
        var driver = new FlakyProbeDriver { FailuresBeforeSuccess = int.MaxValue };
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        await fsm.RequestConnectAsync(ReconnectTestSettings(maxAttempts: 3));

        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
        Assert.Equal(4, driver.ProbeCalls); // initial attempt + 3 retries
    }

    [Fact]
    public async Task AutoReconnect_PendingRetryIsCancelledByExplicitDisconnect()
    {
        var driver = new FlakyProbeDriver { FailuresBeforeSuccess = int.MaxValue };
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        // A long retry delay gives the disconnect a deterministic window to land in:
        // the first attempt fails, the FSM waits 60 s before retrying, and the explicit
        // disconnect must cancel that wait instead of letting the retry fire later.
        Task connectTask = fsm.RequestConnectAsync(ReconnectTestSettings(maxAttempts: 5, delaySeconds: 60));
        await Task.Delay(200);

        await fsm.RequestDisconnectAsync();
        await connectTask;

        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
        Assert.Equal(1, driver.ProbeCalls);
    }

    [Fact]
    public async Task AutoReconnect_ZeroMaxAttempts_RetriesUntilConnected()
    {
        // 0 means unlimited: with delay 0 the loop keeps trying (no budget exhaustion)
        // until the driver finally connects.
        var driver = new FlakyProbeDriver { FailuresBeforeSuccess = 8 };
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        await fsm.RequestConnectAsync(ReconnectTestSettings(maxAttempts: 0));

        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        Assert.Equal(9, driver.ProbeCalls); // initial attempt + 8 retries
        Assert.Equal(0, fsm.CurrentSnapshot.ReconnectAttempt);
        Assert.Null(fsm.CurrentSnapshot.ReconnectNextAttemptUtc);
    }

    [Fact]
    public async Task AutoReconnect_PendingRetryPublishesCountdownToSnapshot()
    {
        var driver = new FlakyProbeDriver { FailuresBeforeSuccess = 1 };
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        Task connectTask = fsm.RequestConnectAsync(ReconnectTestSettings(maxAttempts: 0, delaySeconds: 60));

        // Poll for the published retry state: attempt #1 and a next-attempt time
        // roughly one fixed delay (60 s in the test) ahead.
        ProtectionSnapshot? pending = null;
        for (int i = 0; i < 50 && pending is null; i++)
        {
            ProtectionSnapshot current = fsm.CurrentSnapshot;
            if (current.ReconnectAttempt == 1 && current.ReconnectNextAttemptUtc is not null)
            {
                pending = current;
            }
            else
            {
                await Task.Delay(20);
            }
        }

        Assert.NotNull(pending);
        Assert.Equal(1, pending!.ReconnectAttempt);
        double secondsLeft = (pending.ReconnectNextAttemptUtc!.Value - DateTime.UtcNow).TotalSeconds;
        Assert.InRange(secondsLeft, 30, 61);

        await fsm.RequestDisconnectAsync();
        await connectTask;

        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
        // DisconnectCoreAsync zeroes the published countdown and the loop resets
        // the snapshot counter before returning; the budget resets fully on the
        // next user-initiated connect.
        Assert.Null(fsm.CurrentSnapshot.ReconnectNextAttemptUtc);
        Assert.Equal(0, fsm.CurrentSnapshot.ReconnectAttempt);
    }

    [Fact]
    public async Task AutoReconnect_DoesNotResurrectAfterManualDisconnect()
    {
        var driver = new FlakyProbeDriver { FailuresBeforeSuccess = 0 };
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        await fsm.RequestConnectAsync(ReconnectTestSettings());
        Assert.Equal(TunnelStatus.Connected, fsm.CurrentSnapshot.Status);
        int probesAfterConnect = driver.ProbeCalls;

        await fsm.RequestDisconnectAsync();
        await Task.Delay(100);

        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
        Assert.Equal(probesAfterConnect, driver.ProbeCalls);
    }

    [Fact]
    public async Task NonElevationWfpFailureDuringConnect_CleansUpDriverAndReportsFirewallError()
    {
        var driver = new TrackingDisconnectDriver();
        using var fsm = CreateFsmWithFirewall(new NonElevationWfpFailingFirewall(), driver);

        await fsm.RequestConnectAsync(new AegisSettings
        {
            Mode = OperatingMode.FullAnycastPrivacy,
            KillSwitch = KillSwitchMode.Dynamic,
            AutoReconnect = false,
        });

        Assert.Equal(TunnelStatus.Disconnected, fsm.CurrentSnapshot.Status);
        Assert.Equal(ProtectionError.FirewallApplyFailed, fsm.CurrentSnapshot.Error);
        Assert.Contains("0x80320004", fsm.CurrentSnapshot.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(1, driver.DisconnectCalls);
    }

    [Fact]
    public void TryExtractTunnelServiceExecutable_ParsesQuotedAndUnquotedPathsAndRejectsSvchost()
    {
        Assert.Equal(
            @"C:\Program Files\Carrier\carrier-svc.exe",
            ProtectionStateSideEffects.TryExtractTunnelServiceExecutable("\"C:\\Program Files\\Carrier\\carrier-svc.exe\" --daemon"));
        Assert.Equal(
            @"C:\Program Files\Carrier\carrier-svc.exe",
            ProtectionStateSideEffects.TryExtractTunnelServiceExecutable(@"C:\Program Files\Carrier\carrier-svc.exe -k run"));
        Assert.Null(ProtectionStateSideEffects.TryExtractTunnelServiceExecutable(@"C:\Windows\System32\svchost.exe -k netsvcs"));
        Assert.Null(ProtectionStateSideEffects.TryExtractTunnelServiceExecutable(""));
        Assert.Null(ProtectionStateSideEffects.TryExtractTunnelServiceExecutable("relative\\service.exe"));
    }

    [Fact]
    public async Task ApplySettingsAsync_PropagatesUpdatedNetShieldSettingsToDriver()
    {
        var driver = new RecordingApplyDriver();
        var (fsm, _, _, _, _) = CreateFsm(driver);
        using var _ = fsm;

        await fsm.RequestConnectAsync(new AegisSettings { NetShield = NetShieldLevel.Off });
        Assert.Equal(10808, fsm.CurrentSnapshot.LocalProxyPort);

        var updated = new AegisSettings { NetShield = NetShieldLevel.MalwareAdsTrackersAndAdult };
        await fsm.ApplySettingsAsync(updated);

        Assert.NotNull(driver.LastAppliedSettings);
        Assert.Equal(NetShieldLevel.MalwareAdsTrackersAndAdult, driver.LastAppliedSettings!.NetShield);
    }
}
