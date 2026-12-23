namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    /// <summary>
    /// Read-only snapshot of the configuration as loaded by the running proxy service
    /// (exactly what the runtime uses). Secrets are masked on the server side.
    /// </summary>
    public class RulesResponse
    {
        public required string? loadedAt { get; set; }
        public required bool started { get; set; }
        public required List<PortMappingResponse> proxyMappings { get; set; }
        public required List<HostRuleResponse> hostRules { get; set; }
        public required GlobalDefaultsResponse? globalDefaults { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
