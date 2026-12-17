namespace ProxyMapService.Proxy.WireGuard
{
    /// <summary>
    /// Logging severity for the WireGuard components.
    /// </summary>
    public enum WireGuardLogLevel
    {
        Trace,
        Debug,
        Information,
        Warning,
        Error
    }

    /// <summary>
    /// Minimal logging abstraction owned by the WireGuard components. The WireGuard code deliberately has
    /// no dependencies on the rest of ProxyMapService (or on any logging framework): an implementation of
    /// this interface is injected by the composition layer (WireGuardTunnelManager), which adapts it to
    /// whatever logging infrastructure the host application uses.
    /// </summary>
    public interface IWireGuardLogger
    {
        void Log(WireGuardLogLevel level, string message);
    }

    /// <summary>
    /// Global switch for WireGuard diagnostic logging (DetailedLogging:LogWireGuard, off by default).
    /// Owned by the WireGuard namespace and set by the host at startup, like other DetailedLogging flags.
    /// Checked at emit time, so toggling applies instantly without recreating tunnels.
    /// </summary>
    public static class WireGuardLogging
    {
        public static volatile bool Enabled;
    }

    /// <summary>
    /// Convenience wrapper bound to one component ("source" tag), so component code can call
    /// _log.Debug(...) without null checks, and emit repeated diagnostics (e.g. per-packet drops)
    /// through simple time-based throttling instead of flooding the log.
    /// </summary>
    internal sealed class WireGuardLog
    {
        private readonly object _sync = new();
        private readonly IWireGuardLogger? _sink;
        private readonly string _source;
        private readonly Dictionary<string, (long LastTicks, int Suppressed)> _throttle = new();

        public WireGuardLog(IWireGuardLogger? sink, string source)
        {
            _sink = sink;
            _source = source;
        }

        public bool IsEnabled => _sink != null;

        /// <summary>
        /// Returns a wrapper for a sub-component (e.g. one TCP stream) that shares this logger's sink
        /// but carries its own source tag.
        /// </summary>
        public WireGuardLog For(string source) => new(_sink, source);

        public void Trace(string message) => Log(WireGuardLogLevel.Trace, message);
        public void Debug(string message) => Log(WireGuardLogLevel.Debug, message);
        public void Info(string message) => Log(WireGuardLogLevel.Information, message);
        public void Warning(string message) => Log(WireGuardLogLevel.Warning, message);
        public void Error(string message) => Log(WireGuardLogLevel.Error, message);

        /// <summary>Warning with time-based throttling (at most one per interval per key).</summary>
        public void WarningThrottled(string key, int intervalMs, string message)
            => Throttled(WireGuardLogLevel.Warning, key, intervalMs, message);

        /// <summary>Error with time-based throttling (at most one per interval per key).</summary>
        public void ErrorThrottled(string key, int intervalMs, string message)
            => Throttled(WireGuardLogLevel.Error, key, intervalMs, message);

        /// <summary>Debug with time-based throttling (at most one per interval per key).</summary>
        public void DebugThrottled(string key, int intervalMs, string message)
            => Throttled(WireGuardLogLevel.Debug, key, intervalMs, message);

        private void Throttled(WireGuardLogLevel level, string key, int intervalMs, string message)
        {
            string suffix;
            lock (_sync)
            {
                var now = Environment.TickCount64;
                if (_throttle.TryGetValue(key, out var entry) && now - entry.LastTicks < intervalMs)
                {
                    _throttle[key] = (entry.LastTicks, entry.Suppressed + 1);
                    return;
                }
                suffix = entry.Suppressed > 0 ? $" ({entry.Suppressed} similar suppressed)" : "";
                _throttle[key] = (now, 0);
            }
            Log(level, message + suffix);
        }

        private void Log(WireGuardLogLevel level, string message)
        {
            if (!WireGuardLogging.Enabled) return;
            _sink?.Log(level, $"{_source}: {message}");
        }
    }
}
