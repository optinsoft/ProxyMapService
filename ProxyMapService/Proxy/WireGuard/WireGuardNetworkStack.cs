using ProxyMapService.Proxy.DnsResolver;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Channels;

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
        private readonly record struct PendingDns(TaskCompletionSource<byte[]> Tcs, IPAddress Server);

        private readonly WireGuardTunnel _tunnel;
        private readonly IPAddress _localIp;
        private readonly ConcurrentDictionary<TcpConnectionKey, WireGuardTcpStream> _connections = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _receiveLoopTask;
        private readonly Task _keepaliveTask;
        private int _nextPort = Random.Shared.Next(20000, 55000);
        private int _disposed;
        private readonly WireGuardLog _log;
        private readonly object _rstSync = new();
        private long _rstWindowStartTicks;
        private int _rstWindowCount;
        private const int MassResetThreshold = 10;
        private readonly ConcurrentDictionary<(ushort LocalPort, ushort TransactionId), PendingDns> _pendingDnsQueries = new();

        internal int Mss => _tunnel.Mtu - 60;

        public WireGuardNetworkStack(WireGuardTunnel tunnel, IPAddress localIp, IWireGuardLogger? logger = null)
        {
            _tunnel = tunnel;
            _localIp = localIp;
            _log = new WireGuardLog(logger, "WG.Stack");
            _receiveLoopTask = Task.Run(ReceiveLoopAsync);
            _keepaliveTask = Task.Run(KeepaliveLoopAsync);
        }

        /// <summary>
        /// Opens a new reliable TCP connection through WireGuard and returns a standard Stream.
        /// </summary>
        public async Task<Stream> ConnectTcpAsync(IPAddress remoteIp, ushort remotePort, CancellationToken ct = default)
        {
            // FIX: the stack builds IPv4 packets only. A v6 / v4-mapped address was silently written as 0.0.0.0 and
            // never matched an incoming flow (the key would hold the mapped address).
            if (remoteIp.IsIPv4MappedToIPv6)
                remoteIp = remoteIp.MapToIPv4();
            if (remoteIp.AddressFamily != AddressFamily.InterNetwork)
                throw new NotSupportedException("Only IPv4 destinations are supported inside the WireGuard tunnel.");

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
                stream = new WireGuardTcpStream(this, _localIp, key,
                    _log.For($"WG.Tcp:{localPort}>{remoteIp}:{remotePort}"));

                if (_connections.TryAdd(key, stream))
                    break;

                // Port already used for this destination: don't leak the stream (and its retransmit task).
                await stream.DisposeAsync();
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

        // FIX: remove the entry only if it still belongs to this stream (a duplicate-port candidate must not evict a live connection).
        internal void UnregisterStream(TcpConnectionKey key, WireGuardTcpStream stream)
            => _connections.TryRemove(new KeyValuePair<TcpConnectionKey, WireGuardTcpStream>(key, stream));

        /// <summary>
        /// Records an accepted peer RST. Returns true while individual stream warnings should still be logged;
        /// during a mass-reset storm (many different connections RST-ed within one second) individual lines are
        /// suppressed in favor of a single summary — a mass reset means the upstream path or NAT state was lost
        /// (gateway/WAN flap, conntrack flush), not an ordinary per-connection failure.
        /// </summary>
        internal bool OnPeerResetReceived()
        {
            lock (_rstSync)
            {
                var now = Environment.TickCount64;
                if (now - _rstWindowStartTicks > 1000)
                {
                    _rstWindowStartTicks = now;
                    _rstWindowCount = 0;
                }
                _rstWindowCount++;
                if (_rstWindowCount == MassResetThreshold)
                    _log.Warning($"Mass connection reset: {MassResetThreshold}+ streams received RST within one second. The upstream path or NAT state was likely reset (gateway/WAN flap or conntrack flush) — every connection through the tunnel is affected.");
                return _rstWindowCount < MassResetThreshold;
            }
        }

        private async Task ReceiveLoopAsync()
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                byte[] raw;
                try
                {
                    raw = await _tunnel.ReceiveIpPacketAsync(_cts.Token);
                }
                catch (OperationCanceledException) { break; }
                catch (ChannelClosedException)
                {
                    // FIX: the tunnel was disposed. Previously the blanket catch swallowed this and the loop spun at 100% CPU.
                    _log.Error($"The WireGuard tunnel was closed; aborting {_connections.Count} active connection(s).");
                    AbortAllConnections(new IOException("The WireGuard tunnel was closed."));
                    break;
                }

                try
                {
                    HandleIpPacket(raw);
                }
                catch (Exception ex)
                {
                    // FIX: a processing exception must never be fully silent. If packets of a particular connection keep
                    // failing here, the peer's ACKs are silently eaten and the stream stalls until the RTO gives up —
                    // an exact match for the "did not acknowledge" fatals with a per-stream black hole. Throttled so a
                    // burst of bad packets does not flood the log.
                    _log.ErrorThrottled("handlePacketFailed", 5_000,
                        $"Processing of an inbound IP packet failed, the packet was dropped: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        private void HandleIpPacket(byte[] raw)
        {
            if (raw.Length < 20 || (raw[0] >> 4) != 4) return;

            ushort totalLen = BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(2, 2));
            if (totalLen < 20 || raw.Length < totalLen) return;

            ReadOnlySpan<byte> ip = raw.AsSpan(0, totalLen);
            int ipHeaderLen = (ip[0] & 0x0F) * 4;
            if (ipHeaderLen < 20 || ip.Length < ipHeaderLen) return;

            // FIX: this stack does no IP reassembly. A non-first fragment's payload would otherwise be parsed as a TCP/UDP header.
            ushort fragField = BinaryPrimitives.ReadUInt16BigEndian(ip.Slice(6, 2));
            if ((fragField & 0x3FFF) != 0) return; // MF flag or non-zero fragment offset

            var srcIp = new IPAddress(ip.Slice(12, 4));
            var dstIp = new IPAddress(ip.Slice(16, 4));

            // Make sure the packet is addressed to our virtual IP inside the tunnel.
            if (!dstIp.Equals(_localIp)) return;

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
                else
                {
                    // FIX: answer segments for unknown flows with a RST (RFC 793) so the peer stops retransmitting
                    // (e.g. a FIN/ACK that arrives after we already closed the stream).
                    byte[]? rst = BuildResetPacket(srcIp, srcPort, dstPort, tcp);
                    if (rst != null)
                    {
                        _log.DebugThrottled("unknownFlow", 10_000, $"Segment from unknown flow {srcIp}:{srcPort} to local port {dstPort}; answering with RST.");
                        _ = SendRawBackgroundAsync(rst);
                    }
                }
            }
            else if (protocol == 17 && ip.Length >= ipHeaderLen + 8) // UDP (for DNS responses)
            {
                ReadOnlySpan<byte> udp = ip.Slice(ipHeaderLen);
                ushort srcPort = BinaryPrimitives.ReadUInt16BigEndian(udp.Slice(0, 2));
                ushort dstPort = BinaryPrimitives.ReadUInt16BigEndian(udp.Slice(2, 2));
                ushort udpLen = BinaryPrimitives.ReadUInt16BigEndian(udp.Slice(4, 2));

                // A DNS message has a 12-byte header.
                if (srcPort == 53 && udp.Length >= udpLen && udpLen >= 8 + 12)
                {
                    ReadOnlySpan<byte> dnsPayload = udp.Slice(8, udpLen - 8);
                    ushort txId = BinaryPrimitives.ReadUInt16BigEndian(dnsPayload.Slice(0, 2));
                    bool isResponse = (dnsPayload[2] & 0x80) != 0; // QR bit

                    if (isResponse && _pendingDnsQueries.TryGetValue((dstPort, txId), out var pending)
                        // FIX: only accept the answer from the server we actually queried.
                        && pending.Server.Equals(srcIp))
                    {
                        pending.Tcs.TrySetResult(dnsPayload.ToArray());
                    }
                }
            }
        }

        private byte[]? BuildResetPacket(IPAddress remoteIp, ushort remotePort, ushort localPort, ReadOnlySpan<byte> tcp)
        {
            int hdr = (tcp[12] >> 4) * 4;
            if (hdr < 20 || tcp.Length < hdr) return null;

            byte flags = tcp[13];
            if ((flags & 0x04) != 0) return null; // never answer a RST with a RST

            uint seq = BinaryPrimitives.ReadUInt32BigEndian(tcp.Slice(4, 4));
            uint ack = BinaryPrimitives.ReadUInt32BigEndian(tcp.Slice(8, 4));
            int dataLen = tcp.Length - hdr;

            uint rstSeq, rstAck;
            byte rstFlags;
            if ((flags & 0x10) != 0) // incoming segment has ACK: <SEQ=SEG.ACK><CTL=RST>
            {
                rstSeq = ack;
                rstAck = 0;
                rstFlags = 0x04;
            }
            else                      // otherwise: <SEQ=0><ACK=SEG.SEQ+SEG.LEN><CTL=RST,ACK>
            {
                rstSeq = 0;
                rstAck = seq + (uint)dataLen + ((flags & 0x02) != 0 ? 1u : 0u) + ((flags & 0x01) != 0 ? 1u : 0u);
                rstFlags = 0x04 | 0x10;
            }

            return TcpPacketBuilder.Build(_localIp, remoteIp, localPort, remotePort, rstSeq, rstAck, rstFlags, 0,
                ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty);
        }

        private async Task SendRawBackgroundAsync(byte[] packet)
        {
            try { await _tunnel.SendIpPacketAsync(packet, _cts.Token); }
            catch { /* best effort */ }
        }

        private void AbortAllConnections(Exception ex)
        {
            foreach (var conn in _connections.Values)
                conn.Abort(ex);
        }

        private async Task KeepaliveLoopAsync()
        {
            try
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(25), _cts.Token);
                    try
                    {
                        await _tunnel.SendIpPacketAsync(ReadOnlyMemory<byte>.Empty, _cts.Token);
                    }
                    catch (OperationCanceledException) when (_cts.IsCancellationRequested) { throw; }
                    catch (Exception)
                    {
                        // FIX: no session yet / expired keys / transient socket error. Previously any of these ended the
                        // keepalive loop permanently (and made DisposeAsync throw). Try again on the next tick.
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            _cts.Cancel();

            foreach (var conn in _connections.Values)
            {
                // Abort first: draining outstanding data makes no sense while the whole stack is going away.
                conn.Abort(new IOException("The WireGuard network stack was disposed."));
                try { await conn.DisposeAsync(); } catch { }
            }

            // FIX: fail pending DNS queries immediately instead of letting them wait for their timeout.
            foreach (var pending in _pendingDnsQueries.Values)
                pending.Tcs.TrySetCanceled();

            try { await Task.WhenAll(_receiveLoopTask, _keepaliveTask); }
            catch { }

            _cts.Dispose();
        }

        public async Task<byte[]> SendRawDnsQueryAsync(byte[] dnsQueryPayload, IPAddress dnsServer, CancellationToken ct = default)
        {
            if (dnsQueryPayload.Length < 2)
                throw new ArgumentException("Invalid DNS packet size.", nameof(dnsQueryPayload));

            if (dnsServer.IsIPv4MappedToIPv6)
                dnsServer = dnsServer.MapToIPv4();
            if (dnsServer.AddressFamily != AddressFamily.InterNetwork)
                throw new NotSupportedException("Only IPv4 DNS servers are supported inside the WireGuard tunnel.");

            // Extract TransactionId from the first 2 bytes of the DNS header
            ushort txId = BinaryPrimitives.ReadUInt16BigEndian(dnsQueryPayload.AsSpan(0, 2));

            // FIX: use a cryptographically secure source port (it is part of the spoofing resistance of a DNS query).
            ushort localPort = (ushort)RandomNumberGenerator.GetInt32(30000, 60000);

            var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var queryKey = (localPort, txId);
            var pending = new PendingDns(tcs, dnsServer);

            // Protect against a rare random port collision when txId matches
            while (!_pendingDnsQueries.TryAdd(queryKey, pending))
            {
                localPort = (ushort)RandomNumberGenerator.GetInt32(30000, 60000);
                queryKey = (localPort, txId);
            }

            try
            {
                byte[] ipUdpPacket = DnsPacketCodec.BuildIpv4UdpPacket(_localIp, localPort, dnsServer, 53, dnsQueryPayload);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

                try
                {
                    // Up to 2 attempts to send the UDP datagram (in case the packet is lost in the tunnel)
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        await _tunnel.SendIpPacketAsync(ipUdpPacket, timeoutCts.Token);

                        // FIX: cancel the delay as soon as we have an answer so no timer is left running.
                        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
                        var delayTask = Task.Delay(1500, delayCts.Token);
                        var completed = await Task.WhenAny(tcs.Task, delayTask);
                        if (completed == tcs.Task)
                        {
                            delayCts.Cancel();
                            return await tcs.Task;
                        }
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && !tcs.Task.IsCanceled)
                {
                    // Our own 4 s deadline fired.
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
