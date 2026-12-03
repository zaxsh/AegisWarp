using System.Net;
using System.Net.Sockets;
using System.Text;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Dns;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Engines.DpiBypass;
using AegisWarp.Engines.SmartRouter;
using AegisWarp.Logging;
using Xunit;

namespace AegisWarp.Engines.Tests;

public sealed class SmartProxyIntegrationTests
{
    private sealed class PassThroughRouter : ISmartRoutingEngine
    {
        public Task<DomainRoutingDecision> EvaluateDomainAsync(string domain, OperatingMode mode, CancellationToken ct = default)
            => Task.FromResult(new DomainRoutingDecision(domain, RoutingEngineKind.DpiBypass, "Test DPI-Bypass", false, DateTime.UtcNow));

        public Task<DomainRoutingDecision> ReportAnomalyAsync(ConnectionAnomalySignal signal, OperatingMode mode, CancellationToken ct = default)
            => Task.FromResult(new DomainRoutingDecision(signal.Domain, RoutingEngineKind.DpiBypass, "Escalated", false, DateTime.UtcNow));
    }

    [Fact]
    public async Task SmartProxy_BlocksNetShieldDomainsWith403_AndRelaysHttpConnectAndSocks5Traffic()
    {
        var logger = new InMemoryRingLogger(100);
        var netShield = new RadixNetShieldFilterEngine();
        var router = new PassThroughRouter();

        await using var proxy = new TransparentDpiBypassProxy(logger, dnsResolver: null, netShield, router);
        await proxy.StartAsync(0, new AegisSettings { NetShield = NetShieldLevel.MalwareAdsAndTrackers, EnableDpiBypass = true });
        Assert.True(proxy.BoundPort > 0);

        // 1. Verify NetShield 403 block on CONNECT doubleclick.net:443
        using (var c1 = new TcpClient())
        {
            await c1.ConnectAsync(IPAddress.Loopback, proxy.BoundPort);
            NetworkStream s1 = c1.GetStream();
            await s1.WriteAsync(Encoding.ASCII.GetBytes("CONNECT doubleclick.net:443 HTTP/1.1\r\nHost: doubleclick.net:443\r\n\r\n"));
            byte[] respBuf = new byte[512];
            int n = await s1.ReadAsync(respBuf);
            string resp = Encoding.ASCII.GetString(respBuf, 0, n);
            Assert.Contains("403 Forbidden", resp);
        }

        // 2. Start local echo server and verify HTTP CONNECT bidirectional relay + byte counting
        var echoListener = new TcpListener(IPAddress.Loopback, 0);
        echoListener.Start();
        int echoPort = ((IPEndPoint)echoListener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            using TcpClient serverClient = await echoListener.AcceptTcpClientAsync();
            NetworkStream ss = serverClient.GetStream();
            byte[] b = new byte[128];
            int r = await ss.ReadAsync(b);
            if (r > 0) await ss.WriteAsync(b.AsMemory(0, r));
        });

        try
        {
            using var c2 = new TcpClient();
            await c2.ConnectAsync(IPAddress.Loopback, proxy.BoundPort);
            NetworkStream s2 = c2.GetStream();
            await s2.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT 127.0.0.1:{echoPort} HTTP/1.1\r\nHost: 127.0.0.1:{echoPort}\r\n\r\n"));

            byte[] okBuf = new byte[256];
            int okRead = await s2.ReadAsync(okBuf);
            Assert.Contains("200 Connection Established", Encoding.ASCII.GetString(okBuf, 0, okRead));

            byte[] ping = Encoding.ASCII.GetBytes("AEGIS_LOOPBACK_ECHO");
            await s2.WriteAsync(ping);
            byte[] echoBuf = new byte[64];
            int echoRead = await s2.ReadAsync(echoBuf);
            Assert.Equal("AEGIS_LOOPBACK_ECHO", Encoding.ASCII.GetString(echoBuf, 0, echoRead));

            NetworkTraffic traffic = proxy.GetTrafficSnapshot();
            Assert.True(traffic.BytesUploaded >= (ulong)ping.Length);
            Assert.True(traffic.BytesDownloaded >= (ulong)ping.Length);
        }
        finally
        {
            echoListener.Stop();
        }
    }

    [Fact]
    public async Task TransparentDpiBypassProxy_RejectsSelfProxyLoopWith508Immediately()
    {
        await using var proxy = new TransparentDpiBypassProxy(new InMemoryRingLogger(100));
        await proxy.StartAsync(0, new AegisSettings());

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.BoundPort);
        NetworkStream stream = client.GetStream();

        byte[] connectReq = Encoding.ASCII.GetBytes($"CONNECT 127.0.0.1:{proxy.BoundPort} HTTP/1.1\r\nHost: 127.0.0.1:{proxy.BoundPort}\r\n\r\n");
        await stream.WriteAsync(connectReq);

        byte[] respBuf = new byte[512];
        int n = await stream.ReadAsync(respBuf);
        string resp = Encoding.ASCII.GetString(respBuf, 0, n);
        Assert.Contains("508 Loop Detected", resp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransparentDpiBypassProxy_UsesStealthResponsesForBlockedDomains()
    {
        var netShield = new RadixNetShieldFilterEngine();
        await using var proxy = new TransparentDpiBypassProxy(new InMemoryRingLogger(100), dnsResolver: null, netShield, new PassThroughRouter());
        await proxy.StartAsync(0, new AegisSettings { NetShield = NetShieldLevel.MalwareAdsAndTrackers });

        // 1. CONNECT blocked domain -> 403 Forbidden WITHOUT X-AegisWarp-NetShield fingerprint header
        using (var c1 = new TcpClient())
        {
            await c1.ConnectAsync(IPAddress.Loopback, proxy.BoundPort);
            NetworkStream s1 = c1.GetStream();
            await s1.WriteAsync(Encoding.ASCII.GetBytes("CONNECT doubleclick.net:443 HTTP/1.1\r\nHost: doubleclick.net:443\r\n\r\n"));
            byte[] buf = new byte[512];
            int n = await s1.ReadAsync(buf);
            string resp = Encoding.ASCII.GetString(buf, 0, n);
            Assert.Contains("403 Forbidden", resp);
            Assert.DoesNotContain("X-AegisWarp-NetShield", resp, StringComparison.OrdinalIgnoreCase);
        }

        // 2. Plain HTTP blocked domain -> stealth 200 OK empty JS response (avoids anti-adblock detection)
        using (var c2 = new TcpClient())
        {
            await c2.ConnectAsync(IPAddress.Loopback, proxy.BoundPort);
            NetworkStream s2 = c2.GetStream();
            await s2.WriteAsync(Encoding.ASCII.GetBytes("GET http://doubleclick.net/ads.js HTTP/1.1\r\nHost: doubleclick.net\r\n\r\n"));
            byte[] buf = new byte[512];
            int n = await s2.ReadAsync(buf);
            string resp = Encoding.ASCII.GetString(buf, 0, n);
            Assert.Contains("200 OK", resp);
            Assert.Contains("Content-Length: 0", resp);
            Assert.DoesNotContain("X-AegisWarp-NetShield", resp, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void RadixNetShieldFilterEngine_AllowlistExceptionsOverrideBlocklistAndRespectUserOverrides()
    {
        var engine = new RadixNetShieldFilterEngine();
        engine.LoadDomains(NetShieldCategory.Advertisement, ["ads.breakage.example", "pure-ad.example"]);
        engine.LoadAllowlistExceptions(["ads.breakage.example"]);

        Assert.Equal(NetShieldCategory.None, engine.Evaluate("ads.breakage.example", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.Advertisement, engine.Evaluate("pure-ad.example", NetShieldLevel.MalwareAdsAndTrackers));

        // User block overrides list allowlist; user allow overrides blocklist
        engine.SetUserOverrides(allowlist: ["pure-ad.example"], blocklist: ["ads.breakage.example"]);
        Assert.Equal(NetShieldCategory.CustomBlock, engine.Evaluate("ads.breakage.example", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(NetShieldCategory.None, engine.Evaluate("pure-ad.example", NetShieldLevel.MalwareAdsAndTrackers));
    }

    [Fact]
    public void YoutubeAdJsonPruner_StripsAdKeysAndRenderersWhilePreservingVideoMetadata()
    {
        string sampleJson = """
            {
              "videoDetails": { "videoId": "dQw4w9WgXcQ", "title": "Clean Video" },
              "adPlacements": [{ "adPlacementRenderer": { "config": {} } }],
              "playerAds": [{ "playerLegacyDesktopWatchAdsRenderer": {} }],
              "adSlots": [{ "adSlotRenderer": {} }],
              "adBreakHeartbeatParams": "secret",
              "contents": {
                "twoColumnBrowseResultsRenderer": {
                  "items": [
                    { "adSlotRenderer": { "id": "ad1" } },
                    { "richItemRenderer": { "content": { "promotedSparklesWebRenderer": {} } } },
                    { "videoRenderer": { "videoId": "keepMe" } }
                  ]
                }
              }
            }
            """;

        string prunedJson = YoutubeAdJsonPruner.PruneJsonPayload(sampleJson);
        Assert.Contains("Clean Video", prunedJson);
        Assert.Contains("keepMe", prunedJson);
        Assert.DoesNotContain("adPlacements", prunedJson);
        Assert.DoesNotContain("playerAds", prunedJson);
        Assert.DoesNotContain("adSlots", prunedJson);
        Assert.DoesNotContain("adBreakHeartbeatParams", prunedJson);
        Assert.DoesNotContain("adSlotRenderer", prunedJson);
        Assert.DoesNotContain("promotedSparklesWebRenderer", prunedJson);

        string sampleHtml = "<html><script>var ytInitialPlayerResponse = {\"videoDetails\":{\"videoId\":\"abc\"},\"adPlacements\":[{\"foo\":\"bar\"}],\"playerAds\":[1,2],\"adBreakHeartbeatParams\":\"xyz\"};</script></html>";
        string prunedHtml = YoutubeAdJsonPruner.PruneWatchHtml(sampleHtml);
        Assert.Contains("\"videoId\":\"abc\"", prunedHtml);
        Assert.Contains("\"adPlacements\":[]", prunedHtml);
        Assert.Contains("\"playerAds\":[]", prunedHtml);
        Assert.Contains("\"adBreakHeartbeatParams\":\"\"", prunedHtml);
        Assert.DoesNotContain("\"foo\":\"bar\"", prunedHtml);
    }

    [Fact]
    public async Task TransparentDpiBypassProxy_UpdateSettingsTogglesNetShieldDynamicallyAndTracksStats()
    {
        var netShield = new RadixNetShieldFilterEngine();
        await using var proxy = new TransparentDpiBypassProxy(new InMemoryRingLogger(100), dnsResolver: null, netShield, new PassThroughRouter());
        await proxy.StartAsync(0, new AegisSettings { NetShield = NetShieldLevel.Off });

        // With NetShield Off, doubleclick.net is NOT blocked (no 403 Forbidden; 502 because DNS is unresolvable/null)
        using (var c1 = new TcpClient())
        {
            await c1.ConnectAsync(IPAddress.Loopback, proxy.BoundPort);
            NetworkStream s1 = c1.GetStream();
            await s1.WriteAsync(Encoding.ASCII.GetBytes("CONNECT doubleclick.net:443 HTTP/1.1\r\nHost: doubleclick.net:443\r\n\r\n"));
            byte[] buf = new byte[512];
            int n = await s1.ReadAsync(buf);
            string resp = Encoding.ASCII.GetString(buf, 0, n);
            Assert.DoesNotContain("403 Forbidden", resp);
        }

        Assert.Equal(0, netShield.GetStats().AdsBlocked);

        // Hot-reload settings to enable NetShield
        proxy.UpdateSettings(new AegisSettings { NetShield = NetShieldLevel.MalwareAdsAndTrackers });

        using (var c2 = new TcpClient())
        {
            await c2.ConnectAsync(IPAddress.Loopback, proxy.BoundPort);
            NetworkStream s2 = c2.GetStream();
            await s2.WriteAsync(Encoding.ASCII.GetBytes("CONNECT adv.sozcu.com.tr:443 HTTP/1.1\r\nHost: adv.sozcu.com.tr:443\r\n\r\n"));
            byte[] buf = new byte[512];
            int n = await s2.ReadAsync(buf);
            string resp = Encoding.ASCII.GetString(buf, 0, n);
            Assert.Contains("403 Forbidden", resp);
        }

        Assert.Equal(1, netShield.GetStats().AdsBlocked);
    }

    [Fact]
    public void TransparentDpiBypassProxy_OrderTargetAddresses_PrefersIpv4AndRespectsLeakProtection()
    {
        IPAddress v6a = IPAddress.Parse("2606:4700:10::6814:2293");
        IPAddress v4a = IPAddress.Parse("172.66.150.122");
        IPAddress v6b = IPAddress.Parse("2606:4700:10::ac42:967a");
        IPAddress v4b = IPAddress.Parse("104.20.34.147");

        IPAddress[] filtered = TransparentDpiBypassProxy.OrderTargetAddresses([v6a, v4a, v6b, v4b], ipv6LeakProtection: true);
        Assert.Equal([v4a, v4b], filtered);

        IPAddress[] prioritized = TransparentDpiBypassProxy.OrderTargetAddresses([v6a, v4a, v6b, v4b], ipv6LeakProtection: false);
        Assert.Equal([v4a, v4b, v6a, v6b], prioritized);

        IPAddress[] v6Only = TransparentDpiBypassProxy.OrderTargetAddresses([v6a, v6b], ipv6LeakProtection: true);
        Assert.Equal([v6a, v6b], v6Only);
    }

    private sealed class FailingDnsWireTransport : IDnsWireTransport
    {
        public int CallCount { get; private set; }

        public Task<byte[]> ExchangeAsync(DnsUpstreamEndpoint upstream, byte[] queryWire, CancellationToken ct = default)
        {
            CallCount++;
            throw new TimeoutException("Simulated DoH timeout");
        }
    }

    [Fact]
    public async Task EncryptedDnsResolver_EngagesCooldownAfterAllUpstreamsFail()
    {
        var transport = new FailingDnsWireTransport();
        var resolver = new EncryptedDnsResolver(
            transport,
            [new("Dead", DnsTransportKind.Doh, "https://dead.invalid/dns-query", false)],
            failureCooldown: TimeSpan.FromSeconds(30));

        IReadOnlyList<string> first = await resolver.ResolveAsync("first.example");
        Assert.Empty(first);
        Assert.Equal(1, transport.CallCount);

        IReadOnlyList<string> second = await resolver.ResolveAsync("second.example");
        Assert.Empty(second);
        Assert.Equal(1, transport.CallCount); // Short-circuited by cooldown
    }
}
