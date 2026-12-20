using System.Net;
using ProxyMapService.Proxy.DnsResolver;

namespace ProxyMapService.Tests
{
    public class SmartDnsResolverTests
    {
        private sealed class FakeDnsProvider : IDnsProvider
        {
            public int LookupCount { get; private set; }
            public bool FailLookups { get; set; }

            public string ProviderId => "fake";

            public Task<(IReadOnlyList<IPAddress> Addresses, TimeSpan Ttl)> LookupAsync(
                string hostname, bool includeIpv6, bool ipv4First, CancellationToken ct)
            {
                LookupCount++;
                if (FailLookups)
                {
                    throw new InvalidOperationException(
                        $"None of the DNS servers could resolve '{hostname}'.");
                }

                return Task.FromResult<(IReadOnlyList<IPAddress>, TimeSpan)>(
                    ([IPAddress.Parse("1.2.3.4")], TimeSpan.FromSeconds(60)));
            }
        }

        [Fact]
        public async Task Resolve_CachesResult_ByTtl()
        {
            var provider = new FakeDnsProvider();
            var resolver = new SmartDnsResolver();

            await resolver.ResolveAsync("example.com", provider, minCacheTtlSeconds: 30, maxCacheTtlSeconds: 600);
            await resolver.ResolveAsync("example.com", provider, minCacheTtlSeconds: 30, maxCacheTtlSeconds: 600);

            Assert.Equal(1, provider.LookupCount);
        }

        [Fact]
        public async Task Resolve_ServesStaleEntry_WhenLookupFails()
        {
            var provider = new FakeDnsProvider();
            var resolver = new SmartDnsResolver();

            // Populate the cache with a short TTL (already expired on the next call —
            // the resolver clamps the TTL to minCacheTtlSeconds, so use 0 to expire immediately).
            var first = await resolver.ResolveAsync("example.com", provider, minCacheTtlSeconds: 0, maxCacheTtlSeconds: 0);
            Assert.Equal(1, provider.LookupCount);

            provider.FailLookups = true;
            var second = await resolver.ResolveAsync("example.com", provider, minCacheTtlSeconds: 0, maxCacheTtlSeconds: 0);

            Assert.Equal(2, provider.LookupCount);
            Assert.Equal(first.GetNextIp(ipv4First: true), second.GetNextIp(ipv4First: true));
        }

        [Fact]
        public async Task Resolve_Throws_WhenLookupFails_AndNothingCached()
        {
            var provider = new FakeDnsProvider { FailLookups = true };
            var resolver = new SmartDnsResolver();

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => resolver.ResolveAsync("example.com", provider));
        }

        [Fact]
        public async Task Resolve_RefreshesCache_WhenDnsRecovers()
        {
            var provider = new FakeDnsProvider();
            var resolver = new SmartDnsResolver();

            await resolver.ResolveAsync("example.com", provider, minCacheTtlSeconds: 0, maxCacheTtlSeconds: 0);

            // Serve stale while DNS keeps failing...
            provider.FailLookups = true;
            await resolver.ResolveAsync("example.com", provider, minCacheTtlSeconds: 0, maxCacheTtlSeconds: 0);

            // ...then recover: the entry must be refreshed from the provider.
            provider.FailLookups = false;
            var fresh = await resolver.ResolveAsync("example.com", provider, minCacheTtlSeconds: 0, maxCacheTtlSeconds: 0);

            Assert.Equal(IPAddress.Parse("1.2.3.4"), fresh.GetNextIp(ipv4First: true));
            Assert.Equal(3, provider.LookupCount);
        }
    }
}
