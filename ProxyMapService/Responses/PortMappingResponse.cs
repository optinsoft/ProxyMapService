namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    /// <summary>A single ProxyMappings entry (a listening port range and its settings).</summary>
    public class PortMappingResponse
    {
        public required int startPort { get; set; }
        public required int endPort { get; set; }
        public required string? ipAddress { get; set; }
        public required string mode { get; set; }
        public required string action { get; set; }
        public required bool rejectHttpProxy { get; set; }
        public required bool ignoreHostRules { get; set; }
        public required bool decryptSSL { get; set; }
        public required bool ignoreCertificateErrors { get; set; }
        public required string sslMode { get; set; }
        public required string upstreamSslMode { get; set; }
        public required string? tlsRecordSplit { get; set; }
        public required bool? enableTranslateH1ToH2 { get; set; }
        public required bool? disableDowngradeToHttp1ForCache { get; set; }
        public required bool? enableDowngradeToHttp1ForOverwrittenHost { get; set; }
        public required int? stickyProxyLifetime { get; set; }
        public required string? rootDir { get; set; }
        public required AuthenticationResponse? authentication { get; set; }
        public required ProxyServerResponse? proxyServer { get; set; }
        public required List<ProxyServerResponse>? proxyServers { get; set; }
        public required ReverseProxyResponse? reverseProxy { get; set; }
        public required HeadersRuleResponse? requestHeaders { get; set; }
        public required HeadersRuleResponse? responseHeaders { get; set; }
        public required SslClientOverrideResponse? sslClientOptions { get; set; }
        public required SslServerOverrideResponse? sslServerOptions { get; set; }
        public required DnsOverrideResponse? dnsOptions { get; set; }
        /// <summary>Cache rules at the mapping level; null when the section is not present.</summary>
        public required List<CacheRuleResponse>? cacheRules { get; set; }
        public required string? wireGuardTunnel { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
