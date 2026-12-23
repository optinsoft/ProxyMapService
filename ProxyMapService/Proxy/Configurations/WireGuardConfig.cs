using ProxyMapService.Proxy.WireGuard;
using ProxyMapService.Utils;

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
            set => _clientPrivateKey = EnvironmentVariableExpander.Expand(value) ?? string.Empty;
        }
        private string _clientPrivateKey = string.Empty;
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string ServerPublicKey
        {
            get => _serverPublicKey;
            set => _serverPublicKey = EnvironmentVariableExpander.Expand(value) ?? string.Empty;
        }
        private string _serverPublicKey = string.Empty;
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string? PresharedKey
        {
            get => _presharedKey;
            set => _presharedKey = EnvironmentVariableExpander.Expand(value);
        }
        private string? _presharedKey;
        public DnsConfig? Dns { get; set; }
        public AwgOptions? AwgOptions { get; set; }
    }
}
