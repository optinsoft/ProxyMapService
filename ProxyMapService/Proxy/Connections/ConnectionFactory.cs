using ProxyMapService.Proxy.Sessions;
using ProxyMapService.Proxy.WireGuard;

namespace ProxyMapService.Proxy.Connections
{
    public static class ConnectionFactory
    {
        public static IOutgoingConnection CreateOutgoingConnection(SessionContext context)
        {
            if (!string.IsNullOrEmpty(context.WireGuardTunnel))
            {
                return new WireGuardConnection(
                    context.TunnelManager, 
                    context.DnsResolver, 
                    context.WireGuardTunnel);
            }
            return new DirectTcpConnection(
                context.DnsResolver,
                context.DnsProvider,
                context.DnsOptions);
        }
    }
}
