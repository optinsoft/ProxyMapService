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
            set => _password = ValueExpander.Instance.Expand(value) ?? String.Empty;
        }
        private string _password = String.Empty;
        public bool ResolveIP { get; set; }
        public UsernameParameterList UsernameParameters { get; init; } = new();
    }
}
