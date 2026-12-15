namespace ProxyMapService.Proxy.Configurations
{
    public class DnsConfigOverride
    {
        public DnsMode? Mode { get; set; }
        public List<string>? Servers {  get; set; }
        public bool? IncludeIpv6 { get; set; }
        public bool? Ipv4First { get; set; }
        public int? FailurePenaltySeconds { get; set; }
        public int? MinCacheTtlSeconds { get; set; }
        public int? MaxCacheTtlSeconds { get; set; }
    }
}
