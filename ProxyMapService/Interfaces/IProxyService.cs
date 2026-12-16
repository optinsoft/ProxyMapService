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
    }
}
