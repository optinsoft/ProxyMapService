using ProxyMapService.Proxy.Connections;
using ProxyMapService.Proxy.Exceptions;
using ProxyMapService.Proxy.Network;
using ProxyMapService.Proxy.Proto;
using ProxyMapService.Proxy.Sessions;
using ProxyMapService.Proxy.Socks;

namespace ProxyMapService.Proxy.Handlers
{
    public class ProxyHandler : IHandler
    {
        private static readonly ProxyHandler Self = new();

        public async Task<HandleStep> Run(SessionContext context)
        {
            context.Proxified = true;

            context.ProxyCounters.SessionsCounter?.OnHostProxified(context);

            try
            {
                context.ProxyServer ??= context.ProxyProvider.GetProxyServer(context);
            }
            catch (NoProxyServerException)
            {
                context.Logger.LogNoProxyServer();
                await (context switch
                {
                    { Http: not null } => HttpProto.HttpReplyBadGateway(context, context.Http),
                    { Socks4: not null } => Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestRejectedOrFailed),
                    { Socks5: not null } => Socks5Proto.Socks5ReplyStatus(context, Socks5Status.GeneralFailure),
                    _ => Task.CompletedTask
                });
                return HandleStep.Terminate;
            }

            bool connected = false;

            ConnectionFactory.CreateOutgoingConnection(context);

            if (context.OutgoingConnection == null)
            {
                context.Logger.LogHostError(
                    "OutgoingConnection is not initialized",
                    context.Host.Hostname);
            }
            else
            {
                try
                {
                    //context.OutgoingEndPoint = await HostAddress.GetIPEndPoint(context.ProxyServer.Host, context.ProxyServer.Port);
                    context.OutgoingEndPoint = await context.OutgoingConnection.ResolveEndPointAsync(
                        context.ProxyServer.Host,
                        context.ProxyServer.Port,
                        context.Ct);
                    if (context.RoutingLoopDetector.IsSelfTargeting(context.OutgoingEndPoint.Address, context.OutgoingEndPoint.Port))
                    {
                        context.Logger.LogRoutingLoopPrevented(context.OutgoingEndPoint);
                    }
                    else
                    {
                        await context.OutgoingConnection.ConnectAsync(context.OutgoingEndPoint, context.Ct);
                        connected = true;
                    }
                }
                catch (Exception ex)
                {
                    if (context.OutgoingEndPoint == null)
                    {
                        context.Logger.LogHostError(ex.Message, context.Host.Hostname);
                    }
                    else
                    {
                        context.Logger.LogProxyServerConnectionFailed(ex.Message, context.OutgoingEndPoint, context.ProxyServer);
                    }
                }
            }

            if (!connected) 
            {
                context.ProxyCounters.SessionsCounter?.OnProxyFailed(context);
                await (context switch
                {
                    { Http: not null } => HttpProto.HttpReplyBadGateway(context, context.Http),
                    { Socks4: not null } => Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestRejectedOrFailed),
                    { Socks5: not null } => Socks5Proto.Socks5ReplyStatus(context, Socks5Status.GeneralFailure),
                    _ => Task.CompletedTask
                });
                return HandleStep.Terminate;
            }

            switch (context.ProxyServer.ProxyType)
            {
                case ProxyType.Http:
                    context.Logger.LogHttpProxyServerConnected(context.OutgoingEndPoint, context.ProxyServer);
                    break;
                case ProxyType.Socks4:
                    context.Logger.LogSocks4ProxyServerConnected(context.OutgoingEndPoint, context.ProxyServer);
                    break;
                case ProxyType.Socks5:
                    context.Logger.LogSocks5ProxyServerConnected(context.OutgoingEndPoint, context.ProxyServer);
                    break;
            }

            context.ProxyCounters.SessionsCounter?.OnProxyConnected(context);

            context.CreateOutgoingStream();
            if (context.OutgoingStream != null)
            {
                context.OutgoingStream.DisconnectHandler += HandlerLogger.OnProxyServerDisconnected;
            }

            switch (context.ProxyServer.ProxyType)
            {
                case ProxyType.Http:
                    return HandleStep.HttpProxy;
                case ProxyType.Socks4:
                    return HandleStep.Socks4Proxy;
                case ProxyType.Socks5:
                    return HandleStep.Socks5Proxy;
                default:
                    break;
            }

            return HandleStep.Terminate;
        }

        public static ProxyHandler Instance()
        {
            return Self;
        }
    }
}
