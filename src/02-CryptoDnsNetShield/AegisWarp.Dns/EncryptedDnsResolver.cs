using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Versioning;
using AegisWarp.Dns.Contracts;

namespace AegisWarp.Dns;

public interface IDnsWireTransport
{
    Task<byte[]> ExchangeAsync(DnsUpstreamEndpoint upstream, byte[] queryWire, CancellationToken ct = default);
}

public sealed class HttpAndTlsDnsWireTransport : IDnsWireTransport, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;

    public HttpAndTlsDnsWireTransport(HttpMessageHandler? handler = null)
    {
        if (handler is null)
        {
            var socketsHandler = new SocketsHttpHandler
            {
                UseProxy = false,
                ConnectTimeout = TimeSpan.FromSeconds(1.5),
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(45),
                MaxConnectionsPerServer = 8,
            };
            _httpClient = new HttpClient(socketsHandler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(2) };
            _ownsClient = true;
        }
        else
        {
            _httpClient = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(5) };
            _ownsClient = true;
        }
    }

    public async Task<byte[]> ExchangeAsync(DnsUpstreamEndpoint upstream, byte[] queryWire, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(upstream);
        ArgumentNullException.ThrowIfNull(queryWire);

        return upstream.Transport switch
        {
            DnsTransportKind.Doh => await ExchangeDohAsync(upstream.UriOrAddress, queryWire, ct),
            DnsTransportKind.Dot => await ExchangeDotAsync(upstream.UriOrAddress, queryWire, ct),
            DnsTransportKind.Doq => await ExchangeDoqWithFallbackAsync(upstream.UriOrAddress, queryWire, ct),
            DnsTransportKind.Udp => await ExchangeUdpAsync(upstream.UriOrAddress, queryWire, ct),
            _ => throw new NotSupportedException($"Unsupported DNS transport: {upstream.Transport}"),
        };
    }

    private async Task<byte[]> ExchangeDohAsync(string uri, byte[] queryWire, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new ByteArrayContent(queryWire),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-message"));

        using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private static async Task<byte[]> ExchangeDotAsync(string hostOrUri, byte[] queryWire, CancellationToken ct)
    {
        (string host, int port) = ParseHostPort(hostOrUri, 853);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, ct);

        await using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, ct);

        byte[] framed = new byte[2 + queryWire.Length];
        BinaryPrimitives.WriteUInt16BigEndian(framed.AsSpan(0, 2), (ushort)queryWire.Length);
        queryWire.CopyTo(framed, 2);

        await ssl.WriteAsync(framed, ct);
        await ssl.FlushAsync(ct);

        byte[] lenBuf = new byte[2];
        await ReadExactAsync(ssl, lenBuf, ct);
        int respLen = BinaryPrimitives.ReadUInt16BigEndian(lenBuf);
        byte[] resp = new byte[respLen];
        await ReadExactAsync(ssl, resp, ct);
        return resp;
    }

#pragma warning disable CA2252 // System.Net.Quic is guarded by QuicConnection.IsSupported with transparent DoT fallback
    [SupportedOSPlatform("windows")]
    private static async Task<byte[]> ExchangeDoqWithFallbackAsync(string hostOrUri, byte[] queryWire, CancellationToken ct)
    {
        if (!QuicConnection.IsSupported)
        {
            return await ExchangeDotAsync(hostOrUri, queryWire, ct);
        }

        (string host, int port) = ParseHostPort(hostOrUri, 853);
        try
        {
            await using var conn = await QuicConnection.ConnectAsync(new QuicClientConnectionOptions
            {
                RemoteEndPoint = new System.Net.DnsEndPoint(host, port),
                DefaultStreamErrorCode = 0,
                DefaultCloseErrorCode = 0,
                ClientAuthenticationOptions = new SslClientAuthenticationOptions
                {
                    TargetHost = host,
                    ApplicationProtocols = [new SslApplicationProtocol("doq")],
                },
            }, ct);

            await using QuicStream stream = await conn.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct);
            byte[] framed = new byte[2 + queryWire.Length];
            BinaryPrimitives.WriteUInt16BigEndian(framed.AsSpan(0, 2), (ushort)queryWire.Length);
            queryWire.CopyTo(framed, 2);
            await stream.WriteAsync(framed, completeWrites: true, ct);

            byte[] lenBuf = new byte[2];
            await ReadExactAsync(stream, lenBuf, ct);
            int respLen = BinaryPrimitives.ReadUInt16BigEndian(lenBuf);
            byte[] resp = new byte[respLen];
            await ReadExactAsync(stream, resp, ct);
            return resp;
        }
        catch (Exception ex) when (ex is QuicException or PlatformNotSupportedException or SocketException)
        {
            return await ExchangeDotAsync(hostOrUri, queryWire, ct);
        }
    }
#pragma warning restore CA2252

    private static async Task<byte[]> ExchangeUdpAsync(string hostOrUri, byte[] queryWire, CancellationToken ct)
    {
        (string host, int port) = ParseHostPort(hostOrUri, 53);
        using var udp = new UdpClient();
        await udp.SendAsync(queryWire, host, port, ct);
        UdpReceiveResult res = await udp.ReceiveAsync(ct);
        return res.Buffer;
    }

    private static (string Host, int Port) ParseHostPort(string raw, int defaultPort)
    {
        if (Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri))
        {
            return (uri.Host, uri.Port > 0 ? uri.Port : defaultPort);
        }

        string[] parts = raw.Split(':', 2);
        if (parts.Length == 2 && int.TryParse(parts[1], out int p))
        {
            return (parts[0], p);
        }

        return (raw, defaultPort);
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int readTotal = 0;
        while (readTotal < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(readTotal), ct);
            if (n == 0)
            {
                throw new EndOfStreamException("Unexpected EOF reading DNS stream response.");
            }

            readTotal += n;
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }
}

public sealed class DnsResponseCache
{
    private sealed record CacheEntry(DnsQueryResponse Response, DateTime ExpiresAtUtc);
    private readonly Dictionary<string, CacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private readonly int _maxEntries;

    public DnsResponseCache(int maxEntries = 2048)
    {
        _maxEntries = maxEntries;
    }

    public bool TryGet(string domain, ushort qType, out DnsQueryResponse? response)
    {
        string key = BuildKey(domain, qType);
        lock (_sync)
        {
            if (_entries.TryGetValue(key, out CacheEntry? entry))
            {
                if (entry.ExpiresAtUtc > DateTime.UtcNow)
                {
                    response = entry.Response;
                    return true;
                }

                _entries.Remove(key);
            }
        }

        response = null;
        return false;
    }

    public void Set(string domain, ushort qType, DnsQueryResponse response)
    {
        int ttl = response.ResponseCode == 0 && response.Addresses.Count > 0
            ? Math.Clamp(response.MinTtlSeconds, 30, 3600)
            : 60;

        string key = BuildKey(domain, qType);
        lock (_sync)
        {
            if (_entries.Count >= _maxEntries)
            {
                _entries.Clear();
            }

            _entries[key] = new CacheEntry(response, DateTime.UtcNow.AddSeconds(ttl));
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
        }
    }

    private static string BuildKey(string domain, ushort qType) =>
        $"{domain.Trim().TrimEnd('.').ToLowerInvariant()}:{qType}";
}

public sealed class EncryptedDnsResolver : IEncryptedDnsResolver, IEchConfigResolver
{
    private readonly IDnsWireTransport _transport;
    private readonly IReadOnlyList<DnsUpstreamEndpoint> _upstreams;
    private readonly DnsResponseCache _cache;
    private readonly TimeSpan _failureCooldown;
    private long _cooldownUntilUtcTicks;

    public EncryptedDnsResolver(
        IDnsWireTransport transport,
        IReadOnlyList<DnsUpstreamEndpoint>? upstreams = null,
        DnsResponseCache? cache = null,
        TimeSpan? failureCooldown = null)
    {
        _transport = transport;
        _upstreams = upstreams is { Count: > 0 } ? upstreams : DefaultEncryptedDnsCatalog.BootstrapProviders;
        _cache = cache ?? new DnsResponseCache();
        _failureCooldown = failureCooldown ?? TimeSpan.FromSeconds(30);
    }

    public async Task<IReadOnlyList<string>> ResolveAsync(string host, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        byte[] query = DnsWireCodec.BuildQuery(1, host, DnsWireCodec.TypeA);
        DnsQueryResponse resp = await ExchangeWireAsync(query, ct);
        return resp.Addresses;
    }

    public async Task<EchConfigResult?> ResolveEchConfigAsync(string host, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        byte[] query = DnsWireCodec.BuildQuery(1, host, DnsWireCodec.TypeHttps);
        DnsQueryResponse resp = await ExchangeWireAsync(query, ct);
        if (resp.EchConfigBytes is { Length: > 0 })
        {
            return new EchConfigResult(host, resp.EchConfigBytes, resp.MinTtlSeconds, DateTime.UtcNow);
        }

        return null;
    }

    public async Task<DnsQueryResponse> ExchangeWireAsync(byte[] queryPacket, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(queryPacket);

        if (!DnsWireCodec.TryParseQuery(queryPacket, out ushort reqId, out string domain, out ushort qType))
        {
            return new DnsQueryResponse([], ResponseCode: 1, [], 0, null);
        }

        if (_cache.TryGet(domain, qType, out DnsQueryResponse? cached) && cached is not null)
        {
            return cached with { WireBytes = DnsWireCodec.RewriteQueryId(cached.WireBytes, reqId) };
        }

        if (_failureCooldown > TimeSpan.Zero && Volatile.Read(ref _cooldownUntilUtcTicks) > DateTime.UtcNow.Ticks)
        {
            byte[] cooldownServFail = DnsWireCodec.BuildAddressResponse(queryPacket, [], ttlSeconds: 5, rcode: 2);
            return new DnsQueryResponse(cooldownServFail, ResponseCode: 2, [], 5, null);
        }

        using var raceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tasks = _upstreams.Select(u => QuerySingleUpstreamAsync(u, queryPacket, qType, raceCts.Token)).ToList();

        DnsQueryResponse? negativeFallback = null;
        while (tasks.Count > 0)
        {
            Task<DnsQueryResponse?> completed = await Task.WhenAny(tasks);
            tasks.Remove(completed);

            DnsQueryResponse? candidate = await completed;
            if (candidate is null)
            {
                continue;
            }

            if (candidate.ResponseCode == 0 &&
                (candidate.Addresses.Count > 0 || candidate.EchConfigBytes is { Length: > 0 }))
            {
                raceCts.Cancel();
                Volatile.Write(ref _cooldownUntilUtcTicks, 0);
                _cache.Set(domain, qType, candidate);
                return candidate with { WireBytes = DnsWireCodec.RewriteQueryId(candidate.WireBytes, reqId) };
            }

            negativeFallback ??= candidate;
        }

        if (negativeFallback is not null)
        {
            Volatile.Write(ref _cooldownUntilUtcTicks, 0);
            _cache.Set(domain, qType, negativeFallback);
            return negativeFallback with { WireBytes = DnsWireCodec.RewriteQueryId(negativeFallback.WireBytes, reqId) };
        }

        if (_failureCooldown > TimeSpan.Zero)
        {
            Volatile.Write(ref _cooldownUntilUtcTicks, DateTime.UtcNow.Add(_failureCooldown).Ticks);
        }

        byte[] servFail = DnsWireCodec.BuildAddressResponse(queryPacket, [], ttlSeconds: 5, rcode: 2);
        return new DnsQueryResponse(servFail, ResponseCode: 2, [], 5, null);
    }

    private async Task<DnsQueryResponse?> QuerySingleUpstreamAsync(
        DnsUpstreamEndpoint upstream,
        byte[] queryPacket,
        ushort qType,
        CancellationToken ct)
    {
        try
        {
            byte[] raw = await _transport.ExchangeAsync(upstream, queryPacket, ct);
            DnsQueryResponse parsed = DnsWireCodec.ParseResponse(raw);

            if (qType is DnsWireCodec.TypeA or DnsWireCodec.TypeAaaa && parsed.Addresses.Count > 0)
            {
                var safeAddresses = parsed.Addresses.Where(BogonIpFilter.IsPublicRoutableIp).ToList();
                if (safeAddresses.Count == 0)
                {
                    // Poisoned non-public IP response rejected.
                    return null;
                }
            }

            return parsed;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
