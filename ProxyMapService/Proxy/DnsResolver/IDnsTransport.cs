using System.Net;

namespace ProxyMapService.Proxy.DnsResolver
{
    /// <summary>
    /// Low-level transport for sending a raw DNS packet and receiving a response.
    /// </summary>
    public interface IDnsTransport
    {
        string TransportId { get; }
        Task<byte[]> QueryRawAsync(byte[] dnsQueryPayload, IPAddress dnsServer, CancellationToken ct);
    }
}
