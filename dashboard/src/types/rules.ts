export interface RulesData {
  loadedAt: string | null
  started: boolean
  proxyMappings: PortMappingData[]
  hostRules: HostRuleData[]
  globalDefaults: GlobalDefaultsData | null
}

export interface PortMappingData {
  startPort: number
  endPort: number
  ipAddress: string | null
  mode: string
  action: string
  rejectHttpProxy: boolean
  ignoreHostRules: boolean
  decryptSSL: boolean
  ignoreCertificateErrors: boolean
  sslMode: string
  upstreamSslMode: string
  tlsRecordSplit: string | null
  enableTranslateH1ToH2: boolean | null
  disableDowngradeToHttp1ForCache: boolean | null
  enableDowngradeToHttp1ForOverwrittenHost: boolean | null
  stickyProxyLifetime: number | null
  rootDir: string | null
  authentication: AuthenticationData | null
  proxyServer: ProxyServerData | null
  proxyServers: ProxyServerData[] | null
  reverseProxy: ReverseProxyData | null
  requestHeaders: HeadersRuleData | null
  responseHeaders: HeadersRuleData | null
  sslClientOptions: SslClientOverrideData | null
  sslServerOptions: SslServerOverrideData | null
  dnsOptions: DnsOverrideData | null
  cacheRules: CacheRuleData[] | null
  wireGuardTunnel: string | null
}

export interface HostRuleData {
  order: number
  hostName: string | null
  hostPort: number | null
  pattern: string | null
  action: string
  overrideHostName: string | null
  overrideHostPort: number | null
  decryptSSL: boolean | null
  ignoreCertificateErrors: boolean | null
  sslMode: string | null
  upstreamSslMode: string | null
  tlsRecordSplit: string | null
  enableTranslateH1ToH2: boolean | null
  disableDowngradeToHttp1ForCache: boolean | null
  enableDowngradeToHttp1ForOverwrittenHost: boolean | null
  wireGuardTunnel: string | null
  rootDir: string | null
  proxyServer: ProxyServerData | null
  requestHeaders: HeadersRuleData | null
  responseHeaders: HeadersRuleData | null
  sslClientOptions: SslClientOverrideData | null
  sslServerOptions: SslServerOverrideData | null
  dnsOptions: DnsOverrideData | null
  cacheRules: CacheRuleData[] | null
}

export interface GlobalDefaultsData {
  http: HttpDefaultsData
  sslClientOptions: SslClientDefaultsData
  sslServerOptions: SslServerDefaultsData
  dnsOptions: DnsDefaultsData
  sessionAPI: SessionAPIData
  clientHelloPeekTimeoutMs: number
}

export interface AuthenticationData {
  required: boolean
  verify: boolean
  setAuthentication: boolean
  removeAuthentication: boolean
  parseUsernameParameters: boolean
  username: string
  password: string
  usernameParametersCount: number
}

export interface ProxyServerData {
  host: string
  port: number
  proxyType: string
  username: string
  password: string
  resolveIP: boolean
  usernameParametersCount: number
}

export interface ReverseProxyData {
  targetHost: string
  targetPort: number
  serverName: string | null
}

export interface HeadersRuleData {
  set: Record<string, string> | null
  remove: string[] | null
}

export interface CertificateData {
  path: string | null
  password: string | null
  storeLocation: string | null
  storeName: string | null
  subject: string | null
}

export interface CacheRuleData {
  pattern: string | null
  acceptPattern: string | null
  contentTypePattern: string | null
  maxAge: number
  ignoreCacheControl: boolean
}

export interface TrustedCaData {
  pemFile: string | null
  cerFile: string | null
  storeLocation: string | null
  storeName: string | null
  subject: string | null
}

export interface SslClientOverrideData {
  enabledSslProtocols: string | null
  checkCertificateRevocation: boolean | null
  applicationProtocols: string | null
  tlsClientType: string | null
  trustedCAs: TrustedCaData[] | null
}

export interface SslServerOverrideData {
  enabledSslProtocols: string | null
  clientCertificateRequired: boolean | null
  checkCertificateRevocation: boolean | null
  applicationProtocols: string | null
  serverCertificate: CertificateData | null
  caCertificate: CertificateData | null
}

export interface DnsOverrideData {
  mode: string | null
  servers: string[] | null
  includeIpv6: boolean | null
  ipv4First: boolean | null
  failurePenaltySeconds: number | null
  minCacheTtlSeconds: number | null
  maxCacheTtlSeconds: number | null
}

export interface HttpDefaultsData {
  userAgent: string | null
  enableTranslateH1ToH2: boolean
  disableDowngradeToHttp1ForCache: boolean
  enableDowngradeToHttp1ForOverwrittenHost: boolean
  requestHeaders: HeadersRuleData
  responseHeaders: HeadersRuleData
}

export interface SslClientDefaultsData {
  enabledSslProtocols: string
  checkCertificateRevocation: boolean
  applicationProtocols: string
  tlsClientType: string
  trustedCAs: TrustedCaData[]
}

export interface SslServerDefaultsData {
  enabledSslProtocols: string
  clientCertificateRequired: boolean
  checkCertificateRevocation: boolean
  applicationProtocols: string
  serverCertificate: CertificateData
  caCertificate: CertificateData
}

export interface DnsDefaultsData {
  mode: string
  servers: string[]
  includeIpv6: boolean
  ipv4First: boolean
  failurePenaltySeconds: number
  minCacheTtlSeconds: number
  maxCacheTtlSeconds: number
}

export interface SessionAPIData {
  enabled: boolean
  webSocketsEnabled: boolean
  domain: string
  stickyProxyLifetime: number
}
