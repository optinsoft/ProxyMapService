using System.Net;

namespace ProxyMapService.Proxy.Connections
{
    public interface IOutgoingConnection : IAsyncDisposable, IDisposable
    {
        bool Connected { get; }

        /// <summary>
        /// Connects to the target node (supports both IPEndPoint and DnsEndPoint).
        /// </summary>
        ValueTask ConnectAsync(EndPoint remoteEndPoint, CancellationToken cancellationToken = default);

        /// <summary>
        /// Returns a network stream for reading and writing (NetworkStream or WireGuardTcpStream).
        /// </summary>
        Stream GetStream();
    }    
}
