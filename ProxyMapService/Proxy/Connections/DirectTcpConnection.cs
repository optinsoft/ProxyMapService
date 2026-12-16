using ProxyMapService.Proxy.Configurations;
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
        private readonly DnsConfig _dnsOptions;
        private readonly TimeSpan _failurePenalty;

        private DnsCacheEntry? _lastDnsEntry;
        private IPAddress? _lastResolvedIp;

        public bool Connected => _client.Connected;

        public DirectTcpConnection(SmartDnsResolver dnsResolver, IDnsProvider dnsProvider, DnsConfig dnsOptions)
        {
            _dnsResolver = dnsResolver;
            _dnsProvider = dnsProvider;
            _dnsOptions = dnsOptions;
            _failurePenalty = TimeSpan.FromSeconds(_dnsOptions.FailurePenaltySeconds);
        }

        public async ValueTask<IPEndPoint> ResolveEndPointAsync(string hostname, int port, CancellationToken ct = default)
        {
            _lastDnsEntry = await _dnsResolver.ResolveAsync(
                hostname, 
                _dnsProvider, 
                _dnsOptions.IncludeIpv6, 
                _dnsOptions.Ipv4First, 
                _dnsOptions.MinCacheTtlSeconds,
                _dnsOptions.MaxCacheTtlSeconds,
                ct);
            _lastResolvedIp = _lastDnsEntry.GetNextIp(ipv4First: _dnsOptions.IncludeIpv6 && _dnsOptions.Ipv4First);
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
