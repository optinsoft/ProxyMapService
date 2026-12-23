using ProxyMapService.Proxy.Configurations;
using System.Text;

namespace ProxyMapService.Utils
{
    /// <summary>
    /// Expands "${ENV_VARIABLE_NAME}" placeholders inside configuration values with
    /// environment variables, so that secrets (JWT keys, proxy passwords, certificate
    /// passwords, WireGuard private keys, ...) can be stored in environment variables
    /// instead of appsettings.json.
    ///
    /// A placeholder referencing an unset variable is left as-is (the raw "${NAME}"
    /// text survives), so a missing configuration remains visible in logs instead of
    /// silently becoming an empty value. "$${NAME}" is an escape that produces the
    /// literal text "${NAME}" without expansion.
    /// </summary>
    public class EnvironmentVariableExpander : IValueExpander
    {
        public static readonly EnvironmentVariableExpander Instance = new();

        public string? Expand(string? value)
        {
            if (value == null || !value.Contains("${", StringComparison.Ordinal))
            {
                return value;
            }
            var sb = new StringBuilder(value.Length);
            int pos = 0;
            while (true)
            {
                int start = value.IndexOf("${", pos, StringComparison.Ordinal);
                if (start == -1)
                {
                    sb.Append(value, pos, value.Length - pos);
                    break;
                }
                int end = value.IndexOf('}', start + 2);
                if (end == -1)
                {
                    sb.Append(value, pos, value.Length - pos);
                    break;
                }
                // "$${VAR}" escapes the placeholder: keep the literal "${VAR}" text.
                if (start > 0 && value[start - 1] == '$')
                {
                    sb.Append(value, pos, start - 1 - pos);
                    sb.Append(value, start, end + 1 - start);
                    pos = end + 1;
                    continue;
                }
                var envValue = Environment.GetEnvironmentVariable(value[(start + 2)..end]);
                if (envValue != null)
                {
                    sb.Append(value, pos, start - pos);
                    sb.Append(envValue);
                }
                else
                {
                    // Variable is not set: keep the raw placeholder unchanged.
                    sb.Append(value, pos, end + 1 - pos);
                }
                pos = end + 1;
            }
            return sb.ToString();
        }
    }
}
