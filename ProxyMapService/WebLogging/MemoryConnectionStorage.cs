using Microsoft.Extensions.Options;
using ProxyMapService.WebLogging.Dtos;

namespace ProxyMapService.WebLogging
{
    public class MemoryConnectionStorage(IOptionsMonitor<WebSocketMonitoringOptions> monitoringOptions) : IConnectionStorage
    {
        private readonly WebSocketDoubleBufferedQueue _queue = new();

        public void AddEntry(WebSocketMessageEntry entry)
        {
            var currentSettings = monitoringOptions.CurrentValue.ConnectionMonitor;
            if (!currentSettings.Enabled) return;

            _queue.AddEntry(entry, currentSettings.MaxEntries);
        }

        public ConnectionHistoryDto GetRecentEntries()
        {
            var entries = new List<ConnectionHistoryEntryDto>();

            foreach (var entry in _queue.CurrentQueue.Entries)
            {
                switch (entry)
                {
                    case ConnectionStartedEntry started:
                        entries.Add(new() { Kind = "started", Entry = started.Dto });
                        break;

                    case ConnectionUpdateEntry update:
                        entries.Add(new() { Kind = "update", Entry = update.Dto });
                        break;

                    case ConnectionEndedEntry ended:
                        entries.Add(new() { Kind = "ended", Entry = ended.Dto });
                        break;
                }
            }

            return new ConnectionHistoryDto
            {
                Entries = entries
            };
        }

        public void Clear()
        {
            _queue.Clear();
        }
    }
}
