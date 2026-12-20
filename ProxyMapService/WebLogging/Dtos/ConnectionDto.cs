namespace ProxyMapService.WebLogging.Dtos
{
    public class ConnectionDto
    {
        public required long Id { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
        public bool Ended { get; set; }
        public bool Rejected { get; set; }
        public bool Failed { get; set; }
        public string? FailReason { get; set; }
        public string? Inbound { get; set; }
        public string? Mode { get; set; }
        public string? Route { get; set; }
        public string? ClientProto { get; set; }
        public string? TargetProto { get; set; }
        public string? TargetHost { get; set; }
        public long IncomingSent { get; set; }
        public long IncomingReceived { get; set; }
        public long OutgoingSent { get; set; }
        public long OutgoingReceived { get; set; }
        public long? DurationMs { get; set; }
    }
}
