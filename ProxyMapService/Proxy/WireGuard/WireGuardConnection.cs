using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.Connections;
using ProxyMapService.Proxy.DnsResolver;
using System.Net;

namespace ProxyMapService.Proxy.WireGuard
{
    public sealed class WireGuardConnection : IOutgoingConnection
    {
        private readonly WireGuardTunnelManager _tunnelManager;
        private readonly SmartDnsResolver _dnsResolver;
        private readonly string _tunnelName;

        private WireGuardTunnelContext? _context;
        private Stream? _stream;
        private DnsCacheEntry? _lastDnsEntry;
        private IPAddress? _lastResolvedIp;
        private bool _disposed;

        public bool Connected => _stream != null && !_disposed;

        public WireGuardConnection(
            WireGuardTunnelManager tunnelManager,
            SmartDnsResolver dnsResolver,
            string tunnelName)
        {
            _tunnelManager = tunnelManager ?? throw new ArgumentNullException(nameof(tunnelManager));
            _dnsResolver = dnsResolver ?? throw new ArgumentNullException(nameof(dnsResolver));
            _tunnelName = !string.IsNullOrWhiteSpace(tunnelName)
                ? tunnelName
                : throw new ArgumentException("WireGuard tunnel name cannot be empty.", nameof(tunnelName));
        }

        /// <summary>
        /// Resolves a domain name via DNS servers inside the WireGuard tunnel, taking into account caching and Round-Robin.
        /// </summary>
        public async ValueTask<IPEndPoint> ResolveEndPointAsync(
            string hostname,
            int port,
            CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _context ??= await _tunnelManager.GetContextAsync(_tunnelName, ct);
            var dnsCfg = _context.EffectiveDnsConfig;

            // The WireGuard network stack builds IPv4 packets only (ConnectTcpAsync rejects
            // anything else), so requesting AAAA records here is pointless and harmful:
            // with IncludeIpv6 enabled the resolver would return an IPv6 address whenever
            // the host has AAAA records and all its IPv4 addresses are temporarily marked
            // as failed (or the response contained no A records), and the connection would
            // die with "Only IPv4 destinations are supported inside the WireGuard tunnel".
            _lastDnsEntry = await _dnsResolver.ResolveAsync(
                hostname,
                _context.DnsProvider,
                includeIpv6: false,
                dnsCfg.Ipv4First,
                dnsCfg.MinCacheTtlSeconds,
                dnsCfg.MaxCacheTtlSeconds,
                ct);

            _lastResolvedIp = _lastDnsEntry.GetNextIp(dnsCfg.Ipv4First);
            return new IPEndPoint(_lastResolvedIp, port);
        }

        /// <summary>
        /// Opens a TCP connection inside the WireGuard tunnel and updates the IP health status in the DNS cache.
        /// </summary>
        public async ValueTask ConnectAsync(
            IPEndPoint remoteEndPoint,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _context ??= await _tunnelManager.GetContextAsync(_tunnelName, cancellationToken);
            var penalty = TimeSpan.FromSeconds(_context.EffectiveDnsConfig.FailurePenaltySeconds);

            try
            {
                _stream = await _context.Stack.ConnectTcpAsync(
                    remoteEndPoint.Address,
                    (ushort)remoteEndPoint.Port,
                    cancellationToken);

                if (_lastDnsEntry != null && remoteEndPoint.Address.Equals(_lastResolvedIp))
                {
                    _lastDnsEntry.ReportSuccess(_lastResolvedIp);
                }
            }
            catch
            {
                if (_lastDnsEntry != null && remoteEndPoint.Address.Equals(_lastResolvedIp))
                {
                    _lastDnsEntry.ReportFailure(_lastResolvedIp, penalty);
                }
                throw;
            }
        }

        /// <summary>
        /// Returns the active <see cref="WireGuardTcpStream"/> for reading and writing data.
        /// </summary>
        public Stream GetStream()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _stream ?? throw new InvalidOperationException(
                $"Connection through WireGuard tunnel '{_tunnelName}' has not been established yet. Call ConnectAsync first.");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stream?.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            if (_disposed) return ValueTask.CompletedTask;
            _disposed = true;
            return _stream?.DisposeAsync() ?? ValueTask.CompletedTask;
        }
    }
}
