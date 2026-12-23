using ProxyMapService.Proxy.Network;

namespace ProxyMapService.Proxy.Configurations
{
    public class ProxyServer(string host, int port)
    {
        public string Host { get; init; } = host;
        public int Port { get; init; } = port;
        public ProxyType ProxyType { get; set; } = ProxyType.Http;
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string Username
        {
            get => _username;
            set => _username = ValueExpander.Instance.Expand(value) ?? String.Empty;
        }
        private string _username = String.Empty;
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string Password
        {
            get => _password;
            set
            {
                _password = ValueExpander.Instance.Expand(value) ?? String.Empty;
                // The raw value as written in the configuration, before expansion;
                // used by the dashboard to display "${ENV_VARIABLE}" instead of "***".
                PasswordSource = value ?? String.Empty;
            }
        }
        private string _password = String.Empty;
        /// <summary>The raw value of Password before "${ENV_VARIABLE}" expansion. Not bound from configuration.</summary>
        public string PasswordSource { get; private set; } = String.Empty;
        public bool ResolveIP { get; set; }
        public UsernameParameterList UsernameParameters { get; init; } = new();
    }
}
