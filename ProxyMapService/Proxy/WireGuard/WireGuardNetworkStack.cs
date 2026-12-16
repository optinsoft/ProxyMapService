using ProxyMapService.Proxy.DnsResolver;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;

namespace ProxyMapService.Proxy.WireGuard
{
    /// <summary>
    /// Unique identifier for a TCP flow (a 4-tuple with a fixed local IP address).
    /// </summary>
    public readonly record struct TcpConnectionKey(ushort LocalPort, IPAddress RemoteIp, ushort RemotePort);

    /// <summary>
    /// Manages a single WireGuardTunnel and routes incoming TCP packets to active Stream connections.
    /// </summary>
    public class WireGuardNetworkStack : IAsyncDisposable
    {
        private readonly WireGuardTunnel _tunnel;
        private readonly IPAddress _localIp;
        private readonly ConcurrentDictionary<TcpConnectionKey, WireGuardTcpStream> _connections = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _receiveLoopTask;
        private readonly Task _keepaliveTask;
        private int _nextPort = Random.Shared.Next(20000, 55000);
        private readonly ConcurrentDictionary<(ushort LocalPort, ushort TransactionId), TaskCompletionSource<byte[]>> _pendingDnsQueries = new();

        public WireGuardNetworkStack(WireGuardTunnel tunnel, IPAddress localIp)
        {
            _tunnel = tunnel;
            _localIp = localIp;
            _receiveLoopTask = Task.Run(ReceiveLoopAsync);
            _keepaliveTask = Task.Run(KeepaliveLoopAsync);
        }

        /// <summary>
        /// Opens a new reliable TCP connection through WireGuard and returns a standard Stream.
        /// </summary>
        public async Task<Stream> ConnectTcpAsync(IPAddress remoteIp, ushort remotePort, CancellationToken ct = default)
        {
            TcpConnectionKey key;
            WireGuardTcpStream stream;

            // Find an available local port for the (RemoteIp, RemotePort) pair.
            while (true)
            {
                int next = Interlocked.Increment(ref _nextPort);
                if (next > 64000)
                {
                    Interlocked.Exchange(ref _nextPort, Random.Shared.Next(20000, 50000));
                    continue;
                }

                ushort localPort = (ushort)next;
                key = new TcpConnectionKey(localPort, remoteIp, remotePort);
                stream = new WireGuardTcpStream(this, _localIp, key);

                if (_connections.TryAdd(key, stream))
                    break;
            }

            try
            {
                await stream.ConnectAsync(ct);
                return stream;
            }
            catch
            {
                _connections.TryRemove(key, out _);
                await stream.DisposeAsync();
                throw;
            }
        }

        internal Task SendRawIpPacketAsync(ReadOnlyMemory<byte> ipPacket, CancellationToken ct = default)
            => _tunnel.SendIpPacketAsync(ipPacket, ct);

        internal void UnregisterStream(TcpConnectionKey key)
            => _connections.TryRemove(key, out _);

        private async Task ReceiveLoopAsync()
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                try
                {
                    byte[] raw = await _tunnel.ReceiveIpPacketAsync(_cts.Token);
                    if (raw.Length < 20 || (raw[0] >> 4) != 4) continue;

                    ushort totalLen = BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(2, 2));
                    if (totalLen < 20 || raw.Length < totalLen) continue;

                    ReadOnlySpan<byte> ip = raw.AsSpan(0, totalLen);
                    int ipHeaderLen = (ip[0] & 0x0F) * 4;
                    if (ipHeaderLen < 20 || ip.Length < ipHeaderLen) continue;

                    var srcIp = new IPAddress(ip.Slice(12, 4));
                    var dstIp = new IPAddress(ip.Slice(16, 4));

                    // Make sure the packet is addressed to our virtual IP inside the tunnel.
                    if (!dstIp.Equals(_localIp)) continue;

                    byte protocol = ip[9];

                    if (protocol == 6 && ip.Length >= ipHeaderLen + 20) // TCP
                    {
                        ReadOnlySpan<byte> tcp = ip.Slice(ipHeaderLen);
                        ushort srcPort = BinaryPrimitives.ReadUInt16BigEndian(tcp.Slice(0, 2));
                        ushort dstPort = BinaryPrimitives.ReadUInt16BigEndian(tcp.Slice(2, 2));

                        var key = new TcpConnectionKey(dstPort, srcIp, srcPort);
                        if (_connections.TryGetValue(key, out var stream))
                        {
                            stream.OnTcpSegmentReceived(tcp.ToArray());
                        }
                    }
                    else if (protocol == 17 && ip.Length >= ipHeaderLen + 8) // UDP (for DNS responses)
                    {
                        ReadOnlySpan<byte> udp = ip.Slice(ipHeaderLen);
                        ushort srcPort = BinaryPrimitives.ReadUInt16BigEndian(udp.Slice(0, 2));
                        ushort dstPort = BinaryPrimitives.ReadUInt16BigEndian(udp.Slice(2, 2));
                        ushort udpLen = BinaryPrimitives.ReadUInt16BigEndian(udp.Slice(4, 2));

                        if (srcPort == 53 && udp.Length >= udpLen && udpLen >= 10)
                        {
                            ReadOnlySpan<byte> dnsPayload = udp.Slice(8, udpLen - 8);
                            ushort txId = BinaryPrimitives.ReadUInt16BigEndian(dnsPayload.Slice(0, 2));

                            if (_pendingDnsQueries.TryGetValue((dstPort, txId), out var dnsTcs))
                            {
                                dnsTcs.TrySetResult(dnsPayload.ToArray());
                            }
                        }
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { /* Ignore individual malformed packets. */ }
            }
        }

        private async Task KeepaliveLoopAsync()
        {
            try
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(25), _cts.Token);
                    await _tunnel.SendIpPacketAsync(ReadOnlyMemory<byte>.Empty, _cts.Token);
                }
            }
            catch (OperationCanceledException) { }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            foreach (var conn in _connections.Values)
                await conn.DisposeAsync();
            await Task.WhenAll(_receiveLoopTask, _keepaliveTask);
        }

        public async Task<byte[]> SendRawDnsQueryAsync(byte[] dnsQueryPayload, IPAddress dnsServer, CancellationToken ct = default)
        {
            if (dnsQueryPayload.Length < 2)
                throw new ArgumentException("Invalid DNS packet size.", nameof(dnsQueryPayload));

            // Extract TransactionId from the first 2 bytes of the DNS header
            ushort txId = BinaryPrimitives.ReadUInt16BigEndian(dnsQueryPayload.AsSpan(0, 2));
            ushort localPort = (ushort)Random.Shared.Next(30000, 60000);

            var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var queryKey = (localPort, txId);

            // Protect against a rare random port collision when txId matches
            while (!_pendingDnsQueries.TryAdd(queryKey, tcs))
            {
                localPort = (ushort)Random.Shared.Next(30000, 60000);
                queryKey = (localPort, txId);
            }

            try
            {
                byte[] ipUdpPacket = DnsPacketCodec.BuildIpv4UdpPacket(_localIp, localPort, dnsServer, 53, dnsQueryPayload);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

                // Up to 2 attempts to send the UDP datagram (in case the packet is lost in the tunnel)
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    await _tunnel.SendIpPacketAsync(ipUdpPacket, timeoutCts.Token);

                    var delayTask = Task.Delay(1500, timeoutCts.Token);
                    var completed = await Task.WhenAny(tcs.Task, delayTask);
                    if (completed == tcs.Task)
                    {
                        return await tcs.Task;
                    }
                }

                throw new TimeoutException($"DNS server {dnsServer} did not respond over UDP inside the WireGuard tunnel.");
            }
            finally
            {
                _pendingDnsQueries.TryRemove(queryKey, out _);
            }
        }
    }
}
