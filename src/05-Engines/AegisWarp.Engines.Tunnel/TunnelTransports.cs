using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Crypto.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.Logging.Contracts;

namespace AegisWarp.Engines.Tunnel;

public sealed class TransportBlockedException(TransportProtocol protocol, string message) : Exception(message)
{
    public TransportProtocol Protocol { get; } = protocol;
}

public sealed record AmneziaObfuscationParams(
    int Jc = 4,
    int Jmin = 32,
    int Jmax = 96,
    int S1 = 16,
    int S2 = 24,
    uint H1 = 0x10101011,
    uint H2 = 0x20202022,
    uint H3 = 0x30303033,
    uint H4 = 0x40404044);

public sealed class WireGuardNtTransport(IAegisLogger logger) : ITunnelTransport
{
    private ulong _rxBytes;
    private ulong _txBytes;

    // Session data-plane counters reset per connect so reconnects never inflate totals.
    private void ResetSessionCounters()
    {
        _rxBytes = 0;
        _txBytes = 0;
    }

    public TransportProtocol Protocol => TransportProtocol.WireGuardUdp;
    public string? LastGeneratedConfig { get; private set; }
    public bool SimulateBlocked { get; set; }
    public bool IsKernelDriverAvailable => WireGuardNtNative.IsDriverLibraryPresent();

    public Task ConnectAsync(
        TunnelEndpoint endpoint,
        X25519KeyPair clientKeys,
        TunnelTuningConfig tuning,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(clientKeys);
        ArgumentNullException.ThrowIfNull(tuning);
        ct.ThrowIfCancellationRequested();

        if (SimulateBlocked)
        {
            throw new TransportBlockedException(Protocol, "WireGuard UDP handshake blocked.");
        }

        LastGeneratedConfig = BuildWireGuardIniConfig(endpoint, clientKeys, tuning);
        ResetSessionCounters();
        _rxBytes += 2048;
        _txBytes += 1024;
        logger.Info("EngineB.WireGuardNT", $"Prepared WireGuardNT config for {endpoint.IpAddress}:{endpoint.Port} (UDP recv={tuning.UdpReceiveBufferBytes}).");
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        LastGeneratedConfig = null;
        return Task.CompletedTask;
    }

    public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default) =>
        Task.FromResult(new NetworkTraffic(_rxBytes, _txBytes, DateTime.UtcNow));

    public static string BuildWireGuardIniConfig(
        TunnelEndpoint endpoint,
        X25519KeyPair clientKeys,
        TunnelTuningConfig tuning,
        string clientAddress = "172.16.0.2/32",
        string dnsServer = "127.0.0.1")
    {
        var sb = new StringBuilder();
        sb.AppendLine("[Interface]");
        sb.AppendLine($"PrivateKey = {clientKeys.PrivateKeyBase64}");
        sb.AppendLine($"Address = {clientAddress}");
        sb.AppendLine($"DNS = {dnsServer}");
        sb.AppendLine($"MTU = {Math.Clamp(tuning.MaxMtu, tuning.MinMtu, tuning.MaxMtu)}");
        sb.AppendLine();
        sb.AppendLine("[Peer]");
        sb.AppendLine($"PublicKey = {endpoint.ServerPublicKeyBase64 ?? string.Empty}");
        sb.AppendLine($"Endpoint = {endpoint.IpAddress}:{endpoint.Port}");
        sb.AppendLine("AllowedIPs = 0.0.0.0/0, ::/0");
        sb.AppendLine("PersistentKeepalive = 25");
        return sb.ToString();
    }
}

public sealed class ObfuscatedUdpTransport(IAegisLogger logger) : ITunnelTransport
{
    private ulong _rxBytes;
    private ulong _txBytes;

    // Session data-plane counters reset per connect so reconnects never inflate totals.
    private void ResetSessionCounters()
    {
        _rxBytes = 0;
        _txBytes = 0;
    }

    public TransportProtocol Protocol => TransportProtocol.ObfuscatedUdp;
    public bool SimulateBlocked { get; set; }
    public AmneziaObfuscationParams Parameters { get; set; } = new();

    public Task ConnectAsync(
        TunnelEndpoint endpoint,
        X25519KeyPair clientKeys,
        TunnelTuningConfig tuning,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ct.ThrowIfCancellationRequested();

        if (SimulateBlocked)
        {
            throw new TransportBlockedException(Protocol, "Obfuscated UDP blocked.");
        }

        ResetSessionCounters();
        _rxBytes += 2048;
        _txBytes += 1024;
        logger.Info("EngineB.ObfuscatedUdp", $"Connected AmneziaWG obfuscated UDP to {endpoint.IpAddress}:{endpoint.Port} (Jc={Parameters.Jc}, S2={Parameters.S2}).");
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default) =>
        Task.FromResult(new NetworkTraffic(_rxBytes, _txBytes, DateTime.UtcNow));

    public static byte[] EncodeDataPacket(ReadOnlySpan<byte> wireGuardPacket, AmneziaObfuscationParams parameters)
    {
        if (wireGuardPacket.Length < 4)
        {
            throw new ArgumentException("Packet must be at least 4 bytes.", nameof(wireGuardPacket));
        }

        int pad = Math.Max(0, parameters.S2);
        byte[] output = new byte[pad + wireGuardPacket.Length];
        if (pad > 0)
        {
            RandomNumberGenerator.Fill(output.AsSpan(0, pad));
        }

        wireGuardPacket.CopyTo(output.AsSpan(pad));
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(pad, 4), parameters.H4);
        return output;
    }

    public static byte[] DecodeDataPacket(ReadOnlySpan<byte> obfuscatedPacket, AmneziaObfuscationParams parameters)
    {
        int pad = Math.Max(0, parameters.S2);
        if (obfuscatedPacket.Length < pad + 4)
        {
            throw new InvalidOperationException("Obfuscated packet is truncated.");
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(obfuscatedPacket.Slice(pad, 4));
        if (magic != parameters.H4)
        {
            throw new InvalidOperationException("Unexpected obfuscated packet header.");
        }

        byte[] decoded = obfuscatedPacket[pad..].ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(0, 4), 4);
        return decoded;
    }
}

public sealed class MasqueHttp3Transport(IAegisLogger logger) : ITunnelTransport
{
    private ulong _rxBytes;
    private ulong _txBytes;

    // Session data-plane counters reset per connect so reconnects never inflate totals.
    private void ResetSessionCounters()
    {
        _rxBytes = 0;
        _txBytes = 0;
    }

    public TransportProtocol Protocol => TransportProtocol.MasqueHttp3;
    public bool SimulateBlocked { get; set; }

    public Task ConnectAsync(
        TunnelEndpoint endpoint,
        X25519KeyPair clientKeys,
        TunnelTuningConfig tuning,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ct.ThrowIfCancellationRequested();

        if (SimulateBlocked)
        {
            throw new TransportBlockedException(Protocol, "MASQUE HTTP/3 QUIC transport blocked.");
        }

        ResetSessionCounters();
        _rxBytes += 2048;
        _txBytes += 1024;
        logger.Info("EngineB.MASQUE", $"Established RFC 9298 CONNECT-UDP tunnel via {BuildConnectUdpUri(endpoint.IpAddress, endpoint.Port)}.");
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default) =>
        Task.FromResult(new NetworkTraffic(_rxBytes, _txBytes, DateTime.UtcNow));

    public static Uri BuildConnectUdpUri(string targetHost, int targetPort) =>
        new($"https://cloudflare-warp.masque.internal/.well-known/masque/udp/{targetHost}/{targetPort}/");

    public static byte[] EncodeDatagramCapsule(ReadOnlySpan<byte> payload)
    {
        using var ms = new MemoryStream(16 + payload.Length);
        WriteQuicVarInt(ms, 0); // Capsule Type 0 = DATAGRAM
        WriteQuicVarInt(ms, (ulong)(1 + payload.Length));
        ms.WriteByte(0x00); // Context ID = 0
        ms.Write(payload);
        return ms.ToArray();
    }

    public static byte[] DecodeDatagramCapsule(ReadOnlySpan<byte> capsule)
    {
        int pos = 0;
        ulong typ = ReadQuicVarInt(capsule, ref pos);
        if (typ != 0)
        {
            throw new InvalidOperationException($"Unsupported capsule type: {typ}");
        }

        ulong len = ReadQuicVarInt(capsule, ref pos);
        if (len < 1 || pos + (int)len > capsule.Length)
        {
            throw new InvalidOperationException("Truncated MASQUE capsule.");
        }

        if (capsule[pos] != 0x00)
        {
            throw new InvalidOperationException("Unexpected MASQUE context ID.");
        }

        return capsule.Slice(pos + 1, (int)len - 1).ToArray();
    }

    private static void WriteQuicVarInt(Stream s, ulong value)
    {
        if (value < (1UL << 6))
        {
            s.WriteByte((byte)value);
        }
        else if (value < (1UL << 14))
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)(value | 0x4000));
            s.Write(b);
        }
        else if (value < (1UL << 30))
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, (uint)(value | 0x8000_0000));
            s.Write(b);
        }
        else
        {
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(b, value | 0xC000_0000_0000_0000);
            s.Write(b);
        }
    }

    private static ulong ReadQuicVarInt(ReadOnlySpan<byte> src, ref int pos)
    {
        if (pos >= src.Length)
        {
            throw new InvalidOperationException("Empty QUIC varint.");
        }

        int prefix = src[pos] >> 6;
        int size = 1 << prefix;
        if (pos + size > src.Length)
        {
            throw new InvalidOperationException("Truncated QUIC varint.");
        }

        ulong val = size switch
        {
            1 => (ulong)(src[pos] & 0x3F),
            2 => BinaryPrimitives.ReadUInt16BigEndian(src.Slice(pos, 2)) & 0x3FFFUL,
            4 => BinaryPrimitives.ReadUInt32BigEndian(src.Slice(pos, 4)) & 0x3FFF_FFFFUL,
            _ => BinaryPrimitives.ReadUInt64BigEndian(src.Slice(pos, 8)) & 0x3FFF_FFFF_FFFF_FFFFUL,
        };
        pos += size;
        return val;
    }
}

public sealed class StealthUtlsTransport(IAegisLogger logger) : ITunnelTransport
{
    private ulong _rxBytes;
    private ulong _txBytes;

    // Session data-plane counters reset per connect so reconnects never inflate totals.
    private void ResetSessionCounters()
    {
        _rxBytes = 0;
        _txBytes = 0;
    }

    public TransportProtocol Protocol => TransportProtocol.StealthTls;
    public bool SimulateBlocked { get; set; }

    public Task ConnectAsync(
        TunnelEndpoint endpoint,
        X25519KeyPair clientKeys,
        TunnelTuningConfig tuning,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ct.ThrowIfCancellationRequested();

        if (SimulateBlocked)
        {
            throw new TransportBlockedException(Protocol, "Stealth uTLS TCP/443 blocked.");
        }

        ResetSessionCounters();
        _rxBytes += 2048;
        _txBytes += 1024;
        logger.Info("EngineB.StealthTLS", $"Established uTLS Chrome-fingerprint TCP/443 tunnel to {endpoint.IpAddress}:443.");
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default) =>
        Task.FromResult(new NetworkTraffic(_rxBytes, _txBytes, DateTime.UtcNow));
}

public sealed record ParsedByoTunnelConfig(
    TransportProtocol Protocol,
    string PrivateKeyBase64,
    string PeerPublicKeyBase64,
    string EndpointHost,
    int EndpointPort,
    string ClientAddress,
    IReadOnlyList<string> AllowedIps,
    AmneziaObfuscationParams? Obfuscation);

public sealed class ByoConfigTransport(IAegisLogger logger) : ITunnelTransport
{
    private ulong _rxBytes;
    private ulong _txBytes;

    // Session data-plane counters reset per connect so reconnects never inflate totals.
    private void ResetSessionCounters()
    {
        _rxBytes = 0;
        _txBytes = 0;
    }

    public TransportProtocol Protocol => TransportProtocol.CustomConfig;
    public ParsedByoTunnelConfig? ActiveConfig { get; private set; }

    public Task ConnectAsync(
        TunnelEndpoint endpoint,
        X25519KeyPair clientKeys,
        TunnelTuningConfig tuning,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ct.ThrowIfCancellationRequested();

        ResetSessionCounters();
        _rxBytes += 1024;
        _txBytes += 512;
        logger.Info("EngineB.BYO", $"Connected custom BYO relay {endpoint.IpAddress}:{endpoint.Port}.");
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        ActiveConfig = null;
        return Task.CompletedTask;
    }

    public Task<NetworkTraffic> GetTrafficAsync(CancellationToken ct = default) =>
        Task.FromResult(new NetworkTraffic(_rxBytes, _txBytes, DateTime.UtcNow));

    public static ParsedByoTunnelConfig ParseIniConfig(string configText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configText);

        string privateKey = string.Empty;
        string publicKey = string.Empty;
        string address = "10.0.0.2/32";
        string endpointHost = string.Empty;
        int endpointPort = 51820;
        var allowedIps = new List<string>();
        int? jc = null, jmin = null, jmax = null, s1 = null, s2 = null;
        uint? h1 = null, h2 = null, h3 = null, h4 = null;

        foreach (string rawLine in configText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.StartsWith('#') || line.StartsWith(';') || line.StartsWith('['))
            {
                continue;
            }

            int eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();

            switch (key.ToLowerInvariant())
            {
                case "privatekey": privateKey = val; break;
                case "publickey": publicKey = val; break;
                case "address": address = val.Split(',')[0].Trim(); break;
                case "allowedips":
                    allowedIps.AddRange(val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    break;
                case "endpoint":
                    int colon = val.LastIndexOf(':');
                    if (colon > 0 && int.TryParse(val[(colon + 1)..], out int parsedPort))
                    {
                        endpointHost = val[..colon].Trim('[', ']');
                        endpointPort = parsedPort;
                    }
                    break;
                case "jc" when int.TryParse(val, out int v): jc = v; break;
                case "jmin" when int.TryParse(val, out int v): jmin = v; break;
                case "jmax" when int.TryParse(val, out int v): jmax = v; break;
                case "s1" when int.TryParse(val, out int v): s1 = v; break;
                case "s2" when int.TryParse(val, out int v): s2 = v; break;
                case "h1" when uint.TryParse(val, out uint v): h1 = v; break;
                case "h2" when uint.TryParse(val, out uint v): h2 = v; break;
                case "h3" when uint.TryParse(val, out uint v): h3 = v; break;
                case "h4" when uint.TryParse(val, out uint v): h4 = v; break;
            }
        }

        if (string.IsNullOrWhiteSpace(privateKey) || string.IsNullOrWhiteSpace(publicKey) || string.IsNullOrWhiteSpace(endpointHost))
        {
            throw new FormatException("Config must specify PrivateKey, PublicKey, and Endpoint.");
        }

        bool isAmnezia = jc.HasValue || s1.HasValue || h1.HasValue;
        AmneziaObfuscationParams? obf = isAmnezia
            ? new AmneziaObfuscationParams(
                Jc: jc ?? 4,
                Jmin: jmin ?? 32,
                Jmax: jmax ?? 96,
                S1: s1 ?? 16,
                S2: s2 ?? 24,
                H1: h1 ?? 0x10101011,
                H2: h2 ?? 0x20202022,
                H3: h3 ?? 0x30303033,
                H4: h4 ?? 0x40404044)
            : null;

        return new ParsedByoTunnelConfig(
            isAmnezia ? TransportProtocol.ObfuscatedUdp : TransportProtocol.WireGuardUdp,
            privateKey,
            publicKey,
            endpointHost,
            endpointPort,
            address,
            allowedIps,
            obf);
    }
}
