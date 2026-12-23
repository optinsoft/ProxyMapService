using ProxyMapService.Utils;

namespace ProxyMapService.Proxy.Configurations
{
    public class Authentication
    {
        public bool Required { get; set; }
        public bool Verify { get; set; }
        public bool SetAuthentication { get; set; }
        public bool RemoveAuthentication { get; set; }
        public bool ParseUsernameParameters { get; set; }
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string Username { get; set; } = String.Empty;
        /// <summary>Supports "${ENV_VARIABLE}" expansion with environment variables.</summary>
        public string Password
        {
            get => _password;
            set => _password = EnvironmentVariableExpander.Expand(value) ?? String.Empty;
        }
        private string _password = String.Empty;
        public UsernameParameterList UsernameParameters { get; init; } = new();
    }
}
