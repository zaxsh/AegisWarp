using AegisWarp.Client.Core;
using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Configurations;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Logging;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.Serialization.Json;
using CommunityToolkit.Mvvm.Messaging;
using Xunit;

namespace AegisWarp.Client.Tests;

public sealed class ClientViewModelTests
{
    private sealed class StubGateway : IProtectionServiceGateway
    {
        public List<(string Domain, DomainRouteOverride Override)> Overrides { get; } = [];
        public int RestoreCount { get; private set; }
        public Task ConnectAsync(AegisSettings settings, string? customTunnelConfig = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync(bool keepPermanentKillSwitch, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetOperatingModeAsync(OperatingMode mode, CancellationToken ct = default) => Task.CompletedTask;
        public Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetDomainOverrideAsync(string domain, DomainRouteOverride routeOverride, CancellationToken ct = default)
        {
            Overrides.Add((domain, routeOverride));
            return Task.CompletedTask;
        }
        public Task ClearDomainRouteCacheAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateBlocklistsAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task<NetworkTraffic> GetNetworkTrafficAsync(CancellationToken ct = default) => Task.FromResult(new NetworkTraffic(0, 0, DateTime.UtcNow));
        public Task RestoreNetworkAsync(bool removePermanentKillSwitch, CancellationToken ct = default) { RestoreCount++; return Task.CompletedTask; }
    }

    private sealed class StubAppsDiscoverer : IInstalledAppsDiscoverer
    {
        public Task<IReadOnlyList<DiscoveredApplication>> DiscoverInstalledBrowsersAndAppsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DiscoveredApplication>>([
                new("Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe", IsBrowser: true),
            ]);
    }

    private sealed class StubStartupManager : IStartupRegistrationManager
    {
        public bool Enabled { get; private set; }
        public bool IsEnabled() => Enabled;
        public void SetEnabled(bool enabled, string executablePath) => Enabled = enabled;
    }

    [Fact]
    public async Task InspectorViewModel_FiltersAndPinsOneClickVpnRescue()
    {
        var messenger = new WeakReferenceMessenger();
        var sender = new EventMessageSender(messenger);
        var logger = new InMemoryRingLogger(100);
        var gateway = new StubGateway();
        var inspectorService = new DomainInspectorService(gateway, sender, logger);
        messenger.RegisterAll(inspectorService);

        var vm = new InspectorViewModel(inspectorService, new ImmediateUiDispatcher());
        messenger.RegisterAll(vm);

        sender.Send(new DomainRoutedMessage(new("blocked-news.example", RoutingEngineKind.DpiBypass, "SNI fragment", false, DateTime.UtcNow)));
        sender.Send(new DomainRoutedMessage(new("mybank.example", RoutingEngineKind.AnycastTunnel, "Manual", false, DateTime.UtcNow)));

        Assert.Equal(2, vm.FilteredDecisions.Count);

        vm.SearchQuery = "mybank";
        Assert.Single(vm.FilteredDecisions);
        Assert.Equal("mybank.example", vm.FilteredDecisions[0].Domain);

        await vm.ReportSiteBlockedVpnCommand.ExecuteAsync("https://mybank.example/login");
        Assert.Contains(gateway.Overrides, o => o.Domain == "mybank.example" && o.Override == DomainRouteOverride.DpiBypass);
    }

    [Fact]
    public async Task SettingsAndDiagnosticsViewModels_SurfaceConflictsDiscoverAppsAndExportRedactedLogs()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"aegis_vm_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var logger = new InMemoryRingLogger(100);
            logger.Info("AuthCheck", "Authorization token=secret_should_be_redacted checked.");

            var serializer = new SystemTextJsonSerializer();
            var resolver = new SettingsConflictResolver();
            var messenger = new WeakReferenceMessenger();
            var sender = new EventMessageSender(messenger);
            var store = new JsonSettingsStore(serializer, resolver, sender, logger, Path.Combine(tempDir, "settings.json"));
            var gateway = new StubGateway();
            var orchestrator = new ProtectionOrchestrator(gateway, store, logger);

            var settingsVm = new SettingsViewModel(store, resolver, orchestrator, new StubAppsDiscoverer(), new StubStartupManager());
            settingsVm.CustomDnsText = "9.9.9.9";
            settingsVm.SelectedNetShieldIndex = (int)NetShieldLevel.MalwareAdsAndTrackers;

            Assert.True(settingsVm.HasConflicts);
            Assert.Contains(settingsVm.ActiveConflicts, c => c.Code == SettingsConflictResolver.CustomDnsVsNetShieldCode);

            await settingsVm.DiscoverAppsCommand.ExecuteAsync(null);
            Assert.Single(settingsVm.DiscoveredApps);
            settingsVm.AddDiscoveredAppToSplitTunnelCommand.Execute(settingsVm.DiscoveredApps[0]);
            Assert.Contains("firefox.exe", settingsVm.SplitTunnelAppsText);

            var diagVm = new DiagnosticsViewModel(logger, serializer, orchestrator);
            Assert.NotEmpty(diagVm.RecentLogs);
            string bundlePath = await diagVm.ExportRedactedBundleToDirectoryAsync(tempDir);
            Assert.True(File.Exists(bundlePath));
            string content = await File.ReadAllTextAsync(bundlePath);
            Assert.DoesNotContain("secret_should_be_redacted", content);
            Assert.Contains("[REDACTED]", content);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void DashboardViewModel_TracksPendingProbeTrafficRatesAndResetsOnDisconnect()
    {
        var messenger = new WeakReferenceMessenger();
        var sender = new EventMessageSender(messenger);
        var logger = new InMemoryRingLogger(100);
        var serializer = new SystemTextJsonSerializer();
        var resolver = new SettingsConflictResolver();
        string tempSettings = Path.Combine(Path.GetTempPath(), $"aegis_dash_vm_{Guid.NewGuid():N}.json");
        var store = new JsonSettingsStore(serializer, resolver, sender, logger, tempSettings);
        var orchestrator = new ProtectionOrchestrator(new StubGateway(), store, logger);
        var connectionManager = new StubConnectionManager();

        using var vm = new DashboardViewModel(orchestrator, connectionManager, new ImmediateUiDispatcher());
        messenger.RegisterAll(vm);

        int sparklineCount = 0;
        vm.SparklineUpdated += (_, _) => sparklineCount++;

        // Probe arrives during Probing before Connected
        sender.Send(new ProtectionStateChangedMessage(
            TunnelStatus.Probing,
            OperatingMode.SmartHybrid,
            TransportProtocol.Auto,
            false,
            null,
            0));
        sender.Send(new EndpointProbeUpdatedMessage("162.159.193.1", 2408, TransportProtocol.WireGuardUdp, 42.0, 0.0, true));

        sender.Send(new ProtectionStateChangedMessage(
            TunnelStatus.Connected,
            OperatingMode.SmartHybrid,
            TransportProtocol.WireGuardUdp,
            false,
            "162.159.193.1",
            2408));

        Assert.Equal("42 ms", vm.PingText);
        Assert.Equal("loss 0.0%", vm.PacketLossText);
        Assert.Equal(2, sparklineCount);

        DateTime t0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        sender.Send(new NetworkTrafficUpdatedMessage(new NetworkTraffic(0, 0, t0)));
        sender.Send(new NetworkTrafficUpdatedMessage(new NetworkTraffic(204_800, 102_400, t0.AddSeconds(1))));
        sender.Send(new TelemetryMetricsUpdatedMessage(38.0, 3.2, 0.0, 204_800, 102_400, t0.AddSeconds(1)));

        Assert.Equal("200.0 KB/s", vm.DownloadSpeedText);
        Assert.Equal("100.0 KB/s", vm.UploadSpeedText);
        Assert.Equal("↓ 200.0 KB", vm.TotalDownloadText);
        Assert.Equal("↑ 100.0 KB", vm.TotalUploadText);
        Assert.Equal("peak ↓ 200.0 KB/s · ↑ 100.0 KB/s", vm.PeakSpeedText);
        Assert.Equal("38 ms", vm.PingText);
        Assert.Equal("jitter 3.2 ms", vm.JitterText);
        Assert.Equal("loss 0.0%", vm.PacketLossText);
        Assert.Equal(4, sparklineCount);

        sender.Send(new ProtectionStateChangedMessage(
            TunnelStatus.Disconnected,
            OperatingMode.SmartHybrid,
            TransportProtocol.Auto,
            false,
            null,
            0));

        Assert.Equal("0 B/s", vm.DownloadSpeedText);
        Assert.Equal("0 B/s", vm.UploadSpeedText);
        Assert.Equal("-- ms", vm.PingText);
        Assert.Equal("peak ↓ -- · ↑ --", vm.PeakSpeedText);
        Assert.Equal(5, sparklineCount);
    }

    [Fact]
    public void DashboardViewModel_SurfacesErrorMessageOnDisconnectAndClearsOnConnected()
    {
        var messenger = new WeakReferenceMessenger();
        var sender = new EventMessageSender(messenger);
        var logger = new InMemoryRingLogger(100);
        var serializer = new SystemTextJsonSerializer();
        var resolver = new SettingsConflictResolver();
        string tempSettings = Path.Combine(Path.GetTempPath(), $"aegis_dash_err_{Guid.NewGuid():N}.json");
        var store = new JsonSettingsStore(serializer, resolver, sender, logger, tempSettings);
        var orchestrator = new ProtectionOrchestrator(new StubGateway(), store, logger);

        using var vm = new DashboardViewModel(orchestrator, new StubConnectionManager(), new ImmediateUiDispatcher());
        messenger.RegisterAll(vm);

        sender.Send(new ProtectionStateChangedMessage(
            TunnelStatus.Disconnected,
            OperatingMode.FullAnycastPrivacy,
            TransportProtocol.WireGuardUdp,
            false,
            null,
            0,
            LocalProxyPort: 0,
            Error: ProtectionError.FirewallApplyFailed,
            ErrorMessage: "WFP operation failed."));

        Assert.Equal("WFP operation failed.", vm.LastFeedbackMessage);
        Assert.True(vm.HasFeedback);

        sender.Send(new ProtectionStateChangedMessage(
            TunnelStatus.Connected,
            OperatingMode.FullAnycastPrivacy,
            TransportProtocol.WireGuardUdp,
            false,
            "162.159.193.1",
            2408,
            LocalProxyPort: 10808,
            Error: ProtectionError.None,
            ErrorMessage: null));

        Assert.Equal(string.Empty, vm.LastFeedbackMessage);
        Assert.False(vm.HasFeedback);
    }

    [Fact]
    public void DashboardViewModel_ShowsReconnectAttemptAndCountdownUnderNetwork()
    {
        var messenger = new WeakReferenceMessenger();
        var sender = new EventMessageSender(messenger);
        var logger = new InMemoryRingLogger(100);
        var serializer = new SystemTextJsonSerializer();
        var resolver = new SettingsConflictResolver();
        string tempSettings = Path.Combine(Path.GetTempPath(), $"aegis_dash_retry_{Guid.NewGuid():N}.json");
        var store = new JsonSettingsStore(serializer, resolver, sender, logger, tempSettings);
        var orchestrator = new ProtectionOrchestrator(new StubGateway(), store, logger);

        using var vm = new DashboardViewModel(orchestrator, new StubConnectionManager(), new ImmediateUiDispatcher());
        messenger.RegisterAll(vm);

        Assert.False(vm.HasReconnectStatus);

        // Disconnected with a pending automatic retry: attempt #2, next try in ~15 s.
        sender.Send(new ProtectionStateChangedMessage(
            TunnelStatus.Disconnected,
            OperatingMode.SmartHybrid,
            TransportProtocol.Auto,
            false,
            null,
            0,
            LocalProxyPort: 0,
            Error: ProtectionError.EndpointProbeFailed,
            ErrorMessage: "probe failed",
            ReconnectAttempt: 2,
            ReconnectNextAttemptUtc: DateTime.UtcNow.AddSeconds(15)));

        Assert.True(vm.HasReconnectStatus);
        Assert.StartsWith("Retry #2", vm.ReconnectStatusText);
        Assert.Contains("next in", vm.ReconnectStatusText);

        // Connected clears the retry line.
        sender.Send(new ProtectionStateChangedMessage(
            TunnelStatus.Connected,
            OperatingMode.SmartHybrid,
            TransportProtocol.WireGuardUdp,
            false,
            "162.159.193.1",
            2408,
            LocalProxyPort: 10808,
            Error: ProtectionError.None,
            ErrorMessage: null,
            ReconnectAttempt: 0,
            ReconnectNextAttemptUtc: null));

        Assert.False(vm.HasReconnectStatus);
        Assert.Equal(string.Empty, vm.ReconnectStatusText);
    }

    private sealed class StubConnectionManager : IServiceConnectionManager
    {
        public bool IsConnectedToService => true;
        public bool IsKernelServiceMode => false;
        public Task EnsureConnectedAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task ReconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
