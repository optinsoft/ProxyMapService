namespace ProxyMapService.Proxy.Counters
{
    /// <summary>
    /// Per-connection byte counters and throttling state for the Connections monitor.
    /// Owned by a <see cref="Sessions.SessionContext"/>; incremented from the shared
    /// byte counters' events (sender is the SessionContext, so no lookup is needed
    /// on the hot path). All values are cumulative since the connection started;
    /// the pending flags are used only to throttle notifications.
    /// </summary>
    public class ConnectionStats
    {
        private readonly object _lock = new();

        public long IncomingSent { get; private set; }
        public long IncomingReceived { get; private set; }
        public long OutgoingSent { get; private set; }
        public long OutgoingReceived { get; private set; }

        /// <summary>UtcNow of the last throttled notification sent for this connection.</summary>
        public DateTime LastSentUtc { get; private set; } = DateTime.MinValue;

        /// <summary>True when counters changed since the last notification.</summary>
        public bool HasPendingChanges { get; private set; }

        /// <summary>True once a ConnectionStarted notification has been emitted for this connection.</summary>
        public bool StartedEmitted { get; set; }

        /// <summary>True when the outgoing connection failed to establish (DNS, unreachable host, etc.).</summary>
        public bool ConnectionFailed { get; private set; }

        /// <summary>Reason of the outgoing connection failure, when known.</summary>
        public string? FailReason { get; private set; }

        public void SetConnectionFailed(string? reason)
        {
            ConnectionFailed = true;
            FailReason ??= reason;
        }

        public void AddIncomingSent(int bytes)
        {
            lock (_lock)
            {
                IncomingSent += bytes;
                HasPendingChanges = true;
            }
        }

        public void AddIncomingReceived(int bytes)
        {
            lock (_lock)
            {
                IncomingReceived += bytes;
                HasPendingChanges = true;
            }
        }

        public void AddOutgoingSent(int bytes)
        {
            lock (_lock)
            {
                OutgoingSent += bytes;
                HasPendingChanges = true;
            }
        }

        public void AddOutgoingReceived(int bytes)
        {
            lock (_lock)
            {
                OutgoingReceived += bytes;
                HasPendingChanges = true;
            }
        }

        /// <summary>
        /// Marks a notification as sent when there are pending changes and the update
        /// interval has elapsed. Returns false when there is nothing to send yet.
        /// </summary>
        public bool TryMarkSent(DateTime nowUtc, TimeSpan interval)
        {
            lock (_lock)
            {
                if (!HasPendingChanges) return false;
                if (nowUtc - LastSentUtc < interval) return false;
                LastSentUtc = nowUtc;
                HasPendingChanges = false;
                return true;
            }
        }
    }
}
