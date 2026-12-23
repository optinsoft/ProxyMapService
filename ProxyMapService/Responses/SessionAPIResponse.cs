namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class SessionAPIResponse
    {
        public required bool enabled { get; set; }
        public required bool webSocketsEnabled { get; set; }
        public required string domain { get; set; }
        public required int stickyProxyLifetime { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
