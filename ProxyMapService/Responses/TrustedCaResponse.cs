namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class TrustedCaResponse
    {
        public required string? pemFile { get; set; }
        public required string? cerFile { get; set; }
        public required string? storeLocation { get; set; }
        public required string? storeName { get; set; }
        public required string? subject { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
