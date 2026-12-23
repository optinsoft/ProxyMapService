namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class ProxyServerResponse
    {
        public required string host { get; set; }
        public required int port { get; set; }
        public required string proxyType { get; set; }
        public required string username { get; set; }
        /// <summary>"${ENV_VARIABLE}" placeholder or "***".</summary>
        public required string password { get; set; }
        public required bool resolveIP { get; set; }
        public required int usernameParametersCount { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
