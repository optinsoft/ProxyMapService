<script setup lang="ts">
import { ref, computed } from 'vue'
import type {
  RulesData, PortMappingData, HostRuleData, HeadersRuleData,
  ProxyServerData, AuthenticationData, CertificateData, CacheRuleData
} from '../types/rules'

const props = defineProps<{
  rules: RulesData | null
  rulesError: string
}>()

defineEmits<{ (e: 'refresh'): void }>()

type Section = 'mappings' | 'hostRules' | 'defaults'
const activeSection = ref<Section>('mappings')
const expandedMapping = ref<number | null>(null)
const expandedRule = ref<number | null>(null)

const toggleMapping = (index: number) => {
  expandedMapping.value = expandedMapping.value === index ? null : index
}
const toggleRule = (index: number) => {
  expandedRule.value = expandedRule.value === index ? null : index
}

const portsLabel = (m: PortMappingData): string =>
  m.startPort === m.endPort ? `${m.startPort}` : `${m.startPort}-${m.endPort}`

const bindLabel = (m: PortMappingData): string => {
  const bind = m.ipAddress || 'Loopback'
  return bind.toLowerCase() === 'localhost' ? 'Loopback' : bind
}

const actionClass = (action: string): string => {
  switch (action) {
    case 'Proxy': return 'action-proxy'
    case 'Bypass': return 'action-bypass'
    case 'Deny': return 'action-deny'
    case 'File': return 'action-file'
    default: return 'action-allow'
  }
}

// A HostRule with Action = Allow inherits the action of its mapping.
const ruleActionLabel = (rule: HostRuleData): string => rule.action === 'Allow' ? 'inherit' : rule.action

const cacheRuleLabel = (rule: CacheRuleData): string =>
  rule.pattern ?? rule.acceptPattern ?? rule.contentTypePattern ?? '(any)'

// " /images " / "" — the first element inside the brackets; the brackets and the
// ", ..." continuation marker are rendered (and dimmed) in the template.
const cacheRulesInner = (rules: CacheRuleData[]): string => {
  const [first] = rules
  return first ? ` ${cacheRuleLabel(first)} ` : ''
}

// " http://p1:8888 " / "" — the first element inside the brackets; the brackets
// and the ", ..." continuation marker are rendered (and dimmed) in the template.
const proxyServersInner = (servers: ProxyServerData[]): string => {
  const [first] = servers
  return first ? ` ${proxyServerItemLabel(first)} ` : ''
}

const proxyServerItemLabel = (s: ProxyServerData): string =>
  `${s.proxyType.toLowerCase()}://${s.host}:${s.port}`

// True when the rule sets at least one explicit override (anything besides the
// action itself). Null fields are inherited from the mapping level.
const hasAnyOverride = (rule: HostRuleData): boolean =>
  rule.decryptSSL !== null
  || rule.tlsRecordSplit !== null
  || rule.wireGuardTunnel !== null
  || rule.proxyServer !== null
  || rule.requestHeaders !== null
  || rule.responseHeaders !== null
  || rule.sslClientOptions !== null
  || rule.sslServerOptions !== null
  || rule.dnsOptions !== null
  || rule.overrideHostName !== null
  || rule.sslMode !== null
  || rule.upstreamSslMode !== null
  || rule.ignoreCertificateErrors !== null
  || rule.enableTranslateH1ToH2 !== null
  || rule.disableDowngradeToHttp1ForCache !== null
  || rule.enableDowngradeToHttp1ForOverwrittenHost !== null
  || rule.rootDir !== null
  || rule.cacheRules !== null

const hasInheritValue = (v: unknown): boolean => v === null || v === undefined

const headersSummary = (headers: HeadersRuleData | null): string => {
  if (!headers) return ''
  const parts: string[] = []
  const setNames = headers.set ? Object.keys(headers.set) : []
  if (setNames.length > 0) parts.push(`Set: ${setNames.join(', ')}`)
  if (headers.remove && headers.remove.length > 0) parts.push(`Remove: ${headers.remove.join(', ')}`)
  return parts.join(' · ')
}

const upstreamProxyLabel = (m: PortMappingData): string =>
  m.proxyServer ? `${m.proxyServer.host}:${m.proxyServer.port}` : 'direct'

const authSummary = (auth: AuthenticationData | null): string => {
  if (!auth) return ''
  if (auth.removeAuthentication) return 'remove'
  const parts: string[] = []
  if (auth.required) parts.push('required')
  if (auth.verify) parts.push('verify')
  if (auth.setAuthentication) parts.push('set')
  if (auth.parseUsernameParameters) parts.push('params')
  return parts.length > 0 ? parts.join(', ') : ''
}

const tlsLabel = (m: PortMappingData): string => {
  if (m.mode === 'Reverse') return 'Server TLS'
  return m.decryptSSL ? 'Decrypt' : 'Passthrough'
}

const certificateLabel = (cert: CertificateData): string => {
  if (cert.path) return cert.path
  if (cert.subject) return `${cert.storeName ?? 'My'}/${cert.storeLocation ?? 'LocalMachine'}: ${cert.subject}`
  return '(not set)'
}

const hostRuleLabel = (rule: HostRuleData): string =>
  rule.pattern ? `~ ${rule.pattern}` : (rule.hostName ?? '?')

const mappingsSummary = computed(() => {
  if (!props.rules) return ''
  return [
    props.rules.loadedAt ? `Config loaded at ${props.rules.loadedAt}` : 'Service has not been started yet',
    `${props.rules.proxyMappings.length} mappings`,
    `${props.rules.hostRules.length} host rules`,
    'Read-only (restart to apply)'
  ].join(' · ')
})
</script>

<template>
  <div class="rules-wrapper">
    <div class="rules-header">
      <span class="rules-status">{{ mappingsSummary }}</span>
      <button class="btn-refresh" @click="$emit('refresh')">↻ Refresh</button>
    </div>
    <div v-if="rulesError" class="rules-error">{{ rulesError }}</div>

    <div v-if="rules" class="rules-container">
      <div class="rules-section-navigation">
        <button :class="['rules-section-btn', { active: activeSection === 'mappings' }]" @click="activeSection = 'mappings'">
          Port Mappings ({{ rules.proxyMappings.length }})
        </button>
        <button :class="['rules-section-btn', { active: activeSection === 'hostRules' }]" @click="activeSection = 'hostRules'">
          Host Rules ({{ rules.hostRules.length }})
        </button>
        <button :class="['rules-section-btn', { active: activeSection === 'defaults' }]" @click="activeSection = 'defaults'">
          Global Defaults
        </button>
      </div>

      <!-- Port Mappings -->
      <div v-if="activeSection === 'mappings'" class="rules-section">
        <div v-if="rules.proxyMappings.length === 0" class="rules-empty">
          No proxy mappings are loaded. Start the service first.
        </div>
        <table v-else class="rules-table">
          <thead>
            <tr>
              <th>Ports</th>
              <th>Bind</th>
              <th>Mode</th>
              <th>Action</th>
              <th>Upstream Proxy</th>
              <th>WireGuard</th>
              <th>TLS</th>
              <th>Headers</th>
              <th>Auth</th>
            </tr>
          </thead>
          <tbody v-for="(m, index) in rules.proxyMappings" :key="index">
            <tr :class="{ expanded: expandedMapping === index }" @click="toggleMapping(index)">
              <td><code class="mono">{{ portsLabel(m) }}</code></td>
              <td>{{ bindLabel(m) }}</td>
              <td>{{ m.mode }}</td>
              <td><span :class="['badge', actionClass(m.action)]">{{ m.action }}</span></td>
              <td>
                <code class="mono" v-if="m.proxyServer">{{ upstreamProxyLabel(m) }}</code>
                <code class="mono" v-else-if="m.proxyServers !== null && !m.proxyServer">Proxy Servers ({{ m.proxyServers.length }}): <span class="bracket">[</span>{{ proxyServersInner(m.proxyServers) }}<span v-if="m.proxyServers.length > 1" class="bracket">, ... </span><span class="bracket">]</span></code>
                <code class="mono" v-else>direct</code>
              </td>
              <td>
                <span v-if="m.wireGuardTunnel" class="badge badge-wg">WG: {{ m.wireGuardTunnel }}</span>
                <span v-else class="inherit-value">none</span>
              </td>
              <td>
                <span :class="m.decryptSSL ? 'tls-decrypt' : 'tls-passthrough'">{{ tlsLabel(m) }}</span>
              </td>
              <td class="cell-headers">{{ headersSummary(m.requestHeaders) || headersSummary(m.responseHeaders) || '—' }}</td>
              <td>{{ authSummary(m.authentication) || '—' }}</td>
            </tr>
            <tr v-if="expandedMapping === index" class="details-row">
              <td :colspan="9">
                <div class="details-panel">
                  <div class="details-grid">
                    <div><strong>Listen:</strong></div>
                    <div>
                      <p>RejectHttpProxy: {{ m.rejectHttpProxy }} · IgnoreHostRules: {{ m.ignoreHostRules }} · IgnoreCertificateErrors: {{ m.ignoreCertificateErrors }}</p>
                      <p>SslMode: {{ m.sslMode }} · UpstreamSslMode: {{ m.upstreamSslMode }}</p>
                      <p v-if="m.tlsRecordSplit">TlsRecordSplit: <code class="mono">{{ m.tlsRecordSplit }}</code></p>
                      <p v-if="m.stickyProxyLifetime !== null">StickyProxyLifetime: {{ m.stickyProxyLifetime }}</p>
                      <p v-if="m.enableTranslateH1ToH2 !== null">EnableTranslateH1ToH2: {{ m.enableTranslateH1ToH2 }} <span class="inherit-hint">(mapping override)</span></p>
                      <p v-if="m.disableDowngradeToHttp1ForCache !== null">DisableDowngradeToHttp1ForCache: {{ m.disableDowngradeToHttp1ForCache }} <span class="inherit-hint">(mapping override)</span></p>
                      <p v-if="m.enableDowngradeToHttp1ForOverwrittenHost !== null">EnableDowngradeToHttp1ForOverwrittenHost: {{ m.enableDowngradeToHttp1ForOverwrittenHost }} <span class="inherit-hint">(mapping override)</span></p>
                      <p v-if="m.rootDir">RootDir: <code class="mono">{{ m.rootDir }}</code></p>
                    </div>

                    <template v-if="m.reverseProxy">
                      <div><strong>Reverse Proxy:</strong></div>
                      <div>
                        <p>Target: <code class="mono">{{ m.reverseProxy.targetHost }}:{{ m.reverseProxy.targetPort || '(auto)' }}</code></p>
                        <p v-if="m.reverseProxy.serverName">ServerName (SNI): <code class="mono">{{ m.reverseProxy.serverName }}</code></p>
                      </div>
                    </template>

                    <template v-if="m.authentication">
                      <div><strong>Authentication:</strong></div>
                      <div>
                        <p>Required: {{ m.authentication.required }} · Verify: {{ m.authentication.verify }} · SetAuthentication: {{ m.authentication.setAuthentication }} · RemoveAuthentication: {{ m.authentication.removeAuthentication }}</p>
                        <p>Username: {{ m.authentication.username || '(empty)' }} · Password: <code class="mono">{{ m.authentication.password || '(empty)' }}</code></p>
                        <p v-if="m.authentication.usernameParametersCount > 0">UsernameParameters: {{ m.authentication.usernameParametersCount }}</p>
                      </div>
                    </template>

                    <template v-if="m.proxyServer">
                      <div><strong>Upstream Proxy:</strong></div>
                      <div>
                        <p>
                          <code class="mono">{{ m.proxyServer.proxyType.toLowerCase() }}://{{ m.proxyServer.host }}:{{ m.proxyServer.port }}</code> · ResolveIP: {{ m.proxyServer.resolveIP }}
                          <span v-if="m.proxyServer.username"> · Username: {{ m.proxyServer.username }}</span>
                          <span v-if="m.proxyServer.password"> · Password: <code class="mono">{{ m.proxyServer.password }}</code></span>
                        </p>
                      </div>
                    </template>

                    <template v-if="m.proxyServers && m.proxyServers.length > 0">
                      <div><strong>Proxy Servers ({{ m.proxyServers.length }}):</strong></div>
                      <div><p><code class="mono"><span class="bracket">[</span>{{ proxyServersInner(m.proxyServers) }}<span v-if="m.proxyServers.length > 1" class="bracket">, ... </span><span class="bracket">]</span></code></p></div>
                    </template>

                    <template v-if="m.requestHeaders">
                      <div><strong>Request Headers:</strong></div>
                      <div>
                        <p v-for="(value, name) in m.requestHeaders.set" :key="'req-set-' + name">
                          Set <code class="mono">{{ name }}</code>: <code class="mono">{{ value }}</code>
                        </p>
                        <p v-if="m.requestHeaders.remove && m.requestHeaders.remove.length > 0">
                          Remove: <code class="mono">{{ m.requestHeaders.remove.join(', ') }}</code>
                        </p>
                      </div>
                    </template>
                    <template v-if="m.responseHeaders">
                      <div><strong>Response Headers:</strong></div>
                      <div>
                        <p v-for="(value, name) in m.responseHeaders.set" :key="'res-set-' + name">
                          Set <code class="mono">{{ name }}</code>: <code class="mono">{{ value }}</code>
                        </p>
                        <p v-if="m.responseHeaders.remove && m.responseHeaders.remove.length > 0">
                          Remove: <code class="mono">{{ m.responseHeaders.remove.join(', ') }}</code>
                        </p>
                      </div>
                    </template>

                    <template v-if="m.sslClientOptions">
                      <div><strong>SSL Client Override:</strong></div>
                      <div>
                        <p>EnabledSslProtocols: {{ m.sslClientOptions.enabledSslProtocols }} · ApplicationProtocols: {{ m.sslClientOptions.applicationProtocols }}</p>
                        <p>CheckCertificateRevocation: {{ m.sslClientOptions.checkCertificateRevocation }} · TlsClientType: {{ m.sslClientOptions.tlsClientType }}</p>
                        <p v-if="m.sslClientOptions.trustedCAs && m.sslClientOptions.trustedCAs.length > 0">TrustedCAs: {{ m.sslClientOptions.trustedCAs.length }}</p>
                      </div>
                    </template>

                    <template v-if="m.sslServerOptions">
                      <div><strong>SSL Server Override:</strong></div>
                      <div>
                        <p>EnabledSslProtocols: {{ m.sslServerOptions.enabledSslProtocols }} · ClientCertificateRequired: {{ m.sslServerOptions.clientCertificateRequired }}</p>
                        <p v-if="m.sslServerOptions.serverCertificate">ServerCertificate: <code class="mono">{{ certificateLabel(m.sslServerOptions.serverCertificate) }}</code> · Password: <code class="mono">{{ m.sslServerOptions.serverCertificate.password || '(none)' }}</code></p>
                        <p v-if="m.sslServerOptions.caCertificate">CACertificate: <code class="mono">{{ certificateLabel(m.sslServerOptions.caCertificate) }}</code> · Password: <code class="mono">{{ m.sslServerOptions.caCertificate.password || '(none)' }}</code></p>
                      </div>
                    </template>

                    <template v-if="m.dnsOptions">
                      <div><strong>DNS Override:</strong></div>
                      <div>
                        <p>Mode: {{ m.dnsOptions.mode }} · Servers: {{ (m.dnsOptions.servers || []).join(', ') || '(inherit)' }}</p>
                        <p>IncludeIpv6: {{ m.dnsOptions.includeIpv6 }} · Ipv4First: {{ m.dnsOptions.ipv4First }}</p>
                      </div>
                    </template>

                    <template v-if="m.cacheRules !== null">
                      <div><strong>Cache Rules ({{ m.cacheRules.length }}):</strong></div>
                      <div><p><code class="mono"><span class="bracket">[</span>{{ cacheRulesInner(m.cacheRules) }}<span v-if="m.cacheRules.length > 1" class="bracket">, ... </span><span class="bracket">]</span></code></p></div>
                    </template>
                  </div>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- Host Rules -->
      <div v-if="activeSection === 'hostRules'" class="rules-section">
        <div v-if="rules.hostRules.length === 0" class="rules-empty">
          No host rules are loaded. Start the service first.
        </div>
        <table v-else class="rules-table">
          <thead>
            <tr>
              <th>#</th>
              <th>Host</th>
              <th>Port</th>
              <th>Action</th>
              <th>WireGuard</th>
              <th>TLS</th>
              <th>Split</th>
              <th>Headers</th>
              <th>Proxy Server</th>
            </tr>
          </thead>
          <tbody v-for="(rule, index) in rules.hostRules" :key="index">
            <tr :class="{ expanded: expandedRule === index }" @click="toggleRule(index)">
              <td>{{ rule.order + 1 }}</td>
              <td><code class="mono">{{ hostRuleLabel(rule) }}</code></td>
              <td>{{ rule.hostPort ?? 'any' }}</td>
              <td><span :class="['badge', actionClass(rule.action)]">{{ ruleActionLabel(rule) }}</span></td>
              <td>
                <span v-if="rule.wireGuardTunnel" class="badge badge-wg">WG: {{ rule.wireGuardTunnel }}</span>
                <span v-else class="inherit-value">inherit</span>
              </td>
              <td>
                <span v-if="rule.decryptSSL === null" class="inherit-value">inherit</span>
                <span v-else :class="rule.decryptSSL ? 'tls-decrypt' : 'tls-passthrough'">{{ rule.decryptSSL ? 'Decrypt' : 'Passthrough' }}</span>
              </td>
              <td>
                <span v-if="rule.tlsRecordSplit" class="mono">{{ rule.tlsRecordSplit }}</span>
                <span v-else class="inherit-value">inherit</span>
              </td>
              <td class="cell-headers">{{ headersSummary(rule.requestHeaders) || headersSummary(rule.responseHeaders) || '—' }}</td>
              <td>
                <span v-if="rule.proxyServer" class="mono">{{ rule.proxyServer.host }}:{{ rule.proxyServer.port }}</span>
                <span v-else class="inherit-value">inherit</span>
              </td>
            </tr>
            <tr v-if="expandedRule === index" class="details-row">
              <td :colspan="9">
                <div class="details-panel">
                  <div class="details-grid">
                    <div><strong>Match:</strong></div>
                    <div>
                      <p v-if="rule.hostName">HostName: <code class="mono">{{ rule.hostName }}</code></p>
                      <p v-if="rule.pattern">Pattern (regex): <code class="mono">{{ rule.pattern }}</code></p>
                      <p>HostPort: {{ rule.hostPort ?? 'any' }}</p>
                    </div>

                    <div><strong>Overrides:</strong></div>
                    <div>
                      <p v-if="rule.decryptSSL !== null">DecryptSSL: {{ rule.decryptSSL }}</p>
                      <p v-if="rule.tlsRecordSplit">TlsRecordSplit: <code class="mono">{{ rule.tlsRecordSplit }}</code></p>
                      <p v-if="rule.wireGuardTunnel">WireGuardTunnel: <code class="mono">{{ rule.wireGuardTunnel }}</code></p>
                      <p v-if="rule.overrideHostName">OverrideHostName: <code class="mono">{{ rule.overrideHostName }}</code><span v-if="rule.overrideHostPort">:{{ rule.overrideHostPort }}</span></p>
                      <p v-if="rule.sslMode">SslMode: {{ rule.sslMode }} <span v-if="rule.upstreamSslMode">· UpstreamSslMode: {{ rule.upstreamSslMode }}</span></p>
                      <p v-if="rule.ignoreCertificateErrors !== null">IgnoreCertificateErrors: {{ rule.ignoreCertificateErrors }}</p>
                      <p v-if="rule.enableTranslateH1ToH2 !== null">EnableTranslateH1ToH2: {{ rule.enableTranslateH1ToH2 }}</p>
                      <p v-if="rule.disableDowngradeToHttp1ForCache !== null">DisableDowngradeToHttp1ForCache: {{ rule.disableDowngradeToHttp1ForCache }}</p>
                      <p v-if="rule.enableDowngradeToHttp1ForOverwrittenHost !== null">EnableDowngradeToHttp1ForOverwrittenHost: {{ rule.enableDowngradeToHttp1ForOverwrittenHost }}</p>
                      <p v-if="rule.rootDir">RootDir: <code class="mono">{{ rule.rootDir }}</code></p>
                      <p v-if="rule.cacheRules !== null">Cache Rules ({{ rule.cacheRules.length }}): <span class="bracket">[</span>{{ cacheRulesInner(rule.cacheRules) }}<span v-if="rule.cacheRules.length > 1" class="bracket">, ... </span><span class="bracket">]</span></p>
                      <p v-if="!hasAnyOverride(rule)">
                        <span class="inherit-value">no overrides — the rule only changes the action</span>
                      </p>
                    </div>

                    <template v-if="rule.requestHeaders">
                      <div><strong>Request Headers:</strong></div>
                      <div>
                        <p v-for="(value, name) in rule.requestHeaders.set" :key="'rreq-set-' + name">
                          Set <code class="mono">{{ name }}</code>: <code class="mono">{{ value }}</code>
                        </p>
                        <p v-if="rule.requestHeaders.remove && rule.requestHeaders.remove.length > 0">
                          Remove: <code class="mono">{{ rule.requestHeaders.remove.join(', ') }}</code>
                        </p>
                      </div>
                    </template>
                    <template v-if="rule.responseHeaders">
                      <div><strong>Response Headers:</strong></div>
                      <div>
                        <p v-for="(value, name) in rule.responseHeaders.set" :key="'rres-set-' + name">
                          Set <code class="mono">{{ name }}</code>: <code class="mono">{{ value }}</code>
                        </p>
                        <p v-if="rule.responseHeaders.remove && rule.responseHeaders.remove.length > 0">
                          Remove: <code class="mono">{{ rule.responseHeaders.remove.join(', ') }}</code>
                        </p>
                      </div>
                    </template>

                    <template v-if="rule.proxyServer">
                      <div><strong>Proxy Server:</strong></div>
                      <div>
                        <p>
                          <code class="mono">{{ rule.proxyServer.proxyType.toLowerCase() }}://{{ rule.proxyServer.host }}:{{ rule.proxyServer.port }}</code> · ResolveIP: {{ rule.proxyServer.resolveIP }}
                          <span v-if="rule.proxyServer.username"> · Username: {{ rule.proxyServer.username }}</span>
                          <span v-if="rule.proxyServer.password"> · Password: <code class="mono">{{ rule.proxyServer.password }}</code></span>
                        </p>
                      </div>
                    </template>

                    <template v-if="rule.sslClientOptions">
                      <div><strong>SSL Client Override:</strong></div>
                      <div>
                        <p>EnabledSslProtocols: {{ rule.sslClientOptions.enabledSslProtocols }} · ApplicationProtocols: {{ rule.sslClientOptions.applicationProtocols }} · TlsClientType: {{ rule.sslClientOptions.tlsClientType }}</p>
                        <p v-if="rule.sslClientOptions.trustedCAs && rule.sslClientOptions.trustedCAs.length > 0">TrustedCAs: {{ rule.sslClientOptions.trustedCAs.length }}</p>
                      </div>
                    </template>

                    <template v-if="rule.sslServerOptions">
                      <div><strong>SSL Server Override:</strong></div>
                      <div>
                        <p>EnabledSslProtocols: {{ rule.sslServerOptions.enabledSslProtocols }} · ClientCertificateRequired: {{ rule.sslServerOptions.clientCertificateRequired }}</p>
                        <p v-if="rule.sslServerOptions.serverCertificate">ServerCertificate: <code class="mono">{{ certificateLabel(rule.sslServerOptions.serverCertificate) }}</code></p>
                        <p v-if="rule.sslServerOptions.caCertificate">CACertificate: <code class="mono">{{ certificateLabel(rule.sslServerOptions.caCertificate) }}</code></p>
                      </div>
                    </template>

                    <template v-if="rule.dnsOptions">
                      <div><strong>DNS Override:</strong></div>
                      <div>
                        <p>Mode: {{ rule.dnsOptions.mode }} · Servers: {{ (rule.dnsOptions.servers || []).join(', ') || '(inherit)' }}</p>
                      </div>
                    </template>
                  </div>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- Global Defaults -->
      <div v-if="activeSection === 'defaults'" class="rules-section">
        <div v-if="!rules.globalDefaults" class="rules-empty">
          Global defaults are not loaded yet. Start the service first.
        </div>
        <template v-else>
          <div class="defaults-grid">
            <div class="rules-card">
              <h4>HTTP</h4>
              <p><strong>UserAgent:</strong> {{ rules.globalDefaults.http.userAgent || '(default)' }}</p>
              <p><strong>EnableTranslateH1ToH2:</strong> {{ rules.globalDefaults.http.enableTranslateH1ToH2 }}</p>
              <p><strong>DisableDowngradeToHttp1ForCache:</strong> {{ rules.globalDefaults.http.disableDowngradeToHttp1ForCache }}</p>
              <p><strong>EnableDowngradeToHttp1ForOverwrittenHost:</strong> {{ rules.globalDefaults.http.enableDowngradeToHttp1ForOverwrittenHost }}</p>
              <p v-if="headersSummary(rules.globalDefaults.http.requestHeaders)"><strong>RequestHeaders:</strong> {{ headersSummary(rules.globalDefaults.http.requestHeaders) }}</p>
              <p v-if="headersSummary(rules.globalDefaults.http.responseHeaders)"><strong>ResponseHeaders:</strong> {{ headersSummary(rules.globalDefaults.http.responseHeaders) }}</p>
            </div>

            <div class="rules-card">
              <h4>SSL Client Options</h4>
              <p><strong>EnabledSslProtocols:</strong> <code class="mono">{{ rules.globalDefaults.sslClientOptions.enabledSslProtocols }}</code></p>
              <p><strong>ApplicationProtocols:</strong> <code class="mono">{{ rules.globalDefaults.sslClientOptions.applicationProtocols }}</code></p>
              <p><strong>TlsClientType:</strong> {{ rules.globalDefaults.sslClientOptions.tlsClientType }}</p>
              <p><strong>CheckCertificateRevocation:</strong> {{ rules.globalDefaults.sslClientOptions.checkCertificateRevocation }}</p>
              <p v-if="rules.globalDefaults.sslClientOptions.trustedCAs.length > 0"><strong>TrustedCAs:</strong> {{ rules.globalDefaults.sslClientOptions.trustedCAs.length }} certificate(s)</p>
            </div>

            <div class="rules-card">
              <h4>SSL Server Options</h4>
              <p><strong>EnabledSslProtocols:</strong> <code class="mono">{{ rules.globalDefaults.sslServerOptions.enabledSslProtocols }}</code></p>
              <p><strong>ApplicationProtocols:</strong> <code class="mono">{{ rules.globalDefaults.sslServerOptions.applicationProtocols }}</code></p>
              <p><strong>ClientCertificateRequired:</strong> {{ rules.globalDefaults.sslServerOptions.clientCertificateRequired }}</p>
              <p><strong>CheckCertificateRevocation:</strong> {{ rules.globalDefaults.sslServerOptions.checkCertificateRevocation }}</p>
              <p><strong>ServerCertificate:</strong> <code class="mono">{{ certificateLabel(rules.globalDefaults.sslServerOptions.serverCertificate) }}</code></p>
              <p><strong>CACertificate:</strong> <code class="mono">{{ certificateLabel(rules.globalDefaults.sslServerOptions.caCertificate) }}</code></p>
            </div>

            <div class="rules-card">
              <h4>DNS</h4>
              <p><strong>Mode:</strong> {{ rules.globalDefaults.dnsOptions.mode }}</p>
              <p><strong>Servers:</strong> <code class="mono">{{ rules.globalDefaults.dnsOptions.servers.join(', ') }}</code></p>
              <p><strong>IncludeIpv6:</strong> {{ rules.globalDefaults.dnsOptions.includeIpv6 }} · <strong>Ipv4First:</strong> {{ rules.globalDefaults.dnsOptions.ipv4First }}</p>
              <p><strong>FailurePenaltySeconds:</strong> {{ rules.globalDefaults.dnsOptions.failurePenaltySeconds }}</p>
              <p><strong>Cache TTL:</strong> {{ rules.globalDefaults.dnsOptions.minCacheTtlSeconds }}–{{ rules.globalDefaults.dnsOptions.maxCacheTtlSeconds }} s</p>
            </div>

            <div class="rules-card">
              <h4>Session API</h4>
              <p><strong>Enabled:</strong> {{ rules.globalDefaults.sessionAPI.enabled }}</p>
              <p><strong>WebSocketsEnabled:</strong> {{ rules.globalDefaults.sessionAPI.webSocketsEnabled }}</p>
              <p><strong>Domain:</strong> {{ rules.globalDefaults.sessionAPI.domain || '(none)' }}</p>
              <p><strong>StickyProxyLifetime:</strong> {{ rules.globalDefaults.sessionAPI.stickyProxyLifetime }}</p>
            </div>

            <div class="rules-card">
              <h4>TLS Detection</h4>
              <p><strong>ClientHelloPeekTimeoutMs:</strong> {{ rules.globalDefaults.clientHelloPeekTimeoutMs }}</p>
            </div>
          </div>
        </template>
      </div>
    </div>
  </div>
</template>

<style scoped>
.rules-wrapper {
  width: 100%;
}

.rules-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 8px;
}

.rules-status {
  color: #8a93a5;
  font-size: 13px;
}

.btn-refresh {
  background: transparent;
  border: 1px solid #4a5568;
  color: #c5cbd8;
  border-radius: 6px;
  padding: 4px 12px;
  font-size: 13px;
  cursor: pointer;
}

.btn-refresh:hover {
  border-color: #667eea;
  color: #fff;
}

.rules-error {
  color: #e07b7b;
  padding: 8px 0;
}

.rules-container {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.rules-section-navigation {
  display: flex;
  gap: 8px;
}

.rules-section-btn {
  background: transparent;
  border: 1px solid #3a4356;
  color: #c5cbd8;
  border-radius: 6px;
  padding: 5px 14px;
  font-size: 13px;
  cursor: pointer;
}

.rules-section-btn.active {
  background: #667eea;
  border-color: #667eea;
  color: #fff;
}

.rules-empty {
  color: #8a93a5;
  padding: 24px;
  text-align: center;
  border: 1px dashed #3a4356;
  border-radius: 8px;
}

.rules-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.rules-table th {
  text-align: left;
  color: #8a93a5;
  font-weight: 500;
  padding: 8px 10px;
  border-bottom: 1px solid #3a4356;
  white-space: nowrap;
}

.rules-table td {
  padding: 8px 10px;
  border-bottom: 1px solid #2a3140;
}

.rules-table tbody tr {
  cursor: pointer;
}

.rules-table tbody tr:hover {
  background: rgba(102, 126, 234, 0.08);
}

.rules-table tbody tr.expanded {
  background: rgba(102, 126, 234, 0.12);
}

.details-row {
  cursor: default !important;
}

.details-row:hover {
  background: inherit !important;
}

.details-panel {
  background: #232a38;
  border-radius: 8px;
  padding: 12px 16px;
}

.details-grid {
  display: grid;
  grid-template-columns: minmax(140px, max-content) 1fr;
  gap: 8px 16px;
  font-size: 13px;
}

.details-grid > div:first-child {
  color: #8a93a5;
}

.details-grid p {
  margin: 2px 0;
}

/* Dimmed brackets: the list boundaries must not blend with the content
   (e.g. a "[" inside a regex pattern). */
.bracket {
  color: #6d7689;
}

.badge {
  display: inline-block;
  padding: 1px 8px;
  border-radius: 10px;
  font-size: 12px;
  font-weight: 600;
}

.action-proxy {
  background: rgba(102, 126, 234, 0.25);
  color: #9fb0ff;
}

.action-bypass {
  background: rgba(72, 187, 120, 0.25);
  color: #7ddbA5;
}

.action-deny {
  background: rgba(229, 62, 62, 0.25);
  color: #ff9c9c;
}

.action-file {
  background: rgba(214, 158, 46, 0.25);
  color: #ffd48a;
}

.action-allow {
  background: rgba(138, 147, 165, 0.2);
  color: #aab3c5;
}

.badge-wg {
  background: rgba(128, 90, 213, 0.25);
  color: #c3a4f5;
}

.mono {
  font-family: 'JetBrains Mono', Menlo, Consolas, monospace;
  font-size: 12px;
}

.inherit-value {
  color: #8a93a5;
  font-style: italic;
  border-bottom: 1px dotted #4a5568;
}

.inherit-hint {
  color: #6b7387;
  font-size: 11px;
}

.tls-decrypt {
  color: #7ddba5;
}

.tls-passthrough {
  color: #8a93a5;
}

.cell-headers {
  max-width: 260px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.defaults-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(320px, 1fr));
  gap: 12px;
}

.rules-card {
  background: #232a38;
  border: 1px solid #2a3140;
  border-radius: 8px;
  padding: 14px 16px;
  font-size: 13px;
}

.rules-card h4 {
  margin: 0 0 10px 0;
  font-size: 14px;
  color: #c5cbd8;
}

.rules-card p {
  margin: 4px 0;
}
</style>
