using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace ProxyMapService.Proxy.WireGuard
{
    public class WireGuardTunnel : IAsyncDisposable
    {
        private sealed class CryptoSession
        {
            public required uint LocalIndex { get; init; }
            public required uint RemoteIndex { get; init; }
            public required byte[] SendKey { get; init; }
            public required byte[] RecvKey { get; init; }
            public required long CreatedTicks { get; init; }
            public ulong SendCounter;
        }

        private sealed class PendingHandshake
        {
            public required uint LocalIndex { get; init; }
            public required byte[] EphPriv { get; init; }
            public required byte[] ChainingKey { get; init; }
            public required byte[] Hash { get; init; }
            public TaskCompletionSource<byte[]> ResponseTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private readonly UdpClient _udp;
        private readonly byte[] _clientPrivateKey;
        private readonly byte[] _clientPublicKey;
        private readonly byte[] _serverPublicKey;
        private readonly byte[] _presharedKey;

        private volatile CryptoSession? _currentSession;
        private volatile CryptoSession? _previousSession;
        private volatile PendingHandshake? _pendingHandshake;

        private readonly Channel<byte[]> _incomingIpPackets = Channel.CreateUnbounded<byte[]>();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _udpReceiveTask;
        private readonly Task _rekeyMonitorTask;
        private readonly SemaphoreSlim _handshakeLock = new(1, 1);

        private static readonly byte[] Construction = Encoding.ASCII.GetBytes("Noise_IKpsk2_25519_ChaChaPoly_BLAKE2s");
        private static readonly byte[] Identifier = Encoding.ASCII.GetBytes("WireGuard v1 zx2c4 Jason@zx2c4.com");
        private static readonly byte[] LabelMac1 = Encoding.ASCII.GetBytes("mac1----");

        public TimeSpan RejectAfterTime { get; set; } = TimeSpan.FromSeconds(180);

        // Configurable rekey interval (120 seconds by default, as specified by WireGuard).
        public TimeSpan RekeyInterval { get; set; } = TimeSpan.FromSeconds(120);

        // Successful handshake counter and event for logging.
        public int HandshakeCount => _handshakeCount;
        private int _handshakeCount;
        public event Action<uint, uint, int>? OnRekeyCompleted; // (OldLocalIndex, NewLocalIndex, HandshakeNumber)

        public WireGuardTunnel(string serverIp, int serverPort, string clientPrivKeyBase64, string serverPubKeyBase64, string? pskBase64 = null)
        {
            _udp = new UdpClient();
            _udp.Connect(new IPEndPoint(IPAddress.Parse(serverIp), serverPort));

            _clientPrivateKey = Convert.FromBase64String(clientPrivKeyBase64);
            _clientPublicKey = DerivePublicKey(_clientPrivateKey);
            _serverPublicKey = Convert.FromBase64String(serverPubKeyBase64);
            _presharedKey = string.IsNullOrEmpty(pskBase64) ? new byte[32] : Convert.FromBase64String(pskBase64);

            // Start a single background loop for receiving UDP packets and monitoring rekeys.
            _udpReceiveTask = Task.Run(UdpReceiveLoopAsync);
            _rekeyMonitorTask = Task.Run(RekeyMonitorLoopAsync);
        }

        public async Task HandshakeAsync(CancellationToken ct = default)
        {
            await _handshakeLock.WaitAsync(ct);
            try
            {
                // Attempt the handshake up to 3 times, with a 5-second timeout for each attempt, as specified by REKEY_TIMEOUT.
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        await PerformSingleHandshakeAttemptAsync(ct);
                        return;
                    }
                    catch (TimeoutException) when (attempt < 3)
                    {
                        // Retry with a new ephemeral key and timestamp.
                    }
                }
                throw new TimeoutException("Failed to complete the handshake with the WireGuard server after 3 attempts.");
            }
            finally
            {
                _pendingHandshake = null;
                _handshakeLock.Release();
            }
        }

        private async Task PerformSingleHandshakeAttemptAsync(CancellationToken ct)
        {
            byte[] chainingKey = Blake2s(Construction);
            byte[] hash = Blake2s(Concat(chainingKey, Identifier));
            hash = Blake2s(Concat(hash, _serverPublicKey));

            var ephPriv = new byte[32];
            RandomNumberGenerator.Fill(ephPriv);
            var ephPub = DerivePublicKey(ephPriv);

            uint localIndex = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue);

            byte[] packet = new byte[148];
            packet[0] = 1; // Handshake Initiation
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

            byte[] mac1Key = Blake2s(Concat(LabelMac1, _serverPublicKey));
            byte[] mac1 = Blake2sKeyed(mac1Key, packet.AsSpan(0, 116).ToArray(), 16);
            mac1.CopyTo(packet, 116);

            var pending = new PendingHandshake
            {
                LocalIndex = localIndex,
                EphPriv = ephPriv,
                ChainingKey = chainingKey,
                Hash = hash
            };
            _pendingHandshake = pending;

            await _udp.SendAsync(packet, ct);

            // Wait for a response within REKEY_TIMEOUT (5 seconds).
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

            byte[] resp;
            try
            {
                resp = await pending.ResponseTcs.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException();
            }

            uint remoteIndex = BinaryPrimitives.ReadUInt32LittleEndian(resp.AsSpan(4, 4));
            byte[] serverEphPub = resp.AsSpan(12, 32).ToArray();
            byte[] encryptedNothing = resp.AsSpan(44, 16).ToArray();

            hash = Blake2s(Concat(pending.Hash, serverEphPub));
            chainingKey = Hkdf1(pending.ChainingKey, serverEphPub);

            byte[] sharedEe = X25519(pending.EphPriv, serverEphPub);
            chainingKey = Hkdf1(chainingKey, sharedEe);

            byte[] sharedSe = X25519(_clientPrivateKey, serverEphPub);
            chainingKey = Hkdf1(chainingKey, sharedSe);

            (chainingKey, byte[] tau, byte[] key3) = Hkdf3(chainingKey, _presharedKey);
            hash = Blake2s(Concat(hash, tau));

            DecryptChaCha20Poly1305(key3, 0, encryptedNothing, hash);

            (byte[] sendKey, byte[] recvKey) = Hkdf2(chainingKey, Array.Empty<byte>());

            uint? oldIndex = _currentSession?.LocalIndex;

            // Switch sessions seamlessly: the current session becomes the previous one, and the new session becomes the current one.
            _previousSession = _currentSession;
            _currentSession = new CryptoSession
            {
                LocalIndex = localIndex,
                RemoteIndex = remoteIndex,
                SendKey = sendKey,
                RecvKey = recvKey,
                CreatedTicks = Environment.TickCount64
            };

            int count = Interlocked.Increment(ref _handshakeCount);
            if (oldIndex.HasValue)
            {
                OnRekeyCompleted?.Invoke(oldIndex.Value, localIndex, count);
            }
        }

        public async Task SendIpPacketAsync(ReadOnlyMemory<byte> ipPacket, CancellationToken ct = default)
        {
            var session = _currentSession ?? throw new InvalidOperationException("Handshake has not been completed.");

            // Check RejectAfterTime (REJECT_AFTER_TIME = 180 seconds).
            if (Environment.TickCount64 - session.CreatedTicks >= RejectAfterTime.TotalMilliseconds)
            {
                throw new InvalidOperationException("The WireGuard keys have expired.");
            }

            int paddedLen = (ipPacket.Length + 15) & ~15;
            byte[] padded = new byte[paddedLen];
            ipPacket.Span.CopyTo(padded);

            ulong counter = Interlocked.Increment(ref session.SendCounter) - 1;
            byte[] encrypted = EncryptChaCha20Poly1305(session.SendKey, counter, padded, Array.Empty<byte>());

            byte[] transportPacket = new byte[16 + encrypted.Length];
            transportPacket[0] = 4; // Transport Data
            BinaryPrimitives.WriteUInt32LittleEndian(transportPacket.AsSpan(4, 4), session.RemoteIndex);
            BinaryPrimitives.WriteUInt64LittleEndian(transportPacket.AsSpan(8, 8), counter);
            encrypted.CopyTo(transportPacket, 16);

            await _udp.SendAsync(transportPacket, ct);
        }

        public ValueTask<byte[]> ReceiveIpPacketAsync(CancellationToken ct = default)
            => _incomingIpPackets.Reader.ReadAsync(ct);

        private async Task UdpReceiveLoopAsync()
        {
            try
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    var res = await _udp.ReceiveAsync(_cts.Token);
                    byte[] buf = res.Buffer;
                    if (buf.Length < 4) continue;

                    byte msgType = buf[0];

                    if (msgType == 2 && buf.Length >= 92) // Handshake Response
                    {
                        uint receiverIdx = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(8, 4));
                        var pending = _pendingHandshake;
                        if (pending != null && pending.LocalIndex == receiverIdx)
                        {
                            pending.ResponseTcs.TrySetResult(buf);
                        }
                    }
                    else if (msgType == 4 && buf.Length >= 32) // Transport Data
                    {
                        uint receiverIdx = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(4, 4));
                        ulong counter = BinaryPrimitives.ReadUInt64LittleEndian(buf.AsSpan(8, 8));
                        // Find the session by index (check the current session first, then the previous one for packets still in transit).
                        CryptoSession? session = null;
                        var curr = _currentSession;
                        var prev = _previousSession;
                        if (curr != null && curr.LocalIndex == receiverIdx) session = curr;
                        else if (prev != null && prev.LocalIndex == receiverIdx) session = prev;
                        if (session == null) continue;
                        if (Environment.TickCount64 - session.CreatedTicks >= 180_000) continue;
                        try
                        {
                            byte[] plaintext = DecryptChaCha20Poly1305(session.RecvKey, counter, buf.AsSpan(16).ToArray(), Array.Empty<byte>());
                            if (plaintext.Length > 0) // Ignore empty keepalive packets.
                            {
                                _incomingIpPackets.Writer.TryWrite(plaintext);
                            }
                        }
                        catch (CryptographicException)
                        {
                            // Ignore packets with an invalid authentication tag.
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        private async Task RekeyMonitorLoopAsync()
        {
            try
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), _cts.Token);

                    var curr = _currentSession;
                    if (curr != null)
                    {
                        long ageMs = Environment.TickCount64 - curr.CreatedTicks;
                        // If the session is older than RekeyInterval (REKEY_AFTER_TIME = 120 seconds), rekey in the background.
                        if (ageMs >= RekeyInterval.TotalMilliseconds)
                        {
                            await HandshakeAsync(_cts.Token);
                        }
                    }

                    // Clear the previous session if it is older than 180 seconds (REJECT_AFTER_TIME).
                    var prev = _previousSession;
                    if (prev != null && (Environment.TickCount64 - prev.CreatedTicks >= 180_000))
                    {
                        _previousSession = null;
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _udp.Dispose();
            _incomingIpPackets.Writer.TryComplete();
            await Task.WhenAll(_udpReceiveTask, _rekeyMonitorTask);
        }

        #region Cryptographic helpers (unchanged)
        private static byte[] DerivePublicKey(byte[] privKey) => new X25519PrivateKeyParameters(privKey, 0).GeneratePublicKey().GetEncoded();

        private static byte[] X25519(byte[] privKey, byte[] pubKey)
        {
            var agreement = new X25519Agreement();
            agreement.Init(new X25519PrivateKeyParameters(privKey, 0));
            byte[] secret = new byte[32];
            agreement.CalculateAgreement(new X25519PublicKeyParameters(pubKey, 0), secret, 0);
            return secret;
        }

        private static byte[] EncryptChaCha20Poly1305(byte[] key, ulong counter, byte[] plaintext, byte[] aad)
        {
            byte[] nonce = new byte[12];
            BinaryPrimitives.WriteUInt64LittleEndian(nonce.AsSpan(4, 8), counter);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[16];
            using var chacha = new ChaCha20Poly1305(key);
            chacha.Encrypt(nonce, plaintext, ciphertext, tag, aad);
            return Concat(ciphertext, tag);
        }
        
        private static byte[] DecryptChaCha20Poly1305(byte[] key, ulong counter, byte[] ciphertextWithTag, byte[] aad)
        {
            byte[] nonce = new byte[12];
            BinaryPrimitives.WriteUInt64LittleEndian(nonce.AsSpan(4, 8), counter);
            int cipherLen = ciphertextWithTag.Length - 16;
            byte[] plaintext = new byte[cipherLen];
            using var chacha = new ChaCha20Poly1305(key);
            chacha.Decrypt(nonce, ciphertextWithTag.AsSpan(0, cipherLen), ciphertextWithTag.AsSpan(cipherLen, 16), plaintext, aad);
            return plaintext;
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
        
        private static byte[] GetTai64N()
        {
            var now = DateTimeOffset.UtcNow;
            ulong seconds = (ulong)now.ToUnixTimeSeconds() + 4611686018427387914UL;
            uint nanos = (uint)(now.Ticks % TimeSpan.TicksPerSecond) * 100;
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
    }
}