namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    /// <summary>Global defaults: HTTP, SSL options, DNS, Session API, TLS detection.</summary>
    public class GlobalDefaultsResponse
    {
        public required HttpDefaultsResponse http { get; set; }
        public required SslClientDefaultsResponse sslClientOptions { get; set; }
        public required SslServerDefaultsResponse sslServerOptions { get; set; }
        public required DnsDefaultsResponse dnsOptions { get; set; }
        public required SessionAPIResponse sessionAPI { get; set; }
        public required int clientHelloPeekTimeoutMs { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
