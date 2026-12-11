namespace ProxyMapService.Proxy.Configurations
{
    public class WireGuardTunnels
    {
        public List<WireGuardTunnel> Items { get; init; } = [];
        public List<WireGuardTunnelsFile> Files { get; init; } = [];
    }
}
