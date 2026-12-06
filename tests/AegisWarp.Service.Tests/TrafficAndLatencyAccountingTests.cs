using System.Net.NetworkInformation;
using AegisWarp.Common.Core;
using AegisWarp.Configurations;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Crypto.Contracts;
using AegisWarp.Dns;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Engines.DpiBypass;
using AegisWarp.EntityMapping.Contracts;
using AegisWarp.Logging;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.ProcessCommunication.Service;
using Xunit;

namespace AegisWarp.Service.Tests;

public sealed class TrafficAndLatencyAccountingTests
{
    [Fact]
    public void SelectActiveInternetInterfaces_ExcludesTunnelAndVirtualSwitchesWhenPhysicalWifiPresent()
    {
        NicInterfaceSnapshot[] snapshot =
        [
            new("eth0", "Ethernet", "Realtek PCIe GbE Family Controller", NetworkInterfaceType.Ethernet, OperationalStatus.Down, false, 0, 0),
            new("warp", "CloudflareWARP", "Cloudflare WARP Interface Tunnel", (NetworkInterfaceType)53, OperationalStatus.Up, false, 211_476_227, 22_972_976),
            new("hv", "vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, OperationalStatus.Up, false, 0, 2_674_697),
            new("wifi", "Wi-Fi", "Intel(R) Wi-Fi 6E AX211 160MHz", NetworkInterfaceType.Wireless80211, OperationalStatus.Up, true, 26_828_643_923, 10_727_005_342),
            new("lo", "Loopback Pseudo-Interface 1", "Software Loopback Interface 1", NetworkInterfaceType.Loopback, OperationalStatus.Up, false, 0, 0),
            new("wsl", "vEthernet (WSL (Hyper-V firewall))", "Hyper-V Virtual Ethernet Adapter #2", NetworkInterfaceType.Ethernet, OperationalStatus.Up, false, 1_394, 1_748_407),
        ];

        IReadOnlyList<NicByteSample> selected = NetworkTrafficAccounting.SelectActiveInternetInterfaces(snapshot);

        NicByteSample only = Assert.Single(selected);
        Assert.Equal("wifi", only.Id);
        Assert.Equal(26_828_643_923UL, only.BytesReceived);
        Assert.Equal(10_727_005_342UL, only.BytesSent);
    }

    [Fact]
    public void SelectActiveInternetInterfaces_FallsBackToVmVirtualAdapterWithGatewayWhenNoPhysicalExists()
    {
        NicInterfaceSnapshot[] snapshot =
        [
            new("vm-eth", "Ethernet0", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, OperationalStatus.Up, true, 500_000, 100_000),
            new("warp", "CloudflareWARP", "Cloudflare WARP Interface Tunnel", (NetworkInterfaceType)53, OperationalStatus.Up, false, 250_000, 50_000),
        ];

        IReadOnlyList<NicByteSample> selected = NetworkTrafficAccounting.SelectActiveInternetInterfaces(snapshot);

        NicByteSample only = Assert.Single(selected);
        Assert.Equal("vm-eth", only.Id);
    }

    [Fact]
    public void SessionTrafficAccumulator_HandlesHotPluggedNicAndLoopbackProxyWithoutSpikesOrDoubleCounting()
    {
        var acc = new SessionTrafficAccumulator();

        // Initial seed: existing Wi-Fi adapter has 10 GB lifetime traffic -> session starts at 0.
        (ulong down0, ulong up0) = acc.Sample([new("wifi", 10_000_000_000, 2_000_000_000)], engineRx: 2048, engineTx: 1024);
        Assert.Equal(0UL, down0);
        Assert.Equal(0UL, up0);

        // Normal traffic on Wi-Fi (+50 KB down, +10 KB up) and proxy (+40 KB down, +8 KB up): takes max, not sum.
        (ulong down1, ulong up1) = acc.Sample([new("wifi", 10_000_050_000, 2_000_010_000)], engineRx: 42_048, engineTx: 9_024);
        Assert.Equal(50_000UL, down1);
        Assert.Equal(10_000UL, up1);

        // Hot-plugged Ethernet NIC appears mid-session with 5 GB lifetime bytes -> must NOT inject 5 GB spike.
        (ulong down2, ulong up2) = acc.Sample(
            [new("wifi", 10_000_060_000, 2_000_012_000), new("eth", 5_000_000_000, 1_000_000_000)],
            engineRx: 42_048,
            engineTx: 9_024);
        Assert.Equal(60_000UL, down2);
        Assert.Equal(12_000UL, up2);

        // Loopback-only proxy traffic when NIC is idle: engine delta still advances session totals.
        (ulong down3, ulong up3) = acc.Sample(
            [new("wifi", 10_000_060_000, 2_000_012_000), new("eth", 5_000_000_000, 1_000_000_000)],
            engineRx: 142_048,
            engineTx: 39_024);
        Assert.Equal(140_000UL, down3);
        Assert.Equal(38_000UL, up3);
    }

    [Theory]
    [InlineData(OperatingMode.SmartHybrid)]
    [InlineData(OperatingMode.ZeroVpnIpAccelerator)]
    [InlineData(OperatingMode.FullAnycastPrivacy)]
    public async Task HybridEngineDriver_MeasuresRealUpstreamLatencyAndNicTrafficAcrossAllModes(OperatingMode mode)
    {
        var logger = new InMemoryRingLogger(100);
        var prober = new RecordingProber();
        var probeHub = new BroadcastStreamHub<EndpointProbeSummaryIpcEntity>();
        var domainHub = new BroadcastStreamHub<DomainRouteEventIpcEntity>();
        var netShieldHub = new BroadcastStreamHub<NetShieldStatsIpcEntity>();
        var telemetryHub = new BroadcastStreamHub<TelemetryMetricsIpcEntity>();

        var netShield = new RadixNetShieldFilterEngine();
        var dnsResolver = new EncryptedDnsResolver(new StubDnsWireTransport());
        var dnsProxy = new LocalDnsProxyServer(dnsResolver, logger, netShield);
        var smartProxy = new TransparentDpiBypassProxy(logger, dnsResolver, netShield, smartRouter: null, caManager: null);
        var tunnelOrchestrator = new StubTunnelOrchestrator();
        var blocklistUpdater = new NetShieldBlocklistUpdater(netShield, logger, Path.Combine(Path.GetTempPath(), $"aegis_bl_{Guid.NewGuid():N}"), enableRemoteDownload: false);

        ulong nicRx = 1_000_000;
        ulong nicTx = 500_000;

        await using var driver = new HybridEngineDriver(
            smartProxy,
            dnsProxy,
            tunnelOrchestrator,
            prober,
            new StubSystemProxyManager(),
            netShield,
            blocklistUpdater,
            new DefaultAegisConfiguration(),
            new PassThroughMapper(),
            probeHub,
            domainHub,
            netShieldHub,
            telemetryHub,
            logger)
        {
            NicSampler = () => [new NicByteSample("wifi", nicRx, nicTx)],
        };

        // Disconnected state must report zero traffic.
        NetworkTraffic beforeConnect = driver.GetCurrentTraffic();
        Assert.Equal(0UL, beforeConnect.BytesDownloaded);
        Assert.Equal(0UL, beforeConnect.BytesUploaded);

        var settings = new AegisSettings { Mode = mode };
        var probes = new List<EndpointProbeSummaryIpcEntity>();
        using var probeSubCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task probeCollector = Task.Run(async () =>
        {
            await foreach (EndpointProbeSummaryIpcEntity p in probeHub.SubscribeAsync(replayLatest: false, probeSubCts.Token))
            {
                probes.Add(p);
                break;
            }
        }, CancellationToken.None);

        var telemetryItems = new List<TelemetryMetricsIpcEntity>();
        Task telemetryCollector = Task.Run(async () =>
        {
            await foreach (TelemetryMetricsIpcEntity t in telemetryHub.SubscribeAsync(replayLatest: false, probeSubCts.Token))
            {
                telemetryItems.Add(t);
                if (telemetryItems.Count >= 1)
                {
                    break;
                }
            }
        }, CancellationToken.None);

        await Task.Delay(30);

        StateMachine.EngineProbeOutcome probeOutcome = await driver.ProbeAsync(settings, CancellationToken.None);
        Assert.True(probeOutcome.Succeeded);

        // ZeroVpnIpAccelerator must probe real upstream endpoints, never 127.0.0.1.
        if (mode == OperatingMode.ZeroVpnIpAccelerator)
        {
            Assert.NotEmpty(prober.ProbedBatches);
            Assert.DoesNotContain(prober.ProbedBatches[0], e => e.IpAddress == "127.0.0.1");
        }

        await probeCollector.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Single(probes);
        Assert.True(probes[0].HandshakeSucceeded);
        Assert.Equal(27.5, probes[0].RttMs, 1);

        await driver.ConnectAsync(settings, probeOutcome, CancellationToken.None);
        await telemetryCollector.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(27.5, telemetryItems[0].RttMs, 1);

        nicRx += 250_000;
        nicTx += 64_000;
        NetworkTraffic live = driver.GetCurrentTraffic();
        Assert.Equal(250_000UL, live.BytesDownloaded);
        Assert.Equal(64_000UL, live.BytesUploaded);

        await driver.DisconnectAsync(CancellationToken.None);
        NetworkTraffic afterDisconnect = driver.GetCurrentTraffic();
        Assert.Equal(0UL, afterDisconnect.BytesDownloaded);
        Assert.Equal(0UL, afterDisconnect.BytesUploaded);
    }

    [Theory]
    [InlineData(true, true, ProtectionError.None)]
    [InlineData(false, false, ProtectionError.EndpointProbeFailed)]
    public async Task HybridEngineDriver_FullTunnelProbe_FallsBackToUpstreamReachability(
        bool upstreamReachable,
        bool expectedSuccess,
        ProtectionError expectedError)
    {
        var logger = new InMemoryRingLogger(100);
        var prober = new FixedProber(upstreamReachable);
        var netShield = new RadixNetShieldFilterEngine();
        var dnsResolver = new EncryptedDnsResolver(new StubDnsWireTransport());
        var dnsProxy = new LocalDnsProxyServer(dnsResolver, logger, netShield);
        var smartProxy = new TransparentDpiBypassProxy(logger, dnsResolver, netShield, smartRouter: null, caManager: null);
        var tunnelOrchestrator = new FailedHandshakeTunnelOrchestrator();
        var blocklistUpdater = new NetShieldBlocklistUpdater(netShield, logger, Path.Combine(Path.GetTempPath(), $"aegis_bl_{Guid.NewGuid():N}"), enableRemoteDownload: false);

        await using var driver = new HybridEngineDriver(
            smartProxy,
            dnsProxy,
            tunnelOrchestrator,
            prober,
            new StubSystemProxyManager(),
            netShield,
            blocklistUpdater,
            new DefaultAegisConfiguration(),
            new PassThroughMapper(),
            new BroadcastStreamHub<EndpointProbeSummaryIpcEntity>(),
            new BroadcastStreamHub<DomainRouteEventIpcEntity>(),
            new BroadcastStreamHub<NetShieldStatsIpcEntity>(),
            new BroadcastStreamHub<TelemetryMetricsIpcEntity>(),
            logger);

        StateMachine.EngineProbeOutcome outcome = await driver.ProbeAsync(
            new AegisSettings { Mode = OperatingMode.FullAnycastPrivacy },
            CancellationToken.None);

        Assert.Equal(expectedSuccess, outcome.Succeeded);
        Assert.Equal(expectedError, outcome.Error);
    }

    private sealed class FixedProber(bool handshakeSucceeded) : IAnycastEndpointProber
    {
        public Task<IReadOnlyList<EndpointProbeResult>> ProbeAsync(IReadOnlyList<TunnelEndpoint> candidates, CancellationToken ct = default)
        {
            IReadOnlyList<EndpointProbeResult> results = candidates
                .Select(c => new EndpointProbeResult(
                    c,
                    RttMs: handshakeSucceeded ? 18.0 : 0.0,
                    JitterMs: 1.0,
                    PacketLossPercent: handshakeSucceeded ? 0.0 : 100.0,
                    HandshakeSucceeded: handshakeSucceeded,
                    CompositeScore: handshakeSucceeded ? 20.0 : 10_000.0))
                .ToList();
            return Task.FromResult(results);
        }
    }

    private sealed class FailedHandshakeTunnelOrchestrator : ITunnelOrchestrator
    {
        public Task<EndpointProbeResult> ConnectAsync(AegisSettings settings, CancellationToken ct = default) =>
            Task.FromResult(new EndpointProbeResult(
                new TunnelEndpoint("162.159.193.1", 2408, TransportProtocol.WireGuardUdp),
                RttMs: 1200.0,
                JitterMs: 1200.0,
                PacketLossPercent: 100.0,
                HandshakeSucceeded: false,
                CompositeScore: 16200.0));

        public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default) => Task.FromResult(new NetworkTraffic(0, 0, DateTime.UtcNow));
    }

    private sealed class RecordingProber : IAnycastEndpointProber
    {
        public List<IReadOnlyList<TunnelEndpoint>> ProbedBatches { get; } = [];

        public Task<IReadOnlyList<EndpointProbeResult>> ProbeAsync(IReadOnlyList<TunnelEndpoint> candidates, CancellationToken ct = default)
        {
            ProbedBatches.Add(candidates);
            IReadOnlyList<EndpointProbeResult> results = candidates
                .Select(c => new EndpointProbeResult(c, RttMs: 27.5, JitterMs: 1.8, PacketLossPercent: 0.0, HandshakeSucceeded: true, CompositeScore: 31.1))
                .ToList();
            return Task.FromResult(results);
        }
    }

    private sealed class StubTunnelOrchestrator : ITunnelOrchestrator
    {
        public Task<EndpointProbeResult> ConnectAsync(AegisSettings settings, CancellationToken ct = default) =>
            Task.FromResult(new EndpointProbeResult(
                new TunnelEndpoint("162.159.193.1", 2408, TransportProtocol.WireGuardUdp),
                RttMs: 27.5,
                JitterMs: 1.8,
                PacketLossPercent: 0.0,
                HandshakeSucceeded: true,
                CompositeScore: 31.1));

        public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default) =>
            Task.FromResult(new NetworkTraffic(2048, 1024, DateTime.UtcNow));
    }

    private sealed class StubSystemProxyManager : ISystemProxyManager
    {
        public bool IsProxyActive { get; private set; }
        public Task ApplyLocalProxyAsync(string host, int port, CancellationToken ct = default) { IsProxyActive = true; return Task.CompletedTask; }
        public Task RestoreOriginalProxyAsync(CancellationToken ct = default) { IsProxyActive = false; return Task.CompletedTask; }
    }

    private sealed class StubDnsWireTransport : IDnsWireTransport
    {
        public Task<byte[]> ExchangeAsync(DnsUpstreamEndpoint upstream, byte[] queryWire, CancellationToken ct = default) =>
            Task.FromResult(Array.Empty<byte>());
    }

    private sealed class PassThroughMapper : IEntityMapper
    {
        public TRight Map<TLeft, TRight>(TLeft leftEntity) => throw new NotSupportedException();
    }
}
