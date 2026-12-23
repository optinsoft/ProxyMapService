using ProxyMapService.Proxy.WireGuard;

namespace ProxyMapService.Proxy.Configurations
{
    public class WireGuardConfig
    {
        public string? ConfigFile { get; set; }
        public string Endpoint { get; set; } = string.Empty;         // "IP:Port"
        public string ClientAddress { get; set; } = string.Empty;    // For ex. "10.8.0.2" (without /32)
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string ClientPrivateKey
        {
            get => _clientPrivateKey;
            set => _clientPrivateKey = ValueExpander.Instance.Expand(value) ?? string.Empty;
        }
        private string _clientPrivateKey = string.Empty;
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string ServerPublicKey
        {
            get => _serverPublicKey;
            set => _serverPublicKey = ValueExpander.Instance.Expand(value) ?? string.Empty;
        }
        private string _serverPublicKey = string.Empty;
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string? PresharedKey
        {
            get => _presharedKey;
            set => _presharedKey = ValueExpander.Instance.Expand(value);
        }
        private string? _presharedKey;
        public DnsConfig? Dns { get; set; }
        public AwgOptions? AwgOptions { get; set; }
    }
}
