using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AegisWarp.Common.Core;
using AegisWarp.Engines.Contracts;

namespace AegisWarp.Engines.Tunnel;

public sealed record EndpointProbeSample(
    double RttMs,
    double JitterMs,
    double PacketLossPercent,
    bool HandshakeSucceeded);

public interface IEndpointProbeTransport
{
    Task<EndpointProbeSample> ProbeEndpointAsync(TunnelEndpoint endpoint, int timeoutMs, CancellationToken ct);
}

public sealed class UdpAnycastProbeTransport : IEndpointProbeTransport
{
    public static int ResolveTcpProbePort(TunnelEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        if (endpoint.Protocol == TransportProtocol.CustomConfig && endpoint.Port > 0)
        {
            return endpoint.Port;
        }

        if (endpoint.Protocol is TransportProtocol.WireGuardUdp
            or TransportProtocol.ObfuscatedUdp
            or TransportProtocol.MasqueHttp3
            or TransportProtocol.StealthTls
            or TransportProtocol.DpiBypass
            or TransportProtocol.Auto
            || endpoint.Port is 0 or 2408 or 500 or 1701 or 4500 or 894 or 987)
        {
            return 443;
        }

        return endpoint.Port > 0 ? endpoint.Port : 443;
    }

    public async Task<EndpointProbeSample> ProbeEndpointAsync(TunnelEndpoint endpoint, int timeoutMs, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        const int attempts = 3;
        int effectiveTimeout = Math.Clamp(timeoutMs, 250, 1200);
        int probePort = ResolveTcpProbePort(endpoint);
        var rtts = new List<double>(attempts);
        int successes = 0;

        for (int i = 0; i < attempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var tcp = new TcpClient();
            var sw = Stopwatch.StartNew();
            try
            {
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                probeCts.CancelAfter(effectiveTimeout);

                await tcp.ConnectAsync(endpoint.IpAddress, probePort, probeCts.Token);
                sw.Stop();
                rtts.Add(sw.Elapsed.TotalMilliseconds);
                successes++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // Timeout or unreachable counted as packet loss
                if (i == 0 && successes == 0)
                {
                    break;
                }
            }
        }

        if (successes == 0)
        {
            (List<double> icmpRtts, int icmpSuccesses) = await ProbeIcmpAsync(endpoint.IpAddress, attempts, effectiveTimeout, ct);
            if (icmpSuccesses > 0)
            {
                rtts = icmpRtts;
                successes = icmpSuccesses;
            }
        }

        if (successes == 0)
        {
            return new EndpointProbeSample(effectiveTimeout, effectiveTimeout, 100.0, HandshakeSucceeded: false);
        }

        double avgRtt = rtts.Average();
        double jitter = rtts.Count > 1
            ? rtts.Zip(rtts.Skip(1), (a, b) => Math.Abs(a - b)).Average()
            : 0.0;
        double loss = ((attempts - successes) / (double)attempts) * 100.0;
        return new EndpointProbeSample(avgRtt, jitter, loss, HandshakeSucceeded: true);
    }

    private static async Task<(List<double> Rtts, int Successes)> ProbeIcmpAsync(
        string ipAddress,
        int attempts,
        int timeoutMs,
        CancellationToken ct)
    {
        var rtts = new List<double>(attempts);
        int successes = 0;

        using var ping = new Ping();
        for (int i = 0; i < attempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            try
            {
                PingReply reply = await ping.SendPingAsync(ipAddress, timeoutMs).WaitAsync(ct);
                sw.Stop();
                if (reply.Status == IPStatus.Success)
                {
                    double rttMs = Math.Max(reply.RoundtripTime, sw.Elapsed.TotalMilliseconds);
                    rtts.Add(rttMs);
                    successes++;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // ICMP may be blocked on some networks; count as failed attempt
            }
        }

        return (rtts, successes);
    }
}

public sealed class AnycastEndpointProber(
    IEndpointProbeTransport probeTransport,
    int timeoutMs = 2500) : IAnycastEndpointProber
{
    public TunnelEndpoint? PreWarmedBackupEndpoint { get; private set; }

    public async Task<IReadOnlyList<EndpointProbeResult>> ProbeAsync(
        IReadOnlyList<TunnelEndpoint> candidates,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Count == 0)
        {
            return [];
        }

        IEnumerable<Task<EndpointProbeResult>> tasks = candidates.Select(async candidate =>
        {
            EndpointProbeSample sample = await probeTransport.ProbeEndpointAsync(candidate, timeoutMs, ct);
            double score = ComputeCompositeScore(sample);
            return new EndpointProbeResult(
                candidate,
                sample.RttMs,
                sample.JitterMs,
                sample.PacketLossPercent,
                sample.HandshakeSucceeded,
                score);
        });

        EndpointProbeResult[] results = await Task.WhenAll(tasks);
        List<EndpointProbeResult> ranked = results
            .OrderBy(r => r.CompositeScore)
            .ThenBy(r => r.RttMs)
            .ToList();

        // A single-candidate refresh (live latency sampling) must not discard the backup
        // endpoint that was pre-warmed during the full candidate scan.
        if (ranked.Count > 1)
        {
            PreWarmedBackupEndpoint = ranked[1].HandshakeSucceeded
                ? ranked[1].Endpoint
                : null;
        }

        return ranked;
    }

    public static IReadOnlyList<TunnelEndpoint> BuildDefaultCandidates(TransportProtocol protocol = TransportProtocol.WireGuardUdp)
    {
        var list = new List<TunnelEndpoint>();
        foreach (int port in AnycastEndpointCatalog.DefaultWarpPorts.Take(3))
        {
            foreach (string cidr in AnycastEndpointCatalog.DefaultAnycastCidrs)
            {
                string baseIp = cidr.Split('/')[0];
                string prefix = baseIp[..baseIp.LastIndexOf('.')];
                string ip = $"{prefix}.1";
                list.Add(new TunnelEndpoint(ip, port, protocol));
            }
        }

        return list;
    }

    public static double ComputeCompositeScore(EndpointProbeSample sample)
    {
        double handshakePenalty = sample.HandshakeSucceeded ? 0.0 : 10_000.0;
        return handshakePenalty + sample.RttMs + (sample.JitterMs * 2.0) + (sample.PacketLossPercent * 50.0);
    }
}
