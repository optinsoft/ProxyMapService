namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class HeadersRuleResponse
    {
        public required Dictionary<string, string>? set { get; set; }
        public required List<string>? remove { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
