using System.Net;
using System.Text.Json.Serialization;

namespace ProxyMapService.Proxy.Configurations
{
    public class DnsConfig
    {
        private IPAddress[]? _parsedServers;
        private List<string> _servers = ["1.1.1.1", "8.8.8.8"];

        public DnsMode Mode { get; set; } = DnsMode.System;
        public List<string> Servers
        {
            get => _servers;
            set
            {
                _servers = value;
                _parsedServers = null;
            }
        }
        public bool IncludeIpv6 { get; set; } = true;
        public bool Ipv4First { get; set; } = true;
        public int FailurePenaltySeconds { get; set; } = 60;
        public int MinCacheTtlSeconds { get; set; } = 30;
        public int MaxCacheTtlSeconds { get; set; } = 600;

        public DnsConfig Clone()
        {
            return new DnsConfig
            {
                Mode = Mode,
                Servers = Servers,
                IncludeIpv6 = IncludeIpv6,
                Ipv4First = Ipv4First,
                FailurePenaltySeconds = FailurePenaltySeconds,
                MinCacheTtlSeconds = MinCacheTtlSeconds,
                MaxCacheTtlSeconds = MaxCacheTtlSeconds
            };
        }

        public DnsConfig ApplyOverride(DnsConfigOverride? overrides)
        {
            if (overrides == null)
            {
                return this;
            }
            var result = Clone();
            if (overrides.Mode != null)
            {
                result.Mode = overrides.Mode.Value;
            }
            if (overrides.Servers != null)
            {
                result.Servers = overrides.Servers;
            }
            if (overrides.IncludeIpv6 != null)
            {
                result.IncludeIpv6 = overrides.IncludeIpv6.Value;
            }
            if (overrides.Ipv4First != null)
            {
                result.Ipv4First = overrides.Ipv4First.Value;
            }
            if (overrides.FailurePenaltySeconds != null)
            {
                result.FailurePenaltySeconds = overrides.FailurePenaltySeconds.Value;
            }
            if (overrides.MinCacheTtlSeconds != null)
            {
                result.MinCacheTtlSeconds = overrides.MinCacheTtlSeconds.Value;
            }
            if (overrides.MaxCacheTtlSeconds != null)
            {
                result.MaxCacheTtlSeconds = overrides.MaxCacheTtlSeconds.Value;
            }
            return result;
        }

        /// <summary>
        /// Returns a parsed array of IPAddress objects (cached after the first access).
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<IPAddress> ParsedServers => _parsedServers ??= ParseServers();

        private IPAddress[] ParseServers()
        {
            if (Servers == null || Servers.Count == 0)
                return Array.Empty<IPAddress>();

            return Servers
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => IPAddress.TryParse(s.Trim(), out var ip)
                    ? ip
                    : throw new FormatException("Invalid DNS server IP address in configuration: '{s}'"))
                .ToArray();
        }
    }

    public enum DnsMode
    {
        System,
        Custom
    }
}
