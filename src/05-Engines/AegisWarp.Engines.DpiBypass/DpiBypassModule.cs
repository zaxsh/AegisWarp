using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using Autofac;

namespace AegisWarp.Engines.DpiBypass;

public sealed record DpiDesyncProfile(
    int SniSplitPosition = 1,
    bool EnableAutoTtlFake = true,
    bool EnableHttpHostDesync = true,
    bool EnableQuicInitialObfuscation = true);

public sealed class TransparentDpiBypassProxy : IDpiBypassEngine, IDpiPacketEngine, IAsyncDisposable
{
    private readonly IAegisLogger _logger;
    private readonly IEncryptedDnsResolver? _dnsResolver;
    private readonly IEchConfigResolver? _echResolver;
    private readonly INetShieldFilterEngine? _netShield;
    private readonly ISmartRoutingEngine? _smartRouter;
    private readonly YoutubeHttpsAdFilter _youtubeFilter;

    private readonly SemaphoreSlim _connectionGate = new(256, 256);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private AegisSettings _settings = new();

    private long _activeConnections;
    private long _rxBytes;
    private long _txBytes;

    public TransparentDpiBypassProxy(IAegisLogger logger)
        : this(logger, null, null, null, null)
    {
    }

    public TransparentDpiBypassProxy(
        IAegisLogger logger,
        IEncryptedDnsResolver? dnsResolver,
        INetShieldFilterEngine? netShield,
        ISmartRoutingEngine? smartRouter,
        ILocalFilterCaManager? caManager = null,
        IEchConfigResolver? echResolver = null)
    {
        _logger = logger;
        _dnsResolver = dnsResolver;
        _echResolver = echResolver;
        _netShield = netShield;
        _smartRouter = smartRouter;
        _youtubeFilter = new YoutubeHttpsAdFilter(caManager, logger);
    }

    public string BackendName => "Smart-HTTP-SOCKS5-DPI-Bypass";
    public bool IsRunning => _listener is not null;
    public bool IsActive => IsRunning;
    public int BoundPort { get; private set; }
    public long ActiveConnections => Interlocked.Read(ref _activeConnections);
    public DpiDesyncProfile Profile { get; set; } = new();

    public event EventHandler<BlockedDomainEvent>? DomainBlocked;
    public event EventHandler<DomainRoutingDecision>? DomainRouted;

    public void UpdateSettings(AegisSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Volatile.Write(ref _settings, settings);
    }

    public NetworkTraffic GetTrafficSnapshot() =>
        new((ulong)Math.Max(0, Interlocked.Read(ref _rxBytes)),
            (ulong)Math.Max(0, Interlocked.Read(ref _txBytes)),
            DateTime.UtcNow);

    public Task StartAsync(AegisSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return StartAsync(listenPort: 0, settings, ct);
    }

    public Task StartAsync(int listenPort, AegisSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ct.ThrowIfCancellationRequested();
        Volatile.Write(ref _settings, settings);

        if (_listener is not null)
        {
            return Task.CompletedTask;
        }

        try
        {
            _listener = new TcpListener(IPAddress.Loopback, listenPort);
            _listener.Start(backlog: 256);
        }
        catch (SocketException) when (listenPort != 0)
        {
            // Requested port busy: fall back cleanly to an ephemeral loopback port
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start(backlog: 256);
        }

        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token), CancellationToken.None);
        _logger.Info("EngineA.SmartProxy", $"Smart HTTP/SOCKS5 DPI-Bypass proxy listening on 127.0.0.1:{BoundPort}.");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_listener is null)
        {
            return;
        }

        _cts?.Cancel();
        _listener.Stop();
        _listener = null;

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2), ct);
            }
            catch (Exception)
            {
            }
        }

        _cts?.Dispose();
        _cts = null;
        _acceptLoop = null;
        BoundPort = 0;
    }

    public async Task ForwardWithDesyncAsync(
        TcpClient client,
        string targetHost,
        int targetPort,
        DpiDesyncProfile? profile = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        profile ??= Profile;

        using TcpClient remote = new();
        remote.NoDelay = true;
        client.NoDelay = true;

        await remote.ConnectAsync(targetHost, targetPort, ct);

        NetworkStream clientStream = client.GetStream();
        NetworkStream remoteStream = remote.GetStream();

        byte[] firstChunk = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            int firstRead = await clientStream.ReadAsync(firstChunk, ct);
            if (firstRead <= 0)
            {
                return;
            }

            await SendInitialChunkWithDesyncAsync(remoteStream, firstChunk.AsMemory(0, firstRead), useDesync: true, profile, ct);
            await RelayBidirectionalAsync(clientStream, remoteStream, ct);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(firstChunk);
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientSafeAsync(client, ct), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.Warn("EngineA.SmartProxy", $"Accept loop warning: {ex.Message}");
                try
                {
                    await Task.Delay(50, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleClientSafeAsync(TcpClient client, CancellationToken ct)
    {
        bool gateAcquired = false;
        try
        {
            gateAcquired = await _connectionGate.WaitAsync(TimeSpan.FromSeconds(2), ct);
            if (!gateAcquired)
            {
                client.Dispose();
                return;
            }

            Interlocked.Increment(ref _activeConnections);
            try
            {
                using (client)
                {
                    client.NoDelay = true;
                    NetworkStream clientStream = client.GetStream();

                    byte[] headerBuf = ArrayPool<byte>.Shared.Rent(8192);
                    try
                    {
                        int firstRead = await clientStream.ReadAsync(headerBuf.AsMemory(0, 1), ct);
                        if (firstRead <= 0)
                        {
                            return;
                        }

                        if (headerBuf[0] == 0x05)
                        {
                            await HandleSocks5Async(clientStream, ct);
                        }
                        else
                        {
                            await HandleHttpProxyAsync(clientStream, headerBuf, firstRead, ct);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(headerBuf);
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref _activeConnections);
            }
        }
        catch (OperationCanceledException)
        {
            client.Dispose();
        }
        catch (Exception)
        {
            // Connection reset / client closed early during browsing is normal.
        }
        finally
        {
            if (gateAcquired)
            {
                _connectionGate.Release();
            }
        }
    }

    private async Task HandleSocks5Async(NetworkStream clientStream, CancellationToken ct)
    {
        byte[] methodHdr = new byte[1];
        if (!await ReadExactAsync(clientStream, methodHdr, ct)) return;
        int nMethods = methodHdr[0];
        if (nMethods > 0)
        {
            byte[] methods = new byte[nMethods];
            if (!await ReadExactAsync(clientStream, methods, ct)) return;
        }

        // Reply: SOCKS5, NO AUTHENTICATION REQUIRED (0x00)
        await clientStream.WriteAsync(new byte[] { 0x05, 0x00 }, ct);

        byte[] reqHdr = new byte[4];
        if (!await ReadExactAsync(clientStream, reqHdr, ct)) return;
        if (reqHdr[0] != 0x05 || reqHdr[1] != 0x01) // Only CMD CONNECT supported
        {
            await clientStream.WriteAsync(new byte[] { 0x05, 0x07, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
            return;
        }

        string host;
        switch (reqHdr[3])
        {
            case 0x01: // IPv4
            {
                byte[] addr = new byte[4];
                if (!await ReadExactAsync(clientStream, addr, ct)) return;
                host = new IPAddress(addr).ToString();
                break;
            }
            case 0x03: // Domain name
            {
                byte[] lenBuf = new byte[1];
                if (!await ReadExactAsync(clientStream, lenBuf, ct)) return;
                byte[] domBytes = new byte[lenBuf[0]];
                if (!await ReadExactAsync(clientStream, domBytes, ct)) return;
                host = Encoding.ASCII.GetString(domBytes);
                break;
            }
            case 0x04: // IPv6
            {
                byte[] addr = new byte[16];
                if (!await ReadExactAsync(clientStream, addr, ct)) return;
                host = new IPAddress(addr).ToString();
                break;
            }
            default:
                await clientStream.WriteAsync(new byte[] { 0x05, 0x08, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
                return;
        }

        byte[] portBytes = new byte[2];
        if (!await ReadExactAsync(clientStream, portBytes, ct)) return;
        int port = BinaryPrimitives.ReadUInt16BigEndian(portBytes);

        if (IsSelfProxyTarget(host, port))
        {
            await clientStream.WriteAsync(new byte[] { 0x05, 0x02, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
            return;
        }

        NetShieldLevel shieldLevel = Volatile.Read(ref _settings).NetShield;
        bool stealthIntercept = port == 443 && _youtubeFilter.CanInterceptForStealth(host, shieldLevel);

        if (!stealthIntercept && IsBlockedByNetShield(host, out NetShieldCategory cat))
        {
            EmitNetShieldBlock(host, cat);
            await clientStream.WriteAsync(new byte[] { 0x05, 0x02, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
            return;
        }

        if ((port == 443 && _youtubeFilter.CanIntercept(host, shieldLevel)) || stealthIntercept)
        {
            System.Security.Cryptography.X509Certificates.X509Certificate2? leafCert = _youtubeFilter.TryIssueLeafCertificate(host);
            if (leafCert is not null)
            {
                using TcpClient? mitmRemote = await ConnectWithSelfHealingAsync(host, port, decision: null, ct);
                if (mitmRemote is null)
                {
                    await clientStream.WriteAsync(new byte[] { 0x05, 0x05, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
                    return;
                }

                await clientStream.WriteAsync(new byte[] { 0x05, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
                _ = await _youtubeFilter.HandleInterceptedConnectionAsync(
                    clientStream,
                    mitmRemote,
                    leafCert,
                    host,
                    ct,
                    blockedHost =>
                    {
                        _netShield?.RecordExternalBlock(blockedHost, NetShieldCategory.Advertisement);
                        EmitNetShieldBlock(blockedHost, NetShieldCategory.Advertisement);
                    },
                    onTrafficBytes: (rxDelta, txDelta) =>
                    {
                        if (rxDelta > 0)
                        {
                            Interlocked.Add(ref _rxBytes, rxDelta);
                        }

                        if (txDelta > 0)
                        {
                            Interlocked.Add(ref _txBytes, txDelta);
                        }
                    });
                return;
            }
        }

        DomainRoutingDecision decision = await EvaluateRouteAsync(host, ct);
        using TcpClient? remote = await ConnectWithSelfHealingAsync(host, port, decision, ct);
        if (remote is null)
        {
            await clientStream.WriteAsync(new byte[] { 0x05, 0x05, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
            return;
        }

        await clientStream.WriteAsync(new byte[] { 0x05, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
        await RelayInitialAndLoopAsync(clientStream, remote.GetStream(), decision, host, port, initialForwardPayload: ReadOnlyMemory<byte>.Empty, ct);
    }

    private async Task HandleHttpProxyAsync(NetworkStream clientStream, byte[] buffer, int alreadyRead, CancellationToken ct)
    {
        int totalRead = alreadyRead;
        int headerEnd = -1;

        while (totalRead < buffer.Length)
        {
            headerEnd = FindHttpHeaderEnd(buffer.AsSpan(0, totalRead));
            if (headerEnd >= 0)
            {
                break;
            }

            int n = await clientStream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct);
            if (n <= 0)
            {
                return;
            }
            totalRead += n;
        }

        if (headerEnd < 0)
        {
            return;
        }

        string headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
        int firstLineEnd = headerText.IndexOf("\r\n", StringComparison.Ordinal);
        string requestLine = firstLineEnd >= 0 ? headerText[..firstLineEnd] : headerText;
        string[] parts = requestLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return;
        }

        string method = parts[0];
        string target = parts[1];
        string version = parts[2];

        bool isConnect = string.Equals(method, "CONNECT", StringComparison.OrdinalIgnoreCase);
        string host;
        int port;
        ReadOnlyMemory<byte> initialRemotePayload = ReadOnlyMemory<byte>.Empty;

        if (isConnect)
        {
            if (!TryParseHostPort(target, defaultPort: 443, out host, out port))
            {
                return;
            }
        }
        else
        {
            if (Uri.TryCreate(target, UriKind.Absolute, out Uri? absUri) && !string.IsNullOrEmpty(absUri.Host))
            {
                host = absUri.Host;
                port = absUri.Port > 0 ? absUri.Port : 80;
                string rewrittenFirstLine = $"{method} {absUri.PathAndQuery} {version}";
                string remainderHeaders = firstLineEnd >= 0 ? headerText[firstLineEnd..] : "\r\n";
                byte[] rewrittenHeaderBytes = Encoding.ASCII.GetBytes(rewrittenFirstLine + remainderHeaders + "\r\n\r\n");
                int extraLen = totalRead - (headerEnd + 4);
                byte[] combined = new byte[rewrittenHeaderBytes.Length + Math.Max(0, extraLen)];
                rewrittenHeaderBytes.CopyTo(combined, 0);
                if (extraLen > 0)
                {
                    Buffer.BlockCopy(buffer, headerEnd + 4, combined, rewrittenHeaderBytes.Length, extraLen);
                }
                initialRemotePayload = combined;
            }
            else
            {
                return;
            }
        }

        if (IsSelfProxyTarget(host, port))
        {
            byte[] loopResp = Encoding.ASCII.GetBytes("HTTP/1.1 508 Loop Detected\r\nConnection: close\r\n\r\n");
            await clientStream.WriteAsync(loopResp, ct);
            return;
        }

        NetShieldLevel shieldLevel = Volatile.Read(ref _settings).NetShield;
        bool stealthIntercept = isConnect && port == 443 && _youtubeFilter.CanInterceptForStealth(host, shieldLevel);

        if (!stealthIntercept && IsBlockedByNetShield(host, out NetShieldCategory cat))
        {
            EmitNetShieldBlock(host, cat);
            string rawResp = isConnect
                ? "HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n"
                : "HTTP/1.1 200 OK\r\nContent-Type: application/javascript; charset=utf-8\r\nContent-Length: 0\r\nCache-Control: public, max-age=3600\r\nConnection: close\r\n\r\n";
            byte[] blockedResp = Encoding.ASCII.GetBytes(rawResp);
            await clientStream.WriteAsync(blockedResp, ct);
            return;
        }

        if (isConnect && ((_youtubeFilter.CanIntercept(host, shieldLevel)) || stealthIntercept))
        {
            System.Security.Cryptography.X509Certificates.X509Certificate2? leafCert = _youtubeFilter.TryIssueLeafCertificate(host);
            if (leafCert is not null)
            {
                using TcpClient? mitmRemote = await ConnectWithSelfHealingAsync(host, port, decision: null, ct);
                if (mitmRemote is null)
                {
                    byte[] errResp = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n");
                    await clientStream.WriteAsync(errResp, ct);
                    return;
                }

                byte[] okResp = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                await clientStream.WriteAsync(okResp, ct);
                _ = await _youtubeFilter.HandleInterceptedConnectionAsync(
                    clientStream,
                    mitmRemote,
                    leafCert,
                    host,
                    ct,
                    blockedHost =>
                    {
                        _netShield?.RecordExternalBlock(blockedHost, NetShieldCategory.Advertisement);
                        EmitNetShieldBlock(blockedHost, NetShieldCategory.Advertisement);
                    },
                    onTrafficBytes: (rxDelta, txDelta) =>
                    {
                        if (rxDelta > 0)
                        {
                            Interlocked.Add(ref _rxBytes, rxDelta);
                        }

                        if (txDelta > 0)
                        {
                            Interlocked.Add(ref _txBytes, txDelta);
                        }
                    });
                return;
            }
        }

        DomainRoutingDecision decision = await EvaluateRouteAsync(host, ct);
        using TcpClient? remote = await ConnectWithSelfHealingAsync(host, port, decision, ct);
        if (remote is null)
        {
            byte[] errResp = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n");
            await clientStream.WriteAsync(errResp, ct);
            return;
        }

        if (isConnect)
        {
            byte[] okResp = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
            await clientStream.WriteAsync(okResp, ct);
            int extraLen = totalRead - (headerEnd + 4);
            if (extraLen > 0)
            {
                initialRemotePayload = buffer.AsMemory(headerEnd + 4, extraLen).ToArray();
            }
        }

        await RelayInitialAndLoopAsync(clientStream, remote.GetStream(), decision, host, port, initialRemotePayload, ct);
    }

    private bool IsSelfProxyTarget(string host, int port)
    {
        if (BoundPort <= 0 || port != BoundPort)
        {
            return false;
        }

        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out IPAddress? ip) && IPAddress.IsLoopback(ip));
    }

    private bool IsBlockedByNetShield(string host, out NetShieldCategory category)
    {
        category = NetShieldCategory.None;
        if (_netShield is null || IPAddress.TryParse(host, out _))
        {
            return false;
        }

        AegisSettings current = Volatile.Read(ref _settings);
        category = _netShield.Evaluate(host, current.NetShield);
        return category != NetShieldCategory.None;
    }

    private void EmitNetShieldBlock(string host, NetShieldCategory cat)
    {
        DateTime now = DateTime.UtcNow;
        DomainBlocked?.Invoke(this, new BlockedDomainEvent(host, cat, now));
        DomainRouted?.Invoke(this, new DomainRoutingDecision(host, RoutingEngineKind.BlockedByNetShield, $"NetShield blocked ({cat})", false, now));
    }

    private async Task<DomainRoutingDecision> EvaluateRouteAsync(string host, CancellationToken ct)
    {
        AegisSettings current = Volatile.Read(ref _settings);
        DomainRoutingDecision decision = _smartRouter is not null
            ? await _smartRouter.EvaluateDomainAsync(host, current.Mode, ct)
            : new DomainRoutingDecision(
                host,
                current.EnableDpiBypass ? RoutingEngineKind.DpiBypass : RoutingEngineKind.Direct,
                "Default engine route",
                IsUserOverride: false,
                DateTime.UtcNow);

        if (current.EnableDpiBypass && decision.Engine == RoutingEngineKind.Direct && !decision.IsUserOverride)
        {
            // Keep residential IP while applying harmless TLS ClientHello SNI segmentation if needed on TLS
        }

        DomainRouted?.Invoke(this, decision);
        return decision;
    }

    private async Task<TcpClient?> ConnectWithSelfHealingAsync(
        string host,
        int port,
        DomainRoutingDecision? decision,
        CancellationToken ct)
    {
        IPAddress[] targets = await ResolveTargetAddressesAsync(host, ct);
        if (targets.Length == 0)
        {
            return null;
        }

        TcpClient? connected = await ConnectFirstAsync(targets, port, TimeSpan.FromSeconds(10), ct);
        if (connected is not null)
        {
            return connected;
        }

        if (_smartRouter is not null && decision is not null && decision.Engine == RoutingEngineKind.Direct)
        {
            DomainRoutingDecision escalated = await _smartRouter.ReportAnomalyAsync(
                new ConnectionAnomalySignal(host, ConnectionAnomalyKind.TcpResetInjected, decision.Engine, DateTime.UtcNow),
                Volatile.Read(ref _settings).Mode,
                ct);
            DomainRouted?.Invoke(this, escalated);
        }

        return null;
    }

    private static async Task<TcpClient?> ConnectFirstAsync(
        IPAddress[] targets,
        int port,
        TimeSpan timeout,
        CancellationToken ct)
    {
        int count = Math.Min(targets.Length, 8);
        using var raceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        raceCts.CancelAfter(timeout);

        var tasks = new List<Task<TcpClient?>>(count);
        for (int i = 0; i < count; i++)
        {
            IPAddress ip = targets[i];
            tasks.Add(TryConnectSingleIpAsync(ip, port, raceCts.Token));
        }

        while (tasks.Count > 0)
        {
            Task<TcpClient?> completed = await Task.WhenAny(tasks);
            tasks.Remove(completed);

            TcpClient? winner = await completed;
            if (winner is not null)
            {
                await raceCts.CancelAsync();
                if (tasks.Count > 0)
                {
                    _ = DisposeRemainingClientsAsync(tasks);
                }
                return winner;
            }
        }

        return null;
    }

    private static async Task<TcpClient?> TryConnectSingleIpAsync(IPAddress ip, int port, CancellationToken ct)
    {
        var client = new TcpClient(ip.AddressFamily) { NoDelay = true };
        try
        {
            await client.ConnectAsync(ip, port, ct);
            return client;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            client.Dispose();
            return null;
        }
    }

    private static async Task DisposeRemainingClientsAsync(List<Task<TcpClient?>> remaining)
    {
        foreach (Task<TcpClient?> task in remaining)
        {
            try
            {
                TcpClient? extra = await task;
                extra?.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }

    public static IPAddress[] OrderTargetAddresses(IPAddress[] addresses, bool ipv6LeakProtection)
    {
        if (addresses.Length == 0)
        {
            return addresses;
        }

        var ipv4 = new List<IPAddress>(addresses.Length);
        var ipv6 = new List<IPAddress>(addresses.Length);
        foreach (IPAddress ip in addresses)
        {
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                ipv4.Add(ip);
            }
            else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                ipv6.Add(ip);
            }
        }

        if (ipv6LeakProtection && ipv4.Count > 0)
        {
            return ipv4.ToArray();
        }

        if (ipv4.Count == 0 || ipv6.Count == 0)
        {
            return addresses;
        }

        var ordered = new IPAddress[ipv4.Count + ipv6.Count];
        ipv4.CopyTo(ordered, 0);
        ipv6.CopyTo(ordered, ipv4.Count);
        return ordered;
    }

    private async Task<IPAddress[]> ResolveTargetAddressesAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out IPAddress? parsed))
        {
            return [parsed];
        }

        bool ipv6LeakProtection = Volatile.Read(ref _settings).Ipv6LeakProtection;

        if (_dnsResolver is not null)
        {
            try
            {
                using var dohCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                dohCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
                IReadOnlyList<string> resolved = await _dnsResolver.ResolveAsync(host, dohCts.Token);
                IPAddress[] parsedList = resolved
                    .Select(s => IPAddress.TryParse(s, out IPAddress? ip) ? ip : null)
                    .Where(ip => ip is not null)
                    .Cast<IPAddress>()
                    .ToArray();
                if (parsedList.Length > 0)
                {
                    return OrderTargetAddresses(parsedList, ipv6LeakProtection);
                }
            }
            catch (Exception)
            {
                // Fall back cleanly to OS DNS when offline/DoH unreachable
            }
        }

        try
        {
            IPAddress[] osAddresses = await System.Net.Dns.GetHostAddressesAsync(host, ct);
            return OrderTargetAddresses(osAddresses, ipv6LeakProtection);
        }
        catch (Exception)
        {
            return [];
        }
    }

    // Encrypted Client Hello needs the split to stay inside the genuine ClientHello:
    // once the record carrying the ECH extension is relayed, splitting a later
    // handshake record would desync the encrypted handshake and break the session.
    private static bool IsServerHelloRecord(ReadOnlySpan<byte> record)
    {
        return record.Length >= 6 && record[0] == 0x16 && record[5] == 0x02;
    }

    private async Task RelayInitialAndLoopAsync(
        NetworkStream clientStream,
        NetworkStream remoteStream,
        DomainRoutingDecision decision,
        string host,
        int port,
        ReadOnlyMemory<byte> initialForwardPayload,
        CancellationToken ct)
    {
        AegisSettings current = Volatile.Read(ref _settings);
        bool useDesync = current.EnableDpiBypass &&
            (decision.Engine == RoutingEngineKind.DpiBypass ||
             (decision.Engine == RoutingEngineKind.Direct && current.PreferredProtocol == TransportProtocol.DpiBypass));

        byte[] firstChunk = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            if (!initialForwardPayload.IsEmpty)
            {
                await SendInitialChunkWithDesyncAsync(remoteStream, initialForwardPayload, useDesync, Profile, ct);
                Interlocked.Add(ref _txBytes, initialForwardPayload.Length);
            }
            else
            {
                int firstRead = await clientStream.ReadAsync(firstChunk, ct);
                if (firstRead <= 0)
                {
                    return;
                }

                await SendInitialChunkWithDesyncAsync(remoteStream, firstChunk.AsMemory(0, firstRead), useDesync, Profile, ct);
                Interlocked.Add(ref _txBytes, firstRead);
            }
        }
        catch (IOException) when (_smartRouter is not null && decision.Engine == RoutingEngineKind.Direct)
        {
            DomainRoutingDecision escalated = await _smartRouter.ReportAnomalyAsync(
                new ConnectionAnomalySignal(host, ConnectionAnomalyKind.TcpResetInjected, decision.Engine, DateTime.UtcNow),
                current.Mode,
                ct);
            DomainRouted?.Invoke(this, escalated);
            return;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(firstChunk);
        }

        _ = port;
        await RelayBidirectionalAsync(clientStream, remoteStream, ct);
    }

    private static async Task SendInitialChunkWithDesyncAsync(
        NetworkStream remoteStream,
        ReadOnlyMemory<byte> payload,
        bool useDesync,
        DpiDesyncProfile profile,
        CancellationToken ct)
    {
        if (useDesync && TlsClientHelloInspector.TryExtractSni(payload.Span, out _, out _, out _))
        {
            int splitOffset = TlsClientHelloInspector.ComputeSniSplitOffset(payload.Span, profile.SniSplitPosition);
            if (splitOffset > 0 && splitOffset < payload.Length)
            {
                await remoteStream.WriteAsync(payload[..splitOffset], ct);
                await remoteStream.FlushAsync(ct);
                await Task.Delay(2, ct);
                await remoteStream.WriteAsync(payload[splitOffset..], ct);
                await remoteStream.FlushAsync(ct);
                return;
            }
        }
        else if (useDesync && profile.EnableHttpHostDesync && LooksLikeHttp(payload.Span))
        {
            byte[] modified = TlsClientHelloInspector.DesyncHttpRequest(payload.Span);
            await remoteStream.WriteAsync(modified, ct);
            await remoteStream.FlushAsync(ct);
            return;
        }

        await remoteStream.WriteAsync(payload, ct);
        await remoteStream.FlushAsync(ct);
    }

    private async Task RelayBidirectionalAsync(NetworkStream clientStream, NetworkStream remoteStream, CancellationToken ct)
    {
        using var relayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task c2s = CopyStreamCountedAsync(clientStream, remoteStream, isUpload: true, relayCts.Token);
        Task s2c = CopyStreamCountedAsync(remoteStream, clientStream, isUpload: false, relayCts.Token);
        await Task.WhenAny(c2s, s2c);
        await relayCts.CancelAsync();
        try
        {
            await Task.WhenAll(c2s, s2c);
        }
        catch (Exception)
        {
        }
    }

    private async Task CopyStreamCountedAsync(Stream source, Stream destination, bool isUpload, CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int read = await source.ReadAsync(buffer, ct);
                if (read <= 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), ct);
                if (isUpload)
                {
                    Interlocked.Add(ref _txBytes, read);
                }
                else
                {
                    Interlocked.Add(ref _rxBytes, read);
                }
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct);
            if (n <= 0)
            {
                return false;
            }
            offset += n;
        }
        return true;
    }

    private static int FindHttpHeaderEnd(ReadOnlySpan<byte> span)
    {
        for (int i = 0; i <= span.Length - 4; i++)
        {
            if (span[i] == '\r' && span[i + 1] == '\n' && span[i + 2] == '\r' && span[i + 3] == '\n')
            {
                return i;
            }
        }
        return -1;
    }

    private static bool TryParseHostPort(string target, int defaultPort, out string host, out int port)
    {
        host = string.Empty;
        port = defaultPort;
        string trimmed = target.Trim();
        if (trimmed.StartsWith('['))
        {
            int close = trimmed.IndexOf(']');
            if (close <= 1) return false;
            host = trimmed[1..close];
            if (close + 1 < trimmed.Length && trimmed[close + 1] == ':' && int.TryParse(trimmed[(close + 2)..], out int p6))
            {
                port = p6;
            }
            return true;
        }

        int colon = trimmed.LastIndexOf(':');
        if (colon > 0 && int.TryParse(trimmed[(colon + 1)..], out int p4))
        {
            host = trimmed[..colon];
            port = p4;
            return true;
        }

        host = trimmed;
        return host.Length > 0;
    }

    private static bool LooksLikeHttp(ReadOnlySpan<byte> data) =>
        data.Length >= 4 &&
        (data[0] == (byte)'G' || data[0] == (byte)'P' || data[0] == (byte)'H' || data[0] == (byte)'D' || data[0] == (byte)'O');

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }
}

public sealed class DpiBypassModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<TransparentDpiBypassProxy>()
            .AsSelf()
            .As<IDpiBypassEngine>()
            .As<IDpiPacketEngine>()
            .SingleInstance();
    }
}