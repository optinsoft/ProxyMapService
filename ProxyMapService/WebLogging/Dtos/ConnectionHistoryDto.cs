namespace ProxyMapService.WebLogging.Dtos
{
    /// <summary>A single entry of the connection history; Kind is "started", "update" or "ended".</summary>
    public class ConnectionHistoryEntryDto
    {
        public required string Kind { get; set; }
        public required ConnectionDto Entry { get; set; }
    }

    public class ConnectionHistoryDto
    {
        public List<ConnectionHistoryEntryDto> Entries { get; set; } = [];
    }
}
