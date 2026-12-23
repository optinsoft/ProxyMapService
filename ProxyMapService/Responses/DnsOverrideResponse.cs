namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class DnsOverrideResponse
    {
        public required string? mode { get; set; }
        public required List<string>? servers { get; set; }
        public required bool? includeIpv6 { get; set; }
        public required bool? ipv4First { get; set; }
        public required int? failurePenaltySeconds { get; set; }
        public required int? minCacheTtlSeconds { get; set; }
        public required int? maxCacheTtlSeconds { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
