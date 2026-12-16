using ProxyMapService.Proxy.Connections;
using ProxyMapService.Proxy.Proto;
using ProxyMapService.Proxy.Sessions;
using ProxyMapService.Proxy.Socks;
using System.Net.Sockets;

namespace ProxyMapService.Proxy.Handlers
{
    public class Socks5BypassHandler : IHandler
    {
        private static readonly Socks5BypassHandler Self = new();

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
                await Socks5Proto.Socks5ReplyStatus(context, Socks5Status.GeneralFailure);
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
                await Socks5Proto.Socks5ReplyStatus(context, Socks5Status.GeneralFailure);
                return HandleStep.Terminate;
            }

            if (context.RoutingLoopDetector.IsSelfTargeting(context.OutgoingEndPoint.Address, context.OutgoingEndPoint.Port))
            {
                context.Logger.LogRoutingLoopPrevented(context.OutgoingEndPoint);
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                await Socks5Proto.Socks5ReplyStatus(context, Socks5Status.GeneralFailure);
                return HandleStep.Terminate;
            }

            try
            {
                await context.OutgoingConnection.ConnectAsync(context.OutgoingEndPoint, context.Ct);
            }
            catch (SocketException ex)
            {
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                Socks5Status status = ex.SocketErrorCode switch
                {
                    SocketError.ConnectionRefused => Socks5Status.ConnectionRefused,
                    SocketError.HostUnreachable => Socks5Status.HostUnreachable,
                    SocketError.HostNotFound => Socks5Status.HostUnreachable,
                    SocketError.NoData => Socks5Status.HostUnreachable,
                    SocketError.TimedOut => Socks5Status.HostUnreachable,
                    SocketError.TryAgain => Socks5Status.HostUnreachable,
                    SocketError.AddressNotAvailable => Socks5Status.HostUnreachable,
                    SocketError.NetworkUnreachable => Socks5Status.NetworkUnreachable,
                    _ => Socks5Status.GeneralFailure
                };
                context.Logger.LogBypassConnectionFailed(ex.Message, context.OutgoingEndPoint, context.Host);
                await Socks5Proto.Socks5ReplyStatus(context, status);
                return HandleStep.Terminate;
            }
            catch (Exception ex)
            {
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                context.Logger.LogBypassConnectionFailed(ex.Message, context.OutgoingEndPoint, context.Host);
                await Socks5Proto.Socks5ReplyStatus(context, Socks5Status.GeneralFailure);
                return HandleStep.Terminate;
            }

            context.Logger.LogBypassServerConnected(context.OutgoingEndPoint, context.Host);

            context.ProxyCounters.SessionsCounter?.OnBypassConnected(context);

            context.CreateOutgoingStream();
            if (context.OutgoingStream != null)
            {
                context.OutgoingStream.DisconnectHandler += HandlerLogger.OnBypassServerDisconnected;
            }

            await Socks5Proto.Socks5ReplyStatus(context, Socks5Status.Succeeded);

            return HandleStep.Tunnel;
        }

        public static Socks5BypassHandler Instance()
        {
            return Self;
        }
    }
}
