using AegisWarp.Client.Core;
using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Common.Installers;
using AegisWarp.Configurations;
using AegisWarp.Configurations.Contracts;
using AegisWarp.EntityMapping;
using AegisWarp.Logging;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.ProcessCommunication.Client;
using AegisWarp.ProcessCommunication.Common;
using AegisWarp.ProcessCommunication.EntityMapping;
using AegisWarp.Serialization.Contracts;
using AegisWarp.Serialization.Json;
using Autofac;
using Xunit;

namespace AegisWarp.Client.Tests;

public sealed class ClientLogicOrchestrationTests
{
    private sealed class FakeGateway : IProtectionServiceGateway
    {
        public int ConnectCalls { get; private set; }
        public int DisconnectCalls { get; private set; }
        public int RestoreCalls { get; private set; }
        public List<(string Domain, DomainRouteOverride Override)> Overrides { get; } = [];
        public AegisSettings? LastAppliedSettings { get; private set; }

        public Task ConnectAsync(AegisSettings settings, string? customTunnelConfig = null, CancellationToken ct = default)
        {
            ConnectCalls++;
            LastAppliedSettings = settings;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(bool keepPermanentKillSwitch, CancellationToken ct = default)
        {
            DisconnectCalls++;
            return Task.CompletedTask;
        }

        public Task SetOperatingModeAsync(OperatingMode mode, CancellationToken ct = default) => Task.CompletedTask;

        public Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default)
        {
            LastAppliedSettings = settings;
            return Task.CompletedTask;
        }

        public Task SetDomainOverrideAsync(string domain, DomainRouteOverride routeOverride, CancellationToken ct = default)
        {
            Overrides.Add((domain, routeOverride));
            return Task.CompletedTask;
        }

        public Task ClearDomainRouteCacheAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateBlocklistsAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task<NetworkTraffic> GetNetworkTrafficAsync(CancellationToken ct = default) => Task.FromResult(new NetworkTraffic(1024, 512, DateTime.UtcNow));
        public Task RestoreNetworkAsync(bool removePermanentKillSwitch, CancellationToken ct = default) { RestoreCalls++; return Task.CompletedTask; }
    }

    private sealed class FakeWifiMonitor : IWifiSecurityMonitor
    {
        public WifiSecuritySnapshot Snapshot { get; set; } = new(false, string.Empty, "Unknown", "Unknown", false);
        public event EventHandler<WifiSecuritySnapshot>? WifiSecurityChanged;
        public WifiSecuritySnapshot GetCurrentStatus() => Snapshot;
        public void Raise(WifiSecuritySnapshot snapshot)
        {
            Snapshot = snapshot;
            WifiSecurityChanged?.Invoke(this, snapshot);
        }
    }

    private sealed class FakeAppsDiscoverer : IInstalledAppsDiscoverer
    {
        public Task<IReadOnlyList<DiscoveredApplication>> DiscoverInstalledBrowsersAndAppsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DiscoveredApplication>>([
                new("Edge", @"C:\Program Files\Edge\msedge.exe", IsBrowser: true),
            ]);
    }

    private sealed class FakeStartupManager : IStartupRegistrationManager
    {
        public bool Enabled { get; private set; }
        public bool IsEnabled() => Enabled;
        public void SetEnabled(bool enabled, string executablePath) => Enabled = enabled;
    }

    [Fact]
    public async Task AutofacComposition_ResolvesAllClientModulesAndAutoRegistersReceivers()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"aegis_client_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var fakeGateway = new FakeGateway();
            var builder = new ContainerBuilder();
            builder
                .RegisterAssemblyModule<LoggingModule>()
                .RegisterAssemblyModule<SerializationModule>()
                .RegisterAssemblyModule<EntityMappingModule>()
                .RegisterAssemblyModule<ConfigurationModule>()
                .RegisterAssemblyModule<ProcessCommunicationEntityMappingModule>()
                .RegisterAssemblyModule<EventMessagingModule>()
                .RegisterAssemblyModule<ClientLogicModule>()
                .RegisterAssemblyModule<ClientCoreModule>();

            builder.RegisterInstance(new InMemoryPipeNameStore("test-pipe")).As<IPipeNameStore>().SingleInstance();
            builder.RegisterInstance(fakeGateway).As<IProtectionServiceGateway>().SingleInstance();
            builder.RegisterInstance(new FakeWifiMonitor()).As<IWifiSecurityMonitor>().SingleInstance();
            builder.RegisterInstance(new FakeAppsDiscoverer()).As<IInstalledAppsDiscoverer>().SingleInstance();
            builder.RegisterInstance(new FakeStartupManager()).As<IStartupRegistrationManager>().SingleInstance();

            await using IContainer container = builder.Build();
            var dashboard = container.Resolve<DashboardViewModel>();
            var inspector = container.Resolve<InspectorViewModel>();
            var profiles = container.Resolve<ProfilesViewModel>();
            var settings = container.Resolve<SettingsViewModel>();
            var diagnostics = container.Resolve<DiagnosticsViewModel>();
            var sender = container.Resolve<IEventMessageSender>();

            Assert.NotNull(profiles);
            Assert.NotNull(settings);
            Assert.NotNull(diagnostics);
            Assert.Equal(4, profiles.Profiles.Count);

            sender.Send(new ProtectionStateChangedMessage(
                TunnelStatus.Connected,
                OperatingMode.FullAnycastPrivacy,
                TransportProtocol.WireGuardUdp,
                false,
                "162.159.193.1",
                2408));

            Assert.Equal("PROTECTED", dashboard.StatusBadgeText);
            Assert.Equal(TunnelStatus.Connected, dashboard.Status);

            sender.Send(new DomainRoutedMessage(new(
                "bank.example.com",
                RoutingEngineKind.Direct,
                "Residential sensitive allowlist",
                false,
                DateTime.UtcNow)));

            Assert.Single(inspector.FilteredDecisions);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task JsonSettingsStore_And_LocalProfilesManager_PersistAndProtectBuiltIns()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"aegis_store_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            string profilesPath = Path.Combine(tempDir, "profiles.json");

            var logger = new InMemoryRingLogger(100);
            var serializer = new SystemTextJsonSerializer();
            var resolver = new SettingsConflictResolver();
            var sender = new EventMessageSender(new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger());

            var store = new JsonSettingsStore(serializer, resolver, sender, logger, settingsPath);
            // Custom DNS + NetShield enabled triggers conflict resolution (sets NetShield=Off)
            await store.SaveAsync(new AegisSettings
            {
                Mode = OperatingMode.SmartHybrid,
                CustomDnsServers = ["1.1.1.1"],
                NetShield = NetShieldLevel.MalwareAdsAndTrackers,
            });

            Assert.Equal(NetShieldLevel.Off, store.Current.NetShield);

            var reloaded = new JsonSettingsStore(serializer, resolver, sender, logger, settingsPath);
            await reloaded.LoadAsync();
            Assert.Equal(["1.1.1.1"], reloaded.Current.CustomDnsServers);

            var profiles = new LocalProfilesManager(serializer, logger, profilesPath);
            Assert.Equal(4, profiles.GetProfiles().Count);

            await Assert.ThrowsAsync<InvalidOperationException>(() => profiles.DeleteCustomProfileAsync("smart-everyday"));

            var custom = new ConnectionProfile("my-profile", "My Profile", "Custom test", IsBuiltIn: false, new AegisSettings());
            await profiles.SaveCustomProfileAsync(custom);
            Assert.Equal(5, profiles.GetProfiles().Count);

            await profiles.DeleteCustomProfileAsync("my-profile");
            Assert.Equal(4, profiles.GetProfiles().Count);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task UnsecuredWifiGuard_AutoProtectsOnlyOnOpenOrWepWifi()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"aegis_wifi_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var logger = new InMemoryRingLogger(100);
            var serializer = new SystemTextJsonSerializer();
            var sender = new EventMessageSender(new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger());
            var store = new JsonSettingsStore(serializer, new SettingsConflictResolver(), sender, logger, Path.Combine(tempDir, "s.json"));
            await store.SaveAsync(new AegisSettings { AutoProtectUnsecuredWifi = true });

            var gateway = new FakeGateway();
            var orchestrator = new ProtectionOrchestrator(gateway, store, logger);
            var wifiMonitor = new FakeWifiMonitor();
            using var guard = new UnsecuredWifiGuard(wifiMonitor, store, orchestrator, sender, logger);

            // Secured WPA3 -> does NOT trigger auto-connect
            guard.EvaluateSnapshot(new WifiSecuritySnapshot(true, "HomeFiber", "WPA3-SAE", "CCMP-AES", IsUnsecured: false));
            await Task.Delay(50);
            Assert.Equal(0, gateway.ConnectCalls);

            // Open public Wi-Fi -> auto-engages protection
            guard.EvaluateSnapshot(new WifiSecuritySnapshot(true, "FreeAirportWifi", "Open", "None", IsUnsecured: true));
            for (int i = 0; i < 20 && gateway.ConnectCalls == 0; i++)
            {
                await Task.Delay(25);
            }
            Assert.Equal(1, gateway.ConnectCalls);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ClientLogicModule_OverridesClientProcessCommunicationPipeStoreWithDualModePipeNameStore()
    {
        var builder = new ContainerBuilder();
        builder
            .RegisterAssemblyModule<ClientProcessCommunicationModule>()
            .RegisterAssemblyModule<ClientLogicModule>();

        using IContainer container = builder.Build();
        IPipeNameStore resolved = container.Resolve<IPipeNameStore>();
        Assert.IsType<DualModePipeNameStore>(resolved);
    }

    [Fact]
    public void DualModePipeNameStore_PreferUserModeOnly_BypassesHklmAndReadsHkcu()
    {
        var store = new DualModePipeNameStore { PreferUserModeOnly = true };
        string uniquePipe = $"aegis_test_pipe_{Guid.NewGuid():N}";
        store.PublishPipeName(uniquePipe);
        try
        {
            string? read = store.ReadPipeName();
            Assert.Equal(uniquePipe, read);
            Assert.False(store.IsLastReadKernelMode);
        }
        finally
        {
            store.DeletePipeName();
        }
    }
}
