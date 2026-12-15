using System.Net;

namespace ProxyMapService.Proxy.DnsResolver
{
    /// <summary>
    /// Provider for direct UDP
    /// </summary>
    public sealed class RawUdpDnsProvider : IDnsProvider
    {
        private readonly IDnsTransport _transport;
        private readonly IReadOnlyList<IPAddress> _dnsServers;

        public string ProviderId { get; }

        public RawUdpDnsProvider(IDnsTransport transport, IEnumerable<IPAddress> dnsServers)
        {
            _transport = transport;
            _dnsServers = dnsServers.ToArray();

            ProviderId = $"{_transport.TransportId}:{string.Join(",", _dnsServers)}";
        }

        public async Task<(IReadOnlyList<IPAddress> Addresses, TimeSpan Ttl)> LookupAsync(
            string hostname,
            bool includeIpv6,
            bool ipv4First,
            CancellationToken ct)
        {
            if (_dnsServers.Count < 1)
            {
                throw new InvalidOperationException(
                    $"Unable to resolve '{hostname}': the list of DNS servers is empty.");
            }

            Exception? lastException = null;

            foreach (var dnsServer in _dnsServers)
            {
                try
                {
                    var tasks = new List<Task<(List<IPAddress> Ips, int MinTtl)>>
                    {
                        QueryRecordAsync(hostname, dnsServer, qType: 1, ct) // A (IPv4)
                    };

                    if (includeIpv6)
                    {
                        tasks.Add(QueryRecordAsync(hostname, dnsServer, qType: 28, ct)); // AAAA (IPv6)
                    }

                    var results = await Task.WhenAll(tasks);

                    var allIps = new List<IPAddress>();
                    int minTtl = int.MaxValue;

                    foreach (var (ips, ttl) in results)
                    {
                        if (ips.Count > 0)
                        {
                            allIps.AddRange(ips);
                            if (ttl < minTtl) minTtl = ttl;
                        }
                    }

                    if (allIps.Count > 0)
                    {
                        int effectiveTtlSeconds = Math.Clamp(minTtl == int.MaxValue ? 60 : minTtl, 30, 600);
                        return (allIps, TimeSpan.FromSeconds(effectiveTtlSeconds));
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw; // External cancellation of the operation — abort immediately, without checking the remaining servers
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("NXDOMAIN"))
                {
                    throw; // The server responded that the domain does not exist — there’s no point in asking a second time
                }
                catch (Exception ex)
                {
                    // Timeout or network error for this DNS server — record it and try the next one
                    lastException = ex;
                }
            }

            throw new InvalidOperationException(
                $"None of the DNS servers ({string.Join(", ", _dnsServers)}) could resolve '{hostname}'.",
                lastException);
        }

        private async Task<(List<IPAddress> Ips, int MinTtl)> QueryRecordAsync(
            string hostname,
            IPAddress dnsServer,
            ushort qType, 
            CancellationToken ct)
        {
            ushort txId = (ushort)Random.Shared.Next(1, 65535);
            byte[] queryPayload = DnsPacketCodec.BuildQuery(txId, hostname, qType);

            try
            {
                byte[] response = await _transport.QueryRawAsync(queryPayload, dnsServer, ct);
                return DnsPacketCodec.ParseResponse(response, txId, qType, hostname);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return (new List<IPAddress>(), int.MaxValue);
            }
        }
    }
}
