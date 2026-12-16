using ProxyMapService.Proxy.Sessions;

namespace ProxyMapService.Proxy.WireGuard
{
    internal sealed class WireGuardCryptoSession
    {
        private const ulong RejectAfterMessages = ulong.MaxValue - (1UL << 13);
        private const ulong ReplayWindowSize = 64;

        public required uint LocalIndex { get; init; }
        public required uint RemoteIndex { get; init; }
        public required byte[] SendKey { get; init; }
        public required byte[] RecvKey { get; init; }
        public required long CreatedTicks { get; init; }

        private long _sendCounter = -1;
        private readonly object _replayLock = new();
        private bool _replayInitialized;
        private ulong _replayMaxCounter;
        private ulong _replayBitmap;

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

        public bool TryAcceptRecvCounter(ulong counter)
        {
            if (counter >= RejectAfterMessages)
                return false;

            lock (_replayLock)
            {
                if (!_replayInitialized)
                {
                    _replayInitialized = true;
                    _replayMaxCounter = counter;
                    _replayBitmap = 1UL;
                    return true;
                }

                if (counter > _replayMaxCounter)
                {
                    ulong shift = counter - _replayMaxCounter;
                    if (shift >= ReplayWindowSize)
                    {
                        _replayBitmap = 1UL;
                    }
                    else
                    {
                        _replayBitmap = (_replayBitmap << (int)shift) | 1UL;
                    }
                    _replayMaxCounter = counter;
                    return true;
                }

                ulong diff = _replayMaxCounter - counter;
                if (diff >= ReplayWindowSize)
                {
                    // Packet too old, outside the window
                    return false;
                }

                ulong bitMask = 1UL << (int)diff;
                if ((_replayBitmap & bitMask) != 0)
                {
                    // Replay of an already received packet
                    return false;
                }

                _replayBitmap |= bitMask;
                return true;
            }
        }
    }
}
