using System.Net;
using System.Net.Sockets;

namespace ProxyMapService.Proxy.DnsResolver
{
    /// <summary>
    /// System DNS provider: uses Dns.GetHostAddressesAsync (takes the hosts file and OS settings into account).
    /// </summary>
    public sealed class SystemDnsProvider : IDnsProvider
    {
        private TimeSpan _cacheTtl;

        public string ProviderId => "system";

        public TimeSpan CacheTtl { get => _cacheTtl; set => _cacheTtl = value; }

        public SystemDnsProvider(TimeSpan? cacheTtl = null)
        {
            // The system API does not have access to the TTL from the DNS packet, so we set a fixed duration (60 seconds by default)
            _cacheTtl = cacheTtl ?? TimeSpan.FromSeconds(60);
        }

        public async Task<(IReadOnlyList<IPAddress> Addresses, TimeSpan Ttl)> LookupAsync(
            string hostname,
            bool includeIpv6,
            bool ipv4First,
            CancellationToken ct)
        {
            IPAddress[] rawAddresses = await Dns.GetHostAddressesAsync(hostname, ct);

            IEnumerable<IPAddress> filtered = includeIpv6
                ? rawAddresses
                : rawAddresses.Where(ip => ip.AddressFamily == AddressFamily.InterNetwork);

            var result = includeIpv6 && ipv4First 
                ? filtered
                    .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                    .ToArray()
                : filtered.ToArray();

            if (result.Length == 0)
            {
                throw new SocketException((int)SocketError.HostNotFound);
            }

            return (result, _cacheTtl);
        }
    }
}
