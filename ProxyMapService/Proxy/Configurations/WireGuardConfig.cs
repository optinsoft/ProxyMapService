using ProxyMapService.Proxy.WireGuard;

namespace ProxyMapService.Proxy.Configurations
{
    public class WireGuardConfig
    {
        public required string Endpoint { get; set; }         // "IP:Port"
        public required string ClientAddress { get; set; }    // For ex. "10.8.0.2" (without /32)
        public required string ClientPrivateKey { get; set; }
        public required string ServerPublicKey { get; set; }
        public string? PresharedKey { get; set; }
        public DnsConfig? Dns { get; set; }
        public AwgOptions? AwgOptions { get; set; }
    }
}
