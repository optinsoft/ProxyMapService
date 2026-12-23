namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    /// <summary>A single HostRules entry; null/absent values are inherited from the mapping.</summary>
    public class HostRuleResponse
    {
        public required int order { get; set; }
        public required string? hostName { get; set; }
        public required int? hostPort { get; set; }
        public required string? pattern { get; set; }
        public required string action { get; set; }
        public required string? overrideHostName { get; set; }
        public required int? overrideHostPort { get; set; }
        public required bool? decryptSSL { get; set; }
        public required bool? ignoreCertificateErrors { get; set; }
        public required string? sslMode { get; set; }
        public required string? upstreamSslMode { get; set; }
        public required string? tlsRecordSplit { get; set; }
        public required bool? enableTranslateH1ToH2 { get; set; }
        public required bool? disableDowngradeToHttp1ForCache { get; set; }
        public required bool? enableDowngradeToHttp1ForOverwrittenHost { get; set; }
        public required string? wireGuardTunnel { get; set; }
        public required string? rootDir { get; set; }
        public required ProxyServerResponse? proxyServer { get; set; }
        public required HeadersRuleResponse? requestHeaders { get; set; }
        public required HeadersRuleResponse? responseHeaders { get; set; }
        public required SslClientOverrideResponse? sslClientOptions { get; set; }
        public required SslServerOverrideResponse? sslServerOptions { get; set; }
        public required DnsOverrideResponse? dnsOptions { get; set; }
        /// <summary>Host-level cache rules; null when the rule defines none (inherited).</summary>
        public required List<CacheRuleResponse>? cacheRules { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
