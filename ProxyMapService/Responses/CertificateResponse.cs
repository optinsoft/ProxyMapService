namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class CertificateResponse
    {
        public required string? path { get; set; }
        /// <summary>"${ENV_VARIABLE}" placeholder or "***".</summary>
        public required string? password { get; set; }
        public required string? storeLocation { get; set; }
        public required string? storeName { get; set; }
        public required string? subject { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
