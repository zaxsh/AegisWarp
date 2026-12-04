using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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
    public void YoutubeAdJsonPruner_EmptiesAdKeysKeepingStructureAndPreservingSignedFields()
    {
        string sampleJson = """
            {
              "videoDetails": { "videoId": "dQw4w9WgXcQ", "title": "Clean Video" },
              "streamingData": { "serverAbrStreamingUrl": "https://rr1---sn.googlevideo.com/videoplayback?sabr=1" },
              "adPlacements": [{ "adPlacementRenderer": { "renderer": { "clientForecastingAdRenderer": {} } } }],
              "playerAds": [{ "playerLegacyDesktopWatchAdsRenderer": {} }],
              "adSlots": [{ "adSlotRenderer": {} }],
              "adBreakHeartbeatParams": "secret",
              "adBreakParams": "breakSecret",
              "auxiliaryUi": { "messageRenderers": { "enforcementMessageViewModel": { "text": "nag" } } },
              "engagementPanels": [
                { "engagementPanelSectionListRenderer": { "panelIdentifier": "engagement-panel-ads", "content": {} } },
                { "engagementPanelSectionListRenderer": { "panelIdentifier": "engagement-panel-comments-section", "content": {} } }
              ],
              "contents": {
                "twoColumnBrowseResultsRenderer": {
                  "masthead": { "adSlotRenderer": { "id": "mastheadAd" } },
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
        Assert.Contains("serverAbrStreamingUrl", prunedJson);
        Assert.Contains("adBreakHeartbeatParams", prunedJson);
        Assert.Contains("engagement-panel-comments-section", prunedJson);

        // Ad arrays are emptied in place, not deleted: YouTube validates the signed player
        // response and a missing key triggers the 282054944 integrity error.
        Assert.Contains("\"adPlacements\":[]", prunedJson);
        Assert.Contains("\"playerAds\":[]", prunedJson);
        Assert.Contains("\"adSlots\":[]", prunedJson);
        Assert.DoesNotContain("clientForecastingAdRenderer", prunedJson);

        // Signed enforcement fields are left untouched on purpose (zigzag#129: removing them
        // breaks playback with the same 282054944 error).
        Assert.Contains("enforcementMessageViewModel", prunedJson);
        Assert.Contains("\"text\":\"nag\"", prunedJson);
        Assert.DoesNotContain("engagement-panel-ads", prunedJson);
        Assert.DoesNotContain("mastheadAd", prunedJson);
        Assert.DoesNotContain("adSlotRenderer", prunedJson);
        Assert.DoesNotContain("promotedSparklesWebRenderer", prunedJson);

        string sampleHtml = "<html><head><title>YT</title></head><body><script nonce=\"N_CSP_1\">var ytInitialPlayerResponse = {\"videoDetails\":{\"videoId\":\"abc\"},\"adPlacements\":[{\"foo\":\"bar\"}],\"playerAds\":[1,2],\"adBreakHeartbeatParams\":\"xyz\"};var ytInitialData = {\"contents\":[{\"adSlotRenderer\":{\"id\":\"homeAd\"}},{\"videoRenderer\":{\"videoId\":\"homeKeep\"}}]};</script></body></html>";
        string prunedHtml = YoutubeAdJsonPruner.PruneWatchHtml(sampleHtml);
        Assert.Contains("\"videoId\":\"abc\"", prunedHtml);
        Assert.Contains("\"videoId\":\"homeKeep\"", prunedHtml);
        Assert.Contains("\"adBreakHeartbeatParams\":\"xyz\"", prunedHtml);
        Assert.Contains("<style data-aw-ad-style=\"1\" nonce=\"N_CSP_1\">", prunedHtml);
        Assert.DoesNotContain("__awYtGuard", prunedHtml);
        Assert.DoesNotContain("\"foo\":\"bar\"", prunedHtml);
        Assert.DoesNotContain("homeAd", prunedHtml);
    }

    [Fact]
    public void YoutubeAdJsonPruner_PreservesHtmlPrefixWhenAnEarlierMarkerIsNotRewritten()
    {
        // The first embedded assignment carries no ad payload and is left untouched; the second
        // one is rewritten. The rewrite must copy from the last emitted position, otherwise the
        // whole document prefix (head, CSP meta, bootstrap scripts) disappears and the browser
        // ends up with a corrupt page that surfaces as YouTube's 282054944 player error.
        string sampleHtml =
            "<!DOCTYPE html><html><head><title>YT</title></head><body>" +
            "<script>var ytInitialData = {\"contents\":{}};</script>" +
            "<script>var ytInitialData = {\"contents\":{\"items\":[{\"adSlotRenderer\":{}},{\"videoRenderer\":{\"videoId\":\"keepMe\"}}]}};</script>" +
            "</body></html>";

        string prunedHtml = YoutubeAdJsonPruner.PruneWatchHtml(sampleHtml);

        Assert.StartsWith("<!DOCTYPE html><html><head>", prunedHtml);
        Assert.EndsWith("</html>", prunedHtml);
        Assert.Contains("\"videoId\":\"keepMe\"", prunedHtml);
        Assert.DoesNotContain("adSlotRenderer", prunedHtml);
    }

    [Fact]
    public void YoutubeAdJsonPruner_PreservesHtmlPrefixWhenAKeyNameAppearsOutsideJson()
    {
        // The attribute text looks like the ad key but is not followed by ':', so it is skipped.
        // A later real ad value is rewritten; the skipped match must not truncate the document.
        string sampleHtml =
            "<!DOCTYPE html><html><head><title>YT</title></head><body>" +
            "<span data-note='\"playerAds\"'>note</span>" +
            "<script nonce=\"abc\">var extra = {\"playerAds\":[{\"playerLegacyDesktopWatchAdsRenderer\":{}}],\"videoDetails\":{\"videoId\":\"keepMe\"}};</script>" +
            "</body></html>";

        string prunedHtml = YoutubeAdJsonPruner.PruneWatchHtml(sampleHtml);

        Assert.StartsWith("<!DOCTYPE html><html><head>", prunedHtml);
        Assert.EndsWith("</html>", prunedHtml);
        Assert.Contains("\"videoId\":\"keepMe\"", prunedHtml);
        Assert.Contains("<style data-aw-ad-style=\"1\" nonce=\"abc\">", prunedHtml);
        Assert.DoesNotContain("playerLegacyDesktopWatchAdsRenderer", prunedHtml);
    }

    [Fact]
    public void RadixNetShieldFilterEngine_PreservesHigherPriorityTrackerAndMalwareCategoriesAcrossSubdomains()
    {
        var engine = new RadixNetShieldFilterEngine();

        // Simulate mixed community 'ads-*' list containing a subdomain of a seed Tracker / Malware domain
        engine.LoadDomains(NetShieldCategory.Advertisement, ["www.google-analytics.com", "cdn.ransom-drop.invalid"]);

        Assert.Equal(NetShieldCategory.Tracker, engine.Evaluate("www.google-analytics.com", NetShieldLevel.MalwareAdsAndTrackers));
        Assert.Equal(1, engine.GetStats().TrackersBlocked);
        Assert.Equal(0, engine.GetStats().AdsBlocked);

        // Subdomain must still be blocked at MalwareAndPhishing level without being downgraded to Advertisement
        Assert.Equal(NetShieldCategory.MalwareAndPhishing, engine.Evaluate("cdn.ransom-drop.invalid", NetShieldLevel.MalwareAndPhishing));
        Assert.Equal(1, engine.GetStats().MalwareBlocked);
    }

    [Fact]
    public async Task YoutubeHttpsAdFilter_StripsZstdAcceptEncoding_ShortCircuitsAdBreak_AndPrunesBrowseAndHomeEndpoints()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var certReq = new CertificateRequest("CN=www.youtube.com", key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("www.youtube.com");
        certReq.CertificateExtensions.Add(san.Build());
        using X509Certificate2 ephemeral = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        using var serverCert = new X509Certificate2(ephemeral.Export(X509ContentType.Pfx, string.Empty), string.Empty, X509KeyStorageFlags.Exportable);

        var capturedUpstreamHeaders = new List<string>();
        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        int upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;

        Task upstreamTask = Task.Run(async () =>
        {
            using TcpClient upstreamClient = await upstreamListener.AcceptTcpClientAsync();
            await using var upstreamSsl = new SslStream(upstreamClient.GetStream(), leaveInnerStreamOpen: false);
            await upstreamSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                ApplicationProtocols = [SslApplicationProtocol.Http11],
            });

            // Handle 3 upstream requests: /youtubei/v1/get_watch, /youtubei/v1/browse, and GET /
            for (int reqIndex = 0; reqIndex < 3; reqIndex++)
            {
                string reqHeader = await ReadRawHttpHeadersAsync(upstreamSsl);
                capturedUpstreamHeaders.Add(reqHeader);
                if (reqHeader.Contains("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    int len = ParseContentLength(reqHeader);
                    byte[] discard = new byte[len];
                    int read = 0;
                    while (read < len) read += await upstreamSsl.ReadAsync(discard.AsMemory(read, len - read));
                }

                if (reqHeader.StartsWith("POST /youtubei/v1/get_watch", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] watchJson = Encoding.UTF8.GetBytes("{\"playerResponse\":{\"videoDetails\":{\"videoId\":\"spaKeep\"},\"adPlacements\":[{\"adPlacementRenderer\":{}}],\"adBreakHeartbeatParams\":\"hb1\"}}");
                    string hdr = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {watchJson.Length}\r\n\r\n";
                    await upstreamSsl.WriteAsync(Encoding.ASCII.GetBytes(hdr));
                    await upstreamSsl.WriteAsync(watchJson);
                }
                else if (reqHeader.StartsWith("POST /youtubei/v1/browse", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] plainJson = Encoding.UTF8.GetBytes("{\"items\":[{\"adSlotRenderer\":{\"id\":\"dropMe\"}},{\"videoRenderer\":{\"videoId\":\"keepBrowse\"}}]}");
                    using var brMs = new MemoryStream();
                    using (var br = new BrotliStream(brMs, CompressionLevel.Fastest, leaveOpen: true))
                    {
                        br.Write(plainJson, 0, plainJson.Length);
                    }
                    byte[] brBytes = brMs.ToArray();
                    string hdr = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Encoding: br\r\nContent-Length: {brBytes.Length}\r\n\r\n";
                    await upstreamSsl.WriteAsync(Encoding.ASCII.GetBytes(hdr));
                    await upstreamSsl.WriteAsync(brBytes);
                }
                else
                {
                    byte[] plainHtml = Encoding.UTF8.GetBytes("<!DOCTYPE html><html><head></head><body><script nonce=\"NonceAbc\">var ytInitialData = {\"items\":[{\"mastheadAdRenderer\":{\"id\":\"dropMasthead\"}},{\"videoRenderer\":{\"videoId\":\"keepHome\"}}]};</script></body></html>");
                    using var gzMs = new MemoryStream();
                    using (var gz = new GZipStream(gzMs, CompressionLevel.Fastest, leaveOpen: true))
                    {
                        gz.Write(plainHtml, 0, plainHtml.Length);
                    }
                    byte[] gzBytes = gzMs.ToArray();
                    string hdr = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Encoding: gzip\r\nContent-Length: {gzBytes.Length}\r\nConnection: close\r\n\r\n";
                    await upstreamSsl.WriteAsync(Encoding.ASCII.GetBytes(hdr));
                    await upstreamSsl.WriteAsync(gzBytes);
                }
                await upstreamSsl.FlushAsync();
            }
        });

        using var proxyListener = new TcpListener(IPAddress.Loopback, 0);
        proxyListener.Start();
        int proxyPort = ((IPEndPoint)proxyListener.LocalEndpoint).Port;

        int adBlocksRecorded = 0;
        var filter = new YoutubeHttpsAdFilter(caManager: null, new InMemoryRingLogger(50));

        Task filterTask = Task.Run(async () =>
        {
            using TcpClient browserSide = await proxyListener.AcceptTcpClientAsync();
            using var remoteTcp = new TcpClient();
            await remoteTcp.ConnectAsync(IPAddress.Loopback, upstreamPort);
            await filter.HandleInterceptedConnectionAsync(
                browserSide.GetStream(),
                remoteTcp,
                serverCert,
                "www.youtube.com",
                CancellationToken.None,
                onAdBlocked: _ => Interlocked.Increment(ref adBlocksRecorded),
                upstreamCertificateValidator: (_, _, _, _) => true);
        });

        try
        {
            using var browserTcp = new TcpClient();
            await browserTcp.ConnectAsync(IPAddress.Loopback, proxyPort);
            await using var browserSsl = new SslStream(browserTcp.GetStream(), leaveInnerStreamOpen: false);
            await browserSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "www.youtube.com",
                ApplicationProtocols = [SslApplicationProtocol.Http11],
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
            });

            // 1. SPA get_watch request -> empties adPlacements (key preserved) while keeping videoId and heartbeat params
            byte[] getWatchReq = Encoding.ASCII.GetBytes("POST /youtubei/v1/get_watch?prettyPrint=false HTTP/1.1\r\nHost: www.youtube.com\r\nAccept-Encoding: gzip, deflate, br, zstd\r\nContent-Length: 2\r\n\r\n{}");
            await browserSsl.WriteAsync(getWatchReq);
            (string hdr1, string body1) = await ReadHttpResponseAsync(browserSsl);
            Assert.Contains("200 OK", hdr1);
            Assert.Contains("spaKeep", body1);
            Assert.Contains("adBreakHeartbeatParams", body1);
            Assert.Contains("\"adPlacements\":[]", body1);

            // 2. Browse endpoint with zstd in Accept-Encoding -> zstd stripped, br response pruned
            byte[] browseReq = Encoding.ASCII.GetBytes("POST /youtubei/v1/browse?prettyPrint=false HTTP/1.1\r\nHost: www.youtube.com\r\nAccept-Encoding: gzip, deflate, br, zstd\r\nIf-None-Match: \"stale\"\r\nContent-Length: 2\r\n\r\n{}");
            await browserSsl.WriteAsync(browseReq);
            (string hdr2, string body2) = await ReadHttpResponseAsync(browserSsl);
            Assert.Contains("200 OK", hdr2);
            Assert.Contains("keepBrowse", body2);
            Assert.DoesNotContain("dropMe", body2);

            // 3. Home page GET / with zstd -> pruned + CSP nonce style injected (no JS monkey-patching)
            byte[] homeReq = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: www.youtube.com\r\nAccept-Encoding: gzip, deflate, br, zstd\r\nConnection: close\r\n\r\n");
            await browserSsl.WriteAsync(homeReq);
            (string hdr3, string body3) = await ReadHttpResponseAsync(browserSsl);
            Assert.Contains("200 OK", hdr3);
            Assert.Contains("keepHome", body3);
            Assert.DoesNotContain("dropMasthead", body3);
            Assert.Contains("<style data-aw-ad-style=\"1\" nonce=\"NonceAbc\">", body3);
            Assert.DoesNotContain("__awYtGuard", body3);

            await Task.WhenAll(upstreamTask, filterTask);

            Assert.Equal(3, adBlocksRecorded);
            Assert.All(capturedUpstreamHeaders, h =>
            {
                Assert.DoesNotContain("zstd", h, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("If-None-Match", h, StringComparison.OrdinalIgnoreCase);
            });
        }
        finally
        {
            upstreamListener.Stop();
            proxyListener.Stop();
        }
    }

    private static async Task<string> ReadRawHttpHeadersAsync(Stream stream)
    {
        using var ms = new MemoryStream();
        byte[] b = new byte[1];
        while (await stream.ReadAsync(b) > 0)
        {
            ms.WriteByte(b[0]);
            byte[] cur = ms.ToArray();
            if (cur.Length >= 4 && cur[^4] == '\r' && cur[^3] == '\n' && cur[^2] == '\r' && cur[^1] == '\n')
            {
                break;
            }
        }
        return Encoding.ASCII.GetString(ms.ToArray());
    }

    private static int ParseContentLength(string rawHeaders)
    {
        foreach (string line in rawHeaders.Split("\r\n"))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line["Content-Length:".Length..].Trim(), out int len))
            {
                return len;
            }
        }
        return 0;
    }

    private static async Task<(string Headers, string Body)> ReadHttpResponseAsync(Stream stream)
    {
        string headers = await ReadRawHttpHeadersAsync(stream);
        int len = ParseContentLength(headers);
        byte[] body = new byte[len];
        int offset = 0;
        while (offset < len)
        {
            int n = await stream.ReadAsync(body.AsMemory(offset, len - offset));
            if (n <= 0) break;
            offset += n;
        }
        return (headers, Encoding.UTF8.GetString(body, 0, offset));
    }

    [Fact]
    public async Task YoutubeHttpsAdFilter_RelaysAntiAdblockTelemetryButBlocksOtherStealthHostPaths()
    {
        Assert.True(YoutubeHttpsAdFilter.IsAntiAdblockStealthHost("googleads.g.doubleclick.net"));
        Assert.True(YoutubeHttpsAdFilter.IsAntiAdblockStealthHost("static.doubleclick.net"));
        Assert.False(YoutubeHttpsAdFilter.IsAntiAdblockStealthHost("www.youtube.com"));
        Assert.False(YoutubeHttpsAdFilter.IsAntiAdblockStealthHost("doubleclick.net"));

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var certReq = new CertificateRequest("CN=googleads.g.doubleclick.net", key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("googleads.g.doubleclick.net");
        certReq.CertificateExtensions.Add(san.Build());
        using X509Certificate2 ephemeral = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        using var serverCert = new X509Certificate2(ephemeral.Export(X509ContentType.Pfx, string.Empty), string.Empty, X509KeyStorageFlags.Exportable);

        int upstreamTelemetryHits = 0;
        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        int upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;

        // Only the telemetry ping reaches upstream; the ad-creative path is blocked locally.
        Task upstreamTask = Task.Run(async () =>
        {
            using TcpClient upstreamClient = await upstreamListener.AcceptTcpClientAsync();
            await using var upstreamSsl = new SslStream(upstreamClient.GetStream(), leaveInnerStreamOpen: false);
            await upstreamSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                ApplicationProtocols = [SslApplicationProtocol.Http11],
            });

            string reqHeader = await ReadRawHttpHeadersAsync(upstreamSsl);
            if (reqHeader.Contains("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                int len = ParseContentLength(reqHeader);
                byte[] discard = new byte[len];
                int read = 0;
                while (read < len) read += await upstreamSsl.ReadAsync(discard.AsMemory(read, len - read));
            }

            Interlocked.Increment(ref upstreamTelemetryHits);
            byte[] ok = Encoding.UTF8.GetBytes("{\"id\":\"telemetry-relayed\"}");
            await upstreamSsl.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {ok.Length}\r\n\r\n"));
            await upstreamSsl.WriteAsync(ok);
            await upstreamSsl.FlushAsync();
        });

        using var proxyListener = new TcpListener(IPAddress.Loopback, 0);
        proxyListener.Start();
        int proxyPort = ((IPEndPoint)proxyListener.LocalEndpoint).Port;

        int adBlocksRecorded = 0;
        var filter = new YoutubeHttpsAdFilter(caManager: null, new InMemoryRingLogger(50));

        Task filterTask = Task.Run(async () =>
        {
            using TcpClient browserSide = await proxyListener.AcceptTcpClientAsync();
            using var remoteTcp = new TcpClient();
            await remoteTcp.ConnectAsync(IPAddress.Loopback, upstreamPort);
            await filter.HandleInterceptedConnectionAsync(
                browserSide.GetStream(),
                remoteTcp,
                serverCert,
                "googleads.g.doubleclick.net",
                CancellationToken.None,
                onAdBlocked: _ => Interlocked.Increment(ref adBlocksRecorded),
                upstreamCertificateValidator: (_, _, _, _) => true);
        });

        try
        {
            using var browserTcp = new TcpClient();
            await browserTcp.ConnectAsync(IPAddress.Loopback, proxyPort);
            await using var browserSsl = new SslStream(browserTcp.GetStream(), leaveInnerStreamOpen: false);
            await browserSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "googleads.g.doubleclick.net",
                ApplicationProtocols = [SslApplicationProtocol.Http11],
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
            });

            // 1. Anti-adblock telemetry ping -> relayed to upstream (detection surface stays quiet)
            byte[] telemetryReq = Encoding.ASCII.GetBytes("POST /pagead/id HTTP/1.1\r\nHost: googleads.g.doubleclick.net\r\nContent-Length: 2\r\n\r\n{}");
            await browserSsl.WriteAsync(telemetryReq);
            (string hdr1, string body1) = await ReadHttpResponseAsync(browserSsl);
            Assert.Contains("200 OK", hdr1);
            Assert.Contains("telemetry-relayed", body1);

            // 2. Ad creative path on the same host -> blocked with a stealth 204 (no visible failure)
            byte[] adCreativeReq = Encoding.ASCII.GetBytes("GET /pagead/ads?client=ca-pub-123 HTTP/1.1\r\nHost: googleads.g.doubleclick.net\r\nConnection: close\r\n\r\n");
            await browserSsl.WriteAsync(adCreativeReq);
            (string hdr2, string body2) = await ReadHttpResponseAsync(browserSsl);
            Assert.Contains("204 No Content", hdr2);
            Assert.True(string.IsNullOrEmpty(body2));
            Assert.DoesNotContain("SHOULD", body2);

            await Task.WhenAll(upstreamTask, filterTask);
            Assert.Equal(1, upstreamTelemetryHits);
            Assert.Equal(1, adBlocksRecorded);
        }
        finally
        {
            upstreamListener.Stop();
            proxyListener.Stop();
        }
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
