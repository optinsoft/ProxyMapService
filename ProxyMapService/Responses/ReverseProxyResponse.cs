namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class ReverseProxyResponse
    {
        public required string targetHost { get; set; }
        public required int targetPort { get; set; }
        public required string? serverName { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
