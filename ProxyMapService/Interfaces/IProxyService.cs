using ProxyMapService.Models;
using ProxyMapService.Proxy.Configurations;

namespace ProxyMapService.Interfaces
{
    public interface IProxyService : IAsyncDisposable
    {
        CancellationToken StoppingToken { get; set; }
        bool Started { get; }
        void ResetStats();
        void StartProxyMappingTasks();
        void StopProxyMappingTasks();
        string GetServiceInfo();
        string? GetStartTime();
        string? GetStopTime();
        string GetCurrentTime();
        int GetSessionsCount();
        int GetAuthenticationNotRequired();
        int GetAuthenticationRequired();
        int GetAuthenticated();
        int GetAuthenticationInvalid();
        int GetHttpRejected();
        int GetProxyConnected();
        int GetProxyFailed();
        int GetBypassConnected();
        int GetBypassFailed();
        int GetHeaderFailed();
        int GetNoHost();
        int GetHostRejected();
        int GetHostProxified();
        int GetHostBypassed();
        long GetTotalBytesRead();
        long GetTotalBytesSent();
        long GetProxyBytesRead();
        long GetProxyBytesSent();
        long GetBypassBytesRead();
        long GetBypassBytesSent();
        int GetCacheResponses();
        long GetCacheBytesSent();
        IEnumerable<PortRange> GetListenPorts();
        IEnumerable<KeyValuePair<string, HostStats>>? GetHostStats();

        /// <summary>When the proxy mapping tasks were last started (the moment the current
        /// configuration was loaded), null when the service was never started.</summary>
        DateTime? GetConfigLoadedAt();
        /// <summary>Proxy mappings as loaded by StartProxyMappingTasks (exactly what the runtime uses), null before the first start.</summary>
        IReadOnlyList<ProxyMapping>? GetProxyMappings();
        /// <summary>Host rules as loaded by StartProxyMappingTasks, empty before the first start.</summary>
        IReadOnlyList<HostRule> GetHostRules();
        /// <summary>Global HTTP options as loaded by StartProxyMappingTasks, null before the first start.</summary>
        HttpConfig? GetHttpOptions();
        /// <summary>Global SslClientOptions as loaded by StartProxyMappingTasks, null before the first start.</summary>
        SslClientConfig? GetSslClientOptions();
        /// <summary>Global SslServerOptions as loaded by StartProxyMappingTasks, null before the first start.</summary>
        SslServerConfig? GetSslServerOptions();
        /// <summary>Global DNS options as loaded by StartProxyMappingTasks, null before the first start.</summary>
        DnsConfig? GetDnsOptions();
        /// <summary>Session API settings as loaded by StartProxyMappingTasks, null before the first start.</summary>
        SessionAPIConfig? GetSessionAPI();
    }
}
