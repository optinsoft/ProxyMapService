using ProxyMapService.Proxy.Configurations;
using System.Globalization;

namespace ProxyMapService.Proxy.WireGuard
{
    internal sealed class WireGuardConfFile
    {
        public string? PrivateKey { get; private set; }
        public string? Address { get; private set; }
        public string? PublicKey { get; private set; }
        public string? PresharedKey { get; private set; }
        public string? Endpoint { get; private set; }
        public AwgOptions? Awg { get; private set; }

        public static WireGuardConfFile Load(string path)
        {
            if (!Path.IsPathRooted(path))
                throw new ArgumentException("ConfigFile must be an absolute path.", nameof(path));
            if (!File.Exists(path))
                throw new FileNotFoundException($"WireGuard config file not found: {path}");
            return Parse(File.ReadAllLines(path), path);
        }

        public static WireGuardConfFile Parse(IEnumerable<string> lines, string source)
        {
            var r = new WireGuardConfFile();
            var awg = new AwgOptions();
            bool awgUsed = false;
            string? section = null;
            int peers = 0, lineNo = 0;

            foreach (var rawLine in lines)
            {
                lineNo++;
                string line = rawLine.Trim();
                if (line.Length == 0 || line[0] is '#' or ';') continue;

                if (line[0] == '[')
                {
                    if (line[^1] != ']') throw Err(source, lineNo, "malformed section header");
                    section = line[1..^1].Trim().ToLowerInvariant();
                    if (section == "peer" && ++peers > 1)
                        throw Err(source, lineNo, "only one [Peer] is supported");
                    continue;
                }

                int eq = line.IndexOf('=');          // Base64 may contain '=', so split at the first one.
                if (eq <= 0) throw Err(source, lineNo, "expected 'Key = Value'");
                string key = line[..eq].Trim().ToLowerInvariant();
                string val = line[(eq + 1)..].Trim();

                if (section == "interface")
                {
                    switch (key)
                    {
                        case "privatekey": r.PrivateKey = val; break;
                        case "address": r.Address = FirstIpv4(val); break;
                        case "jc": awg.Jc = Int(val, key, source, lineNo); awgUsed = true; break;
                        case "jmin": awg.Jmin = Int(val, key, source, lineNo); awgUsed = true; break;
                        case "jmax": awg.Jmax = Int(val, key, source, lineNo); awgUsed = true; break;
                        case "s1": awg.S1 = Int(val, key, source, lineNo); awgUsed = true; break;
                        case "s2": awg.S2 = Int(val, key, source, lineNo); awgUsed = true; break;
                        case "s3": awg.S3 = Int(val, key, source, lineNo); awgUsed = true; break;
                        case "s4": awg.S4 = Int(val, key, source, lineNo); awgUsed = true; break;
                        case "h1": awg.H1 = UInt(val, key, source, lineNo); awgUsed = true; break;
                        case "h2": awg.H2 = UInt(val, key, source, lineNo); awgUsed = true; break;
                        case "h3": awg.H3 = UInt(val, key, source, lineNo); awgUsed = true; break;
                        case "h4": awg.H4 = UInt(val, key, source, lineNo); awgUsed = true; break;
                        case "i1": awg.I1 = val; awgUsed = true; break;
                        case "i2": awg.I2 = val; awgUsed = true; break;
                        case "i3": awg.I3 = val; awgUsed = true; break;
                        case "i4": awg.I4 = val; awgUsed = true; break;
                        case "i5": awg.I5 = val; awgUsed = true; break;
                            // ListenPort, MTU, DNS, Table, PostUp, etc. are ignored.
                    }
                }
                else if (section == "peer")
                {
                    switch (key)
                    {
                        case "publickey": r.PublicKey = val; break;
                        case "presharedkey": r.PresharedKey = val; break;
                        case "endpoint": r.Endpoint = val; break;
                    }
                }
            }

            if (awgUsed) r.Awg = awg;
            return r;
        }

        /// <summary>Populates the configuration from the file (the file takes precedence over appsettings).</summary>
        public void ApplyTo(WireGuardConfig cfg)
        {
            if (PrivateKey != null) cfg.ClientPrivateKey = PrivateKey;
            if (Address != null) cfg.ClientAddress = Address;
            if (PublicKey != null) cfg.ServerPublicKey = PublicKey;
            if (PresharedKey != null) cfg.PresharedKey = PresharedKey;
            if (Endpoint != null) cfg.Endpoint = Endpoint;
            if (Awg != null) cfg.AwgOptions = Awg;
        }

        private static string? FirstIpv4(string value)
            => value.Split(',').Select(s => s.Trim()).FirstOrDefault(s => s.Length > 0 && !s.Contains(':'));

        // Do not include values in error messages: they may contain keys.
        private static int Int(string v, string key, string src, int line)
            => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                ? n : throw Err(src, line, $"'{key}' must be a non-negative integer");

        private static uint UInt(string v, string key, string src, int line)
            => uint.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out uint n)
                ? n : throw Err(src, line, $"'{key}' must be a single uint32 (ranges are not supported yet)");

        private static FormatException Err(string src, int line, string msg)
            => new($"{Path.GetFileName(src)}, line {line}: {msg}.");
    }
}
