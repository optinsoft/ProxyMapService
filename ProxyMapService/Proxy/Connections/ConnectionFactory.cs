using ProxyMapService.Proxy.Sessions;

namespace ProxyMapService.Proxy.Connections
{
    public static class ConnectionFactory
    {
        public static void CreateOutgoingConnection(SessionContext context)
        {
            var connection = new DirectTcpConnection(
                context.DnsResolver,
                context.DnsProvider,
                includeIpv6: context.DnsOptions.IncludeIpv6,
                ipv4First: context.DnsOptions.Ipv4First,
                failurePenaltySeconds: context.DnsOptions.FailurePenaltySeconds);
            context.OutgoingConnection = connection;
        }
    }
}
