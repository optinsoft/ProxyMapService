using System.Net;
using System.Net.Sockets;

namespace ProxyMapService.Proxy.Connections
{
    public sealed class DirectTcpConnection : IOutgoingConnection
    {
        private readonly TcpClient _client = new();

        public bool Connected => _client.Connected;

        public ValueTask ConnectAsync(EndPoint remoteEndPoint, CancellationToken cancellationToken = default)
        {
            return remoteEndPoint switch
            {
                IPEndPoint ipEp => _client.ConnectAsync(ipEp, cancellationToken),
                DnsEndPoint dnsEp => _client.ConnectAsync(dnsEp.Host, dnsEp.Port, cancellationToken),
                _ => throw new NotSupportedException($"Unsupported EndPoint type: {remoteEndPoint.GetType().Name}")
            };
        }

        public Stream GetStream() => _client.GetStream();

        public void Dispose() => _client.Dispose();

        public ValueTask DisposeAsync()
        {
            _client.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
