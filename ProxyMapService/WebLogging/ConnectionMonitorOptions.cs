namespace ProxyMapService.WebLogging
{
    public class ConnectionMonitorOptions
    {
        public bool Enabled { get; set; } = false;
        public int MaxEntries { get; set; } = 500;
        public bool Capture { get; set; } = false;
        /// <summary>Minimal interval between Sent/Received notifications for one connection.</summary>
        public int UpdateIntervalMs { get; set; } = 1000;
    }
}
