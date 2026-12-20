using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.Counters;
using ProxyMapService.Proxy.Network;
using ProxyMapService.Proxy.Sessions;
using ProxyMapService.Services;
using ProxyMapService.WebLogging.Dtos;

namespace ProxyMapService.WebLogging
{
    /// <summary>
    /// Collects per-connection data (inbound, route, target host, byte counters) and emits
    /// ConnectionStarted / ConnectionUpdate / ConnectionEnded notifications. Byte counters are
    /// throttled: a connection notifies at most once per UpdateIntervalMs and only when its
    /// counters actually changed; a periodic sweep flushes connections whose traffic stopped
    /// before the throttled update could be sent from the counter event.
    /// </summary>
    public class ConnectionMonitor : IConnectionMonitor, IDisposable
    {
        private readonly WebSocketLogBackgroundService _websocketLogService;
        private readonly IConnectionLoggingSwitch _loggingSwitch;
        private readonly ConcurrentDictionary<long, SessionContext> _connections = new();
        private readonly TimeSpan _updateInterval;
        private readonly Timer _sweepTimer;

        public ConnectionMonitor(
            WebSocketLogBackgroundService websocketLogService,
            IConnectionLoggingSwitch loggingSwitch,
            IOptionsMonitor<WebSocketMonitoringOptions> monitoringOptions)
        {
            _websocketLogService = websocketLogService;
            _loggingSwitch = loggingSwitch;
            _updateInterval = TimeSpan.FromMilliseconds(
                Math.Max(100, monitoringOptions.CurrentValue.ConnectionMonitor?.UpdateIntervalMs ?? 1000));
            _sweepTimer = new Timer(Sweep, null, _updateInterval, _updateInterval);
        }

        void IConnectionMonitor.OnSessionStarted(object? sender, EventArgs e)
        {
            if (sender is not SessionContext context) return;

            // The row is emitted later, when the route becomes known
            // (host action resolved / connect succeeded or failed),
            // so that the first notification carries Inbound, Route and Target Host.
            _connections.TryAdd(context.ConnectionId, context);
        }

        void IConnectionMonitor.OnSessionEnded(object? sender, EventArgs e)
        {
            if (sender is not SessionContext context) return;

            _connections.TryRemove(context.ConnectionId, out _);

            if (_loggingSwitch.IsConnectionCapture)
            {
                RegisterAndEmitStarted(context);
                EmitEnded(context);
            }
        }

        void IConnectionMonitor.OnProxyConnected(object? sender, EventArgs e)
        {
            if (sender is not SessionContext context) return;
            if (_loggingSwitch.IsConnectionCapture) RegisterAndEmitStarted(context);
        }

        void IConnectionMonitor.OnBypassConnected(object? sender, EventArgs e)
        {
            if (sender is not SessionContext context) return;
            if (_loggingSwitch.IsConnectionCapture) RegisterAndEmitStarted(context);
        }

        void IConnectionMonitor.OnNoHost(object? sender, EventArgs e)
        {
            if (sender is not SessionContext context) return;
            if (_loggingSwitch.IsConnectionCapture) RegisterAndEmitStarted(context);
        }

        void IConnectionMonitor.OnHostRejected(object? sender, EventArgs e)
        {
            if (sender is not SessionContext context) return;
            if (_loggingSwitch.IsConnectionCapture) RegisterAndEmitStarted(context);
        }

        void IConnectionMonitor.OnProxyFailed(object? sender, EventArgs e)
        {
            if (sender is not SessionContext context) return;
            if (_loggingSwitch.IsConnectionCapture) RegisterAndEmitStarted(context);
        }

        void IConnectionMonitor.OnBypassFailed(object? sender, EventArgs e)
        {
            if (sender is not SessionContext context) return;
            if (_loggingSwitch.IsConnectionCapture) RegisterAndEmitStarted(context);
        }

        void IConnectionMonitor.OnIncomingSent(object? sender, BytesSentEventArgs e)
        {
            if (sender is not SessionContext context) return;
            var stats = context.ConnectionStats;
            if (stats == null) return;
            stats.AddIncomingSent(e.BytesSent);
            TryQueueUpdate(context);
        }

        void IConnectionMonitor.OnIncomingReceived(object? sender, BytesReadEventArgs e)
        {
            if (sender is not SessionContext context) return;
            var stats = context.ConnectionStats;
            if (stats == null) return;
            stats.AddIncomingReceived(e.BytesRead);
            TryQueueUpdate(context);
        }

        void IConnectionMonitor.OnOutgoingSent(object? sender, BytesSentEventArgs e)
        {
            if (sender is not SessionContext context) return;
            var stats = context.ConnectionStats;
            if (stats == null) return;
            stats.AddOutgoingSent(e.BytesSent);
            TryQueueUpdate(context);
        }

        void IConnectionMonitor.OnOutgoingReceived(object? sender, BytesReadEventArgs e)
        {
            if (sender is not SessionContext context) return;
            var stats = context.ConnectionStats;
            if (stats == null) return;
            stats.AddOutgoingReceived(e.BytesRead);
            TryQueueUpdate(context);
        }

        private void TryQueueUpdate(SessionContext context)
        {
            if (!_loggingSwitch.IsConnectionCapture) return;

            var stats = context.ConnectionStats;
            if (stats == null) return;

            // Updates are only meaningful once the connection row exists;
            // the row is emitted when the route becomes known.
            if (!stats.StartedEmitted) return;

            if (!stats.TryMarkSent(DateTime.UtcNow, _updateInterval)) return;

            _websocketLogService.QueueMessage(new ConnectionUpdateEntry(BuildDto(context, ended: false)));
        }

        private void Sweep(object? state)
        {
            try
            {
                if (!_loggingSwitch.IsConnectionCapture) return;

                var now = DateTime.UtcNow;

                foreach (var pair in _connections)
                {
                    var context = pair.Value;
                    var stats = context.ConnectionStats;
                    if (stats == null || !stats.StartedEmitted) continue;

                    // Flush connections whose traffic stopped after a throttled update:
                    // without this the last changes would stay invisible until new traffic
                    // arrives or the connection ends.
                    if (!stats.TryMarkSent(now, _updateInterval)) continue;

                    _websocketLogService.QueueMessage(new ConnectionUpdateEntry(BuildDto(context, ended: false)));
                }
            }
            catch
            {
                // never throw from the timer callback
            }
        }

        private void RegisterAndEmitStarted(SessionContext context)
        {
            var stats = context.ConnectionStats;
            if (stats == null) return;
            if (stats.StartedEmitted) return;
            stats.StartedEmitted = true;
            _websocketLogService.QueueMessage(new ConnectionStartedEntry(BuildDto(context, ended: false)));
        }

        private void EmitEnded(SessionContext context)
        {
            _websocketLogService.QueueMessage(new ConnectionEndedEntry(BuildDto(context, ended: true)));
        }

        private static ConnectionDto BuildDto(SessionContext context, bool ended)
        {
            long? durationMs = null;
            if (ended)
            {
                durationMs = (long)(DateTime.UtcNow - context.StartedAt).TotalMilliseconds;
            }

            var stats = context.ConnectionStats;

            return new ConnectionDto
            {
                Id = context.ConnectionId,
                Timestamp = context.StartedAt,
                Ended = ended,
                Rejected = context.HostAction?.ActionValue == SessionActionEnum.Deny,
                Failed = stats?.ConnectionFailed ?? false,
                FailReason = stats?.FailReason,
                Inbound = context.Inbound,
                Mode = context.Mode,
                Route = context.Route,
                ClientProto = GetClientProto(context),
                TargetProto = GetTargetProto(context),
                TargetHost = context.TargetHost,
                IncomingSent = stats?.IncomingSent ?? 0,
                IncomingReceived = stats?.IncomingReceived ?? 0,
                OutgoingSent = stats?.OutgoingSent ?? 0,
                OutgoingReceived = stats?.OutgoingReceived ?? 0,
                DurationMs = durationMs
            };
        }

        private static string? GetClientProto(SessionContext context)
        {
            return context.InboundType switch
            {
                ProxyType.Http => context.IncomingHttp2 ? "HTTP/2" : "HTTP/1.1",
                ProxyType.Socks4 => "socks4",
                ProxyType.Socks5 => "socks5",
                _ => null
            };
        }

        private static string? GetTargetProto(SessionContext context)
        {
            if (context.OutgoingConnection == null) return null;
            return context.OutgoingHttp2 ? "HTTP/2" : "HTTP/1.1";
        }

        public void Dispose()
        {
            _sweepTimer.Dispose();
        }
    }
}
