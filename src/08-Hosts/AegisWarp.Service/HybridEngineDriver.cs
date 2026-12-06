using System.Net;
using System.Net.NetworkInformation;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Dns;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Engines.DpiBypass;
using AegisWarp.Engines.Tunnel;
using AegisWarp.EntityMapping.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.ProcessCommunication.Service;
using AegisWarp.Service.StateMachine;

namespace AegisWarp.Service;

internal sealed record NicInterfaceSnapshot(
    string Id,
    string Name,
    string Description,
    NetworkInterfaceType InterfaceType,
    OperationalStatus OperationalStatus,
    bool HasDefaultGateway,
    ulong BytesReceived,
    ulong BytesSent);

internal sealed record NicByteSample(string Id, ulong BytesReceived, ulong BytesSent);

internal static class NetworkTrafficAccounting
{
    private static readonly string[] VirtualOrTunnelKeywords =
    [
        "Hyper-V",
        "Virtual",
        "WSL",
        "vEthernet",
        "VMware",
        "VirtualBox",
        "TAP-",
        "Wintun",
        "WireGuard",
        "Tunnel",
        "Loopback",
        "Bluetooth",
        "Pseudo",
        "Teredo",
        "isatap",
        "Npcap",
        "ZeroTier",
        "Tailscale",
        "Cloudflare",
        "WARP",
        "OpenVPN",
        "VPN",
        "Wi-Fi Direct",
        "KM-TEST",
    ];

    private static readonly string[] TunnelOrVpnOnlyKeywords =
    [
        "Wintun",
        "WireGuard",
        "Tunnel",
        "Cloudflare",
        "WARP",
        "TAP-",
        "OpenVPN",
        "VPN",
        "ZeroTier",
        "Tailscale",
        "WSL",
        "Loopback",
        "Bluetooth",
        "Pseudo",
        "Teredo",
        "isatap",
        "Npcap",
    ];

    public static IReadOnlyList<NicByteSample> SelectActiveInternetInterfaces(IReadOnlyList<NicInterfaceSnapshot> interfaces)
    {
        ArgumentNullException.ThrowIfNull(interfaces);

        var upNonLoopback = new List<NicInterfaceSnapshot>(interfaces.Count);
        foreach (NicInterfaceSnapshot nic in interfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.InterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            upNonLoopback.Add(nic);
        }

        // Tier 1: Physical internet interfaces with a default gateway (avoids double-counting
        // alongside virtual tunnel adapters such as CloudflareWARP or Hyper-V switches).
        var tier1 = new List<NicByteSample>();
        foreach (NicInterfaceSnapshot nic in upNonLoopback)
        {
            if (IsPhysicalInternetType(nic.InterfaceType)
                && !ContainsKeyword(nic.Name, VirtualOrTunnelKeywords)
                && !ContainsKeyword(nic.Description, VirtualOrTunnelKeywords)
                && nic.HasDefaultGateway)
            {
                tier1.Add(new NicByteSample(nic.Id, nic.BytesReceived, nic.BytesSent));
            }
        }

        if (tier1.Count > 0)
        {
            return tier1;
        }

        // Tier 2: Physical internet interfaces even if gateway metadata is unavailable.
        var tier2 = new List<NicByteSample>();
        foreach (NicInterfaceSnapshot nic in upNonLoopback)
        {
            if (IsPhysicalInternetType(nic.InterfaceType)
                && !ContainsKeyword(nic.Name, VirtualOrTunnelKeywords)
                && !ContainsKeyword(nic.Description, VirtualOrTunnelKeywords))
            {
                tier2.Add(new NicByteSample(nic.Id, nic.BytesReceived, nic.BytesSent));
            }
        }

        if (tier2.Count > 0)
        {
            return tier2;
        }

        // Tier 3: VM/hypervisor fallback where the primary NIC uses a virtual Ethernet driver
        // with a default gateway, still excluding VPN/tunnel adapters.
        var tier3 = new List<NicByteSample>();
        foreach (NicInterfaceSnapshot nic in upNonLoopback)
        {
            if (nic.InterfaceType != NetworkInterfaceType.Tunnel
                && (int)nic.InterfaceType != 53
                && nic.HasDefaultGateway
                && !ContainsKeyword(nic.Name, TunnelOrVpnOnlyKeywords)
                && !ContainsKeyword(nic.Description, TunnelOrVpnOnlyKeywords))
            {
                tier3.Add(new NicByteSample(nic.Id, nic.BytesReceived, nic.BytesSent));
            }
        }

        return tier3;
    }

    private static bool IsPhysicalInternetType(NetworkInterfaceType type) =>
        type is NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.Wireless80211
            or NetworkInterfaceType.Wman
            or NetworkInterfaceType.Wwanpp
            or NetworkInterfaceType.Wwanpp2;

    private static bool ContainsKeyword(string? text, string[] keywords)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (string keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class SessionTrafficAccumulator
{
    private readonly Dictionary<string, (ulong Rx, ulong Tx)> _nicBaselines = new(StringComparer.OrdinalIgnoreCase);
    private ulong _nicSessionDown;
    private ulong _nicSessionUp;
    private bool _engineSeeded;
    private ulong _lastEngineDown;
    private ulong _lastEngineUp;
    private ulong _engineSessionDown;
    private ulong _engineSessionUp;
    private ulong _reportedDown;
    private ulong _reportedUp;

    public void Reset()
    {
        _nicBaselines.Clear();
        _nicSessionDown = 0;
        _nicSessionUp = 0;
        _engineSeeded = false;
        _lastEngineDown = 0;
        _lastEngineUp = 0;
        _engineSessionDown = 0;
        _engineSessionUp = 0;
        _reportedDown = 0;
        _reportedUp = 0;
    }

    public (ulong SessionDown, ulong SessionUp) Sample(
        IReadOnlyList<NicByteSample> nics,
        ulong engineRx,
        ulong engineTx)
    {
        ArgumentNullException.ThrowIfNull(nics);

        var nextBaselines = new Dictionary<string, (ulong Rx, ulong Tx)>(nics.Count, StringComparer.OrdinalIgnoreCase);
        foreach (NicByteSample nic in nics)
        {
            if (_nicBaselines.TryGetValue(nic.Id, out (ulong Rx, ulong Tx) prev))
            {
                if (nic.BytesReceived >= prev.Rx)
                {
                    _nicSessionDown += nic.BytesReceived - prev.Rx;
                }

                if (nic.BytesSent >= prev.Tx)
                {
                    _nicSessionUp += nic.BytesSent - prev.Tx;
                }
            }

            // First observation of an adapter (at session start or mid-session hot-plug)
            // seeds its baseline without injecting lifetime adapter bytes as session traffic.
            nextBaselines[nic.Id] = (nic.BytesReceived, nic.BytesSent);
        }

        _nicBaselines.Clear();
        foreach (KeyValuePair<string, (ulong Rx, ulong Tx)> kvp in nextBaselines)
        {
            _nicBaselines[kvp.Key] = kvp.Value;
        }

        if (!_engineSeeded)
        {
            _lastEngineDown = engineRx;
            _lastEngineUp = engineTx;
            _engineSeeded = true;
        }
        else
        {
            if (engineRx >= _lastEngineDown)
            {
                _engineSessionDown += engineRx - _lastEngineDown;
            }

            if (engineTx >= _lastEngineUp)
            {
                _engineSessionUp += engineTx - _lastEngineUp;
            }

            _lastEngineDown = engineRx;
            _lastEngineUp = engineTx;
        }

        // Physical NIC counters capture all real-world internet traffic (including UDP/QUIC/gaming),
        // while engine counters capture local loopback/proxy tests when no NIC traffic occurs.
        // Taking the max avoids double-counting proxy traffic that already transits the NIC.
        _reportedDown = Math.Max(_reportedDown, Math.Max(_nicSessionDown, _engineSessionDown));
        _reportedUp = Math.Max(_reportedUp, Math.Max(_nicSessionUp, _engineSessionUp));
        return (_reportedDown, _reportedUp);
    }
}

public sealed class HybridEngineDriver : IProtectionEngineDriver, IAsyncDisposable
{
    private static readonly TunnelEndpoint[] DefaultUpstreamLatencyEndpoints =
    [
        new("1.1.1.1", 443, TransportProtocol.DpiBypass),
        new("1.0.0.1", 443, TransportProtocol.DpiBypass),
        new("8.8.8.8", 443, TransportProtocol.DpiBypass),
        new("9.9.9.9", 443, TransportProtocol.DpiBypass),
    ];

    private readonly TransparentDpiBypassProxy _smartProxy;
    private readonly LocalDnsProxyServer _dnsProxy;
    private readonly ITunnelOrchestrator _tunnelOrchestrator;
    private readonly IAnycastEndpointProber _prober;
    private readonly ISystemProxyManager _systemProxy;
    private readonly RadixNetShieldFilterEngine _netShield;
    private readonly INetShieldBlocklistUpdater _blocklistUpdater;
    private readonly IAegisConfiguration _config;
    private readonly IEntityMapper _mapper;
    private readonly BroadcastStreamHub<EndpointProbeSummaryIpcEntity> _probeHub;
    private readonly BroadcastStreamHub<DomainRouteEventIpcEntity> _domainEventsHub;
    private readonly BroadcastStreamHub<NetShieldStatsIpcEntity> _netShieldHub;
    private readonly BroadcastStreamHub<TelemetryMetricsIpcEntity> _telemetryHub;
    private readonly IAegisLogger _logger;

    // Refreshed by the background health check so latency is a live measurement.
    private volatile EndpointProbeResult? _lastProbeResult;
    private volatile TunnelEndpoint? _latencyProbeEndpoint;
    private AegisSettings _activeSettings = new();
    private CancellationTokenSource? _telemetryCts;
    private Task? _telemetryTask;

    private readonly object _trafficSync = new();
    private readonly SessionTrafficAccumulator _trafficAccumulator = new();
    private volatile bool _isSessionActive;

    private static readonly TimeSpan ProbeRefreshInterval = TimeSpan.FromSeconds(5);
    private DateTime _lastProbeRefreshUtc = DateTime.MinValue;
    private int _probeRefreshInFlight;
    private int _consecutiveProbeFailures;

    private int _blocklistsHydrated;
    private int _blocklistsHydrating;

    internal Func<IReadOnlyList<NicByteSample>> NicSampler { get; set; } = ReadActiveInternetInterfaceCounters;

    public HybridEngineDriver(
        TransparentDpiBypassProxy smartProxy,
        LocalDnsProxyServer dnsProxy,
        ITunnelOrchestrator tunnelOrchestrator,
        IAnycastEndpointProber prober,
        ISystemProxyManager systemProxy,
        RadixNetShieldFilterEngine netShield,
        INetShieldBlocklistUpdater blocklistUpdater,
        IAegisConfiguration config,
        IEntityMapper mapper,
        BroadcastStreamHub<EndpointProbeSummaryIpcEntity> probeHub,
        BroadcastStreamHub<DomainRouteEventIpcEntity> domainEventsHub,
        BroadcastStreamHub<NetShieldStatsIpcEntity> netShieldHub,
        BroadcastStreamHub<TelemetryMetricsIpcEntity> telemetryHub,
        IAegisLogger logger)
    {
        _smartProxy = smartProxy;
        _dnsProxy = dnsProxy;
        _tunnelOrchestrator = tunnelOrchestrator;
        _prober = prober;
        _systemProxy = systemProxy;
        _netShield = netShield;
        _blocklistUpdater = blocklistUpdater;
        _config = config;
        _mapper = mapper;
        _probeHub = probeHub;
        _domainEventsHub = domainEventsHub;
        _netShieldHub = netShieldHub;
        _telemetryHub = telemetryHub;
        _logger = logger;

        _smartProxy.DomainRouted += OnDomainRouted;
        _smartProxy.DomainBlocked += OnDomainBlocked;
        _dnsProxy.DomainBlocked += OnDomainBlocked;
    }

    public async Task<EngineProbeOutcome> ProbeAsync(AegisSettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Volatile.Write(ref _activeSettings, settings);
        Volatile.Write(ref _consecutiveProbeFailures, 0);

        _dnsProxy.ActiveNetShieldLevel = settings.NetShield;
        _smartProxy.UpdateSettings(settings);
        if (settings.NetShield != NetShieldLevel.Off)
        {
            TryStartBlocklistHydration();
        }

        if (!_dnsProxy.IsRunning)
        {
            try
            {
                await _dnsProxy.StartAsync(_config.LocalDnsProxyPort, ct);
            }
            catch (Exception)
            {
                await _dnsProxy.StartAsync(0, ct);
            }
        }

        if (settings.Mode == OperatingMode.ZeroVpnIpAccelerator)
        {
            EndpointProbeResult upstreamBest = await ProbeBestUpstreamLatencyAsync(settings, ct);
            _lastProbeResult = upstreamBest;
            _latencyProbeEndpoint = upstreamBest.Endpoint;
            _lastProbeRefreshUtc = DateTime.UtcNow;
            PublishProbe(upstreamBest);
            return new EngineProbeOutcome(true, "127.0.0.1", _dnsProxy.BoundPort, TransportProtocol.DpiBypass);
        }

        EndpointProbeResult tunnelResult = await _tunnelOrchestrator.ConnectAsync(settings, ct);
        _lastProbeResult = tunnelResult;

        if (tunnelResult.HandshakeSucceeded && tunnelResult.RttMs > 0)
        {
            _latencyProbeEndpoint = tunnelResult.Endpoint;
            _lastProbeRefreshUtc = DateTime.UtcNow;
            PublishProbe(tunnelResult);
        }
        else if (settings.Mode == OperatingMode.SmartHybrid)
        {
            EndpointProbeResult fallbackBest = await ProbeBestUpstreamLatencyAsync(settings, ct);
            if (fallbackBest.HandshakeSucceeded && fallbackBest.RttMs > 0)
            {
                _lastProbeResult = fallbackBest;
                _latencyProbeEndpoint = fallbackBest.Endpoint;
                _lastProbeRefreshUtc = DateTime.UtcNow;
                PublishProbe(fallbackBest);
            }
            else
            {
                _latencyProbeEndpoint = tunnelResult.Endpoint;
                _lastProbeRefreshUtc = DateTime.UtcNow;
                PublishProbe(tunnelResult);
            }

            return new EngineProbeOutcome(true, "127.0.0.1", _dnsProxy.BoundPort, TransportProtocol.DpiBypass);
        }
        else if (settings.Mode == OperatingMode.FullAnycastPrivacy)
        {
            EndpointProbeResult fallbackBest = await ProbeBestUpstreamLatencyAsync(settings, ct);
            if (fallbackBest.HandshakeSucceeded && fallbackBest.RttMs > 0)
            {
                _lastProbeResult = fallbackBest;
                _latencyProbeEndpoint = fallbackBest.Endpoint;
                _lastProbeRefreshUtc = DateTime.UtcNow;
                PublishProbe(fallbackBest);

                return new EngineProbeOutcome(
                    Succeeded: true,
                    EndpointIp: tunnelResult.Endpoint.IpAddress,
                    EndpointPort: tunnelResult.Endpoint.Port,
                    SelectedProtocol: tunnelResult.Endpoint.Protocol);
            }

            _latencyProbeEndpoint = tunnelResult.Endpoint;
            _lastProbeRefreshUtc = DateTime.UtcNow;
            PublishProbe(tunnelResult);

            return new EngineProbeOutcome(
                Succeeded: false,
                EndpointIp: tunnelResult.Endpoint.IpAddress,
                EndpointPort: tunnelResult.Endpoint.Port,
                SelectedProtocol: tunnelResult.Endpoint.Protocol,
                Error: ProtectionError.EndpointProbeFailed,
                ErrorMessage: "No reachable Anycast or upstream endpoint responded to probe.");
        }
        else
        {
            _latencyProbeEndpoint = tunnelResult.Endpoint;
            _lastProbeRefreshUtc = DateTime.UtcNow;
            PublishProbe(tunnelResult);
        }

        return new EngineProbeOutcome(
            Succeeded: tunnelResult.HandshakeSucceeded,
            EndpointIp: tunnelResult.Endpoint.IpAddress,
            EndpointPort: tunnelResult.Endpoint.Port,
            SelectedProtocol: tunnelResult.Endpoint.Protocol);
    }

    public async Task<EngineConnectOutcome> ConnectAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(probe);

        Volatile.Write(ref _activeSettings, settings);
        _dnsProxy.ActiveNetShieldLevel = settings.NetShield;
        _smartProxy.UpdateSettings(settings);
        if (settings.NetShield != NetShieldLevel.Off)
        {
            TryStartBlocklistHydration();
        }

        if (!_smartProxy.IsRunning)
        {
            await _smartProxy.StartAsync(_config.LocalSmartProxyPort, settings, ct);
        }

        await _systemProxy.ApplyLocalProxyAsync("127.0.0.1", _smartProxy.BoundPort, ct);

        ResetTrafficAccounting();
        _isSessionActive = true;
        _ = GetCurrentTraffic();

        StartTelemetryLoop();
        PublishNetShieldSnapshot(lastBlockedDomain: _netShield.LastBlockedDomain);
        if (settings.NetShield != NetShieldLevel.Off)
        {
            TryStartBlocklistHydration();
        }

        return new EngineConnectOutcome(
            Succeeded: true,
            TransportBlocked: false,
            ActiveProtocol: probe.SelectedProtocol,
            NegotiatedMtu: _config.TunnelTuning.MaxMtu,
            LocalProxyPort: _smartProxy.BoundPort);
    }

    public Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ct.ThrowIfCancellationRequested();

        Volatile.Write(ref _activeSettings, settings);
        _dnsProxy.ActiveNetShieldLevel = settings.NetShield;
        _smartProxy.UpdateSettings(settings);
        if (settings.NetShield != NetShieldLevel.Off)
        {
            TryStartBlocklistHydration();
        }

        if (_isSessionActive && settings.Mode == OperatingMode.ZeroVpnIpAccelerator)
        {
            _latencyProbeEndpoint = BuildUpstreamLatencyCandidates(settings)[0];
            _lastProbeRefreshUtc = DateTime.MinValue;
        }

        return Task.CompletedTask;
    }

    public async Task<EngineConnectOutcome> FailoverAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
    {
        AegisSettings stealthSettings = settings with { PreferredProtocol = TransportProtocol.StealthTls };
        EndpointProbeResult result = await _tunnelOrchestrator.ConnectAsync(stealthSettings, ct);
        _lastProbeResult = result;
        _latencyProbeEndpoint = result.Endpoint;
        _lastProbeRefreshUtc = DateTime.UtcNow;
        Volatile.Write(ref _consecutiveProbeFailures, 0);
        PublishProbe(result);
        return new EngineConnectOutcome(
            Succeeded: true,
            TransportBlocked: false,
            ActiveProtocol: result.Endpoint.Protocol,
            NegotiatedMtu: _config.TunnelTuning.MinMtu);
    }

    public async Task DisconnectAsync(CancellationToken ct)
    {
        StopTelemetryLoop();
        _isSessionActive = false;
        _lastProbeResult = null;
        _latencyProbeEndpoint = null;
        _lastProbeRefreshUtc = DateTime.MinValue;
        Volatile.Write(ref _consecutiveProbeFailures, 0);
        ResetTrafficAccounting();

        if (_systemProxy.IsProxyActive)
        {
            await _systemProxy.RestoreOriginalProxyAsync(ct);
        }
        await _tunnelOrchestrator.DisconnectAsync(ct);
        await _smartProxy.StopAsync(ct);
        await _dnsProxy.StopAsync(ct);
    }

    public NetworkTraffic GetCurrentTraffic()
    {
        if (!_isSessionActive)
        {
            return new NetworkTraffic(0, 0, DateTime.UtcNow);
        }

        lock (_trafficSync)
        {
            if (!_isSessionActive)
            {
                return new NetworkTraffic(0, 0, DateTime.UtcNow);
            }

            IReadOnlyList<NicByteSample> nics = NicSampler();
            NetworkTraffic proxyTraffic = _smartProxy.GetTrafficSnapshot();
            NetworkTraffic tunnelTraffic = _tunnelOrchestrator.GetTrafficAsync().GetAwaiter().GetResult();
            ulong engineRx = proxyTraffic.BytesDownloaded + tunnelTraffic.BytesDownloaded;
            ulong engineTx = proxyTraffic.BytesUploaded + tunnelTraffic.BytesUploaded;

            (ulong down, ulong up) = _trafficAccumulator.Sample(nics, engineRx, engineTx);
            return new NetworkTraffic(down, up, DateTime.UtcNow);
        }
    }

    private void ResetTrafficAccounting()
    {
        lock (_trafficSync)
        {
            _trafficAccumulator.Reset();
        }
    }

    private static IReadOnlyList<NicByteSample> ReadActiveInternetInterfaceCounters()
    {
        var snapshots = new List<NicInterfaceSnapshot>();
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up
                        || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    {
                        continue;
                    }

                    bool hasGateway = false;
                    try
                    {
                        hasGateway = nic.GetIPProperties().GatewayAddresses.Count > 0;
                    }
                    catch (Exception)
                    {
                    }

                    IPInterfaceStatistics stats = nic.GetIPStatistics();
                    ulong rx = (ulong)Math.Max(0, stats.BytesReceived);
                    ulong tx = (ulong)Math.Max(0, stats.BytesSent);

                    snapshots.Add(new NicInterfaceSnapshot(
                        nic.Id,
                        nic.Name ?? string.Empty,
                        nic.Description ?? string.Empty,
                        nic.NetworkInterfaceType,
                        nic.OperationalStatus,
                        hasGateway,
                        rx,
                        tx));
                }
                catch (Exception)
                {
                }
            }
        }
        catch (Exception)
        {
        }

        return NetworkTrafficAccounting.SelectActiveInternetInterfaces(snapshots);
    }

    internal static IReadOnlyList<TunnelEndpoint> BuildUpstreamLatencyCandidates(AegisSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.CustomDnsServers.Count > 0)
        {
            var custom = new List<TunnelEndpoint>(settings.CustomDnsServers.Count);
            foreach (string raw in settings.CustomDnsServers)
            {
                if (IPAddress.TryParse(raw?.Trim(), out IPAddress? ip))
                {
                    custom.Add(new TunnelEndpoint(ip.ToString(), 443, TransportProtocol.DpiBypass));
                }
            }

            if (custom.Count > 0)
            {
                return custom;
            }
        }

        return DefaultUpstreamLatencyEndpoints;
    }

    private async Task<EndpointProbeResult> ProbeBestUpstreamLatencyAsync(AegisSettings settings, CancellationToken ct)
    {
        IReadOnlyList<TunnelEndpoint> candidates = BuildUpstreamLatencyCandidates(settings);
        IReadOnlyList<EndpointProbeResult> ranked = await _prober.ProbeAsync(candidates, ct);
        return ranked.FirstOrDefault(r => r.HandshakeSucceeded && r.RttMs > 0)
            ?? ranked.FirstOrDefault()
            ?? new EndpointProbeResult(candidates[0], 0.0, 0.0, 0.0, HandshakeSucceeded: false, CompositeScore: 10_000.0);
    }

    public async ValueTask DisposeAsync()
    {
        _smartProxy.DomainRouted -= OnDomainRouted;
        _smartProxy.DomainBlocked -= OnDomainBlocked;
        _dnsProxy.DomainBlocked -= OnDomainBlocked;
        await DisconnectAsync(CancellationToken.None);
    }

    private void PublishProbe(EndpointProbeResult result)
    {
        _probeHub.Publish(new EndpointProbeSummaryIpcEntity
        {
            EndpointIp = result.Endpoint.IpAddress,
            Port = result.Endpoint.Port,
            Protocol = (TransportProtocolIpc)result.Endpoint.Protocol,
            RttMs = result.RttMs,
            PacketLossPercent = result.PacketLossPercent,
            HandshakeSucceeded = result.HandshakeSucceeded,
        });
    }

    private void OnDomainRouted(object? sender, DomainRoutingDecision decision)
    {
        _domainEventsHub.Publish(new DomainRouteEventIpcEntity
        {
            Domain = decision.Domain,
            Engine = _mapper.Map<RoutingEngineKind, RoutingEngineIpc>(decision.Engine),
            Reason = decision.Reason,
            IsUserOverride = decision.IsUserOverride,
            UtcTimestamp = decision.UtcTimestamp,
        });
    }

    private void OnDomainBlocked(object? sender, BlockedDomainEvent blocked)
        => PublishNetShieldSnapshot(blocked.Domain);

    private void PublishNetShieldSnapshot(string? lastBlockedDomain)
    {
        NetShieldStats stats = _netShield.GetStats();
        _netShieldHub.Publish(new NetShieldStatsIpcEntity
        {
            MalwareBlocked = stats.MalwareBlocked,
            AdsBlocked = stats.AdsBlocked,
            TrackersBlocked = stats.TrackersBlocked,
            AdultBlocked = stats.AdultBlocked,
            LastBlockedDomain = lastBlockedDomain ?? _netShield.LastBlockedDomain,
            UtcTimestamp = stats.UtcTimestamp,
        });
    }

    private void StartTelemetryLoop()
    {
        StopTelemetryLoop();
        _telemetryCts = new CancellationTokenSource();
        CancellationToken token = _telemetryCts.Token;
        _telemetryTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                // Seed inside the try so a transient counter read failure cannot fault the
                // pump task before the loop even starts.
                NetworkTraffic prev = GetCurrentTraffic();
                DateTime prevTimestamp = DateTime.UtcNow;

                // Publish initial latency metrics immediately so the UI renders ping/jitter/loss
                // right away without waiting for the first periodic tick.
                PublishTelemetrySnapshot(rxRate: 0, txRate: 0, prevTimestamp);

                while (await timer.WaitForNextTickAsync(token))
                {
                    NetworkTraffic curr = GetCurrentTraffic();
                    DateTime now = DateTime.UtcNow;
                    double elapsedSeconds = Math.Clamp((now - prevTimestamp).TotalSeconds, 0.05, 10.0);
                    ulong rxRate = curr.BytesDownloaded >= prev.BytesDownloaded
                        ? (ulong)((curr.BytesDownloaded - prev.BytesDownloaded) / elapsedSeconds)
                        : 0;
                    ulong txRate = curr.BytesUploaded >= prev.BytesUploaded
                        ? (ulong)((curr.BytesUploaded - prev.BytesUploaded) / elapsedSeconds)
                        : 0;
                    prev = curr;
                    prevTimestamp = now;

                    // Re-measure latency in the background so the ping is live instead of
                    // repeating whatever was captured when the tunnel connected.
                    MaybeRefreshEndpointProbe(token);

                    PublishTelemetrySnapshot(rxRate, txRate, now);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.Warn("Telemetry", $"Telemetry pump stopped: {ex.Message}");
            }
        }, CancellationToken.None);
    }

    private void PublishTelemetrySnapshot(ulong rxRate, ulong txRate, DateTime utcNow)
    {
        EndpointProbeResult? probe = _lastProbeResult;
        bool hasLatency = probe is { HandshakeSucceeded: true } && probe.RttMs > 0;
        _telemetryHub.Publish(new TelemetryMetricsIpcEntity
        {
            RttMs = hasLatency ? probe!.RttMs : 0.0,
            JitterMs = hasLatency ? probe!.JitterMs : 0.0,
            PacketLossPercent = hasLatency ? probe!.PacketLossPercent : 0.0,
            RxBytesPerSec = rxRate,
            TxBytesPerSec = txRate,
            UtcTimestamp = utcNow,
        });
    }

    private void TryStartBlocklistHydration()
    {
        if (Volatile.Read(ref _blocklistsHydrated) == 1)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _blocklistsHydrating, 1, 0) == 0)
        {
            _ = Task.Run(HydrateBlocklistsAsync, CancellationToken.None);
        }
    }

    private async Task HydrateBlocklistsAsync()
    {
        try
        {
            int loaded = await _blocklistUpdater.RefreshListsAsync(CancellationToken.None);
            bool hasRealFeeds = _blocklistUpdater is NetShieldBlocklistUpdater updater
                ? updater.HasCachedFeeds
                : loaded > 20;

            if (hasRealFeeds)
            {
                Volatile.Write(ref _blocklistsHydrated, 1);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("NetShield", $"Background blocklist hydration warning: {ex.Message}");
        }
        finally
        {
            Volatile.Write(ref _blocklistsHydrating, 0);
        }
    }

    private void StopTelemetryLoop()
    {
        _telemetryCts?.Cancel();
        _telemetryCts?.Dispose();
        _telemetryCts = null;
        _telemetryTask = null;
    }

    private void MaybeRefreshEndpointProbe(CancellationToken ct)
    {
        TunnelEndpoint? target = _latencyProbeEndpoint ?? _lastProbeResult?.Endpoint;
        if (target is null)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (now - _lastProbeRefreshUtc < ProbeRefreshInterval)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _probeRefreshInFlight, 1, 0) != 0)
        {
            return;
        }

        _lastProbeRefreshUtc = now;
        _ = RefreshEndpointProbeAsync(target, ct);
    }

    private async Task RefreshEndpointProbeAsync(TunnelEndpoint endpoint, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<EndpointProbeResult> results = await _prober.ProbeAsync([endpoint], ct);
            EndpointProbeResult? candidate = results.Count > 0 ? results[0] : null;
            EndpointProbeResult? winning = candidate is { HandshakeSucceeded: true, RttMs: > 0 }
                ? candidate with { Endpoint = endpoint }
                : null;

            if (winning is null)
            {
                var fallbackCandidates = new List<TunnelEndpoint>();
                if (_prober is AnycastEndpointProber concreteProber
                    && concreteProber.PreWarmedBackupEndpoint is { } backup
                    && !string.Equals(backup.IpAddress, endpoint.IpAddress, StringComparison.OrdinalIgnoreCase))
                {
                    fallbackCandidates.Add(backup);
                }

                AegisSettings currentSettings = Volatile.Read(ref _activeSettings);
                if (currentSettings.Mode != OperatingMode.FullAnycastPrivacy)
                {
                    foreach (TunnelEndpoint upstream in BuildUpstreamLatencyCandidates(currentSettings))
                    {
                        if (!string.Equals(upstream.IpAddress, endpoint.IpAddress, StringComparison.OrdinalIgnoreCase))
                        {
                            fallbackCandidates.Add(upstream);
                        }
                    }
                }

                if (fallbackCandidates.Count > 0)
                {
                    IReadOnlyList<EndpointProbeResult> fallbackRanked = await _prober.ProbeAsync(fallbackCandidates, ct);
                    winning = fallbackRanked.FirstOrDefault(r => r.HandshakeSucceeded && r.RttMs > 0);
                }
            }

            if (winning is not null)
            {
                Volatile.Write(ref _consecutiveProbeFailures, 0);
                _lastProbeResult = winning;
                _latencyProbeEndpoint = winning.Endpoint;
                PublishProbe(winning);
                return;
            }

            int failures = Interlocked.Increment(ref _consecutiveProbeFailures);
            if (failures >= 2)
            {
                EndpointProbeResult failed = candidate is not null
                    ? candidate with { Endpoint = endpoint, HandshakeSucceeded = false, RttMs = 0.0, JitterMs = 0.0 }
                    : new EndpointProbeResult(endpoint, 0.0, 0.0, 100.0, HandshakeSucceeded: false, CompositeScore: 10_000.0);
                _lastProbeResult = failed;
                PublishProbe(failed);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Warn("Telemetry", $"Latency refresh failed for {endpoint.IpAddress}:{endpoint.Port}: {ex.Message}");
        }
        finally
        {
            Volatile.Write(ref _probeRefreshInFlight, 0);
        }
    }
}
