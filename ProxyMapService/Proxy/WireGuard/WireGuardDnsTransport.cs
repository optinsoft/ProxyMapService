using ProxyMapService.Proxy.DnsResolver;
using System.Net;

namespace ProxyMapService.Proxy.WireGuard
{
    public sealed class WireGuardDnsTransport : IDnsTransport
    {
        private readonly WireGuardNetworkStack _stack;
        public string TransportId { get; }

        public WireGuardDnsTransport(string tunnelName, WireGuardNetworkStack stack)
        {
            TransportId = $"wg:{tunnelName}";
            _stack = stack;
        }

        public Task<byte[]> QueryRawAsync(byte[] dnsQueryPayload, IPAddress dnsServer, CancellationToken ct)
            => _stack.SendRawDnsQueryAsync(dnsQueryPayload, dnsServer, ct);
    }
}
