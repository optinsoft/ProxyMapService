using ProxyMapService.Proxy.WireGuard;

namespace ProxyMapService.Proxy.Configurations
{
    public class WireGuardConfig
    {
        public string? ConfigFile { get; set; }
        public string Endpoint { get; set; } = string.Empty;         // "IP:Port"
        public string ClientAddress { get; set; } = string.Empty;    // For ex. "10.8.0.2" (without /32)
        public string ClientPrivateKey { get; set; } = string.Empty;
        public string ServerPublicKey { get; set; } = string.Empty;
        public string? PresharedKey { get; set; }
        public DnsConfig? Dns { get; set; }
        public AwgOptions? AwgOptions { get; set; }
    }
}
