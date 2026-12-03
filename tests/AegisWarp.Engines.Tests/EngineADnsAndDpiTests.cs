using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AegisWarp.Common.Core;
using AegisWarp.Dns;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.DpiBypass;
using AegisWarp.Logging;
using Xunit;

namespace AegisWarp.Engines.Tests;

public sealed class EngineADnsAndDpiTests
{
    private sealed class MockDnsWireTransport(Func<DnsUpstreamEndpoint, byte[], byte[]> handler) : IDnsWireTransport
    {
        public int CallCount { get; private set; }

        public Task<byte[]> ExchangeAsync(DnsUpstreamEndpoint upstream, byte[] queryWire, CancellationToken ct = default)
        {
            CallCount++;
            return Task.FromResult(handler(upstream, queryWire));
        }
    }

    private static byte[] BuildSampleClientHello(string hostname)
    {
        byte[] hostBytes = Encoding.ASCII.GetBytes(hostname);
        int sniEntryLen = 1 + 2 + hostBytes.Length;
        int sniExtLen = 2 + sniEntryLen;
        int extTotal = 4 + sniExtLen;
        int hsBodyLen = 2 + 32 + 1 + 2 + 2 + 1 + 1 + 2 + extTotal;
        int recLen = 4 + hsBodyLen;

        using var ms = new MemoryStream(5 + recLen);
        ms.Write([0x16, 0x03, 0x01]);
        Span<byte> len2 = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(len2, (ushort)recLen);
        ms.Write(len2);

        ms.WriteByte(0x01);
        ms.WriteByte((byte)((hsBodyLen >> 16) & 0xFF));
        BinaryPrimitives.WriteUInt16BigEndian(len2, (ushort)hsBodyLen);
        ms.Write(len2);

        ms.Write([0x03, 0x03]);
        ms.Write(new byte[32]); // random
        ms.WriteByte(0);        // session id
        BinaryPrimitives.WriteUInt16BigEndian(len2, 2);
        ms.Write(len2);
        ms.Write([0x13, 0x01]); // TLS_AES_128_GCM_SHA256
        ms.Write([1, 0]);       // compression
        BinaryPrimitives.WriteUInt16BigEndian(len2, (ushort)extTotal);
        ms.Write(len2);
        BinaryPrimitives.WriteUInt16BigEndian(len2, 0); // server_name extension
        ms.Write(len2);
        BinaryPrimitives.WriteUInt16BigEndian(len2, (ushort)sniExtLen);
        ms.Write(len2);
        BinaryPrimitives.WriteUInt16BigEndian(len2, (ushort)sniEntryLen);
        ms.Write(len2);
        ms.WriteByte(0x00);
        BinaryPrimitives.WriteUInt16BigEndian(len2, (ushort)hostBytes.Length);
        ms.Write(len2);
        ms.Write(hostBytes);
        return ms.ToArray();
    }

    [Fact]
    public async Task EncryptedDnsResolver_ExtractsEchRejectsBogonAndCaches()
    {
        byte[] expectedEch = [0xFE, 0x0D, 0x00, 0x10, 1, 2, 3, 4];
        var transport = new MockDnsWireTransport((upstream, query) =>
        {
            DnsWireCodec.TryParseQuery(query, out ushort id, out string domain, out ushort qType);
            if (qType == DnsWireCodec.TypeHttps)
            {
                return DnsWireCodec.BuildHttpsResponse(id, domain, expectedEch, ttlSeconds: 120);
            }

            if (upstream.Name == "Poisoned")
            {
                return DnsWireCodec.BuildAddressResponse(query, [IPAddress.Parse("127.0.0.1")], ttlSeconds: 300);
            }

            return DnsWireCodec.BuildAddressResponse(query, [IPAddress.Parse("93.184.216.34")], ttlSeconds: 300);
        });

        var upstreams = new DnsUpstreamEndpoint[]
        {
            new("Poisoned", DnsTransportKind.Doh, "https://poisoned.invalid/dns-query", false),
            new("Clean", DnsTransportKind.Doh, "https://clean.invalid/dns-query", true),
        };

        var resolver = new EncryptedDnsResolver(transport, upstreams);

        IReadOnlyList<string> ips1 = await resolver.ResolveAsync("example.com");
        Assert.Equal(["93.184.216.34"], ips1);

        int callsAfterFirst = transport.CallCount;
        IReadOnlyList<string> ips2 = await resolver.ResolveAsync("example.com");
        Assert.Equal(["93.184.216.34"], ips2);
        Assert.Equal(callsAfterFirst, transport.CallCount); // Served from TTL cache

        EchConfigResult? ech = await resolver.ResolveEchConfigAsync("example.com");
        Assert.NotNull(ech);
        Assert.Equal(expectedEch, ech!.RawEchConfig);

        Assert.False(BogonIpFilter.IsPublicRoutableIp("10.0.0.1"));
        Assert.False(BogonIpFilter.IsPublicRoutableIp("192.168.1.1"));
        Assert.False(BogonIpFilter.IsPublicRoutableIp("127.0.0.1"));
        Assert.True(BogonIpFilter.IsPublicRoutableIp("1.1.1.1"));
    }

    [Fact]
    public async Task LocalDnsProxyServer_ServesLoopbackUdpQueries()
    {
        var transport = new MockDnsWireTransport((_, query) =>
            DnsWireCodec.BuildAddressResponse(query, [IPAddress.Parse("104.16.132.229")], ttlSeconds: 120));

        var resolver = new EncryptedDnsResolver(transport, [new("Test", DnsTransportKind.Doh, "https://dns.test/dns-query", true)]);
        await using var proxy = new LocalDnsProxyServer(resolver, new InMemoryRingLogger());
        await proxy.StartAsync(0);
        Assert.True(proxy.IsRunning);
        Assert.True(proxy.BoundPort > 0);

        using var udp = new UdpClient();
        byte[] query = DnsWireCodec.BuildQuery(4242, "cloudflare.com", DnsWireCodec.TypeA);
        await udp.SendAsync(query, new IPEndPoint(IPAddress.Loopback, proxy.BoundPort));
        UdpReceiveResult resp = await udp.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5));

        DnsQueryResponse parsed = DnsWireCodec.ParseResponse(resp.Buffer);
        Assert.Equal(0, parsed.ResponseCode);
        Assert.Equal(["104.16.132.229"], parsed.Addresses);

        await proxy.StopAsync();
        Assert.False(proxy.IsRunning);
    }

    [Fact]
    public async Task TransparentDpiBypassProxy_SplitsSniAndDefeatsSimulatedSingleSegmentDpiMiddlebox()
    {
        // Simulated DPI middlebox: inspects ONLY the first TCP ReadAsync chunk on the server side.
        // If the entire blocked SNI hostname appears inside that single read chunk, it closes/resets!
        // If Engine A splits the ClientHello inside the SNI hostname across two TCP segments, it succeeds.
        const string blockedHost = "dpi-blocked.example";
        using var serverListener = new TcpListener(IPAddress.Loopback, 0);
        serverListener.Start();
        int serverPort = ((IPEndPoint)serverListener.LocalEndpoint).Port;

        Task serverTask = Task.Run(async () =>
        {
            for (int connIdx = 0; connIdx < 2; connIdx++)
            {
                using TcpClient accepted = await serverListener.AcceptTcpClientAsync();
                accepted.NoDelay = true;
                NetworkStream stream = accepted.GetStream();

                byte[] firstBuf = new byte[4096];
                int n1 = await stream.ReadAsync(firstBuf);
                string firstText = Encoding.ASCII.GetString(firstBuf, 0, n1);
                if (firstText.Contains(blockedHost, StringComparison.OrdinalIgnoreCase))
                {
                    // Simulate DPI TCP RST / drop
                    accepted.Client.LingerState = new LingerOption(true, 0);
                    accepted.Close();
                    continue;
                }

                // Read remaining split segment and respond with OK
                byte[] restBuf = new byte[4096];
                int n2 = await stream.ReadAsync(restBuf);
                byte[] combined = [.. firstBuf[..n1], .. restBuf[..n2]];
                if (TlsClientHelloInspector.TryExtractSni(combined, out _, out _, out string sni) &&
                    string.Equals(sni, blockedHost, StringComparison.OrdinalIgnoreCase))
                {
                    await stream.WriteAsync("DPI-BYPASSED-OK"u8.ToArray());
                    await stream.FlushAsync();
                }
            }
        });

        byte[] clientHello = BuildSampleClientHello(blockedHost);

        // 1. Direct single-segment send hits DPI reset
        using (var directClient = new TcpClient())
        {
            directClient.NoDelay = true;
            await directClient.ConnectAsync(IPAddress.Loopback, serverPort);
            NetworkStream ds = directClient.GetStream();
            await ds.WriteAsync(clientHello);
            await ds.FlushAsync();

            byte[] reply = new byte[64];
            bool directBlocked = false;
            try
            {
                int read = await ds.ReadAsync(reply);
                directBlocked = read == 0;
            }
            catch (IOException)
            {
                directBlocked = true;
            }
            catch (SocketException)
            {
                directBlocked = true;
            }

            Assert.True(directBlocked, "Expected direct unsplit ClientHello to be reset by simulated DPI middlebox.");
        }

        // 2. Through Engine A TransparentDpiBypassProxy: splits inside SNI and succeeds
        await using var proxy = new TransparentDpiBypassProxy(new InMemoryRingLogger());
        using var relayListener = new TcpListener(IPAddress.Loopback, 0);
        relayListener.Start();
        int relayPort = ((IPEndPoint)relayListener.LocalEndpoint).Port;

        Task relayTask = Task.Run(async () =>
        {
            using TcpClient acceptedFromClient = await relayListener.AcceptTcpClientAsync();
            await proxy.ForwardWithDesyncAsync(acceptedFromClient, "127.0.0.1", serverPort, new DpiDesyncProfile(SniSplitPosition: 3));
        });

        using (var appClient = new TcpClient())
        {
            appClient.NoDelay = true;
            await appClient.ConnectAsync(IPAddress.Loopback, relayPort);
            NetworkStream appStream = appClient.GetStream();
            await appStream.WriteAsync(clientHello);
            await appStream.FlushAsync();

            byte[] okBuf = new byte[64];
            int nOk = await appStream.ReadAsync(okBuf);
            Assert.Equal("DPI-BYPASSED-OK", Encoding.ASCII.GetString(okBuf, 0, nOk));
        }

        await Task.WhenAll(relayTask, serverTask);
    }

    [Fact]
    public void DpiTransforms_HttpHostDesyncQuicPaddingAndAutoTtlWork()
    {
        byte[] http = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: blocked.example\r\n\r\n");
        string modified = Encoding.ASCII.GetString(TlsClientHelloInspector.DesyncHttpRequest(http));
        Assert.Contains("\r\nhOsT:  blocked.example", modified, StringComparison.Ordinal);

        byte[] quicInitial = new byte[64];
        quicInitial[0] = 0xC3;
        byte[] padded = TlsClientHelloInspector.ObfuscateQuicInitial(quicInitial, paddedSize: 1200);
        Assert.Equal(1200, padded.Length);

        Assert.Equal((byte)2, AutoTtlCalibrator.ComputeFakePacketTtl(3));
        Assert.Equal((byte)5, AutoTtlCalibrator.ComputeFakePacketTtl(10));
        Assert.Equal((byte)12, AutoTtlCalibrator.ComputeFakePacketTtl(30));
    }
}
