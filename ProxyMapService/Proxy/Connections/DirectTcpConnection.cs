using ProxyMapService.Proxy.DnsResolver;
using System.Net;
using System.Net.Sockets;

namespace ProxyMapService.Proxy.Connections
{
    public sealed class DirectTcpConnection : IOutgoingConnection
    {
        private readonly TcpClient _client = new();
        private readonly SmartDnsResolver _dnsResolver;
        private readonly IDnsProvider _dnsProvider;
        private readonly bool _includeIpv6;
        private readonly bool _ipv4First;
        private readonly TimeSpan _failurePenalty;

        private DnsCacheEntry? _lastDnsEntry;
        private IPAddress? _lastResolvedIp;

        public bool Connected => _client.Connected;

        public DirectTcpConnection(SmartDnsResolver dnsResolver, IDnsProvider dnsProvider, 
            bool includeIpv6 = true, bool ipv4First = true, int failurePenaltySeconds = 60)
        {
            _dnsResolver = dnsResolver;
            _dnsProvider = dnsProvider;
            _includeIpv6 = includeIpv6;
            _ipv4First = ipv4First;
            _failurePenalty = TimeSpan.FromSeconds(failurePenaltySeconds);
        }

        public async ValueTask<IPEndPoint> ResolveEndPointAsync(string hostname, int port, CancellationToken ct = default)
        {
            _lastDnsEntry = await _dnsResolver.ResolveAsync(hostname, _dnsProvider, includeIpv6: _includeIpv6, ipv4First: _ipv4First, ct: ct);
            _lastResolvedIp = _lastDnsEntry.GetNextIp(ipv4First: _includeIpv6 && _ipv4First);
            return new IPEndPoint(_lastResolvedIp, port);
        }

        public async ValueTask ConnectAsync(IPEndPoint remoteEndPoint, CancellationToken ct = default)
        {
            try
            {
                await _client.ConnectAsync(remoteEndPoint, ct);
                if (_lastDnsEntry != null && remoteEndPoint.Address.Equals(_lastResolvedIp))
                {
                    _lastDnsEntry.ReportSuccess(_lastResolvedIp);
                }
            }
            catch
            {
                if (_lastDnsEntry != null && remoteEndPoint.Address.Equals(_lastResolvedIp))
                {
                    _lastDnsEntry.ReportFailure(_lastResolvedIp, _failurePenalty);
                }
                throw;
            }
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
