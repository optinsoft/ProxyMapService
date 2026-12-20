using ProxyMapService.WebLogging.Dtos;

namespace ProxyMapService.WebLogging
{
    public interface IConnectionStorage
    {
        void AddEntry(WebSocketMessageEntry entry);
        ConnectionHistoryDto GetRecentEntries();
        void Clear();
    }
}
