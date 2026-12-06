using System.Net;
using System.Text;
using AegisWarp.Common.Core;
using AegisWarp.Configurations;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Crypto;
using AegisWarp.Crypto.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Engines.Tunnel;
using AegisWarp.Logging;
using AegisWarp.Serialization.Json;
using Xunit;

namespace AegisWarp.Engines.Tests;

public sealed class EngineBTunnelAndProberTests
{
    private sealed class MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class MockProbeTransport(IReadOnlyDictionary<string, EndpointProbeSample> table) : IEndpointProbeTransport
    {
        public Task<EndpointProbeSample> ProbeEndpointAsync(TunnelEndpoint endpoint, int timeoutMs, CancellationToken ct) =>
            Task.FromResult(table[endpoint.IpAddress]);
    }

    private sealed class MockMtuSender(int maxAcceptedPayloadBytes) : IMtuProbeSender
    {
        public int ProbeCount { get; private set; }

        public Task<bool> CanTransmitPayloadAsync(string targetIp, int targetPort, int payloadSizeBytes, CancellationToken ct)
        {
            ProbeCount++;
            return Task.FromResult(payloadSizeBytes <= maxAcceptedPayloadBytes);
        }
    }

    [Fact]
    public async Task WarpAnonymousProvisioner_RegistersWithoutAccountsAndCachesWithDpapi()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "AegisWarpTests_" + Guid.NewGuid().ToString("N"));
        string credPath = Path.Combine(tempDir, "warp.dpapi");
        string? capturedBody = null;

        try
        {
            var handler = new MockHttpHandler(req =>
            {
                capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                const string json = """
                {
                  "id": "anon-device-123",
                  "config": {
                    "client_id": "AQID",
                    "interface": { "addresses": { "v4": "172.16.0.2", "v6": "fd01:5ca1:ab1e::2" } },
                    "peers": [
                      {
                        "public_key": "bmXOC+F1FxEMF9dyiK2H5/1SUtzH0JuVo51h2wPfgyo=",
                        "endpoint": { "v4": "162.159.192.5:2408", "v6": "[2606:4700:d0::a29f:c005]:2408" }
                      }
                    ]
                  }
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            });

            var storage = new DpapiProtectedFileStorage(new SystemTextJsonSerializer());
            var provisioner = new WarpAnonymousProvisioner(new X25519KeyGenerator(), storage, credPath, handler);

            WarpAnonymousCredential first = await provisioner.ProvisionOrLoadCredentialAsync();
            Assert.Equal("anon-device-123", first.DeviceId);
            Assert.Equal("162.159.192.5", first.EndpointHost);
            Assert.Equal(2408, first.EndpointPort);
            Assert.NotNull(capturedBody);
            Assert.DoesNotContain("email", capturedBody!, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("password", capturedBody!, StringComparison.OrdinalIgnoreCase);

            // Second load reads from DPAPI storage without touching network
            var failHandler = new MockHttpHandler(_ => throw new InvalidOperationException("Should use DPAPI cache."));
            var provisioner2 = new WarpAnonymousProvisioner(new X25519KeyGenerator(), storage, credPath, failHandler);
            WarpAnonymousCredential second = await provisioner2.ProvisionOrLoadCredentialAsync();
            Assert.Equal(first.PrivateKeyBase64, second.PrivateKeyBase64);
            Assert.Equal(first.PeerPublicKeyBase64, second.PeerPublicKeyBase64);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AnycastEndpointProber_SelectsLowestLatencyCleanEndpointAndPreWarmsBackup()
    {
        var samples = new Dictionary<string, EndpointProbeSample>
        {
            ["162.159.192.1"] = new(RttMs: 95, JitterMs: 12, PacketLossPercent: 3, HandshakeSucceeded: true),
            ["162.159.192.2"] = new(RttMs: 12, JitterMs: 1, PacketLossPercent: 0, HandshakeSucceeded: true),
            ["162.159.193.1"] = new(RttMs: 24, JitterMs: 2, PacketLossPercent: 0, HandshakeSucceeded: true),
            ["162.159.195.1"] = new(RttMs: 5, JitterMs: 0, PacketLossPercent: 0, HandshakeSucceeded: false),
        };

        var prober = new AnycastEndpointProber(new MockProbeTransport(samples));
        TunnelEndpoint[] candidates = samples.Keys.Select(ip => new TunnelEndpoint(ip, 2408, TransportProtocol.WireGuardUdp)).ToArray();

        IReadOnlyList<EndpointProbeResult> ranked = await prober.ProbeAsync(candidates);

        Assert.Equal("162.159.192.2", ranked[0].Endpoint.IpAddress);
        Assert.Equal(12, ranked[0].RttMs);
        Assert.NotNull(prober.PreWarmedBackupEndpoint);
        Assert.Equal("162.159.193.1", prober.PreWarmedBackupEndpoint!.IpAddress);
    }

    [Fact]
    public async Task PathMtuDiscoverer_BinarySearchesExactMtuInEightOrFewerProbes()
    {
        var sender = new MockMtuSender(maxAcceptedPayloadBytes: 1380 - 28);
        var discoverer = new PathMtuDiscoverer(sender);

        int mtu = await discoverer.DiscoverMtuAsync("162.159.192.2", 2408, 1280, 1420);
        Assert.Equal(1380, mtu);
        Assert.InRange(sender.ProbeCount, 1, 8);
    }

    [Fact]
    public async Task TunnelOrchestrator_FallsBackToStealthWhenUdpAndMasqueAreBlocked()
    {
        var logger = new InMemoryRingLogger();
        var wg = new WireGuardNtTransport(logger) { SimulateBlocked = true };
        var obf = new ObfuscatedUdpTransport(logger) { SimulateBlocked = true };
        var masque = new MasqueHttp3Transport(logger) { SimulateBlocked = true };
        var stealth = new StealthUtlsTransport(logger) { SimulateBlocked = false };

        var mockProvisioner = new StubProvisioner();
        var samples = new Dictionary<string, EndpointProbeSample>
        {
            ["162.159.192.1"] = new(15, 1, 0, true),
            ["162.159.193.1"] = new(35, 2, 0, true),
            ["162.159.195.1"] = new(40, 2, 0, true),
            ["188.114.96.1"] = new(50, 2, 0, true),
        };
        var prober = new AnycastEndpointProber(new MockProbeTransport(samples));
        var mtu = new PathMtuDiscoverer(new MockMtuSender(1420 - 28));

        var orchestrator = new TunnelOrchestrator(
            new X25519KeyGenerator(),
            mockProvisioner,
            prober,
            mtu,
            new DefaultAegisConfiguration(),
            [wg, obf, masque, stealth],
            logger);

        EndpointProbeResult connected = await orchestrator.ConnectAsync(new AegisSettings { PreferredProtocol = TransportProtocol.Auto });

        Assert.Equal(TransportProtocol.StealthTls, connected.Endpoint.Protocol);
        Assert.Equal(443, connected.Endpoint.Port);
        Assert.Equal(TransportProtocol.StealthTls, orchestrator.ActiveProtocol);

        NetworkTraffic traffic = await orchestrator.GetTrafficAsync();
        Assert.True(traffic.BytesDownloaded > 0);
        await orchestrator.DisconnectAsync();
        Assert.Null(orchestrator.ActiveProtocol);
    }

    [Fact]
    public void ObfuscationMasqueAndByoConfigCodecs_RoundtripCleanly()
    {
        byte[] wgData = [4, 0, 0, 0, 10, 20, 30, 40];
        var obfParams = new AmneziaObfuscationParams();
        byte[] encoded = ObfuscatedUdpTransport.EncodeDataPacket(wgData, obfParams);
        byte[] decoded = ObfuscatedUdpTransport.DecodeDataPacket(encoded, obfParams);
        Assert.Equal(wgData, decoded);

        byte[] payload = "masque-inner-wg"u8.ToArray();
        byte[] capsule = MasqueHttp3Transport.EncodeDatagramCapsule(payload);
        Assert.Equal(payload, MasqueHttp3Transport.DecodeDatagramCapsule(capsule));

        const string amneziaIni = """
            [Interface]
            PrivateKey = cHJpdmF0ZS1rZXktYmFzZTY0
            Address = 10.8.0.2/32
            Jc = 5
            S1 = 12
            S2 = 20
            H1 = 1111

            [Peer]
            PublicKey = cHVibGljLWtleS1iYXNlNjQ=
            Endpoint = 198.51.100.10:51820
            AllowedIPs = 0.0.0.0/0, ::/0
            """;
        ParsedByoTunnelConfig parsed = ByoConfigTransport.ParseIniConfig(amneziaIni);
        Assert.Equal(TransportProtocol.ObfuscatedUdp, parsed.Protocol);
        Assert.Equal("198.51.100.10", parsed.EndpointHost);
        Assert.Equal(51820, parsed.EndpointPort);
        Assert.NotNull(parsed.Obfuscation);
        Assert.Equal(5, parsed.Obfuscation!.Jc);
    }

    [Fact]
    public void UdpAnycastProbeTransport_MapsWarpUdpPortsToTcp443AndPreservesCustomPort()
    {
        Assert.Equal(443, UdpAnycastProbeTransport.ResolveTcpProbePort(new TunnelEndpoint("162.159.192.1", 2408, TransportProtocol.WireGuardUdp)));
        Assert.Equal(443, UdpAnycastProbeTransport.ResolveTcpProbePort(new TunnelEndpoint("162.159.192.1", 500, TransportProtocol.ObfuscatedUdp)));
        Assert.Equal(443, UdpAnycastProbeTransport.ResolveTcpProbePort(new TunnelEndpoint("162.159.192.1", 1701, TransportProtocol.WireGuardUdp)));
        Assert.Equal(443, UdpAnycastProbeTransport.ResolveTcpProbePort(new TunnelEndpoint("162.159.192.1", 4500, TransportProtocol.MasqueHttp3)));
        Assert.Equal(443, UdpAnycastProbeTransport.ResolveTcpProbePort(new TunnelEndpoint("1.1.1.1", 0, TransportProtocol.DpiBypass)));
        Assert.Equal(8443, UdpAnycastProbeTransport.ResolveTcpProbePort(new TunnelEndpoint("198.51.100.10", 8443, TransportProtocol.CustomConfig)));
    }

    [Fact]
    public void BuildDefaultCandidates_Take4_SpansFourDistinctAnycastCidrs()
    {
        IReadOnlyList<TunnelEndpoint> topFour = AnycastEndpointProber.BuildDefaultCandidates().Take(4).ToList();

        Assert.Equal(
            ["162.159.192.1", "162.159.193.1", "162.159.195.1", "188.114.96.1"],
            topFour.Select(e => e.IpAddress).ToArray());
    }

    [Fact]
    public async Task WarpAnonymousProvisioner_RecoversFromCorruptOrMismatchedDpapiCache()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "AegisWarpTests_" + Guid.NewGuid().ToString("N"));
        string credPath = Path.Combine(tempDir, "warp.dpapi");
        Directory.CreateDirectory(tempDir);
        try
        {
            await File.WriteAllBytesAsync(credPath, [0x01, 0x02, 0x03, 0x04, 0x05]);

            var handler = new MockHttpHandler(_ =>
            {
                const string json = """
                {
                  "id": "anon-device-recovered",
                  "config": {
                    "client_id": "AQID",
                    "interface": { "addresses": { "v4": "172.16.0.2", "v6": "fd01:5ca1:ab1e::2" } },
                    "peers": [
                      {
                        "public_key": "bmXOC+F1FxEMF9dyiK2H5/1SUtzH0JuVo51h2wPfgyo=",
                        "endpoint": { "v4": "162.159.193.1:2408" }
                      }
                    ]
                  }
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            });

            var storage = new DpapiProtectedFileStorage(new SystemTextJsonSerializer());
            var provisioner = new WarpAnonymousProvisioner(new X25519KeyGenerator(), storage, credPath, handler);

            WarpAnonymousCredential cred = await provisioner.ProvisionOrLoadCredentialAsync();
            Assert.Equal("anon-device-recovered", cred.DeviceId);
            Assert.Equal("162.159.193.1", cred.EndpointHost);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class StubProvisioner : IAnycastProvisioner
    {
        public Task<TunnelEndpoint> ProvisionAnonymousEndpointAsync(X25519KeyPair clientKeys, CancellationToken ct = default) =>
            Task.FromResult(new TunnelEndpoint("162.159.192.1", 2408, TransportProtocol.WireGuardUdp, "server-pub-key"));
    }
}
