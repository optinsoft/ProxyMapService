using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProxyMapService.Interfaces;
using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Responses;
using ProxyMapService.Utils;

namespace ProxyMapService.Controllers
{
    /// <summary>
    /// Read-only view of the configuration as loaded by the running proxy service
    /// (exactly what the runtime uses). Secrets are masked on the server side, before
    /// serialization: a secret written as "${ENV_VARIABLE}" is returned as the
    /// placeholder itself, every other secret value is returned as "***".
    /// </summary>
    [Authorize]
    [Route("[controller]")]
    [ApiController]
    public class RulesController(IProxyService service) : ControllerBase
    {
        [HttpGet]
        public ActionResult<RulesResponse> GetRules()
        {
            var proxyMappings = service.GetProxyMappings();
            return Ok(new RulesResponse
            {
                loadedAt = service.GetConfigLoadedAt()?.ToString("yyyy-MM-dd HH:mm:ss"),
                started = service.Started,
                proxyMappings = proxyMappings?.Select(BuildMapping).ToList() ?? [],
                hostRules = service.GetHostRules().Select(BuildHostRule).ToList(),
                globalDefaults = BuildGlobalDefaults()
            });
        }

        private GlobalDefaultsResponse? BuildGlobalDefaults()
        {
            var http = service.GetHttpOptions();
            var sslClient = service.GetSslClientOptions();
            var sslServer = service.GetSslServerOptions();
            var dns = service.GetDnsOptions();
            var sessionAPI = service.GetSessionAPI();
            if (http == null && sslClient == null && sslServer == null && dns == null && sessionAPI == null)
            {
                return null;
            }
            return new GlobalDefaultsResponse
            {
                http = BuildHttpDefaults(http ?? new HttpConfig()),
                sslClientOptions = BuildSslClientDefaults(sslClient ?? new SslClientConfig()),
                sslServerOptions = BuildSslServerDefaults(sslServer),
                dnsOptions = BuildDnsDefaults(dns ?? new DnsConfig()),
                sessionAPI = BuildSessionAPI(sessionAPI ?? new SessionAPIConfig()),
                clientHelloPeekTimeoutMs = (int)TlsDetectionConfig.ClientHelloPeekTimeout.TotalMilliseconds
            };
        }

        private static PortMappingResponse BuildMapping(ProxyMapping mapping)
        {
            var listen = mapping.Listen;
            return new PortMappingResponse
            {
                startPort = listen.PortRange.Start,
                endPort = listen.PortRange.End,
                ipAddress = listen.IPAddress,
                mode = listen.Mode.ToString(),
                action = listen.Action.ToString(),
                rejectHttpProxy = listen.RejectHttpProxy,
                ignoreHostRules = listen.IgnoreHostRules,
                decryptSSL = listen.DecryptSSL,
                ignoreCertificateErrors = listen.IgnoreCertificateErrors,
                sslMode = listen.SslMode.ToString(),
                upstreamSslMode = listen.UpstreamSslMode.ToString(),
                tlsRecordSplit = listen.TlsRecordSplit,
                enableTranslateH1ToH2 = listen.EnableTranslateH1ToH2,
                disableDowngradeToHttp1ForCache = listen.DisableDowngradeToHttp1ForCache,
                enableDowngradeToHttp1ForOverwrittenHost = listen.EnableDowngradeToHttp1ForOverwrittenHost,
                stickyProxyLifetime = listen.StickyProxyLifetime,
                rootDir = mapping.RootDir,
                authentication = BuildAuthentication(mapping.Authentication),
                proxyServer = BuildProxyServer(mapping.ProxyServer),
                proxyServers = mapping.ProxyServers.Items.Select(BuildProxyServer).ToList(),
                reverseProxy = BuildReverseProxy(mapping.ReverseProxy),
                requestHeaders = BuildHeadersRule(mapping.RequestHeaders),
                responseHeaders = BuildHeadersRule(mapping.ResponseHeaders),
                sslClientOptions = BuildSslClientOverride(mapping.SslClientOptions),
                sslServerOptions = BuildSslServerOverride(mapping.SslServerOptions),
                dnsOptions = BuildDnsOverride(mapping.DnsOptions),
                cacheRules = mapping.CacheRules != null ? mapping.CacheRules.Items.Select(BuildCacheRule).ToList() : null,
                wireGuardTunnel = mapping.WireGuardTunnel
            };
        }

        private static HostRuleResponse BuildHostRule(HostRule rule, int order)
        {
            return new HostRuleResponse
            {
                order = order,
                hostName = rule.HostName,
                hostPort = rule.HostPort,
                pattern = rule.Pattern,
                action = rule.Action.ToString(),
                overrideHostName = rule.OverrideHostName,
                overrideHostPort = rule.OverrideHostPort,
                decryptSSL = rule.DecryptSSL,
                ignoreCertificateErrors = rule.IgnoreCertificateErrors,
                sslMode = rule.SslMode?.ToString(),
                upstreamSslMode = rule.UpstreamSslMode?.ToString(),
                tlsRecordSplit = rule.TlsRecordSplit,
                enableTranslateH1ToH2 = rule.EnableTranslateH1ToH2,
                disableDowngradeToHttp1ForCache = rule.DisableDowngradeToHttp1ForCache,
                enableDowngradeToHttp1ForOverwrittenHost = rule.EnableDowngradeToHttp1ForOverwrittenHost,
                wireGuardTunnel = rule.WireGuardTunnel,
                rootDir = rule.RootDir,
                proxyServer = BuildProxyServer(rule.ProxyServer),
                requestHeaders = BuildHeadersRule(rule.RequestHeaders),
                responseHeaders = BuildHeadersRule(rule.ResponseHeaders),
                sslClientOptions = BuildSslClientOverride(rule.SslClientOptions),
                sslServerOptions = BuildSslServerOverride(rule.SslServerOptions),
                dnsOptions = BuildDnsOverride(rule.DnsOptions),
                cacheRules = rule.HostCacheRules?.Select(BuildCacheRule).ToList()
            };
        }

        private static AuthenticationResponse BuildAuthentication(Authentication authentication)
        {
            return new AuthenticationResponse
            {
                required = authentication.Required,
                verify = authentication.Verify,
                setAuthentication = authentication.SetAuthentication,
                removeAuthentication = authentication.RemoveAuthentication,
                parseUsernameParameters = authentication.ParseUsernameParameters,
                username = authentication.Username,
                password = SecretMasker.Display(authentication.PasswordSource),
                usernameParametersCount = authentication.UsernameParameters.Count
            };
        }

        private static ProxyServerResponse BuildProxyServer(ProxyServer? proxyServer)
        {
            if (proxyServer == null)
            {
                return null!;
            }
            return new ProxyServerResponse
            {
                host = proxyServer.Host,
                port = proxyServer.Port,
                proxyType = proxyServer.ProxyType.ToString(),
                username = proxyServer.Username,
                password = SecretMasker.Display(proxyServer.PasswordSource),
                resolveIP = proxyServer.ResolveIP,
                usernameParametersCount = proxyServer.UsernameParameters.Count
            };
        }

        private static CacheRuleResponse BuildCacheRule(CacheRule cacheRule)
        {
            return new CacheRuleResponse
            {
                pattern = cacheRule.Pattern,
                acceptPattern = cacheRule.AcceptPattern,
                contentTypePattern = cacheRule.ContentTypePattern,
                maxAge = cacheRule.MaxAge,
                ignoreCacheControl = cacheRule.IgnoreCacheControl
            };
        }

        private static ReverseProxyResponse? BuildReverseProxy(ReverseProxy? reverseProxy)
        {
            if (reverseProxy == null)
            {
                return null;
            }
            return new ReverseProxyResponse
            {
                targetHost = reverseProxy.Target.Host,
                targetPort = reverseProxy.Target.Port,
                serverName = reverseProxy.ServerName
            };
        }

        private static HeadersRuleResponse? BuildHeadersRule(HeadersRule? headersRule)
        {
            if (headersRule == null || headersRule.IsEmpty)
            {
                return null;
            }
            return new HeadersRuleResponse
            {
                set = headersRule.Set,
                remove = headersRule.Remove
            };
        }

        private static SslClientOverrideResponse? BuildSslClientOverride(SslClientConfigOverride? overrideOptions)
        {
            if (overrideOptions == null)
            {
                return null;
            }
            return new SslClientOverrideResponse
            {
                enabledSslProtocols = overrideOptions.EnabledSslProtocols,
                checkCertificateRevocation = overrideOptions.CheckCertificateRevocation,
                applicationProtocols = overrideOptions.ApplicationProtocols,
                tlsClientType = overrideOptions.TlsClientType?.ToString(),
                trustedCAs = overrideOptions.TrustedCAs?.Select(TrustedCa).ToList()
            };
        }

        private static SslServerOverrideResponse? BuildSslServerOverride(SslServerConfigOverride? overrideOptions)
        {
            if (overrideOptions == null)
            {
                return null;
            }
            return new SslServerOverrideResponse
            {
                enabledSslProtocols = overrideOptions.EnabledSslProtocols,
                clientCertificateRequired = overrideOptions.ClientCertificateRequired,
                checkCertificateRevocation = overrideOptions.CheckCertificateRevocation,
                applicationProtocols = overrideOptions.ApplicationProtocols,
                serverCertificate = overrideOptions.ServerCertificate != null ? Certificate(overrideOptions.ServerCertificate) : null,
                caCertificate = overrideOptions.CACertificate != null ? Certificate(overrideOptions.CACertificate) : null
            };
        }

        private static DnsOverrideResponse? BuildDnsOverride(DnsConfigOverride? overrideOptions)
        {
            if (overrideOptions == null)
            {
                return null;
            }
            return new DnsOverrideResponse
            {
                mode = overrideOptions.Mode?.ToString(),
                servers = overrideOptions.Servers,
                includeIpv6 = overrideOptions.IncludeIpv6,
                ipv4First = overrideOptions.Ipv4First,
                failurePenaltySeconds = overrideOptions.FailurePenaltySeconds,
                minCacheTtlSeconds = overrideOptions.MinCacheTtlSeconds,
                maxCacheTtlSeconds = overrideOptions.MaxCacheTtlSeconds
            };
        }

        private static HttpDefaultsResponse BuildHttpDefaults(HttpConfig http)
        {
            return new HttpDefaultsResponse
            {
                userAgent = http.UserAgent,
                enableTranslateH1ToH2 = http.EnableTranslateH1ToH2,
                disableDowngradeToHttp1ForCache = http.DisableDowngradeToHttp1ForCache,
                enableDowngradeToHttp1ForOverwrittenHost = http.EnableDowngradeToHttp1ForOverwrittenHost,
                requestHeaders = BuildHeadersRule(http.RequestHeaders) ?? new HeadersRuleResponse { set = [], remove = [] },
                responseHeaders = BuildHeadersRule(http.ResponseHeaders) ?? new HeadersRuleResponse { set = [], remove = [] }
            };
        }

        private static SslClientDefaultsResponse BuildSslClientDefaults(SslClientConfig sslClient)
        {
            return new SslClientDefaultsResponse
            {
                enabledSslProtocols = sslClient.EnabledSslProtocols,
                checkCertificateRevocation = sslClient.CheckCertificateRevocation,
                applicationProtocols = sslClient.ApplicationProtocols,
                tlsClientType = sslClient.TlsClientType.ToString(),
                trustedCAs = sslClient.TrustedCAs.Select(TrustedCa).ToList()
            };
        }

        private static SslServerDefaultsResponse BuildSslServerDefaults(SslServerConfig? sslServer)
        {
            sslServer ??= new SslServerConfig();
            return new SslServerDefaultsResponse
            {
                enabledSslProtocols = sslServer.EnabledSslProtocols,
                clientCertificateRequired = sslServer.ClientCertificateRequired,
                checkCertificateRevocation = sslServer.CheckCertificateRevocation,
                applicationProtocols = sslServer.ApplicationProtocols,
                serverCertificate = Certificate(sslServer.ServerCertificate),
                caCertificate = Certificate(sslServer.CACertificate)
            };
        }

        private static DnsDefaultsResponse BuildDnsDefaults(DnsConfig dns)
        {
            return new DnsDefaultsResponse
            {
                mode = dns.Mode.ToString(),
                servers = dns.Servers,
                includeIpv6 = dns.IncludeIpv6,
                ipv4First = dns.Ipv4First,
                failurePenaltySeconds = dns.FailurePenaltySeconds,
                minCacheTtlSeconds = dns.MinCacheTtlSeconds,
                maxCacheTtlSeconds = dns.MaxCacheTtlSeconds
            };
        }

        private static SessionAPIResponse BuildSessionAPI(SessionAPIConfig sessionAPI)
        {
            return new SessionAPIResponse
            {
                enabled = sessionAPI.Enabled,
                webSocketsEnabled = sessionAPI.WebSocketsEnabled,
                domain = sessionAPI.Domain,
                stickyProxyLifetime = sessionAPI.StickyProxyLifetime
            };
        }

        private static CertificateResponse Certificate(SslCertificateConfig certificate)
        {
            return new CertificateResponse
            {
                path = certificate.Path,
                password = SecretMasker.Display(certificate.PasswordSource),
                storeLocation = certificate.StoreLocation.ToString(),
                storeName = certificate.StoreName.ToString(),
                subject = certificate.Subject
            };
        }

        private static TrustedCaResponse TrustedCa(TrustedCaConfig ca)
        {
            return new TrustedCaResponse
            {
                pemFile = ca.PemFile,
                cerFile = ca.CerFile,
                storeLocation = ca.StoreLocation,
                storeName = ca.StoreName,
                subject = ca.Subject
            };
        }
    }
}
