namespace ProxyMapService.Proxy.Configurations
{
    public class WireGuardTunnelsFile(string path)
    {
        public string Path { get; init; } = path;
    }
}
