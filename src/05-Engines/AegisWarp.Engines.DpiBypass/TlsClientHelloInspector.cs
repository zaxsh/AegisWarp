using System.Buffers.Binary;
using System.Text;

namespace AegisWarp.Engines.DpiBypass;

public static class TlsClientHelloInspector
{
    public static bool TryExtractSni(ReadOnlySpan<byte> data, out int sniOffset, out int sniLength, out string hostname)
    {
        sniOffset = 0;
        sniLength = 0;
        hostname = string.Empty;

        if (data.Length < 43 || data[0] != 0x16 || data[5] != 0x01)
        {
            return false;
        }

        int pos = 5 + 4 + 2 + 32;
        if (pos >= data.Length)
        {
            return false;
        }

        int sidLen = data[pos];
        pos += 1 + sidLen;
        if (pos + 2 > data.Length)
        {
            return false;
        }

        int csLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
        pos += 2 + csLen;
        if (pos + 1 > data.Length)
        {
            return false;
        }

        int compLen = data[pos];
        pos += 1 + compLen;
        if (pos + 2 > data.Length)
        {
            return false;
        }

        int extTotal = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
        pos += 2;
        int extEnd = Math.Min(pos + extTotal, data.Length);

        while (pos + 4 <= extEnd)
        {
            ushort extType = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
            ushort extLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos + 2, 2));
            pos += 4;
            if (pos + extLen > extEnd)
            {
                break;
            }

            if (extType == 0x0000 && extLen >= 5)
            {
                int sniPos = pos + 2;
                int sniLimit = pos + extLen;
                while (sniPos + 3 <= sniLimit)
                {
                    byte nameType = data[sniPos];
                    ushort nameLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(sniPos + 1, 2));
                    sniPos += 3;
                    if (nameType == 0x00 && sniPos + nameLen <= sniLimit)
                    {
                        sniOffset = sniPos;
                        sniLength = nameLen;
                        hostname = Encoding.ASCII.GetString(data.Slice(sniPos, nameLen));
                        return true;
                    }

                    sniPos += nameLen;
                }
            }

            pos += extLen;
        }

        return false;
    }

    public static int ComputeSniSplitOffset(ReadOnlySpan<byte> clientHello, int splitPos = 1)
    {
        if (TryExtractSni(clientHello, out int sniOffset, out int sniLen, out _))
        {
            int delta = splitPos <= 0 ? 1 : Math.Min(splitPos, Math.Max(1, sniLen - 1));
            return Math.Min(sniOffset + delta, clientHello.Length);
        }

        return clientHello.Length > 2 ? Math.Max(1, clientHello.Length / 2) : clientHello.Length;
    }

    public static byte[] DesyncHttpRequest(ReadOnlySpan<byte> request)
    {
        string text = Encoding.ASCII.GetString(request);
        int idx = text.IndexOf("\r\nHost: ", StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return request.ToArray();
        }

        string modified = string.Concat(
            text.AsSpan(0, idx),
            "\r\nhOsT:  ",
            text.AsSpan(idx + "\r\nHost: ".Length));
        return Encoding.ASCII.GetBytes(modified);
    }

    public static byte[] ObfuscateQuicInitial(ReadOnlySpan<byte> packet, int paddedSize = 1200)
    {
        if (packet.Length < 12 || (packet[0] & 0x80) == 0)
        {
            return packet.ToArray();
        }

        int finalLen = Math.Max(packet.Length, paddedSize);
        byte[] result = new byte[finalLen];
        packet.CopyTo(result);
        return result;
    }
}

public static class AutoTtlCalibrator
{
    public static byte ComputeFakePacketTtl(int measuredHopsToOrigin)
    {
        if (measuredHopsToOrigin <= 3)
        {
            return 2;
        }

        int fakeTtl = Math.Max(2, measuredHopsToOrigin / 2);
        return (byte)Math.Min(fakeTtl, 12);
    }
}
