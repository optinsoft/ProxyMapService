using System.Buffers.Binary;
using System.Net;
using System.Threading.Channels;

namespace ProxyMapService.Proxy.WireGuard
{
    /// <summary>
    /// TCP stream implementation with retransmission (RTT-based RTO, fast retransmit), simple congestion control,
    /// flow control in both directions, window scaling, out-of-order reassembly and a graceful close.
    /// </summary>
    public class WireGuardTcpStream : Stream
    {
        private sealed class UnackedSegment
        {
            public required uint SeqNum { get; set; }              // settable: a partial ACK trims the head segment
            public required byte Flags { get; init; }
            public required byte[] Payload { get; set; }
            public long SentTicks { get; init; }                   // first transmission (for RTT sampling)
            public long LastSentTicks { get; set; }
            public int Retries { get; set; }
            public bool Retransmitted { get; set; }                // Karn's algorithm: no RTT sample from retransmitted segments

            // Sequence space consumed by this segment (a FIN consumes one).
            public uint SeqLength => (uint)Payload.Length + ((Flags & FIN) != 0 ? 1u : 0u);
        }

        private readonly WireGuardNetworkStack _stack;
        private readonly IPAddress _localIp;
        private readonly TcpConnectionKey _key;
        private readonly WireGuardLog _log;

        // --- Send state ---
        private uint _seqNum;          // SND.NXT
        private uint _sndUna;          // SND.UNA
        private bool _finSent;
        private uint _peerWindow = 65535;   // peer's advertised window in bytes (already scaled)
        private int _sndShift;              // peer's window scale
        private readonly int _defaultMss;
        private int _mss;
        private long _cwnd;
        private long _ssthresh = long.MaxValue / 4;
        private int _dupAcks;
        private double _srtt = -1;
        private double _rttvar;
        private double _rtoMs = InitialRtoMs;
        private volatile bool _writerWaiting;
        private long _lastProbeTicks;
        private long _zeroWindowStartTicks;   // when the current zero-window stall began (0 = not stalled)
        private TaskCompletionSource _sendSignal = NewSignal();

        // --- Receive state ---
        private uint _ackNum;          // RCV.NXT
        private bool _finReceived;
        private uint _finSeq;
        private int _rcvShift;
        private int _rxBuffered;       // bytes delivered to _rxChannel but not yet read by the application
        private int _oooBytes;         // bytes held in the out-of-order buffer
        private int _lastAdvWindow;    // last window (bytes) we advertised, for window-update decisions

        private volatile bool _connected;
        private int _disposedFlag;
        private volatile Exception? _fatalError;
        private long _lastPeerTrafficTicks;   // TickCount64 of the last segment received from the peer (0 = none yet)

        private readonly TaskCompletionSource<bool> _synAckTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Channel<byte[]> _rxChannel = Channel.CreateUnbounded<byte[]>();
        private byte[] _currentChunk = Array.Empty<byte>();
        private int _currentChunkOffset;

        // Structures for reliable delivery (RTO) and reordering (Out-of-Order).
        private readonly object _syncLock = new();
        private readonly LinkedList<UnackedSegment> _unackedSegments = new();
        // Wrap-around safe ordering (valid because all keys lie within one receive window of each other).
        private readonly SortedDictionary<uint, byte[]> _outOfOrder = new(Comparer<uint>.Create((a, b) => (int)(a - b)));
        private readonly CancellationTokenSource _streamCts = new();
        private readonly Task _retransmitTask;

        // TCP flags.
        private const byte FIN = 0x01, SYN = 0x02, RST = 0x04, PSH = 0x08, ACK = 0x10;

        private const int RecvBufferLimit = 1 << 20;     // 1 MiB of receive buffering per connection
        private const int RcvWindowShift = 4;            // 65535 << 4 ~= RecvBufferLimit
        private const long MaxCwnd = 8L << 20;
        private const int MaxRetries = 8;
        private const double InitialRtoMs = 1000;
        private const double MinRtoMs = 250;
        private const double MaxRtoMs = 10_000;
        private const int ZeroWindowProbeMs = 1000;      // RFC 793 persist timer: probe interval while the peer window is closed
        private const long ZeroWindowGiveUpMs = 300_000; // give up after 5 minutes of a persistently closed peer window
        private static readonly TimeSpan CloseDrainTimeout = TimeSpan.FromSeconds(10);

        internal WireGuardTcpStream(WireGuardNetworkStack stack, IPAddress localIp, TcpConnectionKey key, WireGuardLog? log = null)
        {
            _stack = stack;
            _localIp = localIp;
            _key = key;
            _log = log ?? new WireGuardLog(null, "WG.Tcp");
            _seqNum = (uint)Random.Shared.Next(100000, int.MaxValue);
            _defaultMss = stack.Mss;
            _mss = _defaultMss;
            _cwnd = 10L * _defaultMss;

            // Observe a possible failure of the handshake TCS so it never surfaces as an unobserved task exception.
            _ = _synAckTcs.Task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);

            _retransmitTask = Task.Run(RetransmitLoopAsync);
        }

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal async Task ConnectAsync(CancellationToken ct)
        {
            uint initialSeq;
            lock (_syncLock)
            {
                initialSeq = _seqNum;
                _seqNum = initialSeq + 1;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

            // FIX: the SYN now carries MSS (1360) and window-scale options. Without the MSS option peers assume 536 bytes.
            byte[] synOptions =
            {
                2, 4, (byte)(_defaultMss >> 8), (byte)(_defaultMss & 0xFF),   // MSS
                1,                                          // NOP
                3, 3, RcvWindowShift                        // window scale
            };

            int[] retryDelaysMs = { 500, 1000, 2000, 2500 };

            try
            {
                for (int attempt = 0; attempt < retryDelaysMs.Length; attempt++)
                {
                    long sentAt = Environment.TickCount64;
                    await SendSegmentAsync(SYN, initialSeq, ReadOnlyMemory<byte>.Empty, synOptions, timeoutCts.Token, windowOverride: 65535);

                    using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
                    var delayTask = Task.Delay(retryDelaysMs[attempt], delayCts.Token);
                    var completedTask = await Task.WhenAny(_synAckTcs.Task, delayTask);

                    if (completedTask == _synAckTcs.Task)
                    {
                        delayCts.Cancel();
                        await _synAckTcs.Task; // throws if the connection was refused (RST)

                        lock (_syncLock)
                        {
                            _sndUna = _seqNum;
                            _cwnd = 10L * _mss;
                            if (attempt == 0)
                                SampleRttLocked(Environment.TickCount64 - sentAt);
                        }

                        // Set before the final ACK goes out so data from the peer is never seen while "not connected".
                        _connected = true;
                        await SendSegmentAsync(ACK, _seqNum, ReadOnlyMemory<byte>.Empty, null, ct);
                        return;
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Our own 6 s deadline fired while sending or waiting.
            }

            throw new TimeoutException($"TCP connection setup timeout with {_key.RemoteIp}:{_key.RemotePort}.");
        }

        internal void Abort(Exception ex) => FailStream(ex);

        // Snapshot of the stream lifecycle state for diagnostics: distinguishes "the app/server is still using this
        // stream" from "the connection was already being closed when the failure happened".
        private string DescribeStateLocked()
        {
            bool eofFromPeer = _finReceived || _rxChannel.Reader.Completion.IsCompleted;
            return $"finSent={(_finSent ? "yes" : "no")}, eofFromPeer={(eofFromPeer ? "yes" : "no")}, disposed={(_disposedFlag != 0 ? "yes" : "no")}";
        }

        private void FailStream(Exception ex)
        {
            _fatalError ??= ex;
            _synAckTcs.TrySetException(ex);
            _rxChannel.Writer.TryComplete(ex);
            try { _streamCts.Cancel(); } catch (ObjectDisposedException) { }
            SignalSender();
        }

        private void SignalSender()
        {
            TaskCompletionSource old;
            lock (_syncLock)
            {
                old = _sendSignal;
                _sendSignal = NewSignal();
            }
            old.TrySetResult();
        }

        internal void OnTcpSegmentReceived(byte[] tcpSegment)
        {
            if (tcpSegment.Length < 20) return;

            Volatile.Write(ref _lastPeerTrafficTicks, Environment.TickCount64);

            uint seq = BinaryPrimitives.ReadUInt32BigEndian(tcpSegment.AsSpan(4, 4));
            uint ack = BinaryPrimitives.ReadUInt32BigEndian(tcpSegment.AsSpan(8, 4));
            int tcpHeaderLen = (tcpSegment[12] >> 4) * 4;
            if (tcpHeaderLen < 20 || tcpSegment.Length < tcpHeaderLen) return;

            byte flags = tcpSegment[13];
            ushort rawWindow = BinaryPrimitives.ReadUInt16BigEndian(tcpSegment.AsSpan(14, 2));
            ReadOnlySpan<byte> payload = tcpSegment.AsSpan(tcpHeaderLen);

            if ((flags & RST) != 0)
            {
                HandleReset(seq, ack, flags);
                return;
            }

            // Handle SYN-ACK during handshake.
            if (!_connected)
            {
                if ((flags & (SYN | ACK)) == (SYN | ACK) && ack == _seqNum && !_synAckTcs.Task.IsCompleted)
                {
                    lock (_syncLock)
                    {
                        _ackNum = seq + 1;
                        ParseSynAckOptions(tcpSegment.AsSpan(20, tcpHeaderLen - 20));
                        _peerWindow = rawWindow;   // the window in a SYN is never scaled
                    }
                    _synAckTcs.TrySetResult(true);
                }
                return;
            }

            // FIX: a retransmitted SYN-ACK means our final handshake ACK was lost: acknowledge again.
            if ((flags & SYN) != 0)
            {
                if ((flags & ACK) != 0)
                {
                    _log.Debug("Peer retransmitted SYN-ACK; our final handshake ACK was lost and is re-sent.");
                    SendAckInBackground();
                }
                return;
            }

            bool needSendAck = false;
            bool signalSender = false;
            uint frSeq = 0;
            byte frFlags = 0;
            byte[]? frPayload = null;

            lock (_syncLock)
            {
                // 1. Process acknowledgments (ACK) for sent segments, peer window and congestion state.
                if ((flags & ACK) != 0)
                    signalSender = ProcessAckLocked(ack, rawWindow, payload.Length, flags, out frSeq, out frFlags, out frPayload);

                // 2. Process incoming payload (in-order, overlapping, out-of-order and duplicates).
                uint endSeq = seq + (uint)payload.Length;   // FIX: a FIN sits *after* the payload of its segment

                if (payload.Length > 0)
                {
                    ReadOnlySpan<byte> data = payload;
                    uint dataSeq = seq;
                    int diff = (int)(dataSeq - _ackNum);

                    if (diff < 0)
                    {
                        // FIX: retransmissions may be re-segmented and overlap data we already have. Trim the part we've seen
                        // instead of discarding the whole segment (which could stall the connection forever).
                        long overlap = -(long)diff;
                        if (overlap >= data.Length)
                        {
                            data = ReadOnlySpan<byte>.Empty;     // pure duplicate
                        }
                        else
                        {
                            data = data.Slice((int)overlap);
                            dataSeq = _ackNum;
                            diff = 0;
                        }
                        needSendAck = true;
                    }

                    if (data.Length > 0)
                    {
                        // FIX: honour the receive window; previously everything was buffered without bound.
                        int room = Math.Max(0, RecvBufferLimit - Volatile.Read(ref _rxBuffered) - _oooBytes);

                        if (diff == 0)
                        {
                            if (data.Length > room) data = data.Slice(0, room);
                            if (data.Length > 0)
                            {
                                _ackNum += (uint)data.Length;
                                DeliverLocked(data.ToArray());
                                DrainOutOfOrderLocked();
                            }
                            needSendAck = true;
                        }
                        else
                        {
                            // Segment arrived out of order; buffer it (bounded) and send a duplicate ACK.
                            if (diff < RecvBufferLimit && data.Length <= room)
                            {
                                _outOfOrder.TryGetValue(dataSeq, out var existing);
                                if (existing == null || existing.Length < data.Length)
                                {
                                    _oooBytes += data.Length - (existing?.Length ?? 0);
                                    _outOfOrder[dataSeq] = data.ToArray();
                                }
                            }
                            needSendAck = true;
                        }
                    }
                }

                // 3. Record FIN if received, even if earlier data/out-of-order segments are still pending.
                if ((flags & FIN) != 0)
                {
                    // FIX: the FIN's sequence number is seq + payload length. The old code used the segment's first sequence
                    // number, so a FIN piggybacked on data was treated as a duplicate and EOF was never delivered.
                    int finDiff = (int)(endSeq - _ackNum);
                    if (finDiff >= 0)
                    {
                        _finReceived = true;
                        _finSeq = endSeq;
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

            if (signalSender) SignalSender();
            if (frPayload != null) _ = SendBackgroundAsync(frFlags, frSeq, frPayload);
            if (needSendAck) SendAckInBackground();
        }

        private void HandleReset(uint seq, uint ack, byte flags)
        {
            bool accept;
            lock (_syncLock)
            {
                if (!_connected)
                    accept = (flags & ACK) != 0 && ack == _seqNum;           // RST answering our SYN
                else
                    accept = (uint)(seq - _ackNum) < (uint)RecvBufferLimit;  // FIX: RST must fall inside the receive window
            }
            if (!accept) return;

            // During a mass-reset storm the stack replaces per-stream warnings with a single summary line.
            if (_stack.OnPeerResetReceived())
                _log.Warning("Connection reset (RST) by the remote peer.");
            else
                _log.Debug("Connection reset (RST) by the remote peer (mass-reset storm in progress).");
            FailStream(new IOException("TCP connection was forcibly reset by the remote peer (RST)."));
        }

        /// <summary>Returns true if the sender should be woken (new data acknowledged or the window changed).</summary>
        private bool ProcessAckLocked(uint ack, ushort rawWindow, int payloadLen, byte flags,
            out uint frSeq, out byte frFlags, out byte[]? frPayload)
        {
            frSeq = 0; frFlags = 0; frPayload = null;

            uint inFlight = _seqNum - _sndUna;
            uint acked = ack - _sndUna;

            // FIX: an ACK for data we never sent (ack > SND.NXT) used to delete every unacked segment. Old ACKs are ignored too.
            if (acked > inFlight) return false;

            // FIX: honour the peer's advertised window (it was ignored before).
            uint newWindow = (uint)rawWindow << _sndShift;
            bool windowChanged = newWindow != _peerWindow;
            _peerWindow = newWindow;
            long now = Environment.TickCount64;

            if (acked > 0)
            {
                UnackedSegment? sample = null;
                while (_unackedSegments.First != null)
                {
                    var seg = _unackedSegments.First.Value;
                    uint segEnd = seg.SeqNum + seg.SeqLength;
                    // Account for uint32 sequence number wrap-around via signed difference.
                    if ((int)(ack - segEnd) >= 0)
                    {
                        if (!seg.Retransmitted) sample = seg;
                        _unackedSegments.RemoveFirst();
                    }
                    else
                    {
                        // Partial ACK: keep only the unacknowledged tail of the head segment.
                        uint cut = ack - seg.SeqNum;
                        if ((int)cut > 0 && cut < (uint)seg.Payload.Length)
                        {
                            seg.Payload = seg.Payload[(int)cut..];
                            seg.SeqNum = ack;
                        }
                        break;
                    }
                }

                if (sample != null)
                    SampleRttLocked(now - sample.SentTicks);

                _sndUna = ack;
                _dupAcks = 0;

                // Slow start below ssthresh, congestion avoidance above.
                long increase = _cwnd < _ssthresh
                    ? Math.Min((long)acked, _mss)
                    : Math.Max(1L, (long)_mss * _mss / Math.Max(_cwnd, 1L));
                _cwnd = Math.Min(_cwnd + increase, MaxCwnd);

                RecomputeRtoLocked();
                return true;
            }

            // Duplicate ACK (same ack, no data, same window): after three of them retransmit the head segment (fast retransmit).
            // FIX: replies to zero-window probes are duplicate ACKs too; they must not trigger a fast retransmit of data the
            // peer cannot accept anyway (its receive window is closed).
            if (payloadLen == 0 && !windowChanged && _peerWindow != 0 && (flags & (SYN | FIN)) == 0 && _unackedSegments.First != null)
            {
                if (++_dupAcks == 3)
                {
                    var head = _unackedSegments.First.Value;
                    head.Retransmitted = true;
                    head.LastSentTicks = now;
                    _ssthresh = Math.Max((long)(inFlight / 2), 2L * _mss);
                    _cwnd = _ssthresh;
                    frSeq = head.SeqNum;
                    frFlags = head.Flags;
                    frPayload = head.Payload;
                }
            }

            return windowChanged;
        }

        private void SampleRttLocked(long rttMs)
        {
            double r = Math.Max(1, rttMs);
            if (_srtt < 0)
            {
                _srtt = r;
                _rttvar = r / 2;
            }
            else
            {
                _rttvar = 0.75 * _rttvar + 0.25 * Math.Abs(_srtt - r);
                _srtt = 0.875 * _srtt + 0.125 * r;
            }
            RecomputeRtoLocked();
        }

        private void RecomputeRtoLocked()
        {
            _rtoMs = _srtt < 0
                ? InitialRtoMs
                : Math.Clamp(_srtt + Math.Max(10, 4 * _rttvar), MinRtoMs, MaxRtoMs);
        }

        private void ParseSynAckOptions(ReadOnlySpan<byte> opts)
        {
            int peerMss = 0;
            bool wsSeen = false;
            int shift = 0;

            int i = 0;
            while (i < opts.Length)
            {
                byte kind = opts[i];
                if (kind == 0) break;
                if (kind == 1) { i++; continue; }
                if (i + 1 >= opts.Length) break;
                int len = opts[i + 1];
                if (len < 2 || i + len > opts.Length) break;

                if (kind == 2 && len == 4)
                    peerMss = BinaryPrimitives.ReadUInt16BigEndian(opts.Slice(i + 2, 2));
                else if (kind == 3 && len == 3)
                {
                    wsSeen = true;
                    shift = Math.Min(opts[i + 2], (byte)14);
                }
                i += len;
            }

            _mss = Math.Min(_defaultMss, peerMss > 0 ? peerMss : 536);
            // Window scaling is only active if both sides offered it.
            _sndShift = wsSeen ? shift : 0;
            _rcvShift = wsSeen ? RcvWindowShift : 0;
        }

        private void DeliverLocked(byte[] chunk)
        {
            Interlocked.Add(ref _rxBuffered, chunk.Length);
            _rxChannel.Writer.TryWrite(chunk);
        }

        // Moves buffered out-of-order data into the receive stream once the gap before it has been filled.
        private void DrainOutOfOrderLocked()
        {
            while (_outOfOrder.Count > 0)
            {
                KeyValuePair<uint, byte[]> first = default;
                foreach (var kv in _outOfOrder) { first = kv; break; }

                int d = (int)(first.Key - _ackNum);
                if (d > 0) break; // still a gap

                _outOfOrder.Remove(first.Key);
                _oooBytes -= first.Value.Length;

                // FIX: entries are matched by trimming overlap, not only on an exact sequence match.
                int skip = -d;
                if (skip >= first.Value.Length) continue; // entirely old

                byte[] chunk = skip == 0 ? first.Value : first.Value[skip..];
                _ackNum += (uint)chunk.Length;
                DeliverLocked(chunk);
            }
        }

        // Window field to put in outgoing segments: free receive buffer, scaled.
        private ushort BuildWindowField()
        {
            int free = RecvBufferLimit - Volatile.Read(ref _rxBuffered) - Volatile.Read(ref _oooBytes);
            if (free < 0) free = 0;
            Volatile.Write(ref _lastAdvWindow, free);
            return (ushort)Math.Min(free >> _rcvShift, 65535);
        }

        private void SendAckInBackground()
            => _ = SendBackgroundAsync(ACK, _seqNum, Array.Empty<byte>());

        // Fire-and-forget send. FIX: failures are observed here instead of becoming unobserved task exceptions;
        // the retransmission machinery / the peer recovers from a lost segment.
        private async Task SendBackgroundAsync(byte flags, uint seq, byte[] payload)
        {
            try
            {
                await SendSegmentAsync(flags, seq, payload, null, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // FIX: failures are observed here instead of becoming unobserved task exceptions; the retransmission
                // machinery / the peer recovers from a lost segment. Logging matters: swallowed send errors (expired
                // session, message limit, socket failure) would otherwise surface only much later as a misleading
                // "did not acknowledge" TimeoutException. Throttled because every retransmission of every stream
                // would repeat the same error until the stream is torn down.
                _log.ErrorThrottled("sendFailed", 5_000,
                    $"Sending a TCP segment failed and was dropped ({ex.GetType().Name}: {ex.Message}); retransmission will keep retrying.");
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

            // The application consumed data: buffer space is free again, tell the peer if the window opened up noticeably.
            Interlocked.Add(ref _rxBuffered, -toCopy);
            MaybeSendWindowUpdate();
            return toCopy;
        }

        private void MaybeSendWindowUpdate()
        {
            if (!_connected) return;
            int free = RecvBufferLimit - Volatile.Read(ref _rxBuffered) - Volatile.Read(ref _oooBytes);
            if (free - Volatile.Read(ref _lastAdvWindow) >= Math.Min(RecvBufferLimit / 2, 2 * _mss))
                SendAckInBackground();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            if (!_connected && _fatalError == null) throw new InvalidOperationException("The TCP connection is not established.");

            int offset = 0;
            while (offset < buffer.Length)
            {
                byte[] chunkData;
                uint currentSeq;

                // FIX: the 10 ms polling loop (which also allocated a linked CTS per poll and ignored the peer's window) is replaced
                // by a signal that the ACK path raises. A segment is only sent when both the peer's window and our
                // congestion window allow it.
                while (true)
                {
                    Task wait;
                    lock (_syncLock)
                    {
                        if (_fatalError != null) throw _fatalError;
                        if (Volatile.Read(ref _disposedFlag) != 0) throw new ObjectDisposedException(nameof(WireGuardTcpStream));
                        if (_finSent) throw new IOException("The write side of the TCP connection has been shut down.");

                        wait = _sendSignal.Task;

                        int want = Math.Min(_mss, buffer.Length - offset);
                        uint inFlight = _seqNum - _sndUna;
                        long window = Math.Min((long)_peerWindow, _cwnd);
                        long allowed = window - inFlight;

                        if (allowed >= want || (inFlight == 0 && allowed > 0))
                        {
                            int len = (int)Math.Min(want, allowed);
                            chunkData = buffer.Slice(offset, len).ToArray();
                            currentSeq = _seqNum;
                            _seqNum += (uint)len;
                            long now = Environment.TickCount64;
                            _unackedSegments.AddLast(new UnackedSegment
                            {
                                SeqNum = currentSeq,
                                Flags = PSH | ACK,
                                Payload = chunkData,
                                SentTicks = now,
                                LastSentTicks = now
                            });
                            break;
                        }
                    }

                    _writerWaiting = true;
                    try { await wait.WaitAsync(ct); }
                    finally { _writerWaiting = false; }
                }

                await SendSegmentAsync(PSH | ACK, currentSeq, chunkData, null, ct);
                offset += chunkData.Length;
            }
        }

        /// <summary>
        /// FIX: half-close. Sends a FIN (tracked and retransmitted like data) while the read side stays usable.
        /// </summary>
        public async Task ShutdownWriteAsync(CancellationToken ct = default)
        {
            uint seq;
            lock (_syncLock)
            {
                if (_fatalError != null) throw _fatalError;
                if (_finSent) return;
                _finSent = true;
                seq = _seqNum;
                _seqNum += 1;
                long now = Environment.TickCount64;
                _unackedSegments.AddLast(new UnackedSegment
                {
                    SeqNum = seq,
                    Flags = FIN | ACK,
                    Payload = Array.Empty<byte>(),
                    SentTicks = now,
                    LastSentTicks = now
                });
            }
            await SendSegmentAsync(FIN | ACK, seq, ReadOnlyMemory<byte>.Empty, null, ct);
        }

        private async Task RetransmitLoopAsync()
        {
            try
            {
                while (!_streamCts.Token.IsCancellationRequested)
                {
                    await Task.Delay(50, _streamCts.Token);

                    byte rFlags = 0;
                    uint rSeq = 0;
                    byte[]? rPayload = null;
                    bool probe = false;
                    Exception? fatal = null;

                    lock (_syncLock)
                    {
                        long now = Environment.TickCount64;
                        var head = _unackedSegments.First?.Value;

                        if (_peerWindow == 0 && (head != null || _writerWaiting))
                        {
                            // FIX: RFC 793 persist timer. The old code only probed a zero window when no data was pending;
                            // with unacked data it kept retransmitting the head segment as a de-facto probe while inflating
                            // _rtoMs up to the cap. Now a small ACK probe is sent on a fixed interval regardless of pending
                            // data: it never burns retries and never inflates the RTO.
                            if (_zeroWindowStartTicks == 0)
                            {
                                _zeroWindowStartTicks = now;
                                _log.DebugThrottled("zeroWindowStart", 30_000, "Peer advertised a zero window; persist probing started.");
                            }

                            if (now - _lastProbeTicks >= ZeroWindowProbeMs)
                            {
                                if (now - _zeroWindowStartTicks >= ZeroWindowGiveUpMs)
                                {
                                    // The peer has kept its window closed for far too long: it is gone or wedged.
                                    fatal = new IOException(
                                        $"The remote peer kept its TCP receive window closed for more than {ZeroWindowGiveUpMs / 1000} seconds.",
                                        new TimeoutException("TCP zero-window probe limit reached."));
                                    _log.Warning($"Aborting TCP stream ({DescribeStateLocked()}): {fatal.Message}");
                                }
                                else
                                {
                                    // Zero-window probe: an ACK with an old sequence number makes the peer answer
                                    // with its current window.
                                    _lastProbeTicks = now;
                                    probe = true;
                                    rSeq = _seqNum - 1;
                                }
                            }
                        }
                        else
                        {
                            _zeroWindowStartTicks = 0;

                            // FIX: RTO is derived from measured RTT (RFC 6298) with exponential backoff, instead of a fixed
                            // 400 ms * n which caused spurious retransmits on any path slower than that.
                            if (head != null && now - head.LastSentTicks >= _rtoMs)
                            {
                                if (head.Retries >= MaxRetries)
                                {
                                    // Connection-level failure, not an operation timeout: the stream is dead and the
                                    // peer is unreachable or the path is dropping packets. IOException is the Stream
                                    // contract for this (matches the RST path and what a real TCP socket surfaces as
                                    // ETIMEDOUT -> SocketException wrapped in IOException); the TimeoutException is
                                    // kept as the inner reason.
                                    fatal = new IOException(
                                        $"The remote peer did not acknowledge receipt of TCP packets after {MaxRetries} attempts.",
                                        new TimeoutException("TCP retransmission limit reached."));
                                    _log.Warning($"Aborting TCP stream ({DescribeStateLocked()}): {fatal.Message}");
                                }
                                else
                                {
                                    head.Retries++;

                                    // Loss-period marker: makes the *start* of a degradation window visible in the log,
                                    // so it can be correlated with rekeys or with the beginning of a heavy transfer.
                                    if (head.Retries >= MaxRetries / 2)
                                    {
                                        var peerSilenceMs = _lastPeerTrafficTicks == 0 ? -1 : now - Volatile.Read(ref _lastPeerTrafficTicks);
                                        _log.WarningThrottled("rto", 15_000,
                                            $"Head segment retransmitted {head.Retries}/{MaxRetries} times (RTO {_rtoMs:F0} ms, peer window {_peerWindow} bytes, in flight {_seqNum - _sndUna} bytes, no inbound for {peerSilenceMs} ms) — the path is losing packets.");
                                    }
                                }

                                if (fatal == null)
                                {
                                    head.Retransmitted = true;
                                    head.LastSentTicks = now;
                                    _rtoMs = Math.Min(_rtoMs * 2, MaxRtoMs);

                                    // Loss detected by timeout: collapse the congestion window.
                                    uint inFlight = _seqNum - _sndUna;
                                    _ssthresh = Math.Max((long)(inFlight / 2), 2L * _mss);
                                    _cwnd = _mss;
                                    _dupAcks = 0;

                                    rFlags = head.Flags;
                                    rSeq = head.SeqNum;
                                    rPayload = head.Payload;
                                }
                            }
                        }
                    }

                    if (fatal != null)
                    {
                        FailStream(fatal);
                        return;
                    }

                    // FIX: send errors are swallowed inside SendBackgroundAsync; previously any exception here (e.g. expired
                    // session) killed the retransmit task silently, and DisposeAsync then rethrew it.
                    if (rPayload != null)
                        await SendBackgroundAsync(rFlags, rSeq, rPayload);
                    else if (probe)
                        await SendBackgroundAsync(ACK, rSeq, Array.Empty<byte>());
                }
            }
            catch (OperationCanceledException) { }
        }

        private Task SendSegmentAsync(byte flags, uint seqNum, ReadOnlyMemory<byte> payload, byte[]? options,
            CancellationToken ct, ushort? windowOverride = null)
        {
            ushort window = windowOverride ?? BuildWindowField();
            byte[] packet = TcpPacketBuilder.Build(
                _localIp, _key.RemoteIp, _key.LocalPort, _key.RemotePort,
                seqNum, _ackNum, flags, window, options, payload.Span);
            return _stack.SendRawIpPacketAsync(packet, ct);
        }

        // Waits (bounded) until everything we sent, including our FIN, has been acknowledged.
        private async Task WaitForSendDrainAsync(TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            while (true)
            {
                Task wait;
                lock (_syncLock)
                {
                    if (_unackedSegments.Count == 0 || _fatalError != null) return;
                    wait = _sendSignal.Task;
                }

                try { await wait.WaitAsync(cts.Token); }
                catch (OperationCanceledException) { return; }
            }
        }

        public override async ValueTask DisposeAsync()
        {
            // FIX: single, thread-safe entry point. Previously a synchronous Dispose() did nothing at all (no FIN, never
            // unregistered, retransmit loop ran forever).
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0) return;

            try
            {
                if (_connected && _fatalError == null)
                {
                    try
                    {
                        // FIX: send the FIN *after* the data and keep retransmitting until it is acknowledged. The old code
                        // cancelled retransmission first, so unacknowledged tail data was lost when the stream was closed.
                        await ShutdownWriteAsync(CancellationToken.None);
                        await WaitForSendDrainAsync(CloseDrainTimeout);
                    }
                    catch (Exception)
                    {
                        // Best effort close.
                    }
                }
            }
            finally
            {
                // FIX: cleanup always runs, even if sending the FIN failed.
                _log.Debug("Stream disposed.");
                try { _streamCts.Cancel(); } catch (ObjectDisposedException) { }
                _stack.UnregisterStream(_key, this);
                _rxChannel.Writer.TryComplete();
                SignalSender();

                try { await _retransmitTask; } catch { }
                _streamCts.Dispose();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DisposeAsync().AsTask().GetAwaiter().GetResult();
            base.Dispose(disposing);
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
