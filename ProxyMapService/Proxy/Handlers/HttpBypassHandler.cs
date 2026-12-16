using ProxyMapService.Proxy.Connections;
using ProxyMapService.Proxy.Proto;
using ProxyMapService.Proxy.Sessions;
using System.Net.Sockets;
using static ProxyMapService.Proxy.Utils.CacheUtils;
using static ProxyMapService.Proxy.Utils.HttpBodyUtils;
using HttpRequestHeader = ProxyMapService.Proxy.Headers.HttpRequestHeader;

namespace ProxyMapService.Proxy.Handlers
{
    public partial class HttpBypassHandler: IHandler
    {
        private static readonly HttpBypassHandler Self = new();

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
                await HttpProto.HttpReplyBadGateway(context, context.Http);
                return HandleStep.Terminate;
            }

            try
            {
                context.OutgoingEndPoint = await context.OutgoingConnection.ResolveEndPointAsync(
                    context.Host.Hostname,
                    context.Host.Port,
                    context.Ct);
            }
            catch (SocketException ex)
            {
                context.Logger.LogHostError(ex.Message, context.Host.Hostname);
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                switch (ex.SocketErrorCode)
                {
                    case SocketError.TimedOut:
                    case SocketError.TryAgain:
                        await HttpProto.HttpReplyGatewayTimeout(context, context.Http, $"SocketError {ex.SocketErrorCode}");
                        break;
                    default:
                        await HttpProto.HttpReplyBadGateway(context, context.Http, $"SocketError {ex.SocketErrorCode}");
                        break;
                }
                return HandleStep.Terminate;
            }
            catch (Exception ex)
            {
                context.Logger.LogHostError(ex.Message, context.Host.Hostname);
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                await HttpProto.HttpReplyBadGateway(context, context.Http);
                return HandleStep.Terminate;
            }

            if (context.RoutingLoopDetector.IsSelfTargeting(context.OutgoingEndPoint.Address, context.OutgoingEndPoint.Port))
            {
                context.Logger.LogRoutingLoopPrevented(context.OutgoingEndPoint);
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                await HttpProto.HttpReplyBadGateway(context, context.Http);
                return HandleStep.Terminate;
            }

            try
            {
                await context.OutgoingConnection.ConnectAsync(context.OutgoingEndPoint, context.Ct);
            }
            catch (SocketException ex)
            {
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
				context.Logger.LogBypassConnectionFailed(ex.Message, context.OutgoingEndPoint, context.Host);
                switch (ex.SocketErrorCode)
                {
                    case SocketError.TimedOut:
                    case SocketError.TryAgain:
                        await HttpProto.HttpReplyGatewayTimeout(context, context.Http, $"SocketError {ex.SocketErrorCode}");
                        break;
                    default:
                        await HttpProto.HttpReplyBadGateway(context, context.Http, $"SocketError {ex.SocketErrorCode}");
                        break;
                }
                return HandleStep.Terminate;
            }
            catch (Exception ex)
            {
                context.ProxyCounters.SessionsCounter?.OnBypassFailed(context);
                context.Logger.LogBypassConnectionFailed(ex.Message, context.OutgoingEndPoint, context.Host);
                await HttpProto.HttpReplyBadGateway(context, context.Http);
                return HandleStep.Terminate;
            }

            context.Logger.LogBypassServerConnected(context.OutgoingEndPoint, context.Host);

            context.ProxyCounters.SessionsCounter?.OnBypassConnected(context);

            context.CreateOutgoingStream();
            context.OutgoingStream?.DisconnectHandler += HandlerLogger.OnBypassServerDisconnected;

            if (context.Http?.HTTPVerb == "CONNECT")
            {
                await HttpProto.HttpReplyConnectionEstablished(context, context.Http);
            }
            else if (context.Http != null)
            {
                var requestFirstLine = $"{context.Http.HTTPVerb} {context.Http.HTTPTargetPath} {context.Http.HTTPProtocol}";
                var httpRequestBytes = context.Http.GetBytes(false, null, requestFirstLine, context.Host, context.RequestHeadersRule);
                if (httpRequestBytes != null && httpRequestBytes.Length > 0)
                {
                    context.RequestHeader = new HttpRequestHeader(httpRequestBytes, context.Http.RequestId);
                    if (!context.RequestHeader.BadRequest)
                    {
                        CreateRequestBodyTracker(context, context.RequestHeader, null);
                    }
                    var cacheEntry = await GetCacheEntry(context, context.RequestHeader);
                    if (cacheEntry != null)
                    {
                        using FileStream? cacheFileStream = GetCacheEntryFileStream(cacheEntry);
                        if (cacheFileStream != null)
                        {
                            context.RequestTunnelState.ResetReadHeaders = true;
                            context.ProxyCounters.SessionsCounter?.OnCacheResponse(context);
                            await HttpProto.HttpReplyCacheFileStream(context, context.Http, cacheEntry, cacheFileStream);
                            context.Logger.LogResponseFromCache(cacheFileStream.Name);
                            return HandleStep.Tunnel;
                        }
                    }
                    await HttpProto.SendTargetHttpRequest(context, httpRequestBytes);
                }
            }

            return HandleStep.Tunnel;
        }
        
        public static HttpBypassHandler Instance()
        {
            return Self;
        }
    }
}
