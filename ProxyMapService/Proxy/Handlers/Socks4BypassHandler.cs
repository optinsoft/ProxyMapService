using ProxyMapService.Proxy.Connections;
using ProxyMapService.Proxy.Proto;
using ProxyMapService.Proxy.Sessions;
using ProxyMapService.Proxy.Socks;

namespace ProxyMapService.Proxy.Handlers
{
    public class Socks4BypassHandler : IHandler
    {
        private static readonly Socks4BypassHandler Self = new();

        public async Task<HandleStep> Run(SessionContext context)
        {
            context.Bypassed = true;

            context.ProxyCounters.SessionsCounter?.OnHostBypassed(context);

            ConnectionFactory.CreateOutgoingConnection(context);

            if (context.OutgoingConnection == null)
            {
                context.Logger.LogHostError(
                    "OutgoingConnection is not initialized",
                    context.Host.Hostname);
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                await Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestRejectedOrFailed);
                return HandleStep.Terminate;
            }

            try
            {
                context.OutgoingEndPoint = await context.OutgoingConnection.ResolveEndPointAsync(
                    context.Host.Hostname,
                    context.Host.Port,
                    context.Ct);
            }
            catch (Exception ex)
            {
                context.Logger.LogHostError(ex.Message, context.Host.Hostname);
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                await Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestRejectedOrFailed);
                return HandleStep.Terminate;
            }

            if (context.RoutingLoopDetector.IsSelfTargeting(context.OutgoingEndPoint.Address, context.OutgoingEndPoint.Port))
            {
                context.Logger.LogRoutingLoopPrevented(context.OutgoingEndPoint);
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                await Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestRejectedOrFailed);
                return HandleStep.Terminate;
            }

            try
            {
                await context.OutgoingConnection.ConnectAsync(context.OutgoingEndPoint, context.Ct);
            }
            catch (Exception ex)
            {
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                context.Logger.LogBypassConnectionFailed(ex.Message, context.OutgoingEndPoint, context.Host);
                await Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestRejectedOrFailed);
                return HandleStep.Terminate;
            }

            context.Logger.LogBypassServerConnected(context.OutgoingEndPoint, context.Host);

            context.ProxyCounters.SessionsCounter?.OnBypassConnected(context);

            context.CreateOutgoingStream();
            if (context.OutgoingStream != null)
            {
                context.OutgoingStream.DisconnectHandler += HandlerLogger.OnBypassServerDisconnected;
            }

            await Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestGranted);

            return HandleStep.Tunnel;
        }

        public static Socks4BypassHandler Instance()
        {
            return Self;
        }
    }
}
