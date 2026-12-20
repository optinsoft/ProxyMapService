using System.Net;
using System.Net.Sockets;

namespace ProxyMapService.Proxy.DnsResolver
{
    public sealed class DnsCacheEntry
    {
        private sealed class IpState
        {
            public required IPAddress Address { get; init; }
            public long FailedUntilTicks; // 0 = healthy, > 0 = time in ticks until which an IP is considered "unsuccessful"
        }

        private readonly IpState[] _items;
        private int _roundRobinIndex = -1;
        public DateTime ExpiresAt { get; private set; }

        public TimeSpan DefaultPenalty { get; set; } = TimeSpan.FromSeconds(60);

        public DnsCacheEntry(IEnumerable<IPAddress> addresses, DateTime expiresAt)
        {
            _items = addresses.Select(ip => new IpState { Address = ip }).ToArray();
            ExpiresAt = expiresAt;
        }

        /// <summary>
        /// Extends the cache entry lifetime (used to serve a stale entry while
        /// the DNS lookup keeps failing — stale-if-error).
        /// </summary>
        public void Extend(DateTime utcExpiresAt)
        {
            if (utcExpiresAt > ExpiresAt)
            {
                ExpiresAt = utcExpiresAt;
            }
        }

        /// <summary>
        /// Returns the next IP using a round-robin algorithm, prioritizing healthy addresses.
        /// </summary>
        public IPAddress GetNextIp(bool ipv4First)
        {
            if (_items.Length == 1)
                return _items[0].Address;

            long now = Environment.TickCount64;
            uint startIdx = (uint)Interlocked.Increment(ref _roundRobinIndex);

            if (ipv4First)
            {
                // 1. Healthy IPv4 addresses (using Round-Robin)
                var healthyV4 = FindNext(startIdx, now, onlyHealthy: true, AddressFamily.InterNetwork);
                if (healthyV4 != null) return healthyV4;

                // 2. Healthy IPv6 (if no healthy IPv4 are available)
                var healthyV6 = FindNext(startIdx, now, onlyHealthy: true, AddressFamily.InterNetworkV6);
                if (healthyV6 != null) return healthyV6;

                // 3. Fallback: failed IPv4 addresses (if all addresses are marked as failed)
                var failedV4 = FindNext(startIdx, now, onlyHealthy: false, AddressFamily.InterNetwork);
                if (failedV4 != null) return failedV4;

                // 4. Fallback: faulty IPv6
                return _items[startIdx % _items.Length].Address;
            }

            // Standard mode without address family priority:
            // 1. Any healthy IP (IPv4 or IPv6)
            var anyHealthy = FindNext(startIdx, now, onlyHealthy: true, familyFilter: null);
            if (anyHealthy != null) return anyHealthy;

            // 2. Round-robin fallback to any IP
            return _items[startIdx % _items.Length].Address;
        }

        private IPAddress? FindNext(uint startIdx, long now, bool onlyHealthy, AddressFamily? familyFilter)
        {
            for (int i = 0; i < _items.Length; i++)
            {
                var item = _items[(startIdx + i) % _items.Length];

                if (familyFilter.HasValue && item.Address.AddressFamily != familyFilter.Value)
                    continue;

                if (onlyHealthy && Volatile.Read(ref item.FailedUntilTicks) > now)
                    continue;

                return item.Address;
            }

            return null;
        }

        /// <summary>
        /// Marks an IP as unsuccessful for a specified duration (e.g., 60 seconds).
        /// </summary>
        public void ReportFailure(IPAddress ip, TimeSpan? penalty = null)
        {
            long until = Environment.TickCount64 + (long)(penalty ?? DefaultPenalty).TotalMilliseconds;
            foreach (var item in _items)
            {
                if (item.Address.Equals(ip))
                {
                    Volatile.Write(ref item.FailedUntilTicks, until);
                    break;
                }
            }
        }

        /// <summary>
        /// Removes the "failed IP" flag upon a successful connection.
        /// </summary>
        public void ReportSuccess(IPAddress ip)
        {
            foreach (var item in _items)
            {
                if (item.Address.Equals(ip))
                {
                    Volatile.Write(ref item.FailedUntilTicks, 0);
                    break;
                }
            }
        }
    }
}
