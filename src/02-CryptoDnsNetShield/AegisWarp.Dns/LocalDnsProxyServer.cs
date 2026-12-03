using System.Net;
using System.Net.Sockets;
using AegisWarp.Common.Core;
using AegisWarp.Dns.Contracts;
using AegisWarp.Logging.Contracts;

namespace AegisWarp.Dns;

public sealed class LocalDnsProxyServer(
    IEncryptedDnsResolver resolver,
    IAegisLogger logger,
    INetShieldFilterEngine? netShieldFilter = null) : ILocalDnsProxyServer, IAsyncDisposable
{
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;

    public bool IsRunning => _udp is not null;
    public int BoundPort { get; private set; }
    public NetShieldLevel ActiveNetShieldLevel { get; set; } = NetShieldLevel.MalwareAdsAndTrackers;

    public event EventHandler<BlockedDomainEvent>? DomainBlocked;

    public Task StartAsync(int listenPort, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_udp is not null)
        {
            return Task.CompletedTask;
        }

        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, listenPort));
        try
        {
            const int SioUdpConnReset = -1744830452;
            _udp.Client.IOControl((IOControlCode)SioUdpConnReset, [0], null);
        }
        catch (Exception)
        {
        }
        BoundPort = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _listenTask = Task.Run(() => ListenLoopAsync(_udp, _cts.Token), CancellationToken.None);
        logger.Info("DNS", $"Local encrypted DNS proxy listening on 127.0.0.1:{BoundPort}.");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_udp is null)
        {
            return;
        }

        _cts?.Cancel();
        _udp.Dispose();
        _udp = null;

        if (_listenTask is not null)
        {
            try
            {
                await _listenTask.WaitAsync(TimeSpan.FromSeconds(2), ct);
            }
            catch (Exception)
            {
            }
        }

        _cts?.Dispose();
        _cts = null;
        _listenTask = null;
        BoundPort = 0;
    }

    private async Task ListenLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                UdpReceiveResult packet = await udp.ReceiveAsync(ct);
                _ = HandlePacketAsync(udp, packet, ct);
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
                logger.Error("DNS", "Local DNS proxy receive error.", ex);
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

    private async Task HandlePacketAsync(UdpClient udp, UdpReceiveResult packet, CancellationToken ct)
    {
        try
        {
            if (DnsWireCodec.TryParseQuery(packet.Buffer, out _, out string domain, out _) &&
                netShieldFilter is not null &&
                ActiveNetShieldLevel != NetShieldLevel.Off)
            {
                NetShieldCategory blockedCategory = netShieldFilter.Evaluate(domain, ActiveNetShieldLevel);
                if (blockedCategory != NetShieldCategory.None)
                {
                    byte[] blockedWire = DnsWireCodec.BuildBlockedResponse(packet.Buffer);
                    await udp.SendAsync(blockedWire, packet.RemoteEndPoint, ct);
                    DomainBlocked?.Invoke(this, new BlockedDomainEvent(domain, blockedCategory, DateTime.UtcNow));
                    return;
                }
            }

            DnsQueryResponse resp = await resolver.ExchangeWireAsync(packet.Buffer, ct);
            if (resp.WireBytes.Length > 0)
            {
                await udp.SendAsync(resp.WireBytes, packet.RemoteEndPoint, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Warn("DNS", $"Failed DNS query handling: {ex.Message}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }
}
