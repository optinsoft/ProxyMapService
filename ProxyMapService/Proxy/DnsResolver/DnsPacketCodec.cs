using System.Buffers.Binary;
using System.Net;

namespace ProxyMapService.Proxy.DnsResolver
{
    public static class DnsPacketCodec
    {
        public static byte[] BuildQuery(ushort txId, string hostname, ushort qType)
        {
            using var ms = new MemoryStream();
            Span<byte> header = stackalloc byte[12];
            BinaryPrimitives.WriteUInt16BigEndian(header.Slice(0, 2), txId);
            BinaryPrimitives.WriteUInt16BigEndian(header.Slice(2, 2), 0x0100); // RD = 1
            BinaryPrimitives.WriteUInt16BigEndian(header.Slice(4, 2), 1);      // QDCOUNT = 1
            ms.Write(header);

            foreach (string label in hostname.TrimEnd('.').Split('.'))
            {
                byte[] labelBytes = System.Text.Encoding.ASCII.GetBytes(label);
                if (labelBytes.Length > 63)
                    throw new ArgumentException($"Domain segment too long: {label}");
                ms.WriteByte((byte)labelBytes.Length);
                ms.Write(labelBytes);
            }
            ms.WriteByte(0);

            Span<byte> qtypeClass = stackalloc byte[4];
            BinaryPrimitives.WriteUInt16BigEndian(qtypeClass.Slice(0, 2), qType); // 1 = A (IPv4), 28 = AAAA (IPv6)
            BinaryPrimitives.WriteUInt16BigEndian(qtypeClass.Slice(2, 2), 1);     // QCLASS = IN
            ms.Write(qtypeClass);

            return ms.ToArray();
        }

        public static (List<IPAddress> Ips, int MinTtl) ParseResponse(
            ReadOnlySpan<byte> dns,
            ushort expectedTxId,
            ushort expectedType,
            string hostname)
        {
            var ips = new List<IPAddress>();
            int minTtl = int.MaxValue;

            if (dns.Length < 12) return (ips, minTtl);

            ushort txId = BinaryPrimitives.ReadUInt16BigEndian(dns.Slice(0, 2));
            if (txId != expectedTxId) return (ips, minTtl);

            ushort flags = BinaryPrimitives.ReadUInt16BigEndian(dns.Slice(2, 2));
            int rcode = flags & 0x000F;
            if (rcode == 3) // NXDOMAIN (domain does not exist)
                throw new InvalidOperationException($"Domain '{hostname}' does not exist (NXDOMAIN).");
            if (rcode != 0)
                return (ips, minTtl);

            ushort qdCount = BinaryPrimitives.ReadUInt16BigEndian(dns.Slice(4, 2));
            ushort anCount = BinaryPrimitives.ReadUInt16BigEndian(dns.Slice(6, 2));

            int offset = 12;
            for (int i = 0; i < qdCount; i++)
            {
                offset = SkipDnsName(dns, offset);
                offset += 4;
            }

            int expectedRdLength = expectedType == 1 ? 4 : 16; // 4 bytes for IPv4, 16 bytes for IPv6

            for (int i = 0; i < anCount && offset < dns.Length; i++)
            {
                offset = SkipDnsName(dns, offset);
                if (offset + 10 > dns.Length) break;

                ushort type = BinaryPrimitives.ReadUInt16BigEndian(dns.Slice(offset, 2));
                ushort @class = BinaryPrimitives.ReadUInt16BigEndian(dns.Slice(offset + 2, 2));
                uint ttl = BinaryPrimitives.ReadUInt32BigEndian(dns.Slice(offset + 4, 4));
                ushort rdLength = BinaryPrimitives.ReadUInt16BigEndian(dns.Slice(offset + 8, 2));
                offset += 10;

                if (offset + rdLength > dns.Length) break;

                if (type == expectedType && @class == 1 && rdLength == expectedRdLength)
                {
                    ips.Add(new IPAddress(dns.Slice(offset, rdLength)));
                    if ((int)ttl < minTtl) minTtl = (int)ttl;
                }

                offset += rdLength;
            }

            return (ips, minTtl);
        }

        public static int SkipDnsName(ReadOnlySpan<byte> dns, int offset)
        {
            while (offset < dns.Length)
            {
                byte len = dns[offset];
                if (len == 0) return offset + 1;
                if ((len & 0xC0) == 0xC0) return offset + 2; // DNS Compression pointer
                offset += 1 + len;
            }
            return offset;
        }

        public static byte[] BuildIpv4UdpPacket(IPAddress srcIp, ushort srcPort, IPAddress dstIp, ushort dstPort, ReadOnlySpan<byte> payload)
        {
            int udpLen = 8 + payload.Length;
            int totalLen = 20 + udpLen;
            byte[] packet = new byte[totalLen];

            // --- IPv4 Header ---
            packet[0] = 0x45;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), (ushort)totalLen);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6, 2), 0x4000);
            packet[8] = 64;
            packet[9] = 17; // Protocol = UDP
            srcIp.TryWriteBytes(packet.AsSpan(12, 4), out _);
            dstIp.TryWriteBytes(packet.AsSpan(16, 4), out _);

            // IPv4 Checksum
            uint sum = 0;
            for (int i = 0; i < 20; i += 2)
                sum += BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(i, 2));
            while ((sum >> 16) != 0)
                sum = (sum & 0xFFFF) + (sum >> 16);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(10, 2), (ushort)~sum);

            // --- UDP Header ---
            Span<byte> udp = packet.AsSpan(20);
            BinaryPrimitives.WriteUInt16BigEndian(udp.Slice(0, 2), srcPort);
            BinaryPrimitives.WriteUInt16BigEndian(udp.Slice(2, 2), dstPort);
            BinaryPrimitives.WriteUInt16BigEndian(udp.Slice(4, 2), (ushort)udpLen);
            BinaryPrimitives.WriteUInt16BigEndian(udp.Slice(6, 2), 0); // Checksum = 0 (optional for UDP over IPv4)
            payload.CopyTo(udp.Slice(8));

            return packet;
        }
    }
}
