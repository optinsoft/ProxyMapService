namespace ProxyMapService.Proxy.Configurations
{
    public class ProxyMapping
    {
        public ListenConfig Listen { get; init; } = new();
        public Authentication Authentication { get; init; } = new();
        /// <summary>
        /// Rules for editing request headers sent to the upstream server, merged over the global
        /// HTTP:RequestHeaders (see HeadersRule).
        /// </summary>
        public HeadersRule? RequestHeaders { get; set; }
        /// <summary>
        /// Rules for editing response headers sent back to the client, merged over the global
        /// HTTP:ResponseHeaders (see HeadersRule).
        /// </summary>
        public HeadersRule? ResponseHeaders { get; set; }
        /// <summary>
        /// Partial override of the global SslClientOptions for this listening port range.
        /// </summary>
        public SslClientConfigOverride? SslClientOptions { get; set; }
        /// <summary>
        /// Partial override of the global SslServerOptions for this listening port range.
        /// </summary>
        public SslServerConfigOverride? SslServerOptions { get; set; }
        public DnsConfigOverride? DnsOptions { get; set; }
        public ProxyServers ProxyServers { get; init; } = new();
        public ProxyServer? ProxyServer { get; set; }
        public string? WireGuardTunnel { get; set; }
        /// <summary>
        /// Root directory for Action = File. In the forward mode it can be overridden
        /// per host by HostRule.RootDir; in the reverse mode it is the only source.
        /// </summary>
        public string? RootDir { get; init; } = null;
        /// <summary>
        /// Reverse proxy settings. Used only when Listen.Mode = Reverse.
        /// </summary>
        public ReverseProxy? ReverseProxy { get; init; } = null;
        public CacheRules? CacheRules { get; init; } = null;
    }
}
