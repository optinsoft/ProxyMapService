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
        public UsernameParameterList UsernameParameters { get; init; } = new();
    }
}
