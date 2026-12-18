namespace ProxyMapService.Proxy.WireGuard
{
    public class AwgOptions
    {
        public int Jc { get; set; } = 0;
        public int Jmin { get; set; } = 0;
        public int Jmax { get; set; } = 0;
        public int S1 { get; set; } = 0;
        public int S2 { get; set; } = 0;
        public int S3 { get; set; } = 0;
        public int S4 { get; set; } = 0;
        public uint H1 { get; set; } = 1;
        public uint H2 { get; set; } = 2;
        public uint H3 { get; set; } = 3;
        public uint H4 { get; set; } = 4;
        public string? I1 { get; set; }
        public string? I2 { get; set; }
        public string? I3 { get; set; }
        public string? I4 { get; set; }
        public string? I5 { get; set; }

        private const int InitiationSize = 148, ResponseSize = 92, CookieSize = 64;
        // Upper limit for UDP packet size. Check the Amnezia documentation for your specific version.
        private const int MaxPacketSize = 1280;
        private const int MaxJunkCount = 128;
        private const int MaxTransportPadding = 32;

        public void Validate()
        {
            // --- Junk ---
            if (Jc < 0 || Jc > MaxJunkCount)
                throw new ArgumentException($"Jc must be in 0..{MaxJunkCount}.", nameof(Jc));
            if (Jc > 0)
            {
                if (Jmin <= 0 || Jmax <= 0 || Jmin > Jmax)
                    throw new ArgumentException("When Jc > 0, Jmin and Jmax must be positive and Jmin <= Jmax.");
                if (Jmax > MaxPacketSize)
                    throw new ArgumentException($"Jmax must not exceed {MaxPacketSize}.", nameof(Jmax));
            }

            // --- Prefixes ---
            CheckPrefix(S1, InitiationSize, nameof(S1));
            CheckPrefix(S2, ResponseSize, nameof(S2));
            CheckPrefix(S3, CookieSize, nameof(S3));
            if (S4 < 0 || S4 > MaxTransportPadding)
                throw new ArgumentException($"S4 must be in 0..{MaxTransportPadding}.", nameof(S4));

            // The sizes of different message types must not be identical (otherwise, packets
            // could only be distinguished by H; in the case of S1/S2, there is the additional
            // condition that S2 != S1 + 56).
            int sizeInit = InitiationSize + S1, sizeResp = ResponseSize + S2, sizeCookie = CookieSize + S3;
            if (sizeInit == sizeResp || sizeInit == sizeCookie || sizeResp == sizeCookie)
                throw new ArgumentException("Handshake message sizes must differ (e.g. S2 must not equal S1 + 56).");

            // --- Message types ---
            var h = new[] { H1, H2, H3, H4 };
            if (h.Distinct().Count() != 4)
                throw new ArgumentException("H1..H4 must be pairwise distinct.");
        }

        public AwgOptions Snapshot() => new()
        {
            Jc = Jc,
            Jmin = Jmin,
            Jmax = Jmax,
            S1 = S1,
            S2 = S2,
            S3 = S3,
            S4 = S4,
            H1 = H1,
            H2 = H2,
            H3 = H3,
            H4 = H4,
            I1 = I1,
            I2 = I2,
            I3 = I3,
            I4 = I4,
            I5 = I5
        };

        internal AwgTemplate?[] ParseTemplates() => new[]
        {
            AwgTemplate.Parse(I1, nameof(I1)),
            AwgTemplate.Parse(I2, nameof(I2)),
            AwgTemplate.Parse(I3, nameof(I3)),
            AwgTemplate.Parse(I4, nameof(I4)),
            AwgTemplate.Parse(I5, nameof(I5)),
        };

        private static void CheckPrefix(int s, int baseSize, string name)
        {
            if (s < 0 || baseSize + s > MaxPacketSize)
                throw new ArgumentException($"{name} must be in 0..{MaxPacketSize - baseSize}.", name);
        }
    }
}
