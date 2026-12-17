using Microsoft.Extensions.Hosting;
using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.Network;
using ProxyMapService.Proxy.Socks;
using System.Diagnostics.Eventing.Reader;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using HttpResponseHeader = ProxyMapService.Proxy.Headers.HttpResponseHeader;

namespace ProxyMapService.Proxy.Handlers
{
    public static partial class HandlerLogExtensions
    {
        /// <summary>
        /// Switches connection lifecycle logging on/off (DetailedLogging:LogConnections, set by ProxyService).
        /// Off by default. When disabled, Information-level connect/disconnect messages are suppressed;
        /// warnings (connection failed, etc.) still pass through.
        /// </summary>
        public static volatile bool ConnectionLogEnabled = false;

        /// <summary>
        /// Switches successful TLS handshake logging on/off (DetailedLogging:LogTlsHandshake, set by ProxyService).
        /// Off by default. Failed handshakes are warnings and are always logged.
        /// </summary>
        public static volatile bool TlsHandshakeLogEnabled = false;

        /// <summary>
        /// Switches HTTP version switch logging on/off (DetailedLogging:LogProtocolSwitch, set by ProxyService).
        /// Off by default. Covers h2 detection, HTTP/1.1 downgrade for host override/cache rules
        /// and HTTP/1.1 -> HTTP/2 translation messages.
        /// </summary>
        public static volatile bool ProtocolSwitchLogEnabled = false;

        /// <summary>
        /// Switches response source logging on/off (DetailedLogging:LogResponseSource, set by ProxyService).
        /// Off by default. Covers "Response served from file/cache" messages.
        /// </summary>
        public static volatile bool ResponseSourceLogEnabled = false;

        /// <summary>
        /// Switches client User-Agent logging on/off (DetailedLogging:LogClientUserAgent, set by ProxyService).
        /// Off by default. Covers TlsClientType.Auto resolution messages: the browser family
        /// resolved from the client User-Agent, and the fallback when no User-Agent is known.
        /// </summary>
        public static volatile bool ClientUserAgentLogEnabled = false;

        [LoggerMessage(
            EventId = 1201,
            Level = LogLevel.Information,
            Message = "Client connected from {remoteEndPoint}.")]
        private static partial void LogClientConnectedInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        public static void LogClientConnected(this ILogger logger, System.Net.EndPoint? remoteEndPoint)
        {
            if (!ConnectionLogEnabled) return;
            logger.LogClientConnectedInternal(remoteEndPoint);
        }

        [LoggerMessage(
            EventId = 1202,
            Level = LogLevel.Information,
            Message = "Connected to server {remoteEndPoint} (direct connection).")]
        private static partial void LogBypassServerConnectedInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1202,
            Level = LogLevel.Information,
            Message = "Connected to server {hostname}:{port} ({remoteEndPoint}) (direct connection).")]
        private static partial void LogBypassServerConnectedInternal2(this ILogger logger, string hostname, int port, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1203,
            Level = LogLevel.Information,
            Message = "Connected to http proxy server {remoteEndPoint}.")]
        private static partial void LogHttpProxyServerConnectedInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1203,
            Level = LogLevel.Information,
            Message = "Connected to http proxy server {hostname}:{port} ({remoteEndPoint}).")]
        private static partial void LogHttpProxyServerConnectedInternal2(this ILogger logger, string hostname, int port, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1204,
            Level = LogLevel.Information,
            Message = "Connected to socks4 proxy server {remoteEndPoint}.")]
        private static partial void LogSocks4ProxyServerConnectedInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1204,
            Level = LogLevel.Information,
            Message = "Connected to socks4 proxy server {hostname}:{port} ({remoteEndPoint}).")]
        private static partial void LogSocks4ProxyServerConnectedInternal2(this ILogger logger, string hostname, int port, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1205,
            Level = LogLevel.Information,
            Message = "Connected to socks5 proxy server {remoteEndPoint}.")]
        private static partial void LogSocks5ProxyServerConnectedInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1205,
            Level = LogLevel.Information,
            Message = "Connected to socks5 proxy server {hostname}:{port} ({remoteEndPoint}).")]
        private static partial void LogSocks5ProxyServerConnectedInternal2(this ILogger logger, string hostname, int port, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1206,
            Level = LogLevel.Information,
            Message = "Connected to server {hostname}:{port}.")]
        private static partial void LogServerConnectedInternal(this ILogger logger, string hostname, int port);

        [LoggerMessage(
            EventId = 1207,
            Level = LogLevel.Information,
            Message = "Connected to server {hostname}:{port} via http proxy {proxyHost}:{proxyPort}.")]
        private static partial void LogServerConnectedViaHttpProxy(this ILogger logger, string hostname, int port, string proxyHost, int proxyPort);

        [LoggerMessage(
            EventId = 1208,
            Level = LogLevel.Information,
            Message = "Connected to server {hostname}:{port} via socks4 proxy {proxyHost}:{proxyPort}.")]
        private static partial void LogServerConnectedViaSocks4Proxy(this ILogger logger, string hostname, int port, string proxyHost, int proxyPort);

        [LoggerMessage(
            EventId = 1209,
            Level = LogLevel.Information,
            Message = "Connected to server {hostname}:{port} via socks5 proxy {proxyHost}:{proxyPort}.")]
        private static partial void LogServerConnectedViaSocks5Proxy(this ILogger logger, string hostname, int port, string proxyHost, int proxyPort);

        [LoggerMessage(
            EventId = 1210,
            Level = LogLevel.Warning,
            Message = "Connection to proxy server {remoteEndPoint} failed. {message}")]
        private static partial void LogProxyServerConnectionFailedInternal(this ILogger logger, string message, System.Net.EndPoint remoteEndPoint);

        [LoggerMessage(
            EventId = 1210,
            Level = LogLevel.Warning,
            Message = "Connection to proxy server {hostname}:{port} ({remoteEndPoint}) failed. {message}")]
        private static partial void LogProxyServerConnectionFailedInternal2(this ILogger logger, string message, string hostname, int port, System.Net.EndPoint remoteEndPoint);

        [LoggerMessage(
            EventId = 1211,
            Level = LogLevel.Warning,
            Message = "HTTP connection to server {hostname}:{port} failed. {message}")]
        private static partial void LogHttpConnectionFailedInternal(this ILogger logger, string message, string hostname, int port);

        [LoggerMessage(
            EventId = 1211,
            Level = LogLevel.Warning,
            Message = "HTTP connection to server {hostname}:{port} via {proxyHost}:{proxyPort} failed. {message}")]
        private static partial void LogHttpConnectionFailedInternal2(this ILogger logger, string message, string hostname, int port, string proxyHost, int proxyPort);

        [LoggerMessage(
            EventId = 1216,
            Level = LogLevel.Warning,
            Message = "Bypass connection to server {remoteEndPoint} failed. {message}")]
        private static partial void LogBypassConnectionFailedInternal(this ILogger logger, string message, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1216,
            Level = LogLevel.Warning,
            Message = "Bypass connection to server {hostname}:{port} ({remoteEndPoint}) failed. {message}")]
        private static partial void LogBypassConnectionFailedInternal2(this ILogger logger, string message, string hostname, int port, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1212,
            Level = LogLevel.Warning,
            Message = "SOCKS4 connection to server {hostname}:{port} failed. {message}")]
        private static partial void LogSocks4ConnectionFailedInternal(this ILogger logger, string message, string hostname, int port);

        [LoggerMessage(
            EventId = 1212,
            Level = LogLevel.Warning,
            Message = "SOCKS4 connection to server {hostname}:{port} via {proxyHost}:{proxyPort} failed. {message}")]
        private static partial void LogSocks4ConnectionFailedInternal2(this ILogger logger, string message, string hostname, int port, string proxyHost, int proxyPort);

        [LoggerMessage(
            EventId = 1213,
            Level = LogLevel.Warning,
            Message = "SOCKS5 authentication on server {hostname}:{port} failed. {message}")]
        private static partial void LogSocks5AuthFailedInternal(this ILogger logger, string message, string hostname, int port);

        [LoggerMessage(
            EventId = 1213,
            Level = LogLevel.Warning,
            Message = "SOCKS5 authentication on server {hostname}:{port} via {proxyHost}:{proxyPort} failed. {message}")]
        private static partial void LogSocks5AuthFailedInternal2(this ILogger logger, string message, string hostname, int port, string proxyHost, int proxyPort);

        [LoggerMessage(
            EventId = 1214,
            Level = LogLevel.Warning,
            Message = "Bad SOCKS5 connect request to server {hostname}:{port}. {message}")]
        private static partial void LogSocks5BadConnectRequestInternal(this ILogger logger, string message, string hostname, int port);

        [LoggerMessage(
            EventId = 1214,
            Level = LogLevel.Warning,
            Message = "Bad SOCKS5 connect request to server {hostname}:{port} via {proxyHost}:{proxyPort}. {message}")]
        private static partial void LogSocks5BadConnectRequestInternal2(this ILogger logger, string message, string hostname, int port, string proxyHost, int proxyPort);

        [LoggerMessage(
            EventId = 1215,
            Level = LogLevel.Warning,
            Message = "SOCKS5 connection to server {hostname}:{port} failed. {message}")]
        private static partial void LogSocks5ConnectionFailedInternal(this ILogger logger, string message, string hostname, int port);

        [LoggerMessage(
            EventId = 1215,
            Level = LogLevel.Warning,
            Message = "SOCKS5 connection to server {hostname}:{port} via {proxyHost}:{proxyPort} failed. {message}")]
        private static partial void LogSocks5ConnectionFailedInternal2(this ILogger logger, string message, string hostname, int port, string proxyHost, int proxyPort);

        [LoggerMessage(
            EventId = 1221,
            Level = LogLevel.Information,
            Message = "Client {remoteEndPoint} disconnected.")]
        private static partial void LogClientDisconnectedInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        public static void LogClientDisconnected(this ILogger logger, System.Net.EndPoint? remoteEndPoint)
        {
            if (!ConnectionLogEnabled) return;
            logger.LogClientDisconnectedInternal(remoteEndPoint);
        }

        [LoggerMessage(
            EventId = 1222,
            Level = LogLevel.Information,
            Message = "Server {remoteEndPoint} disconnected.")]
        private static partial void LogBypassServerDisconnectedInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        public static void LogBypassServerDisconnected(this ILogger logger, System.Net.EndPoint? remoteEndPoint)
        {
            if (!ConnectionLogEnabled) return;
            logger.LogBypassServerDisconnectedInternal(remoteEndPoint);
        }

        [LoggerMessage(
            EventId = 1223,
            Level = LogLevel.Information,
            Message = "Proxy server {remoteEndPoint} disconnected.")]
        private static partial void LogProxyServerDisconnectedInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        public static void LogProxyServerDisconnected(this ILogger logger, System.Net.EndPoint? remoteEndPoint)
        {
            if (!ConnectionLogEnabled) return;
            logger.LogProxyServerDisconnectedInternal(remoteEndPoint);
        }

        [LoggerMessage(
            EventId = 1231,
            Level = LogLevel.Information,
            Message = "Response served from file: {filePath}")]
        private static partial void LogResponseFromFileInternal(this ILogger logger, string filePath);

        public static void LogResponseFromFile(this ILogger logger, string filePath)
        {
            if (!ResponseSourceLogEnabled) return;
            logger.LogResponseFromFileInternal(filePath);
        }

        [LoggerMessage(
            EventId = 1232,
            Level = LogLevel.Information,
            Message = "Response served from cache: {filePath}")]
        private static partial void LogResponseFromCacheInternal(this ILogger logger, string filePath);

        public static void LogResponseFromCache(this ILogger logger, string filePath)
        {
            if (!ResponseSourceLogEnabled) return;
            logger.LogResponseFromCacheInternal(filePath);
        }

        [LoggerMessage(
            EventId = 1241,
            Level = LogLevel.Warning,
            Message = "Host lookup failed: {hostname}. {ErrorMessage}")]
        public static partial void LogHostError(this ILogger logger, string errorMessage, string hostname);

        [LoggerMessage(
            EventId = 1251,
            Level = LogLevel.Information,
            Message = "TLS handshake with {hostname}:{port} completed successfully.")]
        private static partial void LogClientTLSHandshakeSucceededInternal(this ILogger logger, string hostname, int port);

        [LoggerMessage(
            EventId = 1252,
            Level = LogLevel.Information,
            Message = "TLS handshake with {hostname}:{port} completed successfully, protocol: HTTP/2.")]
        private static partial void LogClientTLSHandshakeSucceededInternal2(this ILogger logger, string hostname, int port);

        [LoggerMessage(
            EventId = 1253,
            Level = LogLevel.Information,
            Message = "TLS handshake with client {remoteEndPoint} completed successfully.")]
        private static partial void LogServerTLSHandshakeSucceededInternal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1254,
            Level = LogLevel.Information,
            Message = "TLS handshake with client {remoteEndPoint} completed successfully, protocol: HTTP/2.")]
        private static partial void LogServerTLSHandshakeSucceededInternal2(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        [LoggerMessage(
            EventId = 1255,
            Level = LogLevel.Warning,
            Message = "TLS handshake with {hostname}:{port} failed. {message}")]
        private static partial void LogClientTLSHandshakeFailedInternal(this ILogger logger, string message, string hostname, int port);

        [LoggerMessage(
            EventId = 1256,
            Level = LogLevel.Warning,
            Message = "TLS handshake with client {remoteEndPoint} failed. {message}")]
        public static partial void LogServerTLSHandshakeFailed(this ILogger logger, System.Net.EndPoint? remoteEndPoint, string message);

        [LoggerMessage(
            EventId = 1261,
            Level = LogLevel.Warning,
            Message = "HTTP proxy authentication required.")]
        public static partial void LogHttpProxyAuthenticationRequired(this ILogger logger);

        [LoggerMessage(
            EventId = 1262,
            Level = LogLevel.Warning,
            Message = "HTTP proxy authentication failed: incorrect credentials.")]
        public static partial void LogHttpProxyIncorrectCredentials(this ILogger logger);

        [LoggerMessage(
            EventId = 1263,
            Level = LogLevel.Warning,
            Message = "SOCKS4 proxy authentication required.")]
        public static partial void LogSocks4ProxyAuthenticationRequired(this ILogger logger);

        [LoggerMessage(
            EventId = 1264,
            Level = LogLevel.Warning,
            Message = "SOCKS4 proxy authentication failed: incorrect credentials.")]
        public static partial void LogSocks4ProxyIncorrectCredentials(this ILogger logger);

        [LoggerMessage(
            EventId = 1265,
            Level = LogLevel.Warning,
            Message = "SOCKS5 proxy authentication required.")]
        public static partial void LogSocks5ProxyAuthenticationRequired(this ILogger logger);

        [LoggerMessage(
            EventId = 1266,
            Level = LogLevel.Warning,
            Message = "SOCKS5 proxy authentication failed: no method 0x{method:X2}.")]
        public static partial void LogSocks5ProxyNoMethod(this ILogger logger, byte method);

        [LoggerMessage(
            EventId = 1267,
            Level = LogLevel.Warning,
            Message = "SOCKS5 proxy authentication failed: unable to parse username and password.")]
        public static partial void LogSocks5ProxyParseUsernamePasswordFailed(this ILogger logger);

        [LoggerMessage(
            EventId = 1268,
            Level = LogLevel.Warning,
            Message = "SOCKS5 proxy authentication failed: incorrect credentials.")]
        public static partial void LogSocks5ProxyIncorrectCredentials(this ILogger logger);

        [LoggerMessage(
            EventId = 1269,
            Level = LogLevel.Warning,
            Message = "Failed to read {Protocol} header.")]
        public static partial void LogReadHeaderFailed(this ILogger logger, string protocol);

        [LoggerMessage(
            EventId = 1270,
            Level = LogLevel.Warning,
            Message = "Unknown protocol. First byte: 0x{FirstByte:X2}")]
        public static partial void LogUnknownProtocol(this ILogger logger, byte firstByte);

        [LoggerMessage(
            EventId = 1271,
            Level = LogLevel.Warning,
            Message = "No target host.")]
        public static partial void LogNoTargetHost(this ILogger logger);

        [LoggerMessage(
            EventId = 1272,
            Level = LogLevel.Warning,
            Message = "Host rejected: {hostname}:{port}")]
        public static partial void LogHostRejected(this ILogger logger, string hostname, int port);

        [LoggerMessage(
            EventId = 1273,
            Level = LogLevel.Warning,
            Message = "Forward HTTP proxy connections are not allowed.")]
        public static partial void LogHttpForwardingRejected(this ILogger logger);

        [LoggerMessage(
            EventId = 1275,
            Level = LogLevel.Warning,
            Message = "HTTP Error {statusCode} {statusText}")]
        public static partial void LogHttpResponse(this ILogger logger, string? statusCode, string? statusText);

        [LoggerMessage(
            EventId = 1276,
            Level = LogLevel.Warning,
            Message = "Bad request.")]
        public static partial void LogBadRequest(this ILogger logger);

        [LoggerMessage(
            EventId = 1277,
            Level = LogLevel.Warning,
            Message = "Bad SOCKS version: 0x{version:X2}.")]
        public static partial void LogBadSocksVersion(this ILogger logger, byte version);

        [LoggerMessage(
            EventId = 1278,
            Level = LogLevel.Warning,
            Message = "Bad SOCKS4 request: 0x{command:X2}.")]
        public static partial void LogSocks4BadRequest(this ILogger logger, byte command);

        [LoggerMessage(
            EventId = 1279,
            Level = LogLevel.Warning,
            Message = "Bad SOCKS5 request.")]
        public static partial void LogSocks5BadRequest(this ILogger logger);

        [LoggerMessage(
            EventId = 1280,
            Level = LogLevel.Warning,
            Message = "Bad HTTP request.")]
        public static partial void LogHttpBadRequest(this ILogger logger);

        [LoggerMessage(
            EventId = 1281,
            Level = LogLevel.Warning,
            Message = "Incomplete HTTP request.")]
        public static partial void LogHttpIncompleteRequest(this ILogger logger);

        [LoggerMessage(
            EventId = 1284,
            Level = LogLevel.Warning,
            Message = "File not found: {path}")]
        public static partial void LogHttpFileNotFound(this ILogger logger, string? path);

        [LoggerMessage(
            EventId = 1285,
            Level = LogLevel.Warning,
            Message = "The HTTP request method is not allowed: {method}")]
        public static partial void LogHttpMethodNotAllowed(this ILogger logger, string? method);

        [LoggerMessage(
            EventId = 1286,
            Level = LogLevel.Warning,
            Message = "Not found: {path}")]
        public static partial void LogHttpNotFound(this ILogger logger, string? path);

        [LoggerMessage(
            EventId = 1287,
            Level = LogLevel.Warning,
            Message = "{ExceptionName}: {ErrorMessage}")]
        public static partial void LogExceptionWarning(this ILogger logger, string exceptionName, string errorMessage);

        [LoggerMessage(
            EventId = 1288,
            Level = LogLevel.Warning,
            Message = "No proxy server.")]
        public static partial void LogNoProxyServer(this ILogger logger);

        [LoggerMessage(
            EventId = 1289,
            Level = LogLevel.Warning,
            Message = "Invalid JSON payload: {ErrorMessage}")]
        public static partial void LogInvalidJsonPayload(this ILogger logger, string errorMessage);

        [LoggerMessage(
            EventId = 1290,
            Level = LogLevel.Warning,
            Message = "Missing or empty {headerName} header.")]
        public static partial void LogHttpHeaderMissing(this ILogger logger, string headerName);

        [LoggerMessage(
            EventId = 1291,
            Level = LogLevel.Warning,
            Message = "Routing loop prevented: connection to {outgoingEndPoint}.")]
        public static partial void LogRoutingLoopPrevented(this ILogger logger, System.Net.IPEndPoint outgoingEndPoint);

        [LoggerMessage(
            EventId = 1292,
            Level = LogLevel.Warning,
            Message = "HTTP Request Header is null ({hostname}:{port}).")]
        private static partial void LogNullHTTPRequestHeaderInternal(this ILogger logger, string hostname, int port);

        [LoggerMessage(
            EventId = 1293,
            Level = LogLevel.Warning,
            Message = "HTTP Response Header is not null ({hostname}:{port}).")]
        private static partial void LogNotNullHTTPResponseHeaderInternal(this ILogger logger, string hostname, int port);

        [LoggerMessage(
            EventId = 1294,
            Level = LogLevel.Warning,
            Message = "Context RequestBodyTracker is not null ({hostname}:{port}).")]
        private static partial void LogNotNullRequestBodyTrackerInternal(this ILogger logger, string hostname, int port);

        [LoggerMessage(
            EventId = 1295,
            Level = LogLevel.Warning,
            Message = "Context ResponseBodyTracker is not null ({hostname}:{port}).")]
        private static partial void LogNotNullResponseBodyTrackerInternal(this ILogger logger, string hostname, int port);

        [LoggerMessage(
            EventId = 1296,
            Level = LogLevel.Warning,
            Message = "Tail is not null.")]
        public static partial void LogTailIsNotNull(this ILogger logger);

        [LoggerMessage(
            EventId = 1297,
            Level = LogLevel.Information,
            Message = "Detected HTTP/2 protocol from client {remoteEndPoint}.")]
        private static partial void LogDetectedClientHTTP2Internal(this ILogger logger, System.Net.EndPoint? remoteEndPoint);

        public static void LogDetectedClientHTTP2(this ILogger logger, System.Net.EndPoint? remoteEndPoint)
        {
            if (!ProtocolSwitchLogEnabled) return;
            logger.LogDetectedClientHTTP2Internal(remoteEndPoint);
        }

        [LoggerMessage(
            EventId = 1298,
            Level = LogLevel.Information,
            Message = "HTTP/1.1 -> HTTP/2 translation: client {ClientEndPoint} speaks HTTP/1.1, upstream {Hostname}:{Port} negotiated h2")]
        private static partial void LogHttp1to2TranslationInternal(this ILogger logger, System.Net.EndPoint? clientEndPoint, string hostname, int port);

        [LoggerMessage(
            EventId = 1315,
            Level = LogLevel.Information,
            Message = "Client {Client} is switched to HTTP/1.1 for {Host}: Host override or cache rules need to inspect and modify requests")]
        private static partial void LogIncomingDowngradedToHttp1Internal(this ILogger logger, System.Net.EndPoint? client, HostAddress host);

        public static void LogIncomingDowngradedToHttp1(this ILogger logger, System.Net.EndPoint? client, HostAddress host)
        {
            if (!ProtocolSwitchLogEnabled) return;
            logger.LogIncomingDowngradedToHttp1Internal(client, host);
        }

        [LoggerMessage(
            EventId = 1316,
            Level = LogLevel.Warning,
            Message = "Cannot switch client {Client} to HTTP/1.1 for {Host}: {Reason}. Host override and caching are not applied to this session")]
        public static partial void LogIncomingDowngradeImpossible(this ILogger logger, System.Net.EndPoint? client, HostAddress host, string reason);

        [LoggerMessage(
            EventId = 1317,
            Level = LogLevel.Information,
            Message = "TLS record split ({Spec}) applied to the ClientHello for {Hostname}:{Port}")]
        private static partial void LogTlsRecordSplitInternal(this ILogger logger, string spec, string hostname, int port);

        [LoggerMessage(
            EventId = 1319,
            Level = LogLevel.Warning,
            Message = "TLS record split: invalid split specification '{Spec}', record splitting is disabled for this connection")]
        private static partial void LogSpecParseFailedInternal(this ILogger logger, string spec, Exception ex);

        public static void LogTlsRecordSplit(this ILogger logger, string spec, HostAddress host)
        {
            if (!TlsHandshakeLogEnabled) return;
            logger.LogTlsRecordSplitInternal(spec, host.Hostname, host.Port);
        }

        public static void LogSpecParseFailed(this ILogger logger, string spec, Exception ex)
        {
            logger.LogSpecParseFailedInternal(spec, ex);
        }

        [LoggerMessage(
            EventId = 1320,
            Level = LogLevel.Warning,
            Message = "Reverse proxy mode on port {Port} is not configured: ReverseProxy:Target:Host is missing")]
        public static partial void LogReverseProxyNotConfigured(this ILogger logger, int port);

        [LoggerMessage(
            EventId = 1321,
            Level = LogLevel.Warning,
            Message = "Reverse proxy on port {Port}: Action = File requires a parsed HTTP request; non-HTTP connection is terminated")]
        public static partial void LogReverseProxyFileRequiresHttp(this ILogger logger, int port);

        [LoggerMessage(
            EventId = 1322,
            Level = LogLevel.Information,
            Message = "WebSocket client disconnected without close handshake (session {SessionId}).")]
        private static partial void LogWebSocketClosedPrematurelyInternal(this ILogger logger, string sessionId);

        public static void LogWebSocketClosedPrematurely(this ILogger logger, string sessionId)
        {
            if (!ConnectionLogEnabled) return;
            logger.LogWebSocketClosedPrematurelyInternal(sessionId);
        }

        [LoggerMessage(
            EventId = 1323,
            Level = LogLevel.Information,
            Message = "WebSocket session {SessionId} cancelled.")]
        private static partial void LogWebSocketCancelledInternal(this ILogger logger, string sessionId);

        public static void LogWebSocketCancelled(this ILogger logger, string sessionId)
        {
            if (!ConnectionLogEnabled) return;
            logger.LogWebSocketCancelledInternal(sessionId);
        }

        private static System.Net.EndPoint? GetTcpClientRemoteEndPoint(TcpClient client)
        {
            var remoteEndPoint = client.Client.RemoteEndPoint;
            if (remoteEndPoint is System.Net.IPEndPoint ipEndPoint)
            {
                if (ipEndPoint.Address.IsIPv4MappedToIPv6)
                {
                    return new System.Net.IPEndPoint(ipEndPoint.Address.MapToIPv4(), ipEndPoint.Port);
                }
            }
            return remoteEndPoint;
        }

        public static void LogBypassConnectionFailed(this ILogger logger, string message, System.Net.EndPoint? remoteEndPoint, HostAddress host)
        {
            if (host.IsHostnameIP())
            {
                logger.LogBypassConnectionFailedInternal(message, remoteEndPoint);
            }
            else
            {
                logger.LogBypassConnectionFailedInternal2(message, host.Hostname, host.Port, remoteEndPoint);
            }
        }

        public static void LogBypassServerConnected(this ILogger logger, System.Net.EndPoint? remoteEndPoint, HostAddress host)
        {
            if (!ConnectionLogEnabled) return;
            if (host.IsHostnameIP())
            {
                logger.LogBypassServerConnectedInternal(remoteEndPoint);
            }
            else
            {
                logger.LogBypassServerConnectedInternal2(host.Hostname, host.Port, remoteEndPoint);
            }
        }

        public static void LogHttpProxyServerConnected(this ILogger logger, System.Net.EndPoint? remoteEndPoint, ProxyServer proxyServer)
        {
            if (!ConnectionLogEnabled) return;
            if (HostAddress.IsHostnameIP(proxyServer.Host))
            {
                logger.LogHttpProxyServerConnectedInternal(remoteEndPoint);
            }
            else
            {
                logger.LogHttpProxyServerConnectedInternal2(proxyServer.Host, proxyServer.Port, remoteEndPoint);
            }
        }

        public static void LogSocks4ProxyServerConnected(this ILogger logger, System.Net.EndPoint? remoteEndPoint, ProxyServer proxyServer)
        {
            if (!ConnectionLogEnabled) return;
            if (HostAddress.IsHostnameIP(proxyServer.Host))
            {
                logger.LogSocks4ProxyServerConnectedInternal(remoteEndPoint);
            }
            else
            {
                logger.LogSocks4ProxyServerConnectedInternal2(proxyServer.Host, proxyServer.Port, remoteEndPoint);
            }
        }

        public static void LogSocks5ProxyServerConnected(this ILogger logger, System.Net.EndPoint? remoteEndPoint, ProxyServer proxyServer)
        {
            if (!ConnectionLogEnabled) return;
            if (HostAddress.IsHostnameIP(proxyServer.Host))
            {
                logger.LogSocks5ProxyServerConnectedInternal(remoteEndPoint);
            }
            else
            {
                logger.LogSocks5ProxyServerConnectedInternal2(proxyServer.Host, proxyServer.Port, remoteEndPoint);
            }
        }

        public static void LogServerConnectedViaHttpProxy(this ILogger logger, HostAddress host, ProxyServer? proxyServer)
        {
            if (!ConnectionLogEnabled) return;
            if (proxyServer != null)
            {
                logger.LogServerConnectedViaHttpProxy(host.Hostname, host.Port, proxyServer.Host, proxyServer.Port);
            }
            else
            {
                logger.LogServerConnectedInternal(host.Hostname, host.Port);
            }
        }

        public static void LogServerConnectedViaSocks4Proxy(this ILogger logger, HostAddress host, ProxyServer? proxyServer)
        {
            if (!ConnectionLogEnabled) return;
            if (proxyServer != null)
            {
                logger.LogServerConnectedViaSocks4Proxy(host.Hostname, host.Port, proxyServer.Host, proxyServer.Port);
            }
            else
            {
                logger.LogServerConnectedInternal(host.Hostname, host.Port);
            }
        }

        public static void LogServerConnectedViaSocks5Proxy(this ILogger logger, HostAddress host, ProxyServer? proxyServer)
        {
            if (!ConnectionLogEnabled) return;
            if (proxyServer != null)
            {
                logger.LogServerConnectedViaSocks5Proxy(host.Hostname, host.Port, proxyServer.Host, proxyServer.Port);
            }
            else
            {
                logger.LogServerConnectedInternal(host.Hostname, host.Port);
            }
        }

        public static void LogProxyServerConnectionFailed(this ILogger logger, string message, System.Net.EndPoint remoteEndPoint, ProxyServer proxyServer)
        {
            if (HostAddress.IsHostnameIP(proxyServer.Host))
            {
                logger.LogProxyServerConnectionFailedInternal(message, remoteEndPoint);
            }
            else
            {
                logger.LogProxyServerConnectionFailedInternal2(message, proxyServer.Host, proxyServer.Port, remoteEndPoint);
            }
        }

        public static void LogHttpConnectionFailed(this ILogger logger, HttpResponseHeader? responseHttp, HostAddress host, ProxyServer? proxyServer)
        {
            string message = responseHttp != null ? $"{responseHttp.StatusCode} {responseHttp.StatusText}" : "response it empty";
            if (proxyServer != null)
            {
                logger.LogHttpConnectionFailedInternal2(message, host.Hostname, host.Port, proxyServer.Host, proxyServer.Port);
            }
            else
            {
                logger.LogHttpConnectionFailedInternal(message, host.Hostname, host.Port);
            }
        }

        public static void LogSocks4ConnectionFailed(this ILogger logger, Socks4Command command, HostAddress host, ProxyServer? proxyServer)
        {
            string message = command.ToLogMessage();
            if (proxyServer != null)
            {
                logger.LogSocks4ConnectionFailedInternal2(message, host.Hostname, host.Port, proxyServer.Host, proxyServer.Port);
            }
            else
            {
                logger.LogSocks4ConnectionFailedInternal(message, host.Hostname, host.Port);
            }
        }

        public static void LogSocks5AuthFailed(this ILogger logger, Socks5Status status, HostAddress host, ProxyServer? proxyServer)
        {
            string message = status.ToLogMessage();
            if (proxyServer != null)
            {
                logger.LogSocks5AuthFailedInternal2(message, host.Hostname, host.Port, proxyServer.Host, proxyServer.Port);
            }
            else
            {
                logger.LogSocks5AuthFailedInternal(message, host.Hostname, host.Port);
            }
        }

        public static void LogSocks5BadConnectRequest(this ILogger logger, Socks5Status status, HostAddress host, ProxyServer? proxyServer)
        {
            string message = status.ToLogMessage();
            if (proxyServer != null)
            {
                logger.LogSocks5BadConnectRequestInternal2(message, host.Hostname, host.Port, proxyServer.Host, proxyServer.Port);
            }
            else
            {
                logger.LogSocks5BadConnectRequestInternal(message, host.Hostname, host.Port);
            }
        }

        public static void LogSocks5ConnectionFailed(this ILogger logger, Socks5Status status, HostAddress host, ProxyServer? proxyServer)
        {
            string message = status.ToLogMessage();
            if (proxyServer != null)
            {
                logger.LogSocks5ConnectionFailedInternal2(message, host.Hostname, host.Port, proxyServer.Host, proxyServer.Port);
            }
            else
            {
                logger.LogSocks5ConnectionFailedInternal(message, host.Hostname, host.Port);
            }
        }

        public static void LogClientTLSHandshakeSucceeded(this ILogger logger, HostAddress host, SslApplicationProtocol negotiatedProtocol)
        {
            if (!TlsHandshakeLogEnabled) return;
            if (negotiatedProtocol == SslApplicationProtocol.Http2)
            {
                logger.LogClientTLSHandshakeSucceededInternal2(host.Hostname, host.Port);
            }
            else
            {
                logger.LogClientTLSHandshakeSucceededInternal(host.Hostname, host.Port);
            }
        }

        public static void LogServerTLSHandshakeSucceeded(this ILogger logger, System.Net.EndPoint? remoteEndPoint, SslApplicationProtocol negotiatedProtocol)
        {
            if (!TlsHandshakeLogEnabled) return;
            if (negotiatedProtocol == SslApplicationProtocol.Http2)
            {
                logger.LogServerTLSHandshakeSucceededInternal2(remoteEndPoint);
            }
            else
            {
                logger.LogServerTLSHandshakeSucceededInternal(remoteEndPoint);
            }
        }

        public static void LogClientTLSHandshakeFailed(this ILogger logger, string message, HostAddress host)
        {
            logger.LogClientTLSHandshakeFailedInternal(message, host.Hostname, host.Port);
        }

        public static void LogNullHTTPRequestHeader(this ILogger logger, HostAddress host)
        {
            logger.LogNullHTTPRequestHeaderInternal(host.Hostname, host.Port);
        }

        public static void LogNotNullHTTPResponseHeader(this ILogger logger, HostAddress host)
        {
            logger.LogNotNullHTTPResponseHeaderInternal(host.Hostname, host.Port);
        }

        public static void LogNotNullRequestBodyTracker(this ILogger logger, HostAddress host)
        {
            logger.LogNotNullRequestBodyTrackerInternal(host.Hostname, host.Port);
        }

        public static void LogNotNullResponseBodyTracker(this ILogger logger, HostAddress host)
        {
            logger.LogNotNullResponseBodyTrackerInternal(host.Hostname, host.Port);
        }

        public static void LogHttp1to2Translation(this ILogger logger, System.Net.EndPoint? clientEndPoint, HostAddress host)
        {
            if (!ProtocolSwitchLogEnabled) return;
            logger.LogHttp1to2TranslationInternal(clientEndPoint, host.Hostname, host.Port);
        }

        [LoggerMessage(
            EventId = 1324,
            Level = LogLevel.Information,
            Message = "Client User-Agent '{userAgent}' resolved to TlsClientType={tlsClientType} for [{hostname}:{port}]")]
        private static partial void LogClientUserAgentResolvedInternal(this ILogger logger, string? userAgent, string tlsClientType, string hostname, int port);

        public static void LogClientUserAgentResolved(this ILogger logger, string? userAgent, TlsClientType tlsClientType, HostAddress host)
        {
            if (!ClientUserAgentLogEnabled) return;
            logger.LogClientUserAgentResolvedInternal(userAgent, tlsClientType.ToString(), host.Hostname, host.Port);
        }

        [LoggerMessage(
            EventId = 1325,
            Level = LogLevel.Warning,
            Message = "TlsClientType=Auto but no client User-Agent is known for [{hostname}:{port}]: falling back to Native")]
        private static partial void LogClientUserAgentUnknownInternal(this ILogger logger, string hostname, int port);

        public static void LogClientUserAgentUnknown(this ILogger logger, HostAddress host)
        {
            if (!ClientUserAgentLogEnabled) return;
            logger.LogClientUserAgentUnknownInternal(host.Hostname, host.Port);
        }
    }
}
