namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class SslServerOverrideResponse
    {
        public required string? enabledSslProtocols { get; set; }
        public required bool? clientCertificateRequired { get; set; }
        public required bool? checkCertificateRevocation { get; set; }
        public required string? applicationProtocols { get; set; }
        public required CertificateResponse? serverCertificate { get; set; }
        public required CertificateResponse? caCertificate { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
