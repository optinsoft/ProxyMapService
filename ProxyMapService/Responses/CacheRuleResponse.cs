namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    /// <summary>A single cache rule (a URL pattern with optional accept/content-type filters).</summary>
    public class CacheRuleResponse
    {
        public required string? pattern { get; set; }
        public required string? acceptPattern { get; set; }
        public required string? contentTypePattern { get; set; }
        public required int maxAge { get; set; }
        public required bool ignoreCacheControl { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
