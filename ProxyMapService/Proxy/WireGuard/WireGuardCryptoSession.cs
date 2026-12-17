namespace ProxyMapService.Proxy.WireGuard
{
    internal sealed class WireGuardCryptoSession
    {
        private const ulong RejectAfterMessages = ulong.MaxValue - (1UL << 13);

        // FIX: WireGuard's REKEY_AFTER_MESSAGES (2^60). Exposed through NeedsRekeyBySendCount.
        private const ulong RekeyAfterMessages = 1UL << 60;

        // FIX: the replay window was 64 bits. WireGuard uses 8192 bits (8128 usable, RFC 6479 style),
        // because the peer encrypts on multiple cores and packets are routinely reordered by far more than 64 counters.
        private const int BlockCount = 128;                                   // 128 * 64 = 8192 bits (power of two)
        private const ulong WindowSize = (ulong)BlockCount * 64 - 64;         // 8128 usable bits

        public required uint LocalIndex { get; init; }
        public required uint RemoteIndex { get; init; }
        public required byte[] SendKey { get; init; }
        public required byte[] RecvKey { get; init; }
        public required long CreatedTicks { get; init; }

        private long _sendCounter = -1;
        private readonly object _replayLock = new();
        private readonly ulong[] _replayBits = new ulong[BlockCount];
        private ulong _replayLast;

        /// <summary>True once the send counter reached REKEY_AFTER_MESSAGES.</summary>
        public bool NeedsRekeyBySendCount => (ulong)(Interlocked.Read(ref _sendCounter) + 1) >= RekeyAfterMessages;

        public bool TryReserveSendCounter(out ulong counter)
        {
            while (true)
            {
                long current = Interlocked.Read(ref _sendCounter);
                ulong next = (ulong)(current + 1);
                if (next >= RejectAfterMessages)
                {
                    counter = 0;
                    return false;
                }
                if (Interlocked.CompareExchange(ref _sendCounter, (long)next, current) == current)
                {
                    counter = next;
                    return true;
                }
            }
        }

        /// <summary>
        /// FIX: read-only pre-check so obvious replays / too-old packets are dropped before paying for AEAD decryption.
        /// It never modifies the window; the authoritative check-and-set is TryAcceptRecvCounter (after authentication).
        /// </summary>
        public bool IsPossibleReplay(ulong counter)
        {
            if (counter >= RejectAfterMessages)
                return true;

            lock (_replayLock)
            {
                if (counter + WindowSize < _replayLast)
                    return true;
                if (counter > _replayLast)
                    return false;

                ulong word = _replayBits[(counter >> 6) & (BlockCount - 1)];
                return (word & (1UL << (int)(counter & 63))) != 0;
            }
        }

        public bool TryAcceptRecvCounter(ulong counter)
        {
            if (counter >= RejectAfterMessages)
                return false;

            lock (_replayLock)
            {
                // Too old: outside the window.
                if (counter + WindowSize < _replayLast)
                    return false;

                ulong index = counter >> 6;

                if (counter > _replayLast)
                {
                    // Window moves forward: clear the blocks that are newly entering it.
                    ulong current = _replayLast >> 6;
                    ulong top = Math.Min(index - current, (ulong)BlockCount);
                    for (ulong i = 1; i <= top; i++)
                        _replayBits[(current + i) & (BlockCount - 1)] = 0;
                    _replayLast = counter;
                }

                ulong bit = 1UL << (int)(counter & 63);
                ref ulong word = ref _replayBits[index & (BlockCount - 1)];
                if ((word & bit) != 0)
                    return false; // replay of an already received packet

                word |= bit;
                return true;
            }
        }
    }
}
