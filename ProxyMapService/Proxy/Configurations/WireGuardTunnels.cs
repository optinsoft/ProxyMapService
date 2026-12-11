namespace ProxyMapService.Proxy.Configurations
{
    public class WireGuardTunnels
    {
        public List<WireGuardConfig> Items { get; init; } = [];
        public List<WireGuardTunnelsFile> Files { get; init; } = [];
    }
}
