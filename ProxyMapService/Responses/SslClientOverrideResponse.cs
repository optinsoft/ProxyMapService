namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class SslClientOverrideResponse
    {
        public required string? enabledSslProtocols { get; set; }
        public required bool? checkCertificateRevocation { get; set; }
        public required string? applicationProtocols { get; set; }
        public required string? tlsClientType { get; set; }
        public required List<TrustedCaResponse>? trustedCAs { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
