using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AegisWarp.Dns.Contracts;

namespace AegisWarp.Dns;

public static class DnsWireCodec
{
    public const ushort TypeA = 1;
    public const ushort TypeAaaa = 28;
    public const ushort TypeHttps = 65;
    public const ushort ClassIn = 1;

    public static byte[] BuildQuery(ushort id, string domain, ushort qType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);

        using var ms = new MemoryStream(128);
        Span<byte> hdr = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(hdr[0..2], id);
        BinaryPrimitives.WriteUInt16BigEndian(hdr[2..4], 0x0100); // RD=1
        BinaryPrimitives.WriteUInt16BigEndian(hdr[4..6], 1);      // QDCOUNT=1
        ms.Write(hdr);

        WriteDomainName(ms, domain);

        Span<byte> qTail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(qTail[0..2], qType);
        BinaryPrimitives.WriteUInt16BigEndian(qTail[2..4], ClassIn);
        ms.Write(qTail);

        return ms.ToArray();
    }

    public static bool TryParseQuery(ReadOnlySpan<byte> packet, out ushort id, out string domain, out ushort qType)
    {
        id = 0;
        domain = string.Empty;
        qType = 0;

        if (packet.Length < 17)
        {
            return false;
        }

        id = BinaryPrimitives.ReadUInt16BigEndian(packet[0..2]);
        ushort qdCount = BinaryPrimitives.ReadUInt16BigEndian(packet[4..6]);
        if (qdCount == 0)
        {
            return false;
        }

        int offset = 12;
        if (!TryReadDomainName(packet, ref offset, out domain))
        {
            return false;
        }

        if (offset + 4 > packet.Length)
        {
            return false;
        }

        qType = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
        return !string.IsNullOrWhiteSpace(domain);
    }

    public static DnsQueryResponse ParseResponse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12)
        {
            return new DnsQueryResponse(packet.ToArray(), ResponseCode: 1, [], 0, null);
        }

        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(packet[2..4]);
        int rcode = flags & 0x000F;
        ushort qdCount = BinaryPrimitives.ReadUInt16BigEndian(packet[4..6]);
        ushort anCount = BinaryPrimitives.ReadUInt16BigEndian(packet[6..8]);

        int offset = 12;
        for (int i = 0; i < qdCount; i++)
        {
            if (!TryReadDomainName(packet, ref offset, out _) || offset + 4 > packet.Length)
            {
                return new DnsQueryResponse(packet.ToArray(), rcode, [], 0, null);
            }

            offset += 4;
        }

        var addresses = new List<string>();
        int minTtl = int.MaxValue;
        byte[]? echConfig = null;

        for (int i = 0; i < anCount; i++)
        {
            if (!TryReadDomainName(packet, ref offset, out _) || offset + 10 > packet.Length)
            {
                break;
            }

            ushort rType = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            ushort rdLength = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 8, 2));
            int ttl = (int)BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(offset + 4, 4));
            offset += 10;

            if (offset + rdLength > packet.Length)
            {
                break;
            }

            ReadOnlySpan<byte> rdata = packet.Slice(offset, rdLength);
            offset += rdLength;

            if (ttl > 0 && ttl < minTtl)
            {
                minTtl = ttl;
            }

            if (rType == TypeA && rdLength == 4)
            {
                addresses.Add(new IPAddress(rdata).ToString());
            }
            else if (rType == TypeAaaa && rdLength == 16)
            {
                addresses.Add(new IPAddress(rdata).ToString());
            }
            else if (rType == TypeHttps && echConfig is null)
            {
                echConfig = TryExtractEchFromHttpsRdata(rdata);
            }
        }

        return new DnsQueryResponse(
            packet.ToArray(),
            rcode,
            addresses,
            minTtl == int.MaxValue ? 60 : minTtl,
            echConfig);
    }

    public static byte[] BuildAddressResponse(
        ReadOnlySpan<byte> queryPacket,
        IReadOnlyList<IPAddress> addresses,
        int ttlSeconds = 60,
        int rcode = 0)
    {
        if (!TryParseQuery(queryPacket, out ushort id, out _, out ushort qType))
        {
            return [];
        }

        using var ms = new MemoryStream(256);
        int questionEnd = FindQuestionEnd(queryPacket);
        if (questionEnd <= 12)
        {
            return [];
        }

        ms.Write(queryPacket[..questionEnd]);
        byte[] buf = ms.ToArray();

        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), id);
        ushort reqFlags = BinaryPrimitives.ReadUInt16BigEndian(queryPacket[2..4]);
        ushort respFlags = (ushort)(0x8180 | (reqFlags & 0x0100) | (rcode & 0x000F));
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), respFlags);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(4, 2), 1);

        var matching = addresses.Where(ip =>
            (qType == TypeA && ip.AddressFamily == AddressFamily.InterNetwork) ||
            (qType == TypeAaaa && ip.AddressFamily == AddressFamily.InterNetworkV6)).ToList();

        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), (ushort)matching.Count);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(8, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(10, 2), 0);

        ms.SetLength(0);
        ms.Write(buf);

        Span<byte> rrHeader = stackalloc byte[12];
        foreach (IPAddress ip in matching)
        {
            byte[] addrBytes = ip.GetAddressBytes();
            BinaryPrimitives.WriteUInt16BigEndian(rrHeader[0..2], 0xC00C); // pointer to question QNAME
            BinaryPrimitives.WriteUInt16BigEndian(rrHeader[2..4], ip.AddressFamily == AddressFamily.InterNetwork ? TypeA : TypeAaaa);
            BinaryPrimitives.WriteUInt16BigEndian(rrHeader[4..6], ClassIn);
            BinaryPrimitives.WriteUInt32BigEndian(rrHeader[6..10], (uint)Math.Max(1, ttlSeconds));
            BinaryPrimitives.WriteUInt16BigEndian(rrHeader[10..12], (ushort)addrBytes.Length);
            ms.Write(rrHeader);
            ms.Write(addrBytes);
        }

        return ms.ToArray();
    }

    public static byte[] BuildBlockedResponse(ReadOnlySpan<byte> queryPacket, bool nxDomain = false)
    {
        if (nxDomain)
        {
            return BuildAddressResponse(queryPacket, [], ttlSeconds: 60, rcode: 3);
        }

        if (!TryParseQuery(queryPacket, out _, out _, out ushort qType))
        {
            return [];
        }

        IPAddress[] sinkhole = qType == TypeAaaa ? [IPAddress.IPv6None] : [IPAddress.Any];
        return BuildAddressResponse(queryPacket, sinkhole, ttlSeconds: 60, rcode: 0);
    }

    public static byte[] BuildHttpsResponse(ushort id, string domain, byte[] echConfig, int ttlSeconds = 300)
    {
        byte[] query = BuildQuery(id, domain, TypeHttps);
        using var ms = new MemoryStream(256);
        ms.Write(query);

        // Build HTTPS RDATA: SvcPriority(2)=1, TargetName(1)=0x00, SvcParamKey=5(ech), Len, Bytes
        int rdataLen = 2 + 1 + 4 + echConfig.Length;
        Span<byte> rrHdr = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(rrHdr[0..2], 0xC00C);
        BinaryPrimitives.WriteUInt16BigEndian(rrHdr[2..4], TypeHttps);
        BinaryPrimitives.WriteUInt16BigEndian(rrHdr[4..6], ClassIn);
        BinaryPrimitives.WriteUInt32BigEndian(rrHdr[6..10], (uint)ttlSeconds);
        BinaryPrimitives.WriteUInt16BigEndian(rrHdr[10..12], (ushort)rdataLen);
        ms.Write(rrHdr);

        Span<byte> svcbPrefix = stackalloc byte[7];
        BinaryPrimitives.WriteUInt16BigEndian(svcbPrefix[0..2], 1); // priority 1
        svcbPrefix[2] = 0; // root target '.'
        BinaryPrimitives.WriteUInt16BigEndian(svcbPrefix[3..5], 5); // SvcParamKey = 5 (ech)
        BinaryPrimitives.WriteUInt16BigEndian(svcbPrefix[5..7], (ushort)echConfig.Length);
        ms.Write(svcbPrefix);
        ms.Write(echConfig);

        byte[] bytes = ms.ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2, 2), 0x8180);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(6, 2), 1);
        return bytes;
    }

    public static byte[] RewriteQueryId(ReadOnlySpan<byte> responsePacket, ushort id)
    {
        byte[] copy = responsePacket.ToArray();
        if (copy.Length >= 2)
        {
            BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(0, 2), id);
        }

        return copy;
    }

    private static byte[]? TryExtractEchFromHttpsRdata(ReadOnlySpan<byte> rdata)
    {
        if (rdata.Length < 3)
        {
            return null;
        }

        int pos = 2; // skip SvcPriority
        if (!TrySkipWireName(rdata, ref pos))
        {
            return null;
        }

        while (pos + 4 <= rdata.Length)
        {
            ushort key = BinaryPrimitives.ReadUInt16BigEndian(rdata.Slice(pos, 2));
            ushort valLen = BinaryPrimitives.ReadUInt16BigEndian(rdata.Slice(pos + 2, 2));
            pos += 4;
            if (pos + valLen > rdata.Length)
            {
                break;
            }

            if (key == 5) // RFC 9460 SvcParamKey 5 = ech
            {
                return rdata.Slice(pos, valLen).ToArray();
            }

            pos += valLen;
        }

        return null;
    }

    private static bool TrySkipWireName(ReadOnlySpan<byte> data, ref int pos)
    {
        int guard = 0;
        while (pos < data.Length && guard++ < 128)
        {
            byte len = data[pos++];
            if (len == 0)
            {
                return true;
            }

            if ((len & 0xC0) == 0xC0)
            {
                if (pos >= data.Length)
                {
                    return false;
                }

                pos++;
                return true;
            }

            if (pos + len > data.Length)
            {
                return false;
            }

            pos += len;
        }

        return false;
    }

    private static int FindQuestionEnd(ReadOnlySpan<byte> packet)
    {
        int offset = 12;
        if (!TryReadDomainName(packet, ref offset, out _))
        {
            return -1;
        }

        return offset + 4 <= packet.Length ? offset + 4 : -1;
    }

    private static void WriteDomainName(Stream stream, string domain)
    {
        string trimmed = domain.Trim().TrimEnd('.');
        foreach (string label in trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            byte[] utf8 = Encoding.ASCII.GetBytes(label);
            if (utf8.Length > 63)
            {
                throw new ArgumentException($"DNS label exceeds 63 bytes: {label}", nameof(domain));
            }

            stream.WriteByte((byte)utf8.Length);
            stream.Write(utf8);
        }

        stream.WriteByte(0);
    }

    private static bool TryReadDomainName(ReadOnlySpan<byte> packet, ref int offset, out string domain)
    {
        domain = string.Empty;
        var sb = new StringBuilder();
        int current = offset;
        bool jumped = false;
        int endOffset = offset;
        int safety = 0;

        while (current < packet.Length && safety++ < 128)
        {
            byte len = packet[current];
            if (len == 0)
            {
                if (!jumped)
                {
                    endOffset = current + 1;
                }

                offset = endOffset;
                domain = sb.ToString();
                return true;
            }

            if ((len & 0xC0) == 0xC0)
            {
                if (current + 1 >= packet.Length)
                {
                    return false;
                }

                if (!jumped)
                {
                    endOffset = current + 2;
                }

                int ptr = ((len & 0x3F) << 8) | packet[current + 1];
                if (ptr >= packet.Length)
                {
                    return false;
                }

                current = ptr;
                jumped = true;
                continue;
            }

            current++;
            if (current + len > packet.Length)
            {
                return false;
            }

            if (sb.Length > 0)
            {
                sb.Append('.');
            }

            sb.Append(Encoding.ASCII.GetString(packet.Slice(current, len)));
            current += len;
        }

        return false;
    }
}
