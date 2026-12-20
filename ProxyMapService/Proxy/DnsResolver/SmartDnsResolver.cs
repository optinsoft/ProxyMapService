using System.Collections.Concurrent;
using System.Net;

namespace ProxyMapService.Proxy.DnsResolver
{
    /// <summary>
    /// A universal DNS resolver featuring TTL caching, round-robin, and passive IP health checks.
    /// </summary>
    public sealed class SmartDnsResolver
    {
        private readonly ConcurrentDictionary<string, DnsCacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);

        public async Task<DnsCacheEntry> ResolveAsync(
            string hostname,
            IDnsProvider provider,
            bool includeIpv6 = true,
            bool ipv4First = true,
            int minCacheTtlSeconds = 30,
            int maxCacheTtlSeconds = 600,
            CancellationToken ct = default)
        {
            if (IPAddress.TryParse(hostname, out var parsedIp))
            { 
                return new DnsCacheEntry(new[] { parsedIp }, DateTime.MaxValue); 
            }

            string cacheKey = $"{provider.ProviderId}:{includeIpv6}:{hostname}";
            if (_cache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > DateTime.UtcNow)
            { 
                return cached;
            }

            var minTtl = TimeSpan.FromSeconds(minCacheTtlSeconds);
            var maxTtl = TimeSpan.FromSeconds(maxCacheTtlSeconds);

            try
            {
                var (addresses, rawTtl) = await provider.LookupAsync(hostname, includeIpv6, ipv4First, ct);

                var clampedTtl = rawTtl < minTtl ? minTtl : (rawTtl > maxTtl ? maxTtl : rawTtl);

                var entry = new DnsCacheEntry(addresses, DateTime.UtcNow.Add(clampedTtl));
                _cache[cacheKey] = entry;
                return entry;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // The caller aborted — not a DNS failure, do not serve a stale entry.
            }
            catch (Exception)
            {
                // The DNS lookup failed (e.g., the tunnel to the DNS server is down).
                // Serve the stale cache entry, if any, instead of failing the connection,
                // and extend its lifetime briefly so that the failing DNS server is not
                // hammered by every new connection. The stale entry is re-validated once
                // the extension expires (i.e., as soon as DNS is reachable again).
                if (_cache.TryGetValue(cacheKey, out var stale))
                {
                    stale.Extend(DateTime.UtcNow.Add(minTtl));
                    return stale;
                }

                throw;
            }
        }
    }
}
