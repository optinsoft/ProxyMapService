using ProxyMapService.Proxy.Counters;

namespace ProxyMapService.WebLogging
{
    public interface IConnectionMonitor
    {
        void OnSessionStarted(object? sender, EventArgs e);
        void OnSessionEnded(object? sender, EventArgs e);
        void OnProxyConnected(object? sender, EventArgs e);
        void OnBypassConnected(object? sender, EventArgs e);
        void OnNoHost(object? sender, EventArgs e);
        void OnHostRejected(object? sender, EventArgs e);
        void OnProxyFailed(object? sender, EventArgs e);
        void OnBypassFailed(object? sender, EventArgs e);
        void OnIncomingSent(object? sender, BytesSentEventArgs e);
        void OnIncomingReceived(object? sender, BytesReadEventArgs e);
        void OnOutgoingSent(object? sender, BytesSentEventArgs e);
        void OnOutgoingReceived(object? sender, BytesReadEventArgs e);
    }
}
