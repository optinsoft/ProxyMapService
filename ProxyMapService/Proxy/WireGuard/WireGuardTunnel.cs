using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace ProxyMapService.Proxy.WireGuard
{
    public class WireGuardTunnel : IAsyncDisposable
    {
        private sealed class PendingHandshake
        {
            public required uint LocalIndex { get; init; }
            public required byte[] EphPriv { get; init; }
            public required byte[] ChainingKey { get; init; }
            public required byte[] Hash { get; init; }
            public required byte[] LastMac1 { get; init; }

            // FIX: responses are queued and validated by the handshake task. Previously the first packet carrying a
            // matching index and a (public-key derived) mac1 completed a TCS, so one bogus packet could abort the handshake.
            public Channel<byte[]> Responses { get; } = Channel.CreateBounded<byte[]>(
                new BoundedChannelOptions(8) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        }

        private sealed record CookieInfo(byte[] Value, long Ticks);

        private enum HandshakeOutcome { Completed, CookieReceived }

        private readonly UdpClient _udp;
        private readonly byte[] _clientPrivateKey;
        private readonly byte[] _clientPublicKey;
        private readonly byte[] _serverPublicKey;
        private readonly byte[] _presharedKey;
        private readonly byte[] _outboundMac1Key;
        private readonly byte[] _inboundMac1Key;
        private readonly byte[] _cookieKey;

        private volatile WireGuardCryptoSession? _currentSession;
        private volatile WireGuardCryptoSession? _previousSession;
        private volatile PendingHandshake? _pendingHandshake;
        private volatile CookieInfo? _cookie;
        private long _lastTimestampTicks;
        private long _lastInboundPacketTicks;   // last time any packet arrived from the server (blackout detector)
        private readonly WireGuardLog _log;

        // FIX: bounded queue (tail drop, like a NIC) instead of unbounded growth with a slow consumer.
        private readonly Channel<byte[]> _incomingIpPackets = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(4096) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true, SingleWriter = true });
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _udpReceiveTask;
        private readonly Task _rekeyMonitorTask;
        private readonly SemaphoreSlim _handshakeLock = new(1, 1);
        private int _disposed;

        private static readonly byte[] Construction = Encoding.ASCII.GetBytes("Noise_IKpsk2_25519_ChaChaPoly_BLAKE2s");
        private static readonly byte[] Identifier = Encoding.ASCII.GetBytes("WireGuard v1 zx2c4 Jason@zx2c4.com");
        private static readonly byte[] LabelMac1 = Encoding.ASCII.GetBytes("mac1----");
        private static readonly byte[] LabelCookie = Encoding.ASCII.GetBytes("cookie--");

        private const int RekeyTimeoutMs = 5000;          // REKEY_TIMEOUT
        private const int CookieLifetimeMs = 120_000;     // cookies are valid for 2 minutes
        private const int MaxHandshakeAttempts = 3;
        private const int MaxCookieRetries = 3;

        public TimeSpan RejectAfterTime { get; set; } = TimeSpan.FromSeconds(180);

        // Configurable rekey interval (120 seconds by default, as specified by WireGuard).
        public TimeSpan RekeyInterval { get; set; } = TimeSpan.FromSeconds(120);

        /// <summary>
        /// FIX: tunnel MTU. Transport padding is capped at this value (the reference implementation does the same),
        /// so a near-MTU packet is not padded beyond the MTU and then fragmented/dropped.
        /// </summary>
        public int Mtu { get; set; } = 1420;

        // Buffer size for the single UDP socket carrying the whole tunnel (see ctor comment).
        private const int UdpSocketBufferSize = 8 << 20;

        // Successful handshake counter and event for logging.
        public int HandshakeCount => _handshakeCount;
        private int _handshakeCount;
        public event Action<uint, uint, int>? OnRekeyCompleted; // (OldLocalIndex, NewLocalIndex, HandshakeNumber)

        private readonly AwgOptions _awg;
        private readonly AwgTemplate?[] _awgTemplates;
        private int _awgCounter;

        public WireGuardTunnel(string serverIp, int serverPort, string clientPrivKeyBase64, string serverPubKeyBase64, 
            string? pskBase64 = null, AwgOptions? awgOptions = null, IWireGuardLogger? logger = null)
        {
            if (!System.Security.Cryptography.ChaCha20Poly1305.IsSupported)
                throw new PlatformNotSupportedException("ChaCha20-Poly1305 is not supported on this platform.");

            awgOptions ??= new AwgOptions();
            awgOptions.Validate();
            _awgTemplates = awgOptions.ParseTemplates();
            _awg = awgOptions.Snapshot();

            Mtu = 1420 - _awg.S4;
            if (Mtu < 576)
                throw new ArgumentException("S4 is too large: the tunnel MTU would drop below 576.", nameof(awgOptions));

            _log = new WireGuardLog(logger, "WG.Tunnel");
            _lastInboundPacketTicks = Environment.TickCount64;
            _log.Debug($"Tunnel created for server {serverIp}:{serverPort} (MTU {Mtu}, rekey every {RekeyInterval.TotalSeconds}s).");

            // FIX: validate key material before any resource (socket) is created, so nothing leaks on bad input.
            _clientPrivateKey = DecodeKey(clientPrivKeyBase64, nameof(clientPrivKeyBase64));
            _clientPublicKey = DerivePublicKey(_clientPrivateKey);
            _serverPublicKey = DecodeKey(serverPubKeyBase64, nameof(serverPubKeyBase64));
            _presharedKey = string.IsNullOrEmpty(pskBase64) ? new byte[32] : DecodeKey(pskBase64, nameof(pskBase64));

            // Precompute protocol MAC and cookie derivation keys.
            _outboundMac1Key = Blake2s(Concat(LabelMac1, _serverPublicKey));
            _inboundMac1Key = Blake2s(Concat(LabelMac1, _clientPublicKey));
            _cookieKey = Blake2s(Concat(LabelCookie, _serverPublicKey));

            // FIX: use the endpoint's address family (was IPv4-only, so IPv6 servers failed in Connect).
            var endpoint = new IPEndPoint(IPAddress.Parse(serverIp), serverPort);
            _udp = new UdpClient(endpoint.AddressFamily);
            try
            {
                // FIX: enlarge the UDP socket buffers. The whole tunnel (bulk video data, TCP ACKs, handshakes) flows
                // through this single socket, and the default buffers are tiny: Windows gives UDP ~64 KB (~43 packets
                // of 1420 B). During a heavy download any hiccup in the single receive loop then makes the kernel
                // silently drop packets — including small ACK/handshake packets of unrelated connections, which is
                // exactly the "our segments are never acknowledged" pattern. 8 MB absorbs long scheduling bursts.
                try
                {
                    _udp.Client.ReceiveBufferSize = UdpSocketBufferSize;
                    _udp.Client.SendBufferSize = UdpSocketBufferSize;
                    _log.Debug($"UDP socket buffers set to {UdpSocketBufferSize >> 20} MiB.");
                }
                catch (SocketException ex)
                {
                    _log.Warning($"Could not enlarge UDP socket buffers: {ex.Message}.");
                }

                // FIX: on Windows an ICMP "port unreachable" otherwise surfaces as SocketException(ConnectionReset) from ReceiveAsync.
                if (OperatingSystem.IsWindows())
                {
                    try { _udp.Client.IOControl(-1744830452 /* SIO_UDP_CONNRESET */, new byte[] { 0 }, null); } catch { }
                }
                _udp.Connect(endpoint);
            }
            catch
            {
                _udp.Dispose();
                throw;
            }

            // Start background loops for receiving UDP packets and monitoring session rekeys.
            _udpReceiveTask = Task.Run(UdpReceiveLoopAsync);
            _rekeyMonitorTask = Task.Run(RekeyMonitorLoopAsync);
        }

        private static byte[] DecodeKey(string base64, string paramName)
        {
            byte[] key;
            try { key = Convert.FromBase64String(base64); }
            catch (FormatException ex) { throw new ArgumentException("Key is not valid base64.", paramName, ex); }
            if (key.Length != 32)
                throw new ArgumentException("A WireGuard key must be exactly 32 bytes.", paramName);
            return key;
        }

        public async Task HandshakeAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            long requestedAt = Environment.TickCount64;
            await _handshakeLock.WaitAsync(ct);
            try
            {
                // FIX: if another caller completed a handshake while we waited for the lock, don't run a redundant one.
                var existing = _currentSession;
                if (existing != null && existing.CreatedTicks >= requestedAt)
                    return;

                int timeouts = 0;
                int cookieRetries = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (await PerformSingleHandshakeAttemptAsync(ct) == HandshakeOutcome.Completed)
                        {
                            _log.Info($"Handshake completed (session #{HandshakeCount}).");
                            return;
                        }

                        // FIX: the server answered with a Cookie Reply: retry immediately with mac2 instead of waiting out the timeout.
                        _log.Warning("The WireGuard server replied with a cookie reply (it is under load); retrying with mac2.");
                        if (++cookieRetries > MaxCookieRetries)
                            throw new TimeoutException("The WireGuard server keeps replying with cookie replies.");
                    }
                    catch (TimeoutException) when (++timeouts < MaxHandshakeAttempts)
                    {
                        // Retry with a fresh ephemeral keypair and timestamp (and cookie if received).
                        _log.Warning($"Handshake attempt {timeouts} of {MaxHandshakeAttempts} timed out.");
                    }
                }
            }
            finally
            {
                _pendingHandshake = null;
                _handshakeLock.Release();
            }
        }

        private async Task<HandshakeOutcome> PerformSingleHandshakeAttemptAsync(CancellationToken ct)
        {
            byte[] chainingKey = Blake2s(Construction);
            byte[] hash = Blake2s(Concat(chainingKey, Identifier));
            hash = Blake2s(Concat(hash, _serverPublicKey));

            var ephPriv = new byte[32];
            RandomNumberGenerator.Fill(ephPriv);

            try
            {
                var ephPub = DerivePublicKey(ephPriv);

                uint localIndex = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue);

                byte[] packet = new byte[148];
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0, 4), _awg.H1); // Handshake Initiation
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), localIndex);
                ephPub.CopyTo(packet, 8);

                hash = Blake2s(Concat(hash, ephPub));
                chainingKey = Hkdf1(chainingKey, ephPub);

                byte[] sharedEs = X25519(ephPriv, _serverPublicKey);
                (chainingKey, byte[] key1) = Hkdf2(chainingKey, sharedEs);

                byte[] encryptedStatic = EncryptChaCha20Poly1305(key1, 0, _clientPublicKey, hash);
                encryptedStatic.CopyTo(packet, 40);
                hash = Blake2s(Concat(hash, encryptedStatic));

                byte[] sharedSs = X25519(_clientPrivateKey, _serverPublicKey);
                (chainingKey, byte[] key2) = Hkdf2(chainingKey, sharedSs);

                byte[] encryptedTimestamp = EncryptChaCha20Poly1305(key2, 0, GetTai64N(), hash);
                encryptedTimestamp.CopyTo(packet, 88);
                hash = Blake2s(Concat(hash, encryptedTimestamp));

                byte[] mac1 = Blake2sKeyed(_outboundMac1Key, packet.AsSpan(0, 116).ToArray(), 16);
                mac1.CopyTo(packet, 116);

                // Attach mac2 if the peer previously issued a (still valid) Cookie Reply.
                byte[]? cookie = GetValidCookie();
                if (cookie is { Length: 16 })
                {
                    byte[] mac2 = Blake2sKeyed(cookie, packet.AsSpan(0, 132).ToArray(), 16);
                    mac2.CopyTo(packet, 132);
                }

                var pending = new PendingHandshake
                {
                    LocalIndex = localIndex,
                    EphPriv = ephPriv,
                    ChainingKey = chainingKey,
                    Hash = hash,
                    LastMac1 = mac1
                };
                _pendingHandshake = pending;

                await SendPreHandshakePacketsAsync(ct);

                await _udp.SendAsync(WithPrefix(_awg.S1, packet), ct);

                // Wait for a response within REKEY_TIMEOUT (5 seconds + up to 333 ms jitter, as in the reference implementation).
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(RekeyTimeoutMs + Random.Shared.Next(0, 334)));

                while (true)
                {
                    byte[] resp;
                    try
                    {
                        resp = await pending.Responses.Reader.ReadAsync(timeoutCts.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new TimeoutException("No valid handshake response received from the WireGuard server.");
                    }
                    catch (ChannelClosedException)
                    {
                        throw new ObjectDisposedException(nameof(WireGuardTunnel));
                    }

                    if (resp.Length == 64)
                        return HandshakeOutcome.CookieReceived;

                    // FIX: fully validate the response here; an invalid (forged/corrupted) one is ignored and we keep waiting.
                    if (TryProcessHandshakeResponse(pending, resp, out var session))
                    {
                        InstallSession(session!);

                        // FIX: per the spec the initiator confirms the new session to the responder right away
                        // (an empty keepalive when there is no data queued).
                        try { await SendIpPacketAsync(ReadOnlyMemory<byte>.Empty, ct); }
                        catch (Exception ex) when (ex is not OperationCanceledException) { }

                        return HandshakeOutcome.Completed;
                    }
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(ephPriv);
            }
        }

        private async Task SendPreHandshakePacketsAsync(CancellationToken ct)
        {
            try
            {
                uint now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                foreach (var t in _awgTemplates)
                {
                    if (t == null) continue;
                    uint counter = unchecked((uint)Interlocked.Increment(ref _awgCounter));
                    await _udp.SendAsync(t.Build(counter, now), ct);
                }

                for (int i = 0; i < _awg.Jc; i++)
                {
                    byte[] junk = new byte[RandomNumberGenerator.GetInt32(_awg.Jmin, _awg.Jmax + 1)];
                    RandomNumberGenerator.Fill(junk);
                    await _udp.SendAsync(junk, ct);
                }
            }
            catch (SocketException ex)
            {
                _log.Debug($"Pre-handshake packet send failed (ignored): {ex.SocketErrorCode}");
            }
        }

        private bool TryProcessHandshakeResponse(PendingHandshake pending, byte[] resp, out WireGuardCryptoSession? session)
        {
            session = null;
            try
            {
                uint remoteIndex = BinaryPrimitives.ReadUInt32LittleEndian(resp.AsSpan(4, 4));
                byte[] serverEphPub = resp.AsSpan(12, 32).ToArray();
                byte[] encryptedNothing = resp.AsSpan(44, 16).ToArray();

                byte[] hash = Blake2s(Concat(pending.Hash, serverEphPub));
                byte[] chainingKey = Hkdf1(pending.ChainingKey, serverEphPub);

                byte[] sharedEe = X25519(pending.EphPriv, serverEphPub);
                chainingKey = Hkdf1(chainingKey, sharedEe);

                byte[] sharedSe = X25519(_clientPrivateKey, serverEphPub);
                chainingKey = Hkdf1(chainingKey, sharedSe);

                (chainingKey, byte[] tau, byte[] key3) = Hkdf3(chainingKey, _presharedKey);
                hash = Blake2s(Concat(hash, tau));

                DecryptChaCha20Poly1305(key3, 0, encryptedNothing, hash);

                (byte[] sendKey, byte[] recvKey) = Hkdf2(chainingKey, Array.Empty<byte>());

                session = new WireGuardCryptoSession
                {
                    LocalIndex = pending.LocalIndex,
                    RemoteIndex = remoteIndex,
                    SendKey = sendKey,
                    RecvKey = recvKey,
                    CreatedTicks = Environment.TickCount64
                };
                return true;
            }
            catch (CryptographicException) { return false; }
            catch (InvalidOperationException) { return false; }   // e.g. low-order / all-zero X25519 result
            catch (ArgumentException) { return false; }
        }

        private void InstallSession(WireGuardCryptoSession newSession)
        {
            uint? oldIndex = _currentSession?.LocalIndex;

            // Rotate sessions seamlessly so in-flight packets on the previous session can still be decrypted.
            _previousSession = _currentSession;
            _currentSession = newSession;

            int count = Interlocked.Increment(ref _handshakeCount);
            _log.Info($"Session #{count} installed (local index {newSession.LocalIndex}, remote index {newSession.RemoteIndex}).");
            if (oldIndex.HasValue)
            {
                // FIX: a throwing subscriber must not make an already successful handshake look like a failure.
                try { OnRekeyCompleted?.Invoke(oldIndex.Value, newSession.LocalIndex, count); }
                catch { }
            }
        }

        private byte[]? GetValidCookie()
        {
            var c = _cookie;
            if (c == null) return null;
            // FIX: a cookie is only valid for 2 minutes; a stale one only makes the server reject mac2.
            return Environment.TickCount64 - c.Ticks < CookieLifetimeMs ? c.Value : null;
        }

        public async Task SendIpPacketAsync(ReadOnlyMemory<byte> ipPacket, CancellationToken ct = default)
        {
            var session = _currentSession ?? throw new InvalidOperationException("Handshake has not been completed.");

            // Enforce REJECT_AFTER_TIME (180 seconds).
            if (Environment.TickCount64 - session.CreatedTicks >= RejectAfterTime.TotalMilliseconds)
            {
                throw new InvalidOperationException("The WireGuard keys have expired.");
            }

            // Enforce REJECT_AFTER_MESSAGES and atomically reserve a unique counter.
            if (!session.TryReserveSendCounter(out ulong counter))
            {
                throw new InvalidOperationException("The WireGuard session message limit has been reached.");
            }

            // FIX: pad to a multiple of 16, but never beyond the MTU (unless the packet itself is already larger).
            int paddedLen = (ipPacket.Length + 15) & ~15;
            paddedLen = Math.Min(paddedLen, Math.Max(ipPacket.Length, Mtu));
            byte[] padded = new byte[paddedLen];
            ipPacket.Span.CopyTo(padded);

            byte[] encrypted = EncryptChaCha20Poly1305(session.SendKey, counter, padded, Array.Empty<byte>());

            int s4 = _awg.S4;
            byte[] transportPacket = new byte[s4 + 16 + encrypted.Length];
            if (s4 > 0) RandomNumberGenerator.Fill(transportPacket.AsSpan(0, s4));

            BinaryPrimitives.WriteUInt32LittleEndian(transportPacket.AsSpan(s4, 4), _awg.H4); // Transport Data
            BinaryPrimitives.WriteUInt32LittleEndian(transportPacket.AsSpan(s4 + 4, 4), session.RemoteIndex);
            BinaryPrimitives.WriteUInt64LittleEndian(transportPacket.AsSpan(s4 + 8, 8), counter);
            encrypted.CopyTo(transportPacket, s4 + 16);

            await _udp.SendAsync(transportPacket, ct);
        }

        public ValueTask<byte[]> ReceiveIpPacketAsync(CancellationToken ct = default)
            => _incomingIpPackets.Reader.ReadAsync(ct);

        private async Task UdpReceiveLoopAsync()
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                UdpReceiveResult res;
                try
                {
                    res = await _udp.ReceiveAsync(_cts.Token);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException ex)
                {
                    // FIX: a socket error (e.g. ICMP port unreachable) must not kill the receive loop for good.
                    if (ex.SocketErrorCode == SocketError.ConnectionReset) continue;
                    try { await Task.Delay(100, _cts.Token); }
                    catch (OperationCanceledException) { break; }
                    continue;
                }

                try
                {
                    HandlePacket(res.Buffer);
                }
                catch
                {
                    // FIX: any malformed/unexpected packet is dropped; it must never terminate the loop.
                }
            }
        }

        private void HandlePacket(byte[] raw)
        {
            if (raw.Length < 4) return;

            Volatile.Write(ref _lastInboundPacketTicks, Environment.TickCount64);

            if (!TryClassify(raw, out var kind, out var buf)) return;   // trash / unknown

            if (kind == MsgKind.Response) // Handshake Response
            {
                uint receiverIdx = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(8, 4));
                var pending = _pendingHandshake;
                if (pending != null && pending.LocalIndex == receiverIdx && VerifyHandshakeResponseMac1(buf))
                {
                    // Full validation happens in the handshake task.
                    pending.Responses.Writer.TryWrite(buf);
                }
            }
            else if (kind == MsgKind.Cookie) // Cookie Reply
            {
                uint receiverIdx = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(4, 4));
                var pending = _pendingHandshake;
                if (pending != null && pending.LocalIndex == receiverIdx)
                {
                    try
                    {
                        byte[] nonce24 = buf.AsSpan(8, 24).ToArray();
                        byte[] encryptedCookie = buf.AsSpan(32, 32).ToArray();
                        byte[] cookie = DecryptXChaCha20Poly1305(_cookieKey, nonce24, encryptedCookie, pending.LastMac1);
                        if (cookie.Length == 16)
                        {
                            _cookie = new CookieInfo(cookie, Environment.TickCount64);
                            // Wake the handshake task so it retries immediately with mac2.
                            pending.Responses.Writer.TryWrite(buf);
                        }
                    }
                    catch (CryptographicException)
                    {
                        // Ignore malformed or unauthenticated cookie replies.
                    }
                }
            }
            else if (kind == MsgKind.Transport) // Transport Data
            {
                uint receiverIdx = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(4, 4));
                ulong counter = BinaryPrimitives.ReadUInt64LittleEndian(buf.AsSpan(8, 8));

                // Match current session first, then previous session for packets still in flight.
                WireGuardCryptoSession? session = null;
                var curr = _currentSession;
                var prev = _previousSession;
                if (curr != null && curr.LocalIndex == receiverIdx) session = curr;
                else if (prev != null && prev.LocalIndex == receiverIdx) session = prev;

                if (session == null)
                {
                    // Diagnostic for the "remote peer did not acknowledge TCP packets" family of failures: the server
                    // switched to a session key we never installed (e.g. it initiated a rekey we ignore) and its ACKs
                    // are silently dropped here.
                    _log.WarningThrottled("unknownIndex", 10_000,
                        $"Transport data packet with unknown receiver index {receiverIdx} dropped; the server is using a session key we do not know.");
                    return;
                }
                if (Environment.TickCount64 - session.CreatedTicks >= RejectAfterTime.TotalMilliseconds)
                {
                    _log.WarningThrottled("expiredSession", 10_000, "Transport data packet from an expired session dropped (rekey is overdue).");
                    return;
                }

                // FIX: cheap read-only replay / too-old check before paying for decryption.
                if (session.IsPossibleReplay(counter))
                {
                    _log.DebugThrottled("replay", 10_000, $"Replayed or too-old transport packet dropped (counter {counter}).");
                    return;
                }

                byte[] plaintext;
                try
                {
                    // Authenticate and decrypt before updating the anti-replay window so forged packets cannot shift it.
                    plaintext = DecryptChaCha20Poly1305(session.RecvKey, counter, buf.AsSpan(16).ToArray(), Array.Empty<byte>());
                }
                catch (CryptographicException)
                {
                    // Ignore packets that fail authentication.
                    _log.DebugThrottled("authFail", 10_000, $"Transport data packet failed authentication (counter {counter}).");
                    return;
                }

                if (!session.TryAcceptRecvCounter(counter)) return;

                if (plaintext.Length > 0) // Ignore empty keepalive packets.
                {
                    if (!_incomingIpPackets.Writer.TryWrite(plaintext))
                    {
                        _log.WarningThrottled("inboundOverflow", 10_000,
                            "Inbound IP packet queue overflow: packet dropped (consumer too slow or burst too large). TCP inside the tunnel will retransmit, but throughput suffers.");
                    }
                }
            }
            else if (kind == MsgKind.Initiation) // Handshake Initiation (from the server)
            {
                // This client implements the initiator role only. When the server initiates a rekey, it switches to the
                // new session immediately after its Response, so every packet it sends (including TCP ACKs) becomes
                // undecryptable here until our own rekey completes. This is a prime suspect for "the remote peer did
                // not acknowledge receipt of TCP packets" stream failures; log it prominently.
                _log.WarningThrottled("serverInitiation", 30_000,
                    "Received Handshake Initiation from the server (server-initiated rekey); it is ignored by this client. " +
                    "Incoming server traffic may stall until our own rekey completes.");
            }
        }

        private bool VerifyHandshakeResponseMac1(byte[] responsePacket)
        {
            byte[] expectedMac1 = Blake2sKeyed(_inboundMac1Key, responsePacket.AsSpan(0, 60).ToArray(), 16);
            return CryptographicOperations.FixedTimeEquals(expectedMac1, responsePacket.AsSpan(60, 16));
        }

        private async Task RekeyMonitorLoopAsync()
        {
            long nextAttemptTicks = 0;
            try
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), _cts.Token);

                    try
                    {
                        var curr = _currentSession;
                        long now = Environment.TickCount64;

                        var inboundSilenceMs = now - Volatile.Read(ref _lastInboundPacketTicks);
                        if (inboundSilenceMs > 5_000)
                            _log.WarningThrottled("inboundBlackout", 10_000,
                                $"No inbound packets from the WireGuard server for {inboundSilenceMs / 1000} s — the UDP path is blackholed (server down, NAT rebinding or ISP UDP filtering). Outgoing packets keep being sent and will fail to be acknowledged.");
                        if (curr != null)
                        {
                            // Never let a misconfigured RekeyInterval exceed the point where the session would already be rejected.
                            double rekeyMs = Math.Min(RekeyInterval.TotalMilliseconds, Math.Max(1000, RejectAfterTime.TotalMilliseconds - 20_000));
                            bool due = now - curr.CreatedTicks >= rekeyMs || curr.NeedsRekeyBySendCount;

                            // FIX: back off after a failed rekey (REKEY_TIMEOUT + jitter) instead of re-initiating every second.
                            if (due && now >= nextAttemptTicks)
                            {
                                try
                                {
                                    await HandshakeAsync(_cts.Token);
                                    nextAttemptTicks = 0;
                                }
                                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                                {
                                    throw;
                                }
                                catch (Exception ex)
                                {
                                    // FIX: back off after a failed rekey (REKEY_TIMEOUT + jitter) instead of re-initiating every second.
                                    _log.Warning($"Rekey handshake failed: {ex.GetType().Name}: {ex.Message}");
                                    nextAttemptTicks = Environment.TickCount64 + RekeyTimeoutMs + Random.Shared.Next(0, 334);
                                }
                            }
                        }

                        // Expire previous session after REJECT_AFTER_TIME (180 seconds).
                        var prev = _previousSession;
                        if (prev != null && (now - prev.CreatedTicks >= RejectAfterTime.TotalMilliseconds))
                        {
                            _previousSession = null;
                        }
                    }
                    catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch
                    {
                        // Keep the background rekey monitor alive across transient failures.
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        public async ValueTask DisposeAsync()
        {
            // FIX: idempotent, and tolerant of the receive loop having been disposed under it.
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            _log.Debug("Tunnel disposed.");

            _cts.Cancel();
            _udp.Dispose();
            _pendingHandshake?.Responses.Writer.TryComplete();
            _incomingIpPackets.Writer.TryComplete();

            try { await Task.WhenAll(_udpReceiveTask, _rekeyMonitorTask); }
            catch { }

            _cts.Dispose();
        }

        #region Cryptographic helpers
        private static byte[] DerivePublicKey(byte[] privKey) => new X25519PrivateKeyParameters(privKey, 0).GeneratePublicKey().GetEncoded();

        private static byte[] X25519(byte[] privKey, byte[] pubKey)
        {
            var agreement = new X25519Agreement();
            agreement.Init(new X25519PrivateKeyParameters(privKey, 0));
            byte[] secret = new byte[32];
            agreement.CalculateAgreement(new X25519PublicKeyParameters(pubKey, 0), secret, 0);

            // FIX: explicitly reject an all-zero shared secret (low-order point), as the WireGuard spec requires.
            if (CryptographicOperations.FixedTimeEquals(secret, new byte[32]))
                throw new CryptographicException("X25519 produced an all-zero shared secret.");
            return secret;
        }

        private static byte[] EncryptChaCha20Poly1305(byte[] key, ulong counter, byte[] plaintext, byte[] aad)
        {
            byte[] nonce = new byte[12];
            BinaryPrimitives.WriteUInt64LittleEndian(nonce.AsSpan(4, 8), counter);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[16];
            using var chacha = new System.Security.Cryptography.ChaCha20Poly1305(key);
            chacha.Encrypt(nonce, plaintext, ciphertext, tag, aad);
            return Concat(ciphertext, tag);
        }

        private static byte[] DecryptChaCha20Poly1305(byte[] key, ulong counter, byte[] ciphertextWithTag, byte[] aad)
        {
            if (ciphertextWithTag.Length < 16)
                throw new CryptographicException("Ciphertext is too short.");

            byte[] nonce = new byte[12];
            BinaryPrimitives.WriteUInt64LittleEndian(nonce.AsSpan(4, 8), counter);
            int cipherLen = ciphertextWithTag.Length - 16;
            byte[] plaintext = new byte[cipherLen];
            using var chacha = new System.Security.Cryptography.ChaCha20Poly1305(key);
            chacha.Decrypt(nonce, ciphertextWithTag.AsSpan(0, cipherLen), ciphertextWithTag.AsSpan(cipherLen, 16), plaintext, aad);
            return plaintext;
        }

        private static byte[] DecryptXChaCha20Poly1305(byte[] key, byte[] nonce24, byte[] ciphertextWithTag, byte[] aad)
        {
            if (ciphertextWithTag.Length < 16)
                throw new CryptographicException("Ciphertext is too short.");

            // XChaCha20: derive a subkey with HChaCha20 from the first 16 nonce bytes, then use the last 8 bytes as a 96-bit nonce.
            byte[] subKey = HChaCha20(key, nonce24.AsSpan(0, 16));
            byte[] nonce12 = new byte[12];
            nonce24.AsSpan(16, 8).CopyTo(nonce12.AsSpan(4, 8));

            // FIX: the previous BouncyCastle code never fed the 16-byte tag to the decryptor (so every cookie reply failed) and threw
            // InvalidCipherTextException, which the caller did not catch. The built-in implementation throws CryptographicException
            // for a bad tag and takes the tag separately.
            int cipherLen = ciphertextWithTag.Length - 16;
            byte[] plaintext = new byte[cipherLen];
            using var chacha = new System.Security.Cryptography.ChaCha20Poly1305(subKey);
            chacha.Decrypt(nonce12, ciphertextWithTag.AsSpan(0, cipherLen), ciphertextWithTag.AsSpan(cipherLen, 16), plaintext, aad);
            return plaintext;
        }

        private static byte[] HChaCha20(byte[] key, ReadOnlySpan<byte> nonce16)
        {
            // Quarter-round helper for HChaCha20 key derivation (RFC / WireGuard cookie specification).
            static void QuarterRound(uint[] s, int a, int b, int c, int d)
            {
                s[a] += s[b]; s[d] = BitOperations.RotateLeft(s[d] ^ s[a], 16);
                s[c] += s[d]; s[b] = BitOperations.RotateLeft(s[b] ^ s[c], 12);
                s[a] += s[b]; s[d] = BitOperations.RotateLeft(s[d] ^ s[a], 8);
                s[c] += s[d]; s[b] = BitOperations.RotateLeft(s[b] ^ s[c], 7);
            }

            uint[] state = new uint[16];
            state[0] = 0x61707865;
            state[1] = 0x3320646e;
            state[2] = 0x79622d32;
            state[3] = 0x6b206574;

            for (int i = 0; i < 8; i++)
                state[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4, 4));

            for (int i = 0; i < 4; i++)
                state[12 + i] = BinaryPrimitives.ReadUInt32LittleEndian(nonce16.Slice(i * 4, 4));

            for (int round = 0; round < 10; round++)
            {
                QuarterRound(state, 0, 4, 8, 12);
                QuarterRound(state, 1, 5, 9, 13);
                QuarterRound(state, 2, 6, 10, 14);
                QuarterRound(state, 3, 7, 11, 15);

                QuarterRound(state, 0, 5, 10, 15);
                QuarterRound(state, 1, 6, 11, 12);
                QuarterRound(state, 2, 7, 8, 13);
                QuarterRound(state, 3, 4, 9, 14);
            }

            byte[] outKey = new byte[32];
            for (int i = 0; i < 4; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(outKey.AsSpan(i * 4, 4), state[i]);
            for (int i = 0; i < 4; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(outKey.AsSpan(16 + i * 4, 4), state[12 + i]);

            return outKey;
        }

        private static byte[] Blake2s(byte[] data, int outLen = 32)
        {
            var digest = new Blake2sDigest(outLen * 8);
            digest.BlockUpdate(data, 0, data.Length);
            byte[] res = new byte[outLen];
            digest.DoFinal(res, 0);
            return res;
        }

        private static byte[] Blake2sKeyed(byte[] key, byte[] data, int outLen = 32)
        {
            var digest = new Blake2sDigest(key, outLen, null, null);
            digest.BlockUpdate(data, 0, data.Length);
            byte[] res = new byte[outLen];
            digest.DoFinal(res, 0);
            return res;
        }

        private static byte[] HmacBlake2s(byte[] key, byte[] data)
        {
            var hmac = new HMac(new Blake2sDigest(256));
            hmac.Init(new KeyParameter(key));
            hmac.BlockUpdate(data, 0, data.Length);
            byte[] res = new byte[32];
            hmac.DoFinal(res, 0);
            return res;
        }

        private static byte[] Hkdf1(byte[] chainingKey, byte[] input)
        {
            byte[] temp = HmacBlake2s(chainingKey, input);
            return HmacBlake2s(temp, new byte[] { 0x01 });
        }

        private static (byte[], byte[]) Hkdf2(byte[] chainingKey, byte[] input)
        {
            byte[] temp = HmacBlake2s(chainingKey, input);
            byte[] out1 = HmacBlake2s(temp, new byte[] { 0x01 });
            byte[] out2 = HmacBlake2s(temp, Concat(out1, new byte[] { 0x02 }));
            return (out1, out2);
        }

        private static (byte[], byte[], byte[]) Hkdf3(byte[] chainingKey, byte[] input)
        {
            byte[] temp = HmacBlake2s(chainingKey, input);
            byte[] out1 = HmacBlake2s(temp, new byte[] { 0x01 });
            byte[] out2 = HmacBlake2s(temp, Concat(out1, new byte[] { 0x02 }));
            byte[] out3 = HmacBlake2s(temp, Concat(out2, new byte[] { 0x03 }));
            return (out1, out2, out3);
        }

        /// <summary>
        /// FIX: timestamps are now strictly increasing for this tunnel instance (the server rejects an initiation whose
        /// TAI64N is not greater than the last accepted one, e.g. after a clock step back or two attempts in the same tick).
        /// Only called while holding the handshake lock.
        /// </summary>
        private byte[] GetTai64N()
        {
            long unixTicks = DateTimeOffset.UtcNow.Ticks - DateTimeOffset.UnixEpoch.Ticks;
            if (unixTicks <= _lastTimestampTicks)
                unixTicks = _lastTimestampTicks + 1;
            _lastTimestampTicks = unixTicks;

            ulong seconds = (ulong)(unixTicks / TimeSpan.TicksPerSecond) + 4611686018427387914UL;
            uint nanos = (uint)(unixTicks % TimeSpan.TicksPerSecond) * 100;
            byte[] res = new byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(res.AsSpan(0, 8), seconds);
            BinaryPrimitives.WriteUInt32BigEndian(res.AsSpan(8, 4), nanos);
            return res;
        }

        private static byte[] Concat(byte[] a, byte[] b)
        {
            byte[] res = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, res, 0, a.Length);
            Buffer.BlockCopy(b, 0, res, a.Length, b.Length);
            return res;
        }
        #endregion

        #region Awg helpers
        private enum MsgKind { Unknown, Initiation, Response, Cookie, Transport }

        private static byte[] WithPrefix(int s, byte[] msg)
        {
            if (s == 0) return msg;
            byte[] r = new byte[s + msg.Length];
            RandomNumberGenerator.Fill(r.AsSpan(0, s));
            msg.CopyTo(r, s);
            return r;
        }

        private static byte[] Strip(byte[] raw, int s) => s == 0 ? raw : raw.AsSpan(s).ToArray();

        private static bool Is(byte[] raw, int s, int size, bool exact, uint h)
            => (exact ? raw.Length == s + size : raw.Length >= s + size)
               && BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(s, 4)) == h;

        private bool TryClassify(byte[] raw, out MsgKind kind, out byte[] msg)
        {
            var o = _awg;
            if (Is(raw, o.S2, 92, true, o.H2)) { kind = MsgKind.Response; msg = Strip(raw, o.S2); return true; }
            if (Is(raw, o.S3, 64, true, o.H3)) { kind = MsgKind.Cookie; msg = Strip(raw, o.S3); return true; }
            if (Is(raw, o.S1, 148, true, o.H1)) { kind = MsgKind.Initiation; msg = Strip(raw, o.S1); return true; }
            if (Is(raw, o.S4, 32, false, o.H4)) { kind = MsgKind.Transport; msg = Strip(raw, o.S4); return true; }
            kind = MsgKind.Unknown; msg = raw; return false;
        }
        #endregion
    }
}
