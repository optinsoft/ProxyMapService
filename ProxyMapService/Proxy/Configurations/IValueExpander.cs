namespace ProxyMapService.Proxy.Configurations
{
    /// <summary>
    /// Expands "${ENV_VARIABLE_NAME}" placeholders inside configuration values with
    /// environment variables, so that secrets (JWT keys, proxy passwords, certificate
    /// passwords, WireGuard private keys, ...) can be stored in environment variables
    /// instead of appsettings.json.
    ///
    /// The interface lives in the configuration layer (no external dependencies); the
    /// implementation (<see cref="ProxyMapService.Utils.EnvironmentVariableExpander"/>) is
    /// registered once at the composition root in Program.cs. Until registration the
    /// default no-op instance keeps values unchanged, so the behavior is safe by default.
    /// </summary>
    public interface IValueExpander
    {
        string? Expand(string? value);
    }

    /// <summary>
    /// Ambient access point for <see cref="IValueExpander"/>: configuration models are
    /// created by the configuration binder (no constructor injection), so the expander
    /// is provided through a single static instance set at the composition root.
    /// </summary>
    public static class ValueExpander
    {
        public static IValueExpander Instance { get; set; } = new NoOpExpander();

        private sealed class NoOpExpander : IValueExpander
        {
            public string? Expand(string? value) => value;
        }
    }
}
