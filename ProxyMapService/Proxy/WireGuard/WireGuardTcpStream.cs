using System.Buffers.Binary;
using System.Net;
using System.Threading.Channels;

namespace ProxyMapService.Proxy.WireGuard
{
    /// <summary>
    /// TCP stream implementation with retransmission of lost segments (RTO) and out-of-order packet reassembly.
    /// </summary>
    public class WireGuardTcpStream : Stream
    {
        private sealed class UnackedSegment
        {
            public required uint SeqNum { get; init; }
            public required byte Flags { get; init; }
            public required byte[] Payload { get; init; }
            public long LastSentTicks { get; set; }
            public int Retries { get; set; }
        }

        private readonly WireGuardNetworkStack _stack;
        private readonly IPAddress _localIp;
        private readonly TcpConnectionKey _key;

        private uint _seqNum;
        private uint _ackNum;
        private bool _connected;
        private bool _disposed;
        private bool _finReceived;
        private uint _finSeq;
        private volatile Exception? _fatalError;

        private readonly TaskCompletionSource<bool> _synAckTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Channel<byte[]> _rxChannel = Channel.CreateUnbounded<byte[]>();
        private byte[] _currentChunk = Array.Empty<byte>();
        private int _currentChunkOffset;

        // Structures for reliable delivery (RTO) and reordering (Out-of-Order).
        private readonly object _syncLock = new();
        private readonly LinkedList<UnackedSegment> _unackedSegments = new();
        private readonly SortedDictionary<uint, byte[]> _outOfOrderBuffer = new();
        private readonly CancellationTokenSource _streamCts = new();
        private readonly Task _retransmitTask;

        // TCP flags.
        private const byte FIN = 0x01, SYN = 0x02, RST = 0x04, PSH = 0x08, ACK = 0x10;

        internal WireGuardTcpStream(WireGuardNetworkStack stack, IPAddress localIp, TcpConnectionKey key)
        {
            _stack = stack;
            _localIp = localIp;
            _key = key;
            _seqNum = (uint)Random.Shared.Next(100000, int.MaxValue);
            _retransmitTask = Task.Run(RetransmitLoopAsync);
        }

        internal async Task ConnectAsync(CancellationToken ct)
        {
            uint initialSeq = _seqNum;
            _seqNum = initialSeq + 1;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

            int[] retryDelaysMs = { 500, 1000, 2000, 2500 };

            for (int attempt = 0; attempt < retryDelaysMs.Length; attempt++)
            {
                await SendTcpSegmentWithSeqAsync(SYN, initialSeq, ReadOnlyMemory<byte>.Empty, timeoutCts.Token);

                var delayTask = Task.Delay(retryDelaysMs[attempt], timeoutCts.Token);
                var completedTask = await Task.WhenAny(_synAckTcs.Task, delayTask);

                if (completedTask == _synAckTcs.Task)
                {
                    await _synAckTcs.Task;
                    await SendTcpSegmentAsync(ACK, ReadOnlyMemory<byte>.Empty, ct);
                    _connected = true;
                    return;
                }
            }

            throw new TimeoutException($"TCP connection setup timeout with {_key.RemoteIp}:{_key.RemotePort}.");
        }

        internal void OnTcpSegmentReceived(byte[] tcpSegment)
        {
            if (tcpSegment.Length < 20) return;

            uint seq = BinaryPrimitives.ReadUInt32BigEndian(tcpSegment.AsSpan(4, 4));
            uint ack = BinaryPrimitives.ReadUInt32BigEndian(tcpSegment.AsSpan(8, 4));
            int tcpHeaderLen = (tcpSegment[12] >> 4) * 4;
            if (tcpHeaderLen < 20 || tcpSegment.Length < tcpHeaderLen) return;

            byte flags = tcpSegment[13];
            ReadOnlySpan<byte> payload = tcpSegment.AsSpan(tcpHeaderLen);

            if ((flags & RST) != 0)
            {
                var ex = new IOException("TCP connection was forcibly reset by the remote peer (RST).");
                _fatalError = ex;
                _synAckTcs.TrySetException(ex);
                _rxChannel.Writer.TryComplete(ex);
                _streamCts.Cancel();
                return;
            }

            // Handle SYN-ACK during handshake.
            if (!_connected && (flags & (SYN | ACK)) == (SYN | ACK))
            {
                if (ack == _seqNum)
                {
                    _ackNum = seq + 1;
                    _synAckTcs.TrySetResult(true);
                }
                return;
            }

            // 1. Process acknowledgments (ACK) for sent segments.
            if ((flags & ACK) != 0)
            {
                lock (_syncLock)
                {
                    while (_unackedSegments.First != null)
                    {
                        var seg = _unackedSegments.First.Value;
                        uint segEnd = seg.SeqNum + (uint)seg.Payload.Length;
                        // Account for uint32 sequence number wrap-around via signed difference.
                        if ((int)(ack - segEnd) >= 0)
                        {
                            _unackedSegments.RemoveFirst();
                        }
                        else
                        {
                            break;
                        }
                    }
                }
            }

            bool needSendAck = false;

            lock (_syncLock)
            {
                // 2. Process incoming payload (in-order, out-of-order, and duplicates).
                if (payload.Length > 0)
                {
                    int diff = (int)(seq - _ackNum);
                    if (diff == 0)
                    {
                        // Segment arrived strictly in order.
                        _ackNum += (uint)payload.Length;
                        _rxChannel.Writer.TryWrite(payload.ToArray());

                        // Drain contiguous buffered segments that are now in order.
                        while (_outOfOrderBuffer.TryGetValue(_ackNum, out var bufferedData))
                        {
                            _outOfOrderBuffer.Remove(_ackNum);
                            _ackNum += (uint)bufferedData.Length;
                            _rxChannel.Writer.TryWrite(bufferedData);
                        }
                        needSendAck = true;
                    }
                    else if (diff > 0)
                    {
                        // Segment arrived out of order; buffer it and send a duplicate ACK.
                        _outOfOrderBuffer.TryAdd(seq, payload.ToArray());
                        needSendAck = true;
                    }
                    else
                    {
                        // Duplicate segment; repeat ACK in case the previous ACK was lost.
                        needSendAck = true;
                    }
                }

                // 3. Record FIN if received, even if earlier data/out-of-order segments are still pending.
                if ((flags & FIN) != 0)
                {
                    int finDiff = (int)(seq - _ackNum);
                    if (finDiff >= 0)
                    {
                        _finReceived = true;
                        _finSeq = seq;
                    }
                    else
                    {
                        // Duplicate or already-processed FIN; acknowledge it.
                        needSendAck = true;
                    }
                }

                // Complete the receive stream once _ackNum reaches the FIN sequence number.
                if (_finReceived && _ackNum == _finSeq)
                {
                    _ackNum++;
                    _finReceived = false;
                    needSendAck = true;
                    _rxChannel.Writer.TryComplete();
                }
            }

            if (needSendAck)
            {
                _ = SendTcpSegmentAsync(ACK, ReadOnlyMemory<byte>.Empty, CancellationToken.None);
            }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_fatalError != null) throw _fatalError;
            while (_currentChunkOffset >= _currentChunk.Length)
            {
                if (!await _rxChannel.Reader.WaitToReadAsync(ct))
                    return 0; // EOF
                if (_rxChannel.Reader.TryRead(out var next))
                {
                    _currentChunk = next;
                    _currentChunkOffset = 0;
                }
            }
            int toCopy = Math.Min(buffer.Length, _currentChunk.Length - _currentChunkOffset);
            _currentChunk.AsSpan(_currentChunkOffset, toCopy).CopyTo(buffer.Span);
            _currentChunkOffset += toCopy;
            return toCopy;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            if (_fatalError != null) throw _fatalError;
            const int mss = 1360;
            int offset = 0;
            while (offset < buffer.Length)
            {
                // Limit the window of unacknowledged segments (at most 32 packets in flight).
                while (GetUnackedCount() > 32)
                {
                    if (_fatalError != null) throw _fatalError;
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _streamCts.Token);
                    await Task.Delay(10, linkedCts.Token);
                }
                int chunkLen = Math.Min(mss, buffer.Length - offset);
                byte[] chunkData = buffer.Slice(offset, chunkLen).ToArray();
                uint currentSeq;
                lock (_syncLock)
                {
                    currentSeq = _seqNum;
                    _seqNum += (uint)chunkLen;
                    _unackedSegments.AddLast(new UnackedSegment
                    {
                        SeqNum = currentSeq,
                        Flags = PSH | ACK,
                        Payload = chunkData,
                        LastSentTicks = Environment.TickCount64
                    });
                }
                await SendTcpSegmentWithSeqAsync(PSH | ACK, currentSeq, chunkData, ct);
                offset += chunkLen;
            }
        }

        private async Task RetransmitLoopAsync()
        {
            try
            {
                while (!_streamCts.Token.IsCancellationRequested)
                {
                    await Task.Delay(150, _streamCts.Token);
                    List<UnackedSegment>? toResend = null;
                    long now = Environment.TickCount64;
                    lock (_syncLock)
                    {
                        foreach (var seg in _unackedSegments)
                        {
                            // Retransmission timeout (RTO) = 400 ms, growing linearly with retry count.
                            long rto = 400L * (seg.Retries + 1);
                            if (now - seg.LastSentTicks >= rto)
                            {
                                if (seg.Retries >= 8)
                                {
                                    var ex = new TimeoutException("The remote peer did not acknowledge receipt of TCP packets after 8 attempts.");
                                    _fatalError = ex;
                                    _rxChannel.Writer.TryComplete(ex);
                                    _streamCts.Cancel();
                                    return;
                                }
                                seg.Retries++;
                                seg.LastSentTicks = now;
                                toResend ??= new List<UnackedSegment>();
                                toResend.Add(seg);
                            }
                        }
                    }
                    if (toResend != null)
                    {
                        foreach (var seg in toResend)
                        {
                            await SendTcpSegmentWithSeqAsync(seg.Flags, seg.SeqNum, seg.Payload, _streamCts.Token);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        private int GetUnackedCount()
        {
            lock (_syncLock) return _unackedSegments.Count;
        }

        private Task SendTcpSegmentAsync(byte flags, ReadOnlyMemory<byte> payload, CancellationToken ct)
            => SendTcpSegmentWithSeqAsync(flags, _seqNum, payload, ct);

        private Task SendTcpSegmentWithSeqAsync(byte flags, uint seqNum, ReadOnlyMemory<byte> payload, CancellationToken ct)
        {
            int tcpLen = 20 + payload.Length;
            int totalLen = 20 + tcpLen;
            byte[] packet = new byte[totalLen];

            // --- IPv4 Header (20 bytes) ---
            packet[0] = 0x45;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), (ushort)totalLen);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6, 2), 0x4000);
            packet[8] = 64;
            packet[9] = 6; // TCP
            _localIp.TryWriteBytes(packet.AsSpan(12, 4), out _);
            _key.RemoteIp.TryWriteBytes(packet.AsSpan(16, 4), out _);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(10, 2), ComputeChecksum(packet.AsSpan(0, 20)));

            // --- TCP Header (20 bytes) ---
            Span<byte> tcp = packet.AsSpan(20);
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(0, 2), _key.LocalPort);
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(2, 2), _key.RemotePort);
            BinaryPrimitives.WriteUInt32BigEndian(tcp.Slice(4, 4), seqNum);
            BinaryPrimitives.WriteUInt32BigEndian(tcp.Slice(8, 4), _ackNum);
            tcp[12] = 0x50;
            tcp[13] = flags;
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(14, 2), 65535);
            payload.Span.CopyTo(tcp.Slice(20));

            // --- TCP Checksum ---
            ushort tcpChecksum = ComputeTcpChecksum(packet.AsSpan(12, 4), packet.AsSpan(16, 4), tcp);
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(16, 2), tcpChecksum);

            return _stack.SendRawIpPacketAsync(packet, ct);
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

        public override async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            _streamCts.Cancel();
            if (_connected && _fatalError == null)
            {
                await SendTcpSegmentAsync(FIN | ACK, ReadOnlyMemory<byte>.Empty, CancellationToken.None);
            }
            _stack.UnregisterStream(_key);
            _rxChannel.Writer.TryComplete();
            await _retransmitTask;
            await base.DisposeAsync();
        }

        #region System.IO.Stream Overrides

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        #endregion
    }
}