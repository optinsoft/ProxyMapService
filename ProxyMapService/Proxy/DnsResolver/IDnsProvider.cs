using System.Net;

namespace ProxyMapService.Proxy.DnsResolver
{
    /// <summary>
    /// Defines a provider for resolving domain names (DNS) into IP addresses.
    /// Allows for abstraction of the method used to retrieve records (e.g., the OS system resolver, a direct UDP request, or a request via a VPN tunnel).
    /// </summary>
    public interface IDnsProvider
    {
        string ProviderId { get; }
        Task<(IReadOnlyList<IPAddress> Addresses, TimeSpan Ttl)> LookupAsync(
            string hostname,
            bool includeIpv6,
            bool ipv4First,
            CancellationToken ct);
    }
}
