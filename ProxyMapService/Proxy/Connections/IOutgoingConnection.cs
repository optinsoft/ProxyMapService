using System.Net;

namespace ProxyMapService.Proxy.Connections
{
    public interface IOutgoingConnection : IAsyncDisposable, IDisposable
    {
        bool Connected { get; }

        /// <summary>
        /// Resolves a domain name into a specific IPEndPoint, taking into account the DNS cache and round-robin.
        /// </summary>
        ValueTask<IPEndPoint> ResolveEndPointAsync(string hostname, int port, CancellationToken cancellationToken = default);

        /// <summary>
        /// Connects to an allowed IPEndPoint and updates the IP's health status upon success or failure.
        /// </summary>
        ValueTask ConnectAsync(IPEndPoint remoteEndPoint, CancellationToken ct = default);

        /// <summary>
        /// Returns a network stream for reading and writing (NetworkStream or WireGuardTcpStream).
        /// </summary>
        Stream GetStream();
    }    
}
