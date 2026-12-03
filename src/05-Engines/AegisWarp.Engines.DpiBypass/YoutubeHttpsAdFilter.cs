using System.Buffers;
using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AegisWarp.Common.Core;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.Engines.DpiBypass;

public static class YoutubeAdJsonPruner
{
    private static readonly HashSet<string> AdPropertyKeys = new(StringComparer.Ordinal)
    {
        "adPlacements",
        "playerAds",
        "adSlots",
        "adBreakHeartbeatParams",
    };

    private static readonly string[] AdRendererKeys =
    [
        "adSlotRenderer",
        "promotedSparklesWebRenderer",
        "promotedSparklesTextSearchRenderer",
        "displayAdRenderer",
        "inFeedAdLayoutRenderer",
        "statementBannerRenderer",
    ];

    public static string PruneJsonPayload(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        try
        {
            JsonNode? root = JsonNode.Parse(json);
            if (root is null)
            {
                return json;
            }

            PruneNode(root);
            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        }
        catch (JsonException)
        {
            return json;
        }
    }

    public static string PruneWatchHtml(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return html;
        }

        string updated = html;
        updated = ReplaceJsonPropertyValues(updated, "\"adPlacements\"", "[]");
        updated = ReplaceJsonPropertyValues(updated, "\"playerAds\"", "[]");
        updated = ReplaceJsonPropertyValues(updated, "\"adSlots\"", "[]");
        updated = ReplaceJsonPropertyValues(updated, "\"adBreakHeartbeatParams\"", "\"\"");
        return updated;
    }

    private static void PruneNode(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            List<string>? toRemove = null;
            foreach (KeyValuePair<string, JsonNode?> kv in obj)
            {
                if (AdPropertyKeys.Contains(kv.Key))
                {
                    toRemove ??= [];
                    toRemove.Add(kv.Key);
                }
                else if (kv.Value is not null)
                {
                    PruneNode(kv.Value);
                }
            }

            if (toRemove is not null)
            {
                foreach (string key in toRemove)
                {
                    obj.Remove(key);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            for (int i = arr.Count - 1; i >= 0; i--)
            {
                JsonNode? item = arr[i];
                if (item is null)
                {
                    continue;
                }

                if (ContainsAdRenderer(item))
                {
                    arr.RemoveAt(i);
                }
                else
                {
                    PruneNode(item);
                }
            }
        }
    }

    private static bool ContainsAdRenderer(JsonNode node)
    {
        if (node is not JsonObject obj)
        {
            return false;
        }

        foreach (string key in AdRendererKeys)
        {
            if (obj.ContainsKey(key))
            {
                return true;
            }
        }

        if (obj.TryGetPropertyValue("richItemRenderer", out JsonNode? rich) && rich is JsonObject richObj &&
            richObj.TryGetPropertyValue("content", out JsonNode? content) && content is JsonObject contentObj)
        {
            foreach (string key in AdRendererKeys)
            {
                if (contentObj.ContainsKey(key))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string ReplaceJsonPropertyValues(string input, string quotedKey, string replacementLiteral)
    {
        int searchFrom = 0;
        StringBuilder? sb = null;

        while (searchFrom < input.Length)
        {
            int idx = input.IndexOf(quotedKey, searchFrom, StringComparison.Ordinal);
            if (idx < 0)
            {
                break;
            }

            int pos = idx + quotedKey.Length;
            while (pos < input.Length && char.IsWhiteSpace(input[pos]))
            {
                pos++;
            }

            if (pos >= input.Length || input[pos] != ':')
            {
                searchFrom = idx + quotedKey.Length;
                continue;
            }

            pos++;
            while (pos < input.Length && char.IsWhiteSpace(input[pos]))
            {
                pos++;
            }

            if (pos >= input.Length)
            {
                break;
            }

            int valueEnd = ScanBalancedJsonValueEnd(input, pos);
            if (valueEnd <= pos)
            {
                searchFrom = pos + 1;
                continue;
            }

            sb ??= new StringBuilder(input.Length);
            sb.Append(input, searchFrom, pos - searchFrom);
            sb.Append(replacementLiteral);
            searchFrom = valueEnd;
        }

        if (sb is null)
        {
            return input;
        }

        sb.Append(input, searchFrom, input.Length - searchFrom);
        return sb.ToString();
    }

    private static int ScanBalancedJsonValueEnd(string s, int start)
    {
        char first = s[start];
        if (first == '"')
        {
            return ScanJsonStringEnd(s, start);
        }

        if (first is not ('[' or '{'))
        {
            return -1;
        }

        int depth = 0;
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"')
            {
                i = ScanJsonStringEnd(s, i) - 1;
                if (i < 0)
                {
                    return -1;
                }
            }
            else if (c is '[' or '{')
            {
                depth++;
            }
            else if (c is ']' or '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i + 1;
                }
            }
        }

        return -1;
    }

    private static int ScanJsonStringEnd(string s, int startQuote)
    {
        for (int i = startQuote + 1; i < s.Length; i++)
        {
            if (s[i] == '\\')
            {
                i++;
                continue;
            }

            if (s[i] == '"')
            {
                return i + 1;
            }
        }

        return -1;
    }
}

public sealed class YoutubeHttpsAdFilter(ILocalFilterCaManager? caManager, IAegisLogger logger)
{
    private const int MaxPrunableBodyBytes = 12 * 1024 * 1024;
    private static readonly SslApplicationProtocol[] Http11Protocols = [SslApplicationProtocol.Http11];

    public static bool IsYoutubeFilterHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        string normalized = host.Trim().TrimEnd('.').ToLowerInvariant();
        return normalized is "www.youtube.com" or "m.youtube.com" or "music.youtube.com";
    }

    public bool CanIntercept(string host, NetShieldLevel level) =>
        level >= NetShieldLevel.MalwareAdsAndTrackers
        && IsYoutubeFilterHost(host)
        && caManager is not null
        && caManager.IsTrustedInCurrentUserRoot();

    public X509Certificate2? TryIssueLeafCertificate(string host)
    {
        if (caManager is null)
        {
            return null;
        }

        X509Certificate2? leafCert = caManager.IssueLeafCertificate(host);
        return leafCert is { HasPrivateKey: true } ? leafCert : null;
    }

    public async Task<(long RxBytes, long TxBytes)> HandleInterceptedConnectionAsync(
        NetworkStream clientStream,
        string host,
        int port,
        Func<string, CancellationToken, Task<IPAddress[]>> resolveAsync,
        CancellationToken ct,
        Action<string>? onAdBlocked = null,
        Action<long, long>? onTrafficBytes = null)
    {
        X509Certificate2? leafCert = TryIssueLeafCertificate(host);
        if (leafCert is null)
        {
            return (0, 0);
        }

        IPAddress[] targets = await resolveAsync(host, ct);
        if (targets.Length == 0)
        {
            return (0, 0);
        }

        using var remoteTcp = new TcpClient { NoDelay = true };
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(TimeSpan.FromSeconds(8));
            await remoteTcp.ConnectAsync(targets, port, connectCts.Token);
        }

        return await HandleInterceptedConnectionAsync(clientStream, remoteTcp, leafCert, host, ct, onAdBlocked, onTrafficBytes);
    }

    public async Task<(long RxBytes, long TxBytes)> HandleInterceptedConnectionAsync(
        NetworkStream clientStream,
        TcpClient remoteTcp,
        X509Certificate2 leafCert,
        string host,
        CancellationToken ct,
        Action<string>? onAdBlocked = null,
        Action<long, long>? onTrafficBytes = null)
    {
        long rxTotal = 0;
        long txTotal = 0;

        await using var clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: true);
        await using var remoteSsl = new SslStream(remoteTcp.GetStream(), leaveInnerStreamOpen: false);
        try
        {
            await clientSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = leafCert,
                ApplicationProtocols = [.. Http11Protocols],
                ClientCertificateRequired = false,
            }, ct);

            await remoteSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                ApplicationProtocols = [.. Http11Protocols],
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Warn("YoutubeFilter", $"TLS handshake failed for '{host}': {ex.Message}");
            return (0, 0);
        }

        try
        {
            while (!ct.IsCancellationRequested)
            {
                HttpHeaderBlock? reqHdr = await ReadHeaderBlockAsync(clientSsl, ct);
                if (reqHdr is null)
                {
                    break;
                }

                string path = ExtractRequestPath(reqHdr.StartLine);
                byte[]? reqBody = await ReadBodyIfPresentAsync(clientSsl, reqHdr, ct);
                long reqBytes = reqHdr.RawHeaderLength + (reqBody?.Length ?? 0);
                txTotal += reqBytes;
                onTrafficBytes?.Invoke(0, reqBytes);

                if (IsAdTelemetryPath(path))
                {
                    onAdBlocked?.Invoke(host);
                    byte[] noContent = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n");
                    await clientSsl.WriteAsync(noContent, ct);
                    await clientSsl.FlushAsync(ct);
                    rxTotal += noContent.Length;
                    onTrafficBytes?.Invoke(noContent.Length, 0);
                    if (ShouldCloseConnection(reqHdr))
                    {
                        break;
                    }
                    continue;
                }

                await WriteHeaderAndBodyAsync(remoteSsl, reqHdr, reqBody, ct);

                HttpHeaderBlock? respHdr = await ReadHeaderBlockAsync(remoteSsl, ct);
                if (respHdr is null)
                {
                    break;
                }

                bool isMethodHead = reqHdr.StartLine.StartsWith("HEAD ", StringComparison.OrdinalIgnoreCase);
                bool shouldPrune = !isMethodHead && IsPrunableEndpoint(path) && respHdr.StatusCode == 200;

                if (shouldPrune)
                {
                    byte[]? rawBody = await ReadResponseBodyAsync(remoteSsl, respHdr, MaxPrunableBodyBytes, ct);
                    if (rawBody is not null)
                    {
                        byte[] processed = TryPruneResponseBody(path, respHdr, rawBody, out bool pruned);
                        if (pruned)
                        {
                            onAdBlocked?.Invoke(host);
                        }
                        byte[] rewrittenHeaders = BuildRewrittenHeaders(respHdr, processed.Length, strippedEncoding: pruned);
                        await clientSsl.WriteAsync(rewrittenHeaders, ct);
                        await clientSsl.WriteAsync(processed, ct);
                        await clientSsl.FlushAsync(ct);
                        long prunedBytes = rewrittenHeaders.Length + processed.Length;
                        rxTotal += prunedBytes;
                        onTrafficBytes?.Invoke(prunedBytes, 0);

                        if (ShouldCloseConnection(reqHdr) || ShouldCloseConnection(respHdr))
                        {
                            break;
                        }
                        continue;
                    }
                }

                // Stream-through path for video chunks, assets, and non-JSON/HTML traffic
                byte[] passHeaders = BuildRewrittenHeaders(respHdr, overrideContentLength: null, strippedEncoding: false);
                await clientSsl.WriteAsync(passHeaders, ct);
                rxTotal += passHeaders.Length;
                onTrafficBytes?.Invoke(passHeaders.Length, 0);

                if (!isMethodHead && ResponseHasBody(respHdr.StatusCode))
                {
                    long streamed = await RelayResponseBodyAsync(
                        remoteSsl,
                        clientSsl,
                        respHdr,
                        onTrafficBytes is null ? null : delta => onTrafficBytes(delta, 0),
                        ct);
                    rxTotal += streamed;
                }

                await clientSsl.FlushAsync(ct);
                if (ShouldCloseConnection(reqHdr) || ShouldCloseConnection(respHdr))
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // Normal socket close or cancellation
        }
        catch (Exception ex)
        {
            logger.Warn("YoutubeFilter", $"YouTube HTTPS filter session ended: {ex.Message}");
        }

        return (rxTotal, txTotal);
    }

    private static bool IsAdTelemetryPath(string path) =>
        path.StartsWith("/api/stats/ads", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/pagead/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/ptracking", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/get_midroll_info", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/stats/atr", StringComparison.OrdinalIgnoreCase);

    private static bool IsPrunableEndpoint(string path) =>
        path.StartsWith("/youtubei/v1/player", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/youtubei/v1/next", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/watch", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/watch?", StringComparison.OrdinalIgnoreCase);

    private static byte[] TryPruneResponseBody(string path, HttpHeaderBlock headers, byte[] rawBody, out bool wasModified)
    {
        wasModified = false;
        string encoding = headers.GetHeader("Content-Encoding") ?? string.Empty;
        string contentType = headers.GetHeader("Content-Type") ?? string.Empty;

        try
        {
            byte[] plainBytes = DecompressIfNeeded(rawBody, encoding);
            string text = Encoding.UTF8.GetString(plainBytes);
            string prunedText = contentType.Contains("json", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/youtubei/", StringComparison.OrdinalIgnoreCase)
                ? YoutubeAdJsonPruner.PruneJsonPayload(text)
                : YoutubeAdJsonPruner.PruneWatchHtml(text);

            wasModified = !string.Equals(prunedText, text, StringComparison.Ordinal);
            return wasModified ? Encoding.UTF8.GetBytes(prunedText) : rawBody;
        }
        catch (Exception)
        {
            return rawBody;
        }
    }

    private static byte[] DecompressIfNeeded(byte[] raw, string encoding)
    {
        if (string.IsNullOrWhiteSpace(encoding) || encoding.Equals("identity", StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        using var input = new MemoryStream(raw);
        using var output = new MemoryStream();
        if (encoding.Contains("gzip", StringComparison.OrdinalIgnoreCase))
        {
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            gz.CopyTo(output);
            return output.ToArray();
        }

        if (encoding.Contains("br", StringComparison.OrdinalIgnoreCase))
        {
            using var br = new BrotliStream(input, CompressionMode.Decompress);
            br.CopyTo(output);
            return output.ToArray();
        }

        if (encoding.Contains("deflate", StringComparison.OrdinalIgnoreCase))
        {
            using var df = new DeflateStream(input, CompressionMode.Decompress);
            df.CopyTo(output);
            return output.ToArray();
        }

        return raw;
    }

    private sealed class HttpHeaderBlock(string startLine, List<(string Name, string Value)> headers, int rawHeaderLength)
    {
        public string StartLine { get; } = startLine;
        public List<(string Name, string Value)> Headers { get; } = headers;
        public int RawHeaderLength { get; } = rawHeaderLength;

        public int StatusCode
        {
            get
            {
                string[] parts = StartLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                return parts.Length >= 2 && int.TryParse(parts[1], out int code) ? code : 0;
            }
        }

        public string? GetHeader(string name)
        {
            foreach ((string n, string v) in Headers)
            {
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                {
                    return v;
                }
            }
            return null;
        }

        public bool IsChunked =>
            GetHeader("Transfer-Encoding")?.Contains("chunked", StringComparison.OrdinalIgnoreCase) == true;

        public long? ContentLength =>
            long.TryParse(GetHeader("Content-Length"), out long len) ? len : null;
    }

    private static async Task<HttpHeaderBlock?> ReadHeaderBlockAsync(Stream stream, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        byte[] oneByte = new byte[1];
        int state = 0;

        while (ms.Length < 65536)
        {
            int n = await stream.ReadAsync(oneByte, ct);
            if (n <= 0)
            {
                return null;
            }

            byte b = oneByte[0];
            ms.WriteByte(b);

            state = (state, b) switch
            {
                (0, (byte)'\r') => 1,
                (1, (byte)'\n') => 2,
                (2, (byte)'\r') => 3,
                (3, (byte)'\n') => 4,
                (_, (byte)'\r') => 1,
                _ => 0,
            };

            if (state == 4)
            {
                break;
            }
        }

        if (state != 4)
        {
            return null;
        }

        byte[] raw = ms.ToArray();
        string text = Encoding.ASCII.GetString(raw, 0, raw.Length - 4);
        string[] lines = text.Split("\r\n");
        if (lines.Length == 0)
        {
            return null;
        }

        var headers = new List<(string Name, string Value)>(lines.Length);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon > 0)
            {
                headers.Add((lines[i][..colon].Trim(), lines[i][(colon + 1)..].Trim()));
            }
        }

        return new HttpHeaderBlock(lines[0], headers, raw.Length);
    }

    private static async Task<byte[]?> ReadBodyIfPresentAsync(Stream stream, HttpHeaderBlock hdr, CancellationToken ct)
    {
        if (hdr.IsChunked)
        {
            return await ReadChunkedBodyAsync(stream, maxBytes: 4 * 1024 * 1024, ct);
        }

        if (hdr.ContentLength is > 0 and <= 4 * 1024 * 1024)
        {
            return await ReadExactBytesAsync(stream, (int)hdr.ContentLength.Value, ct);
        }

        return null;
    }

    private static async Task<byte[]?> ReadResponseBodyAsync(Stream stream, HttpHeaderBlock hdr, int maxBytes, CancellationToken ct)
    {
        if (hdr.IsChunked)
        {
            return await ReadChunkedBodyAsync(stream, maxBytes, ct);
        }

        if (hdr.ContentLength is { } len)
        {
            if (len > maxBytes)
            {
                return null;
            }
            return len == 0 ? [] : await ReadExactBytesAsync(stream, (int)len, ct);
        }

        using var ms = new MemoryStream();
        byte[] buf = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            while (ms.Length < maxBytes)
            {
                int n = await stream.ReadAsync(buf, ct);
                if (n <= 0)
                {
                    break;
                }
                ms.Write(buf, 0, n);
            }
            return ms.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    private static async Task<byte[]?> ReadChunkedBodyAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        while (true)
        {
            string? sizeLine = await ReadAsciiLineAsync(stream, ct);
            if (sizeLine is null)
            {
                return null;
            }

            int semi = sizeLine.IndexOf(';');
            string hex = (semi >= 0 ? sizeLine[..semi] : sizeLine).Trim();
            if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int chunkSize))
            {
                return null;
            }

            if (chunkSize == 0)
            {
                while (true)
                {
                    string? trailer = await ReadAsciiLineAsync(stream, ct);
                    if (string.IsNullOrEmpty(trailer))
                    {
                        break;
                    }
                }
                return ms.ToArray();
            }

            if (ms.Length + chunkSize > maxBytes)
            {
                return null;
            }

            byte[] chunk = await ReadExactBytesAsync(stream, chunkSize, ct);
            ms.Write(chunk, 0, chunk.Length);
            _ = await ReadAsciiLineAsync(stream, ct); // trailing CRLF
        }
    }

    private static async Task<long> RelayResponseBodyAsync(Stream source, Stream dest, HttpHeaderBlock hdr, Action<long>? onRxBytes, CancellationToken ct)
    {
        long total = 0;
        if (hdr.IsChunked)
        {
            while (true)
            {
                string? sizeLine = await ReadAsciiLineAsync(source, ct);
                if (sizeLine is null)
                {
                    break;
                }

                byte[] sizeBytes = Encoding.ASCII.GetBytes(sizeLine + "\r\n");
                await dest.WriteAsync(sizeBytes, ct);
                total += sizeBytes.Length;
                onRxBytes?.Invoke(sizeBytes.Length);

                int semi = sizeLine.IndexOf(';');
                string hex = (semi >= 0 ? sizeLine[..semi] : sizeLine).Trim();
                if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int chunkSize))
                {
                    break;
                }

                if (chunkSize == 0)
                {
                    while (true)
                    {
                        string? trailer = await ReadAsciiLineAsync(source, ct);
                        byte[] tBytes = Encoding.ASCII.GetBytes((trailer ?? string.Empty) + "\r\n");
                        await dest.WriteAsync(tBytes, ct);
                        total += tBytes.Length;
                        onRxBytes?.Invoke(tBytes.Length);
                        if (string.IsNullOrEmpty(trailer))
                        {
                            break;
                        }
                    }
                    break;
                }

                await CopyExactAsync(source, dest, chunkSize, onRxBytes, ct);
                total += chunkSize;

                _ = await ReadAsciiLineAsync(source, ct);
                await dest.WriteAsync("\r\n"u8.ToArray(), ct);
                total += 2;
                onRxBytes?.Invoke(2);
            }
            return total;
        }

        if (hdr.ContentLength is { } len)
        {
            await CopyExactAsync(source, dest, len, onRxBytes, ct);
            return len;
        }

        byte[] buf = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            while (true)
            {
                int n = await source.ReadAsync(buf, ct);
                if (n <= 0)
                {
                    break;
                }
                await dest.WriteAsync(buf.AsMemory(0, n), ct);
                total += n;
                onRxBytes?.Invoke(n);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
        return total;
    }

    private static async Task WriteHeaderAndBodyAsync(Stream dest, HttpHeaderBlock hdr, byte[]? body, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append(hdr.StartLine).Append("\r\n");
        foreach ((string name, string value) in hdr.Headers)
        {
            if (body is not null && hdr.IsChunked &&
                (string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            sb.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        if (body is not null && hdr.IsChunked)
        {
            sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        }

        sb.Append("\r\n");
        byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await dest.WriteAsync(headerBytes, ct);
        if (body is { Length: > 0 })
        {
            await dest.WriteAsync(body, ct);
        }
        await dest.FlushAsync(ct);
    }

    private static byte[] BuildRewrittenHeaders(HttpHeaderBlock hdr, int? overrideContentLength, bool strippedEncoding)
    {
        var sb = new StringBuilder();
        sb.Append(hdr.StartLine).Append("\r\n");
        foreach ((string name, string value) in hdr.Headers)
        {
            if (string.Equals(name, "Alt-Svc", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (overrideContentLength.HasValue &&
                (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (strippedEncoding && string.Equals(name, "Content-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            sb.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        if (overrideContentLength.HasValue)
        {
            sb.Append("Content-Length: ").Append(overrideContentLength.Value).Append("\r\n");
        }

        sb.Append("\r\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static async Task<string?> ReadAsciiLineAsync(Stream stream, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        byte[] b = new byte[1];
        while (ms.Length < 8192)
        {
            int n = await stream.ReadAsync(b, ct);
            if (n <= 0)
            {
                return null;
            }
            if (b[0] == '\n')
            {
                byte[] arr = ms.ToArray();
                int len = arr.Length > 0 && arr[^1] == '\r' ? arr.Length - 1 : arr.Length;
                return Encoding.ASCII.GetString(arr, 0, len);
            }
            ms.WriteByte(b[0]);
        }
        return null;
    }

    private static async Task<byte[]> ReadExactBytesAsync(Stream stream, int count, CancellationToken ct)
    {
        byte[] buf = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int n = await stream.ReadAsync(buf.AsMemory(offset, count - offset), ct);
            if (n <= 0)
            {
                throw new EndOfStreamException();
            }
            offset += n;
        }
        return buf;
    }

    private static async Task CopyExactAsync(Stream source, Stream dest, long count, Action<long>? onRxBytes, CancellationToken ct)
    {
        byte[] buf = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            long remaining = count;
            while (remaining > 0)
            {
                int toRead = (int)Math.Min(buf.Length, remaining);
                int n = await source.ReadAsync(buf.AsMemory(0, toRead), ct);
                if (n <= 0)
                {
                    break;
                }
                await dest.WriteAsync(buf.AsMemory(0, n), ct);
                onRxBytes?.Invoke(n);
                remaining -= n;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    private static string ExtractRequestPath(string startLine)
    {
        string[] parts = startLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? parts[1] : "/";
    }

    private static bool ResponseHasBody(int statusCode) =>
        statusCode is not (204 or 304) && (statusCode < 100 || statusCode >= 200);

    private static bool ShouldCloseConnection(HttpHeaderBlock hdr) =>
        string.Equals(hdr.GetHeader("Connection"), "close", StringComparison.OrdinalIgnoreCase);
}
