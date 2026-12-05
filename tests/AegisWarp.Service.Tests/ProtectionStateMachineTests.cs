using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging;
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

        public Task ApplyKillSwitchAsync(
            KillSwitchMode mode,
            bool allowLan,
            bool blockOutsideDns,
            bool blockIpv6Leaks,
            IReadOnlyList<string> permitEndpoints,
            IReadOnlyList<string> permitApplicationPaths,
            CancellationToken ct = default)
        {
            Calls.Add($"ApplyKillSwitch:{mode}");
            LastApplicationPaths.Clear();
            LastApplicationPaths.AddRange(permitApplicationPaths);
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

    private static (ProtectionStateMachine Fsm, List<TunnelStatus> Transitions, RecordingFirewall Firewall, RecordingSplitTunnel Split, RecordingNrpt Nrpt)
        CreateFsm(IProtectionEngineDriver? driver = null)
    {
        var firewall = new RecordingFirewall();
        var split = new RecordingSplitTunnel();
        var nrpt = new RecordingNrpt();
        var logger = new InMemoryRingLogger();
        var sideEffects = new ProtectionStateSideEffects(firewall, split, nrpt, logger);
        var hub = new BroadcastStreamHub<ProtectionStateIpcEntity>();
        var fsm = new ProtectionStateMachine(driver ?? new Phase1SimulatedEngineDriver { StepDelay = TimeSpan.Zero }, sideEffects, hub, logger);

        var transitions = new List<TunnelStatus>();
        fsm.StateChanged += (_, snapshot) => transitions.Add(snapshot.Status);
        return (fsm, transitions, firewall, split, nrpt);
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

        await fsm.RequestConnectAsync(new AegisSettings());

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

        await fsm.RequestConnectAsync(new AegisSettings());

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
