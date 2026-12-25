using Microsoft.Extensions.Caching.Memory;
using ProxyMapService.Proxy.Authenticator;
using ProxyMapService.Proxy.Cache;
using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.Connections;
using ProxyMapService.Proxy.Counters;
using ProxyMapService.Proxy.DnsResolver;
using ProxyMapService.Proxy.Listeners;
using ProxyMapService.Proxy.Providers;
using ProxyMapService.Proxy.RoutingLoopDetector;
using ProxyMapService.Proxy.Sessions;
using ProxyMapService.Proxy.WireGuard;
using System.Net.Sockets;

namespace ProxyMapService.Proxy
{
    public class ProxyMapper(ProxyMapping mapping, List<PortRange> listenPorts,
        IRoutingLoopDetector loopDetector, SessionAPIConfig sessionAPI, HostRuleSearcher hostRuleSearcher, 
        List<CacheRule> cacheRules, CacheManager cacheManager, HttpConfig httpOptions,
        SslClientConfig sslClientOptions, SslServerConfig sslServerOptions,
        DnsConfig dnsOptions, SmartDnsResolver dnsResolver, WireGuardTunnelManager tunnelManager,
        ProxyCounters proxyCounters, ILogger serviceLogger, ILogger sessionLogger, 
        int maxListenerStartRetries, CancellationToken stoppingToken)
    {
        private readonly List<ProxyServer> _proxyServers = [];
        private readonly List<IConfigurationRoot> _proxyServerFileConfigurations = [];

        private List<CacheRule>? _cacheRules = null;

        private void LoadProxyServers()
        {
            _proxyServers.Clear();
            _proxyServers.AddRange(mapping.ProxyServers.Items);
            _proxyServerFileConfigurations.Clear();
            foreach (var proxyServersFile in mapping.ProxyServers.Files) 
            {
                var fileConfig = new ConfigurationBuilder()
                    .SetBasePath(Directory.GetCurrentDirectory())
                    .AddJsonFile(proxyServersFile.Path, optional: false)
                    .Build();
                _proxyServerFileConfigurations.Add(fileConfig);
            }
            foreach (var fileConfig in _proxyServerFileConfigurations)
            {
                var addProxyServers = fileConfig.GetSection("Items").Get<List<ProxyServer>>();
                if (addProxyServers != null)
                {
                    _proxyServers.AddRange(addProxyServers);
                }
            }
        }

        public async Task Start()
        {
            try
            {
                LoadProxyServers();

                if (mapping.CacheRules != null)
                {
                    _cacheRules = [];
                    CacheRules.LoadRulesList(_cacheRules, mapping.CacheRules);
                }
                else
                {
                    _cacheRules = null;
                }

                ProxyProvider proxyProvider = new(_proxyServers);
                ProxyAuthenticator proxyAuthenticator = new(mapping.Authentication);

                List<Task> tasks = [];

                for (int port = mapping.Listen.PortRange.Start; port <= mapping.Listen.PortRange.End; port++)
                {
                    if (port > 0 && port < 65536)
                    {
                        tasks.Add(StartListenerAsync(port, proxyProvider, proxyAuthenticator));
                    }
                    else
                    {
                        serviceLogger.LogWarning("Bad listen port: {}", port);
                    }
                }

                if (tasks.Count > 0)
                {
                    listenPorts.Add(mapping.Listen.PortRange);
                    try
                    {
                        await Task.WhenAll(tasks);
                    }
                    finally
                    {
                        listenPorts.Remove(mapping.Listen.PortRange);
                    }
                }
            } 
            catch (Exception ex)
            {
                serviceLogger.LogError(ex, "ProxyMapper.Start failed with exception");
            }
        }

        private async Task StartListenerAsync(int listenPort, ProxyProvider proxyProvider, ProxyAuthenticator proxyAuthenticator)
        {
            var (listenAddress, dualMode) = ParseListenAddress(mapping.Listen.IPAddress);
            var inboundEndPoint = new System.Net.IPEndPoint(listenAddress, listenPort);

            // Effective SSL configs for this listening port range:
            // global SslClient/SslServerOptions overridden by mapping.Listen.SslClient/SslServerOptions.
            var listenSslClientOptions = sslClientOptions.ApplyOverride(mapping.SslClientOptions);
            var listenSslServerOptions = sslServerOptions.ApplyOverride(mapping.SslServerOptions);
            var listenDnsOptions = dnsOptions.ApplyOverride(mapping.DnsOptions);

            IDnsProvider listenDnsProvider = listenDnsOptions.Mode == DnsMode.Custom
                ? new RawUdpDnsProvider(DirectUdpDnsTransport.Instance, listenDnsOptions.ParsedServers)
                : new SystemDnsProvider(TimeSpan.FromSeconds(listenDnsOptions.MinCacheTtlSeconds));

            SessionManager sessionManager = new(sessionLogger);

            async void incomingClientHandler(TcpClient client, CancellationToken ct)
            {
                await Session.Run(inboundEndPoint, client,
                    mapping, loopDetector, sessionAPI, proxyProvider, proxyAuthenticator, 
                    sessionManager, hostRuleSearcher, _cacheRules ?? cacheRules, cacheManager, 
                    httpOptions, listenSslClientOptions, listenSslServerOptions,
                    listenDnsOptions, dnsResolver, listenDnsProvider, tunnelManager,
                    proxyCounters, sessionLogger, ct);
            }

            using var listener = new Listener(inboundEndPoint, incomingClientHandler, serviceLogger, dualMode);
            await listener.Start(maxListenerStartRetries, sessionManager, stoppingToken);
        }

        /// <summary>
        /// Resolves the Listen.IPAddress setting into an System.Net.IPAddress plus a dual-mode flag.
        /// Falls back to the loopback interface when the value is missing or invalid.
        /// </summary>
        private (System.Net.IPAddress Address, bool DualMode) ParseListenAddress(string? address)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                return (System.Net.IPAddress.Loopback, false);
            }

            switch (address.Trim().ToLowerInvariant())
            {
                case "loopback":
                case "localhost":
                    return (System.Net.IPAddress.Loopback, false);
                case "*":
                case "any":
                    // All interfaces: bind to :: and enable dual-mode so that
                    // both IPv4 and IPv6 connections are accepted.
                    return (System.Net.IPAddress.IPv6Any, true);
                case "any6":
                    // All IPv6 interfaces only (IPv6-only socket, no IPv4 mapping).
                    return (System.Net.IPAddress.IPv6Any, false);
                case "any4":
                    // All IPv4 interfaces only.
                    return (System.Net.IPAddress.Any, false);
                default:
                    if (System.Net.IPAddress.TryParse(address.Trim(), out var parsed))
                    {
                        return (parsed, false);
                    }
                    serviceLogger.LogWarning("Invalid Listen.IPAddress value '{}', falling back to Loopback", address);
                    return (System.Net.IPAddress.Loopback, false);
            }
        }
    }
}
