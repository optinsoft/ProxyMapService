using System.Buffers.Binary;
using System.Net;

namespace ProxyMapService.Proxy.WireGuard
{
    /// <summary>
    /// IPv4/TCP packet construction shared by WireGuardTcpStream and the network stack (RST replies).
    /// </summary>
    internal static class TcpPacketBuilder
    {
        public static byte[] Build(
            IPAddress localIp, IPAddress remoteIp, ushort localPort, ushort remotePort,
            uint seq, uint ack, byte flags, ushort window,
            ReadOnlySpan<byte> options, ReadOnlySpan<byte> payload)
        {
            int tcpHeaderLen = 20 + options.Length;           // options length must be a multiple of 4
            int tcpLen = tcpHeaderLen + payload.Length;
            int totalLen = 20 + tcpLen;
            byte[] packet = new byte[totalLen];

            // --- IPv4 Header (20 bytes) ---
            packet[0] = 0x45;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), (ushort)totalLen);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6, 2), 0x4000); // DF
            packet[8] = 64;
            packet[9] = 6; // TCP
            localIp.TryWriteBytes(packet.AsSpan(12, 4), out _);
            remoteIp.TryWriteBytes(packet.AsSpan(16, 4), out _);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(10, 2), ComputeChecksum(packet.AsSpan(0, 20)));

            // --- TCP Header ---
            Span<byte> tcp = packet.AsSpan(20);
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(0, 2), localPort);
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(2, 2), remotePort);
            BinaryPrimitives.WriteUInt32BigEndian(tcp.Slice(4, 4), seq);
            BinaryPrimitives.WriteUInt32BigEndian(tcp.Slice(8, 4), ack);
            tcp[12] = (byte)((tcpHeaderLen / 4) << 4);
            tcp[13] = flags;
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(14, 2), window);
            options.CopyTo(tcp.Slice(20));
            payload.CopyTo(tcp.Slice(tcpHeaderLen));

            // --- TCP Checksum ---
            ushort tcpChecksum = ComputeTcpChecksum(packet.AsSpan(12, 4), packet.AsSpan(16, 4), tcp);
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(16, 2), tcpChecksum);

            return packet;
        }

        private static ushort ComputeTcpChecksum(ReadOnlySpan<byte> srcIp, ReadOnlySpan<byte> dstIp, ReadOnlySpan<byte> tcpSegment)
        {
            uint sum = 0;
            sum += BinaryPrimitives.ReadUInt16BigEndian(srcIp.Slice(0, 2));
            sum += BinaryPrimitives.ReadUInt16BigEndian(srcIp.Slice(2, 2));
            sum += BinaryPrimitives.ReadUInt16BigEndian(dstIp.Slice(0, 2));
            sum += BinaryPrimitives.ReadUInt16BigEndian(dstIp.Slice(2, 2));
            sum += 6;
            sum += (uint)tcpSegment.Length;
            for (int i = 0; i < tcpSegment.Length - 1; i += 2)
                sum += BinaryPrimitives.ReadUInt16BigEndian(tcpSegment.Slice(i, 2));
            if (tcpSegment.Length % 2 != 0)
                sum += (uint)(tcpSegment[^1] << 8);
            while ((sum >> 16) != 0)
                sum = (sum & 0xFFFF) + (sum >> 16);
            return (ushort)~sum;
        }

        private static ushort ComputeChecksum(ReadOnlySpan<byte> data)
        {
            uint sum = 0;
            for (int i = 0; i < data.Length - 1; i += 2)
                sum += BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i, 2));
            while ((sum >> 16) != 0)
                sum = (sum & 0xFFFF) + (sum >> 16);
            return (ushort)~sum;
        }
    }
}
