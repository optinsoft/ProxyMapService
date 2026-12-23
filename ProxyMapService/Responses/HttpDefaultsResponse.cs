namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class HttpDefaultsResponse
    {
        public required string? userAgent { get; set; }
        public required bool enableTranslateH1ToH2 { get; set; }
        public required bool disableDowngradeToHttp1ForCache { get; set; }
        public required bool enableDowngradeToHttp1ForOverwrittenHost { get; set; }
        public required HeadersRuleResponse requestHeaders { get; set; }
        public required HeadersRuleResponse responseHeaders { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
