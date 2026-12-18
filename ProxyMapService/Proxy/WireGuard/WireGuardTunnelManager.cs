using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.DnsResolver;
using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;

namespace ProxyMapService.Proxy.WireGuard
{
    /// <summary>
    /// Composition-layer adapter: bridges the dependency-free <see cref="IWireGuardLogger"/> used inside the WireGuard
    /// components to Microsoft.Extensions.Logging. Deliberately kept next to WireGuardTunnelManager (the composition
    /// layer) and not in the protocol components, so WireGuard itself stays free of host logging dependencies.
    /// </summary>
    public sealed class MicrosoftWireGuardLogger(ILogger logger, string category) : IWireGuardLogger
    {
        public void Log(WireGuardLogLevel level, string message)
        {
            var logLevel = level switch
            {
                WireGuardLogLevel.Trace => LogLevel.Trace,
                WireGuardLogLevel.Debug => LogLevel.Debug,
                WireGuardLogLevel.Information => LogLevel.Information,
                WireGuardLogLevel.Warning => LogLevel.Warning,
                _ => LogLevel.Error
            };
            logger.Log(logLevel, "[{WireGuardCategory}] {Message}", category, message);
        }
    }

    public sealed class WireGuardTunnelContext
    {
        public required WireGuardTunnel Tunnel { get; init; }
        public required WireGuardNetworkStack Stack { get; init; }
        public required IDnsProvider DnsProvider { get; init; }
        public required DnsConfig EffectiveDnsConfig { get; init; }
    }

    public sealed class WireGuardTunnelManager : IAsyncDisposable
    {
        private readonly Dictionary<string, WireGuardConfig> _configs;
        private readonly DnsConfig _globalDnsOptions;
        private readonly ILogger? _logger;
        private readonly ConcurrentDictionary<string, WireGuardTunnelContext> _contexts = new(StringComparer.OrdinalIgnoreCase);
        private readonly SemaphoreSlim _initLock = new(1, 1);

        public WireGuardTunnelManager(IConfiguration configuration, DnsConfig globalDnsOptions, ILogger? logger = null)
        {
            _globalDnsOptions = globalDnsOptions;
            _logger = logger;
            _configs = LoadConfigs(configuration);
        }

        /// <summary>
        /// Returns the active network stack, DNS provider, and effective DNS settings for the specified tunnel.
        /// On first access, initializes the tunnel and performs the Handshake.
        /// </summary>
        public async Task<WireGuardTunnelContext> GetContextAsync(string tunnelName, CancellationToken ct = default)
        {
            if (_contexts.TryGetValue(tunnelName, out var existing))
                return existing;

            await _initLock.WaitAsync(ct);
            try
            {
                if (_contexts.TryGetValue(tunnelName, out existing))
                    return existing;

                if (!_configs.TryGetValue(tunnelName, out var cfg))
                    throw new KeyNotFoundException($"WireGuard tunnel configuration '{tunnelName}' not found in appsettings.json.");

                if (!string.IsNullOrWhiteSpace(cfg.ConfigFile))
                {
                    WarnIfReadableByOthers(cfg.ConfigFile);
                    WireGuardConfFile.Load(cfg.ConfigFile).ApplyTo(cfg);
                }

                if (string.IsNullOrWhiteSpace(cfg.Endpoint) || string.IsNullOrWhiteSpace(cfg.ClientPrivateKey)
                    || string.IsNullOrWhiteSpace(cfg.ServerPublicKey) || string.IsNullOrWhiteSpace(cfg.ClientAddress))
                {
                    throw new InvalidOperationException($"Tunnel '{tunnelName}' is incomplete: Endpoint, ClientAddress, ClientPrivateKey and ServerPublicKey are required (in appsettings or in ConfigFile).");
                }

                // Parse Endpoint ("IP:Port")
                var endpointParts = cfg.Endpoint.Split(':');
                if (endpointParts.Length != 2 || !int.TryParse(endpointParts[1], out int serverPort))
                    throw new FormatException($"Invalid Endpoint format '{cfg.Endpoint}' for tunnel '{tunnelName}'. Expected 'IP:Port'.");

                string serverIp = endpointParts[0].Trim();
                var clientIp = IPAddress.Parse(cfg.ClientAddress.Split('/')[0].Trim());

                // 1. Create the tunnel and perform the initial cryptographic Handshake.
                // The components stay free of host dependencies: the sink passed here is IWireGuardLogger,
                // adapted from Microsoft.Extensions.Logging only at this composition layer.
                var tunnelLogger = _logger == null
                    ? null
                    : new MicrosoftWireGuardLogger(_logger, $"WireGuard[{tunnelName}]");

                var tunnel = new WireGuardTunnel(
                    serverIp,
                    serverPort,
                    cfg.ClientPrivateKey,
                    cfg.ServerPublicKey,
                    cfg.PresharedKey,
                    cfg.AwgOptions,
                    tunnelLogger
                );

                if (WireGuardLogging.Enabled)
                    _logger?.LogInformation("[WireGuard[{TunnelName}]] Initializing tunnel to {ServerIp}:{ServerPort}.", tunnelName, serverIp, serverPort);

                try
                {
                    await tunnel.HandshakeAsync(ct);
                }
                catch
                {
                    await tunnel.DisposeAsync();
                    throw;
                }

                // 2. Bring up the user-space TCP/UDP stack over the tunnel
                var stack = new WireGuardNetworkStack(tunnel, clientIp, tunnelLogger);

                // 3. Build effective DNS settings (tunnel settings or fallback to global)
                var effectiveDns = ResolveEffectiveDnsConfig(cfg.Dns, _globalDnsOptions);
                if (effectiveDns.ParsedServers.Count == 0)
                {
                    await stack.DisposeAsync();
                    await tunnel.DisposeAsync();
                    throw new InvalidOperationException($"No DNS server is configured for WireGuard tunnel '{tunnelName}'.");
                }

                var dnsTransport = new WireGuardDnsTransport(tunnelName, stack);
                var dnsProvider = new RawUdpDnsProvider(dnsTransport, effectiveDns.ParsedServers);

                var context = new WireGuardTunnelContext
                {
                    Tunnel = tunnel,
                    Stack = stack,
                    DnsProvider = dnsProvider,
                    EffectiveDnsConfig = effectiveDns
                };

                _contexts[tunnelName] = context;
                return context;
            }
            finally
            {
                _initLock.Release();
            }
        }

        private static DnsConfig ResolveEffectiveDnsConfig(DnsConfig? tunnelDns, DnsConfig dnsOptions)
        {
            if (tunnelDns == null)
                return dnsOptions;

            return new DnsConfig
            {
                Mode = DnsMode.Custom, // Raw UDP inside the tunnel is always used for WireGuard
                Servers = tunnelDns.Servers.Count > 0 ? tunnelDns.Servers : dnsOptions.Servers,
                IncludeIpv6 = tunnelDns.IncludeIpv6,
                Ipv4First = tunnelDns.Ipv4First,
                FailurePenaltySeconds = tunnelDns.FailurePenaltySeconds,
                MinCacheTtlSeconds = tunnelDns.MinCacheTtlSeconds,
                MaxCacheTtlSeconds = tunnelDns.MaxCacheTtlSeconds
            };
        }

        private static Dictionary<string, WireGuardConfig> LoadConfigs(IConfiguration configuration)
        {
            var section = configuration.GetSection("WireGuardTunnels");
            var result = section.Get<Dictionary<string, WireGuardConfig>>() ?? new(StringComparer.OrdinalIgnoreCase);

            // Account for the Servers array override in the top config layer (appsettings.Development.json)
            foreach (var (name, cfg) in result)
            {
                if (cfg.Dns == null) continue;

                var serversSection = ConfigurationTopLayerBinder.GetTopLayerSection(configuration, $"WireGuardTunnels:{name}:Dns:Servers");
                if (serversSection.Exists())
                {
                    cfg.Dns.Servers = serversSection.Get<List<string>>() ?? [];
                }
            }

            return result;
        }

        private void WarnIfReadableByOthers(string path)
        {
            if (OperatingSystem.IsWindows() || !File.Exists(path)) return;
            var others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                       | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(path) & others) != 0)
                _logger?.LogWarning("WireGuard config file '{Path}' is accessible by other users; run: chmod 600 {Path}", path, path);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var ctx in _contexts.Values)
            {
                await ctx.Stack.DisposeAsync();
                await ctx.Tunnel.DisposeAsync();
            }
            _contexts.Clear();
            _initLock.Dispose();
        }
    }
}