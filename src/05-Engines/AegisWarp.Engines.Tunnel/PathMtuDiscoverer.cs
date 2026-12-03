using System.Net.Sockets;

namespace AegisWarp.Engines.Tunnel;

public interface IMtuProbeSender
{
    Task<bool> CanTransmitPayloadAsync(string targetIp, int targetPort, int payloadSizeBytes, CancellationToken ct);
}

public sealed class UdpDontFragmentMtuProbeSender : IMtuProbeSender
{
    public async Task<bool> CanTransmitPayloadAsync(string targetIp, int targetPort, int payloadSizeBytes, CancellationToken ct)
    {
        using var udp = new UdpClient();
        udp.Client.DontFragment = true;
        try
        {
            byte[] payload = new byte[Math.Max(1, payloadSizeBytes)];
            await udp.SendAsync(payload, targetIp, targetPort, ct);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}

public sealed class PathMtuDiscoverer(IMtuProbeSender sender)
{
    private const int HeaderOverheadBytes = 28; // IPv4 (20) + UDP (8)

    public async Task<int> DiscoverMtuAsync(
        string targetIp,
        int targetPort,
        int minMtu = 1280,
        int maxMtu = 1420,
        CancellationToken ct = default)
    {
        int low = minMtu;
        int high = maxMtu;
        int best = minMtu;

        while (low <= high)
        {
            ct.ThrowIfCancellationRequested();
            int mid = low + ((high - low) / 2);
            int payloadSize = Math.Max(1, mid - HeaderOverheadBytes);

            if (await sender.CanTransmitPayloadAsync(targetIp, targetPort, payloadSize, ct))
            {
                best = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return best;
    }
}
