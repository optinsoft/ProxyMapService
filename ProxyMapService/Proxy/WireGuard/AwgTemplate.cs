using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace ProxyMapService.Proxy.WireGuard
{
    /// <summary>Parsed I1..I5 template: &lt;b 0x..&gt; &lt;r N&gt; &lt;rc N&gt; &lt;rd N&gt; &lt;t&gt; &lt;c&gt;.</summary>
    internal sealed class AwgTemplate
    {
        private enum Kind { Bytes, Random, RandomChars, RandomDigits, Timestamp, Counter }
        private readonly record struct Chunk(Kind Kind, int Length, byte[]? Data);

        private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

        private readonly Chunk[] _chunks;

        /// <summary>The packet length is known in advance: all tags have a fixed size.</summary>
        public int Length { get; }

        private AwgTemplate(Chunk[] chunks, int length)
        {
            _chunks = chunks;
            Length = length;
        }

        /// <returns>null for an empty string (packet not needed); ArgumentException on syntax error.</returns>
        public static AwgTemplate? Parse(string? template, string name, int maxLength = 1280)
        {
            if (string.IsNullOrWhiteSpace(template)) return null;

            var chunks = new List<Chunk>();
            int total = 0, pos = 0;

            while (true)
            {
                while (pos < template.Length && char.IsWhiteSpace(template[pos])) pos++;
                if (pos >= template.Length) break;

                if (template[pos] != '<')
                    throw Error(name, pos, "expected '<'");
                int end = template.IndexOf('>', pos + 1);
                if (end < 0)
                    throw Error(name, pos, "missing closing '>'");

                string inner = template.Substring(pos + 1, end - pos - 1).Trim();
                int tagPos = pos;
                pos = end + 1;

                int sp = inner.IndexOfAny(new[] { ' ', '\t' });
                string tag = (sp < 0 ? inner : inner[..sp]).ToLowerInvariant();
                string arg = sp < 0 ? "" : inner[(sp + 1)..].Trim();

                Chunk chunk = tag switch
                {
                    "b" => ParseBytes(arg, name, tagPos),
                    "r" => new Chunk(Kind.Random, ParseCount(arg, name, tagPos, maxLength), null),
                    "rc" => new Chunk(Kind.RandomChars, ParseCount(arg, name, tagPos, maxLength), null),
                    "rd" => new Chunk(Kind.RandomDigits, ParseCount(arg, name, tagPos, maxLength), null),
                    "t" => NoArg(Kind.Timestamp, arg, name, tagPos),
                    "c" => NoArg(Kind.Counter, arg, name, tagPos),
                    _ => throw Error(name, tagPos, $"unknown tag '<{tag}>'")
                };

                total += chunk.Length;
                if (total > maxLength)
                    throw Error(name, tagPos, $"template is longer than {maxLength} bytes");
                chunks.Add(chunk);
            }

            if (chunks.Count == 0)
                throw new ArgumentException($"{name}: template contains no tags.", name);

            return new AwgTemplate(chunks.ToArray(), total);
        }

        /// <summary>Builds one packet. Random fields are regenerated on every call.</summary>
        public byte[] Build(uint counter, uint unixSeconds)
        {
            byte[] buf = new byte[Length];
            int offset = 0;
            foreach (var c in _chunks)
            {
                Span<byte> span = buf.AsSpan(offset, c.Length);
                switch (c.Kind)
                {
                    case Kind.Bytes:
                        c.Data!.CopyTo(span);
                        break;
                    case Kind.Random:
                        RandomNumberGenerator.Fill(span);
                        break;
                    case Kind.RandomChars:
                        for (int i = 0; i < span.Length; i++)
                            span[i] = (byte)Letters[RandomNumberGenerator.GetInt32(Letters.Length)];
                        break;
                    case Kind.RandomDigits:
                        for (int i = 0; i < span.Length; i++)
                            span[i] = (byte)('0' + RandomNumberGenerator.GetInt32(10));
                        break;
                    case Kind.Timestamp:
                        BinaryPrimitives.WriteUInt32BigEndian(span, unixSeconds);
                        break;
                    case Kind.Counter:
                        BinaryPrimitives.WriteUInt32BigEndian(span, counter);
                        break;
                }
                offset += c.Length;
            }
            return buf;
        }

        private static Chunk ParseBytes(string arg, string name, int pos)
        {
            if (!arg.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                throw Error(name, pos, "<b> argument must start with 0x");
            string hex = arg[2..];
            if (hex.Length == 0 || hex.Length % 2 != 0)
                throw Error(name, pos, "<b> needs a non-empty even number of hex digits");
            try
            {
                byte[] data = Convert.FromHexString(hex);
                return new Chunk(Kind.Bytes, data.Length, data);
            }
            catch (FormatException)
            {
                throw Error(name, pos, "<b> contains non-hex characters");
            }
        }

        private static int ParseCount(string arg, string name, int pos, int max)
        {
            if (!int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n <= 0 || n > max)
                throw Error(name, pos, $"expected a number in 1..{max}");
            return n;
        }

        private static Chunk NoArg(Kind kind, string arg, string name, int pos)
        {
            if (arg.Length != 0)
                throw Error(name, pos, "this tag takes no argument");
            return new Chunk(kind, 4, null);
        }

        private static ArgumentException Error(string name, int pos, string message)
            => new($"{name}: {message} (at position {pos}).", name);
    }
}
