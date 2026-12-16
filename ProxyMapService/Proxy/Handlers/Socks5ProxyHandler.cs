using ProxyMapService.Proxy.Headers;
using ProxyMapService.Proxy.Proto;
using ProxyMapService.Proxy.Sessions;
using ProxyMapService.Proxy.Socks;
using System.Text;
using HttpRequestHeader = ProxyMapService.Proxy.Headers.HttpRequestHeader;
using static ProxyMapService.Proxy.Utils.ProxyHandlerUtils;
using static ProxyMapService.Proxy.Utils.CacheUtils;
using static ProxyMapService.Proxy.Utils.HttpBodyUtils;

namespace ProxyMapService.Proxy.Handlers
{
    public class Socks5ProxyHandler : IHandler
    {
        private static readonly Socks5ProxyHandler Self = new();

        public async Task<HandleStep> Run(SessionContext context)
        {
            var socks5 = context.Socks5;

            if (socks5 == null)
            {
                var httpProxyAuthorization =
                    !String.IsNullOrEmpty(context.Http?.ProxyAuthorization)
                    ? Encoding.ASCII.GetString(Convert.FromBase64String(context.Http.ProxyAuthorization)).Split(':')
                    : null;
                string? clientUsername =
                    httpProxyAuthorization != null
                    ? httpProxyAuthorization[0]
                    : (!String.IsNullOrEmpty(context.Socks4?.UserId) ? context.Socks4?.UserId : null);
                string? clientPassword =
                     httpProxyAuthorization != null && httpProxyAuthorization.Length > 1
                    ? httpProxyAuthorization[1]
                    : null;
                socks5 = new Socks5Header(clientUsername, clientPassword);
            }

            context.OutgoingHeaderStream.ProtocolType = ProtocolTypeEnum.Socks5;

            string? username = 
                !String.IsNullOrEmpty(context.ProxyServer?.Username) 
                ? GetContextProxyUsernameWithParameters(context)
                : (context.Mapping.Authentication.SetAuthentication 
                ? GetContextAuthenticationUsernameWithParameters(context)
                : (context.Mapping.Authentication.RemoveAuthentication ? null : socks5.Username));
            string? password = 
                !String.IsNullOrEmpty(context.ProxyServer?.Password)
                ? context.ProxyServer.Password
                : (context.Mapping.Authentication.SetAuthentication 
                ? context.Mapping.Authentication.Password 
                : (context.Mapping.Authentication.RemoveAuthentication ? null : socks5.Password));

            Socks5Status status = await Socks5Auth(context, username, password);

            if (status != Socks5Status.Succeeded)
            {
                context.Logger.LogSocks5ConnectionFailed(status, context.Host, context.ProxyServer);
            }

            if (status == Socks5Status.Succeeded)
            {
                System.Net.IPEndPoint? hostEndPoint = null;

                if (context.ProxyServer?.ResolveIP == true)
                {
                    if (context.OutgoingConnection == null)
                    {
                        status = Socks5Status.GeneralFailure;
                        context.Logger.LogHostError(
                            "OutgoingConnection is not initialized",
                            context.Host.Hostname);
                    }
                    else
                    {

                        try
                        {
                            hostEndPoint = await context.OutgoingConnection.ResolveEndPointAsync(
                                context.Host.Hostname,
                                context.Host.Port,
                                context.Ct);
                        }
                        catch (Exception ex)
                        {
                            status = Socks5Status.HostUnreachable;
                            context.Logger.LogHostError(ex.Message, context.Host.Hostname);
                        }
                    }
                }

                if (status == Socks5Status.Succeeded)
                {
                    byte[] requestBytes = hostEndPoint != null
                        ? Socks5Header.GetConnectRequestBytes(hostEndPoint)
                        : Socks5Header.GetConnectRequestBytes(context.Host.Hostname, context.Host.Port);

                    await Socks5Proto.SendSocks5Request(context, requestBytes);

                    var socks5Reply = await Socks5Proto.ReadConnectReply(context);

                    status = socks5Reply != null && socks5Reply[0] == 0x05 ? (Socks5Status)socks5Reply[1] : Socks5Status.GeneralFailure;

                    if (status == Socks5Status.Succeeded)
                    {
                        context.Logger.LogServerConnectedViaSocks5Proxy(context.Host, context.ProxyServer);
                    }
                    else
                    {
                        context.Logger.LogSocks5ConnectionFailed(status, context.Host, context.ProxyServer);
                    }

                    if (context.Socks5 != null)
                    {
                        if (socks5Reply != null && socks5Reply.Length > 0)
                        {
                            if (context.IncomingStream != null)
                            {
                                await context.IncomingStream.WriteAsync(socks5Reply, context.Ct);
                            }
                            return HandleStep.Tunnel;
                        }
                        // if socks5Reply == null then status == Socks5Status.GeneralFailure, return error and terminate
                    }

                    if (status == Socks5Status.Succeeded)
                    {
                        if (context.Http != null)
                        {
                            if (context.Http.HTTPVerb == "CONNECT")
                            {
                                await HttpProto.HttpReplyConnectionEstablished(context, context.Http);
                            }
                            else
                            {
                                var requestFirstLine = $"{context.Http.HTTPVerb} {context.Http.HTTPTargetPath} {context.Http.HTTPProtocol}";
                                var httpRequestBytes = context.Http.GetBytes(false, null, requestFirstLine, context.Host, context.RequestHeadersRule);
                                if (httpRequestBytes != null && httpRequestBytes.Length > 0)
                                {
                                    context.RequestHeader = new HttpRequestHeader(httpRequestBytes);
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
                                            await HttpProto.HttpReplyCacheFileStream(context, context.RequestHeader, cacheEntry, cacheFileStream);
                                            context.Logger.LogResponseFromCache(cacheFileStream.Name);
                                        }
                                        else
                                        {
                                            await HttpProto.SendTargetHttpRequest(context, httpRequestBytes);
                                        }
                                    }
                                    else
                                    {
                                        await HttpProto.SendTargetHttpRequest(context, httpRequestBytes);
                                    }
                                }
                            }
                        }
                        if (context.Socks4 != null)
                        {
                            await Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestGranted);
                        }
                        return HandleStep.Tunnel;
                    }
                }
            }

            if (context.Http != null)
            {
                await HttpProto.HttpReplyBadGateway(context, context.Http);
            }
            if (context.Socks4 != null)
            {
                await Socks4Proto.Socks4ReplyCommand(context, Socks4Command.RequestRejectedOrFailed);
            }
            if (context.Socks5 != null)
            {
                await Socks5Proto.Socks5ReplyStatus(context, status != Socks5Status.Succeeded ? status : Socks5Status.GeneralFailure);
            }

            return HandleStep.Terminate;
        }

        public static Socks5ProxyHandler Instance()
        {
            return Self;
        }

        private static async Task<Socks5Status> Socks5Auth(SessionContext context, string? username, string? password)
        {
            var requestBytes = Socks5Header.GetMethodsBytes(username, password);
            await Socks5Proto.SendSocks5Request(context, requestBytes);
            byte[]? authMethod = await Socks5Proto.ReadSocks5Reply(context, 2);
            if (authMethod == null || authMethod[0] != 0x05)
            {
                return Socks5Status.NetworkUnreachable;
            }
            if (authMethod[1] == 0x02)
            {
                requestBytes = Socks5Header.GetUsernamePasswordBytes(username, password);
                await Socks5Proto.SendSocks5Request(context, requestBytes);
                byte[]? authResult = await Socks5Proto.ReadSocks5Reply(context, 2);
                if (authResult == null || authResult[0] != 0x01)
                {
                    return Socks5Status.NetworkUnreachable;
                }
                if (authResult[1] != 0x0)
                {
                    return Socks5Status.ConnectionNotAllowed;
                }
            }
            else if (authMethod[1] != 0x0)
            {
                return Socks5Status.ConnectionNotAllowed;
            }
            return Socks5Status.Succeeded;
        }
    }
}
