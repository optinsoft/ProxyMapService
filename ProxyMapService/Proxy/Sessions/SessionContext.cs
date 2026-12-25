// Ignore Spelling: Proxified, Ssl, Alpn

using ProxyMapService.Proxy;
using ProxyMapService.Proxy.Authenticator;
using ProxyMapService.Proxy.Cache;
using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.Connections;
using ProxyMapService.Proxy.Counters;
using ProxyMapService.Proxy.DnsResolver;
using ProxyMapService.Proxy.Headers;
using ProxyMapService.Proxy.Http;
using ProxyMapService.Proxy.Http2;
using ProxyMapService.Proxy.Network;
using ProxyMapService.Proxy.Providers;
using ProxyMapService.Proxy.RoutingLoopDetector;
using ProxyMapService.Proxy.Tls;
using ProxyMapService.Proxy.WireGuard;
using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using HttpRequestHeader = ProxyMapService.Proxy.Headers.HttpRequestHeader;
using HttpResponseHeader = ProxyMapService.Proxy.Headers.HttpResponseHeader;

namespace ProxyMapService.Proxy.Sessions
{
    public class SessionContext : IDisposable, IHttpLoggersProvider
    {
        private readonly HostAddress _host;
        private HttpRequestHeader? _requestHeader;
        private HttpResponseHeader? _responseHeader;
        private List<CacheRule> _requestCacheRules;
        private int _lastRequestNum = 0;
        private int _lastResponseNum = 0;
        private IOutgoingConnection? _outgoingConnection;
        private CountingStream? _incomingStream;
        private CountingStream? _outgoingStream;

        public System.Net.IPEndPoint InboundEndpoint { get; private set; }
        public TcpClient IncomingClient { get; private set; }
        public IOutgoingConnection? OutgoingConnection 
        {
            get => _outgoingConnection;
            set
            {
                if (_outgoingConnection == value) 
                    return;
                DisposeOutgoingConnection();
                _outgoingConnection = value;
            }
        }
        public ProxyMapping Mapping { get; private set; }
        public IRoutingLoopDetector RoutingLoopDetector { get; private set; }
        public SessionAPIConfig SessionAPI { get; set; }
        public int StickyProxyLifetime { get; set; }
        public SessionAction Action { get; set; }
        public bool DecryptSSL { get; set; }
        /// <summary>
        /// TLS record split specification (see Listen.TlsRecordSplit), taken from the Listen
        /// settings and optionally overridden by a HostRule.
        /// </summary>
        public string? TlsRecordSplit { get; set; }
        public bool IgnoreCertificateErrors { get; set; }
        public SslMode SslMode { get; set; }
        public SslMode UpstreamSslMode { get; set; }
        public bool H1ToH2TranslationEnabled { get; set; }
        public bool DowngradeToHttp1ForCacheEnabled { get; set; }
        public bool DowngradeToHttp1ForOverwrittenHostEnabled { get; set; }
        public bool IgnoreHostRules { get; set; }
        /// <summary>
        /// Rules for editing request headers sent to the upstream server (global HTTP:RequestHeaders
        /// merged with ProxyMapping.RequestHeaders and optionally overridden by a HostRule).
        /// </summary>
        public HeadersRule RequestHeadersRule { get; set; }
        /// <summary>
        /// Rules for editing response headers sent back to the client (global HTTP:ResponseHeaders
        /// merged with ProxyMapping.ResponseHeaders and optionally overridden by a HostRule).
        /// </summary>
        public HeadersRule ResponseHeadersRule { get; set; }
        public SslClientConfig SslClientOptions { get; set; }
        public SslServerConfig SslServerOptions { get; set; }
        public DnsConfig DnsOptions { get; set; }
        public SmartDnsResolver DnsResolver { get; }
        public IDnsProvider DnsProvider { get; set; }
        public WireGuardTunnelManager TunnelManager { get; set; }
        public X509Certificate2? ServerCertificate { get; set; }
        public X509Certificate2? CACertificate { get; set; }
        public IProxyProvider ProxyProvider { get; private set; }
        public IProxyAuthenticator ProxyAuthenticator { get; private set; }
        public ISessionManager SessionManager { get; private set; }
        public HostRuleSearcher? HostRuleSearcher { get; private set; }
        public List<CacheRule> CacheRules { get; set; }
        public CacheManager CacheManager { get; private set; }
        /// <summary>
        /// Configured (HTTP:ConnectUserAgent) User-Agent sent in the CONNECT request
        /// when chaining to an upstream proxy. Distinct from ClientUserAgent, which is
        /// the browser User-Agent of the proxied client (set via the Session API).
        /// </summary>
        public string? ConnectUserAgent { get; private set; }
        /// <summary>
        /// Client (browser) User-Agent set explicitly via the Session API (or taken from
        /// its request headers); used by TlsClientType.Auto to pick the upstream TLS
        /// fingerprint. Not to be confused with ConnectUserAgent.
        /// </summary>
        public string? ClientUserAgent { get; set; }
        /// <summary>
        /// Last HTTP request User-Agent; SetClientUsetAgent() set it. Used by SessionManager
        /// to restore _currentUserAgent when sticky session expired
        /// </summary>
        public string? LastRequestUserAgent { get; set; }
        public ProxyCounters ProxyCounters { get; private set; }
        /// <summary>Unique connection id, assigned by SessionsCounter.OnSessionStarted.</summary>
        public long ConnectionId { get; internal set; }
        /// <summary>UtcNow of the session start, assigned by SessionsCounter.OnSessionStarted.</summary>
        public DateTime StartedAt { get; internal set; }
        /// <summary>Per-connection byte counters; assigned by SessionsCounter.OnSessionStarted.</summary>
        public ConnectionStats? ConnectionStats { get; internal set; }
        public ILogger Logger { get; private set; }
        public CancellationToken Ct { get; private set; }
        public CancellationToken TunnelCt { get; set; }

        public ReadHeaderStream IncomingHeaderStream { get; private set; }
        public ReadHeaderStream OutgoingHeaderStream { get; private set; }

        public CountingStream? IncomingStream 
        { 
            get => _incomingStream; 
            set
            {
                if (_incomingStream == value)
                    return;
                DisposeIncomingStream();
                _incomingStream = value;
            } 
        }
        public CountingStream? OutgoingStream 
        {
            get => _outgoingStream;
            set
            {
                if (_outgoingStream == value) 
                    return;
                DisposeOutgoingStream();
                _outgoingStream = value;
            }
        }

        public System.Net.EndPoint? IncomingEndPoint { get; set; }
        public System.Net.IPEndPoint? OutgoingEndPoint { get; set; }

        public bool IncomingHttp2 { get; set; }
        public bool OutgoingHttp2 { get; set; }

        public ClientHelloInfo? IncomingClientHello { get; set; }
        public SslApplicationProtocol OutgoingNegotiatedAlpn { get; set; } = new();
        public bool TranslateH1ToH2 { get; set; }
        public bool DowngradeIncomingToHttp1 { get; set; }

        /// <summary>
        /// Heuristic used by the request-sending handlers (Bypass/Proxy) to decide whether
        /// the connection to the target will be TLS and therefore the (rewritten) HTTP
        /// request must not be sent before the upstream TLS handshake (it is stashed in
        /// <see cref="PendingOutgoingBytes"/> and injected by TunnelHandler afterwards).
        /// Mirrors the TunnelHandler outgoing-TLS decision for the cases reachable from
        /// those handlers, where the incoming side is plaintext.
        /// </summary>
        public bool IsUpstreamTlsExpected() => UpstreamSslMode switch
        {
            SslMode.Yes => true,
            SslMode.No => false,
            _ => NetworkSecurityHelper.IsStandardTlsPort(Host.Port)
                || (!NetworkSecurityHelper.IsStandardCleartextPort(Host.Port) && SslMode == SslMode.Yes)
        };
        public bool RequiresHttp1Incoming
        {
            get
            {
                if (DowngradeToHttp1ForOverwrittenHostEnabled && Host.Overwritten)
                {
                    return true;
                }
                if (DowngradeToHttp1ForCacheEnabled && CacheRules is { Count: > 0 })
                {
                    return true;
                }
                return false;
            }
        }
        public Http2ClientConnection? OutgoingHttp2Client { get; set; }
        public Http2TrafficObserver? Http2Observer { get; set; }
        public Http2HeaderRewriter? Http2RequestRewriter { get; set; }

        public ProxyType? InboundType { get; set; }

        public HttpRequestHeader? Http { get; set; }
        public Socks4Header? Socks4 { get; set; }
        public Socks5Header? Socks5 { get; set; }
        public HostAddress Host {
            get => _host;
            set
            {
                _host.Assign(value);
            }
        }
        public SessionAction? HostAction { get; set; }
        public ProxyServer? ProxyServer { get; set; }
        public string? WireGuardTunnel { get; set; }
        public bool Proxified { get; set; }
        public bool Bypassed { get; set; }
        public bool FileRequested { get; set; }
        public UsernameParameterList? UsernameParameters { get; set; }
        public string? SessionId { get; set; }
        public int SessionTime { get; set; }
        public string? RootDir { get; set; }
        /// <summary>
        /// The (rewritten) HTTP request that a request-sending handler (Bypass/Proxy)
        /// did NOT send because the upstream connection will be TLS: it must go out only
        /// after the upstream TLS handshake. TunnelHandler injects these bytes into the
        /// tunnel right after the handshake (raw for h1 upstream, prepended to the source
        /// stream of the H1->H2 translation tunnel otherwise). Null — nothing pending.
        /// </summary>
        public byte[]? PendingOutgoingBytes { get; set; }
        /// <summary>
        /// Optional SNI (TLS TargetHost) override for the upstream connection
        /// (ReverseProxy.ServerName). Null — context.Host.Hostname is used.
        /// Affects only the TLS handshake, not the connect endpoint.
        /// </summary>
        public string? UpstreamServerName { get; set; }
        public TunnelState RequestTunnelState { get; private set; }
        public TunnelState ResponseTunnelState { get; private set; }
        public bool SwitchProtocol { get; set; }
        public HttpRequestHeader? RequestHeader
        {
            get => _requestHeader;
            set
            {
                if (_requestHeader == value) return;
                _requestHeader = value;
                if (_requestHeader != null)
                {
                    _requestHeader.RequestNum = Interlocked.Increment(ref _lastRequestNum);
                    RequestHeaderHistory.TryAdd(_requestHeader.RequestNum, _requestHeader);
                    _requestCacheRules = CacheRule.FindRules(_requestHeader.HTTPTargetPath, _requestHeader.Accept, CacheRules);
                }
                else
                {
                    _requestCacheRules = [];
                }
            }
        }
        public HttpResponseHeader? ResponseHeader
        {
            get => _responseHeader;
            set
            {
                if (_responseHeader == value) return;
                _responseHeader = value;
                _responseHeader?.ResponseNum = Interlocked.Increment(ref _lastResponseNum);
            }
        }
        public IHttpBodyTracker? RequestBodyTracker { get; set; }
        public IHttpBodyTracker? ResponseBodyTracker { get; set; }
        public CacheEntry? ResponseCacheEntry { get; set; }
        public FileStream? ResponseCacheFileStream { get; set; }
        public List<CacheRule> RequestCacheRules { get => _requestCacheRules; }
        public bool CachedReply { get; set; }

        public ConcurrentDictionary<int, HttpRequestHeader> RequestHeaderHistory { get; private set; } = new();

        // IHttpLoggersProvider
        public IHttpHeadersLogger? RequestHeadersLogger { get => ProxyCounters.HttpRequestHeadersLogger; }
        public IHttpHeadersLogger? ResponseHeadersLogger { get => ProxyCounters.HttpResponseHeadersLogger; }
        public IHttpCompletionLogger? CompletionLogger { get => ProxyCounters.HttpCompletionLogger; }
        public IHttpBodyLogger? RequestBodyLogger { get => ProxyCounters.HttpRequestBodyLogger; }
        public IHttpBodyLogger? ResponseBodyLogger { get => ProxyCounters.HttpResponseBodyLogger; }
        public string? Inbound
        {
            get => (InboundType switch
            {
                ProxyType.Http => $"http://{InboundEndpoint}",
                ProxyType.Socks4 => $"socks4://{InboundEndpoint}",
                ProxyType.Socks5 => $"socks5://{InboundEndpoint}",
                _ => null
            });
        }
        public string? Mode
        {
            get => (Mapping.Listen.Mode switch {
                ModeEnum.Forward => "Forward",
                ModeEnum.Reverse => "Reverse",
                _ => null
            });
        }
        public string? Route
        {
            get
            {
                string cachePrefix = CachedReply ? "(cache) " : "";
                string transportPrefix = (Transport != null) ? $"[{Transport}] " : "";
                switch (ProxyServer?.ProxyType)
                {
                    case ProxyType.Http:
                        return $"{transportPrefix}{cachePrefix}http://{ProxyServer.Host}:{ProxyServer.Port}";
                    case ProxyType.Socks4:
                        return $"{transportPrefix}{cachePrefix}socks4://{ProxyServer.Host}:{ProxyServer.Port}";
                    case ProxyType.Socks5:
                        return $"{transportPrefix}{cachePrefix}socks5://{ProxyServer.Host}:{ProxyServer.Port}";
                    default:
                        break;
                }
                if (HostAction == null) return null;
                switch (HostAction.Value.ActionValue)
                {
                    case SessionActionEnum.Proxy:
                        return $"{transportPrefix}{cachePrefix}proxy";
                    case SessionActionEnum.Bypass:
                        return $"{transportPrefix}{cachePrefix}direct";
                    case SessionActionEnum.File:
                        return $"{transportPrefix}{cachePrefix}file";
                    case SessionActionEnum.SessionAPI:
                        return $"{transportPrefix}{cachePrefix}session api";
                    default:
                        //SessionActionEnum.Deny
                        return "deny";
                }
            }
        }
        public string? Transport
        {
            get => (WireGuardTunnel != null) ? $"wg:{WireGuardTunnel}" : null;
        }
        public string? TargetHost
        {
            get => ((Host.Hostname.Length == 0) ? null : $"{Host.Hostname}:{Host.Port}");
        }
        public bool ClientHttp2 => IncomingHttp2;
        public bool TargetHttp2 => OutgoingHttp2;

        public SessionContext(System.Net.IPEndPoint inboundEndpoint, TcpClient incomingClient,
            System.Net.EndPoint? incomingEndPoint,  ProxyMapping mapping, 
            IRoutingLoopDetector loopDetector, SessionAPIConfig sessionAPI,
            X509Certificate2? serverCertificate, X509Certificate2? caCertificate,
            IProxyProvider proxyProvider, IProxyAuthenticator proxyAuthenticator,
            ISessionManager sessionManager, HostRuleSearcher? hostRuleSearcher,
            List<CacheRule> cacheRules, CacheManager cacheManager, HttpConfig httpOptions,
            SslClientConfig sslClientOptions, SslServerConfig sslServerOptions,
            DnsConfig dnsOptions, SmartDnsResolver dnsResolver, IDnsProvider dnsProvider,
            WireGuardTunnelManager tunnelManager, ProxyCounters proxyCounters, ILogger logger, 
            CancellationToken ct)
        {
            InboundEndpoint = inboundEndpoint;
            IncomingClient = incomingClient;
            IncomingEndPoint = incomingEndPoint;
            OutgoingEndPoint = null;
            Mapping = mapping;
            RoutingLoopDetector = loopDetector;
            SessionAPI = sessionAPI;
            StickyProxyLifetime = mapping.Listen.StickyProxyLifetime ?? SessionAPI.StickyProxyLifetime;
            Action = mapping.Listen.Action switch {
                ActionEnum.Allow => SessionActionEnum.Proxy,
                ActionEnum.Deny => SessionActionEnum.Deny,
                ActionEnum.Bypass => SessionActionEnum.Bypass,
                ActionEnum.File => SessionActionEnum.File,
                ActionEnum.Proxy => SessionActionEnum.Proxy,
                _ => SessionActionEnum.Proxy
            };
            DecryptSSL = mapping.Listen.DecryptSSL;
            TlsRecordSplit = mapping.Listen.TlsRecordSplit;
            IgnoreCertificateErrors = mapping.Listen.IgnoreCertificateErrors;
            SslMode = mapping.Listen.SslMode;
            UpstreamSslMode = mapping.Listen.UpstreamSslMode;
            H1ToH2TranslationEnabled = mapping.Listen.EnableTranslateH1ToH2 ?? httpOptions.EnableTranslateH1ToH2;
            DowngradeToHttp1ForCacheEnabled = !(mapping.Listen.DisableDowngradeToHttp1ForCache ?? httpOptions.DisableDowngradeToHttp1ForCache);
            DowngradeToHttp1ForOverwrittenHostEnabled = mapping.Listen.EnableDowngradeToHttp1ForOverwrittenHost ?? httpOptions.EnableDowngradeToHttp1ForOverwrittenHost;
            IgnoreHostRules = mapping.Listen.IgnoreHostRules;
            RequestHeadersRule = HeadersRule.Merge(httpOptions.RequestHeaders, mapping.RequestHeaders);
            ResponseHeadersRule = HeadersRule.Merge(httpOptions.ResponseHeaders, mapping.ResponseHeaders);
            ProxyServer = mapping.ProxyServer;
            WireGuardTunnel = mapping.WireGuardTunnel;
            RootDir = mapping.RootDir;
            ServerCertificate = serverCertificate;
            CACertificate = caCertificate;
            ProxyProvider = proxyProvider;
            ProxyAuthenticator = proxyAuthenticator;
            SessionManager = sessionManager;
            HostRuleSearcher = hostRuleSearcher;
            CacheRules = cacheRules;
            CacheManager = cacheManager;
            ConnectUserAgent = httpOptions.UserAgent;
            SslClientOptions = sslClientOptions;
            SslServerOptions = sslServerOptions;
            DnsOptions = dnsOptions;
            DnsResolver = dnsResolver;
            DnsProvider = dnsProvider;
            TunnelManager = tunnelManager;
            ProxyCounters = proxyCounters;
            Logger = logger;
            Ct = ct;
            IncomingHeaderStream = new ReadHeaderStream();
            OutgoingHeaderStream = new ReadHeaderStream();
            _host = new HostAddress("", 0);
            RequestTunnelState = new TunnelState();
            ResponseTunnelState = new TunnelState();
            _requestCacheRules = [];
        }

        public CountingStream CreateIncomingStream()
        {
            var stream = new CountingStream(IncomingClient.GetStream(), this,
                ProxyCounters.IncomingReadCounter, ProxyCounters.IncomingSendCounter,
                RequestTunnelState.TunnelId, ResponseTunnelState.TunnelId);
            IncomingStream = stream;
            return stream;
        }

        public void CreateOutgoingStream()
        {
            if (OutgoingConnection == null) return;
            var stream = new CountingStream(OutgoingConnection.GetStream(), this,
                ProxyCounters.OutgoingReadCounter, ProxyCounters.OutgoingSendCounter,
                ResponseTunnelState.TunnelId, RequestTunnelState.TunnelId);
            OutgoingStream = stream;
        }

        public void CreateResponseCacheFileStream()
        {
            if (ResponseCacheEntry != null)
            {
                DisposeResponseCacheFileStream();
                ResponseCacheFileStream = new FileStream(
                    ResponseCacheEntry.FilePath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    64 * 1024,
                    useAsync: true);
            }
        }

        public void DisposeOutgoingConnection()
        {
            if (_outgoingConnection != null)
            {
                using (_outgoingConnection)
                {
                }
                _outgoingConnection = null;
            }
        }

        public void DisposeIncomingStream()
        {
            if (_incomingStream != null)
            {
                using (_incomingStream)
                {
                }
                _incomingStream = null;
            }
        }

        public void DisposeOutgoingStream()
        {
            if (_outgoingStream != null)
            {
                using (_outgoingStream)
                {
                }
                _outgoingStream = null;
            }
        }

        public void DisposeResponseCacheFileStream()
        {
            if (ResponseCacheFileStream != null)
            {
                using (ResponseCacheFileStream)
                {
                }
                ResponseCacheFileStream = null;
            }
        }

        public void DisposeRequestBodyTracker()
        {
            if (RequestBodyTracker != null)
            {
                using (RequestBodyTracker)
                {
                }
                RequestBodyTracker = null;
            }
        }

        public void DisposeResponseBodyTracker()
        {
            if (ResponseBodyTracker != null)
            {
                using (ResponseBodyTracker)
                {
                }
                ResponseBodyTracker = null;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeIncomingStream();
                DisposeOutgoingStream();
                DisposeOutgoingConnection();
                IncomingHeaderStream.Dispose();
                OutgoingHeaderStream.Dispose();
                DisposeResponseCacheFileStream();
                DisposeRequestBodyTracker();
                DisposeResponseBodyTracker();
                Http2Observer?.Close();
                Http2RequestRewriter?.Dispose();
            }
        }

        public void CompleteRequest(HttpRequestHeader? requestHeader)
        {
            if (requestHeader == null || !requestHeader.TryMarkCompleted()) return;
            RequestHeaderHistory.TryRemove(requestHeader.RequestNum, out _);
            CompletionLogger?.OnHttpCompleted(this, requestHeader);
        }

        public void CompleteAllRequests()
        {
            // finish everything that didn't finish on its own: aborted requests, "until connection close" responses
            foreach (var request in RequestHeaderHistory.OrderBy(kv => kv.Key).Select(kv => kv.Value))
            {
                CompleteRequest(request);
            }
            CompleteRequest(RequestHeader);
        }
    }
}