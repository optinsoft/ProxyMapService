using ProxyMapService.Proxy;
using ProxyMapService.Proxy.Authenticator;
using ProxyMapService.Proxy.Cache;
using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.Connections;
using ProxyMapService.Proxy.Counters;
using ProxyMapService.Proxy.DnsResolver;
using ProxyMapService.Proxy.Handlers;
using ProxyMapService.Proxy.Providers;
using ProxyMapService.Proxy.RoutingLoopDetector;
using ProxyMapService.Proxy.WireGuard;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace ProxyMapService.Proxy.Sessions
{
    public partial class Session
    {
        private static readonly Dictionary<HandleStep, IHandler> Handlers = new()
        {
            { HandleStep.Initialize, InitializeHandler.Instance() },
            { HandleStep.ReverseProxy, ReverseProxyActionHandler.Instance() },
            { HandleStep.ReverseProxyHttp, ReverseProxyActionHandler.Instance() },
            { HandleStep.HttpInitialized, HttpAuthenticationHandler.Instance() },
            { HandleStep.HttpAuthenticationNotRequired, HttpHostActionHandler.Instance() },
            { HandleStep.HttpAuthenticated, HttpHostActionHandler.Instance() },
            { HandleStep.HttpProxy, HttpProxyHandler.Instance() },
            { HandleStep.HttpBypass, HttpBypassHandler.Instance() },
            { HandleStep.HttpFile, HttpFileHandler.Instance() },
            { HandleStep.HttpSessionAPI, HttpSessionAPIHandler.Instance() },
            { HandleStep.Socks4Initialized, Socks4AuthenticationHandler.Instance() },
            { HandleStep.Socks4AuthenticationNotRequired, Socks4HostActionHandler.Instance() },
            { HandleStep.Socks4Authenticated, Socks4HostActionHandler.Instance() },
            { HandleStep.Socks4Bypass, Socks4BypassHandler.Instance() },
            { HandleStep.Socks4File, Socks4FileHandler.Instance() },
            { HandleStep.Socks4Proxy, Socks4ProxyHandler.Instance() },
            { HandleStep.Socks4SessionAPI, Socks4SessionAPIHandler.Instance() },
            { HandleStep.Socks5Initialized, Socks5AuthenticationHandler.Instance() },
            { HandleStep.Socks5AuthenticationNotRequired, Socks5ConnectRequestHandler.Instance() },
            { HandleStep.Socks5UsernamePasswordAuthentication, Socks5UsernamePasswordHandler.Instance() },
            { HandleStep.Socks5Authenticated, Socks5ConnectRequestHandler.Instance() },
            { HandleStep.Socks5ConnectRequested, Socks5HostActionHandler.Instance() },
            { HandleStep.Socks5Proxy, Socks5ProxyHandler.Instance() },
            { HandleStep.Socks5Bypass, Socks5BypassHandler.Instance() },
            { HandleStep.Socks5File, Socks5FileHandler.Instance() },
            { HandleStep.Socks5SessionAPI, Socks5SessionAPIHandler.Instance() },
            { HandleStep.Proxy, ProxyHandler.Instance() },
            { HandleStep.Tunnel, TunnelHandler.Instance() },
            { HandleStep.HandleFileRequest, FileRequestHandler.Instance() },
            { HandleStep.HandleSessionAPI, SessionAPIHandler.Instance() },
            { HandleStep.HandleSessionWebSocket, SessionWebSocketHandler.Instance() },
        };

        #region High-Performance Logging

        [LoggerMessage(
            EventId = 1101,
            Level = LogLevel.Error,
            Message = "Server Certificate Error: {ErrorMessage}")]
        private static partial void LogCertificateError(ILogger logger, string errorMessage);

        [LoggerMessage(
            EventId = 1102,
            Level = LogLevel.Error,
            Message = "CA Certificate Error: {ErrorMessage}")]
        private static partial void LogCACertificateError(ILogger logger, string errorMessage);

        [LoggerMessage(
            EventId = 1103,
            Level = LogLevel.Debug,
            Message = "Run step: {step}")]
        private static partial void LogRunStep(ILogger logger, HandleStep step);

        [LoggerMessage(
            EventId = 1104,
            Level = LogLevel.Debug,
            Message = "Next step: {step}")]
        private static partial void LogNextStep(ILogger logger, HandleStep step);

        #endregion

        // set by ProxyService from DetailedLogging:LogStep (checked once per run)
        internal static volatile bool LogStepEnabled = false;

        public static async Task Run(System.Net.IPEndPoint inboundEndpoint, TcpClient incomingClient, 
            ProxyMapping mapping, IRoutingLoopDetector loopDetector, 
            SessionAPIConfig sessionAPI, IProxyProvider proxyProvider, IProxyAuthenticator proxyAuthenticator, 
            ISessionManager sessionManager, HostRuleSearcher? hostRuleSearcher, 
            List<CacheRule> cacheRules, CacheManager cacheManager,
            HttpConfig httpOptions, SslClientConfig sslClientOptions, SslServerConfig sslServerOptions,
            DnsConfig dnsOptions, SmartDnsResolver dnsResolver, IDnsProvider dnsProvider,
            WireGuardTunnelManager tunnelManager, ProxyCounters proxyCounters, ILogger logger, 
            CancellationToken ct)
        {
            var incomingEndPoint = incomingClient.Client.RemoteEndPoint;
            if (incomingEndPoint is System.Net.IPEndPoint ipEndPoint)
            {
                if (ipEndPoint.Address.IsIPv4MappedToIPv6)
                {
                    incomingEndPoint = new System.Net.IPEndPoint(ipEndPoint.Address.MapToIPv4(), ipEndPoint.Port);
                }
            }

            logger.LogClientConnected(incomingEndPoint);

            X509Certificate2? serverCertificate, caCertificate;
            try
            {
                serverCertificate = sslServerOptions.ServerCertificate.Certificate;
            }
            catch (Exception ex)
            {
                LogCertificateError(logger, ex.Message);
                incomingClient.Close();
                return;
            }
            try
            {
                caCertificate = sslServerOptions.CACertificate.Certificate;
            }
            catch (Exception ex)
            {
                LogCACertificateError(logger, ex.Message);
                incomingClient.Close();
                return;
            }
            try
            {
                using var context = new SessionContext(
                    inboundEndpoint, incomingClient, incomingEndPoint, 
                    mapping, loopDetector, sessionAPI, 
                    serverCertificate, caCertificate,
                    proxyProvider, proxyAuthenticator, sessionManager,
                    hostRuleSearcher, cacheRules, cacheManager, 
                    httpOptions, sslClientOptions, sslServerOptions, 
                    dnsOptions, dnsResolver, dnsProvider, 
                    tunnelManager, proxyCounters, logger, ct);
                proxyCounters.SessionsCounter?.OnSessionStarted(context);
                var step = HandleStep.Initialize;
                do
                {
                    try
                    {
                        if (LogStepEnabled)
                        {
                            LogRunStep(logger, step);
                        }
                        step = await Handlers[step].Run(context);
                        if (LogStepEnabled)
                        {
                            LogNextStep(logger, step);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or SocketException)
                    {
                        context.Logger.LogExceptionWarning(ex.GetType().Name, ex.Message);
                        step = HandleStep.Terminate;
                    }
                    catch (Exception ex)
                    {
                        logger.LogError("Error (step {step}): {ErrorMessage}", step, ex.Message);
                        step = HandleStep.Terminate;
                    }
                } while (step != HandleStep.Terminate);
                context.CompleteAllRequests();
                proxyCounters.SessionsCounter?.OnSessionEnded(context);
            }
            finally
            {
                incomingClient.Close();
            }
        }
    }
}
