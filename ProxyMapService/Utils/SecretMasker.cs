namespace ProxyMapService.Utils
{
    /// <summary>
    /// Prepares secret values (proxy passwords, certificate passwords, ...) for display
    /// in the dashboard. A secret written in the configuration as a whole-value
    /// "${ENV_VARIABLE}" placeholder is shown as the placeholder itself (the variable
    /// name is not a secret); every other value is replaced with "***".
    /// </summary>
    public static class SecretMasker
    {
        private const string Mask = "***";

        public static string Display(string? source)
        {
            if (String.IsNullOrEmpty(source))
            {
                return String.Empty;
            }
            if (IsEnvironmentVariablePlaceholder(source))
            {
                return source;
            }
            return Mask;
        }

        /// <summary>Returns true when the value is exactly "${ENV_VARIABLE_NAME}".</summary>
        public static bool IsEnvironmentVariablePlaceholder(string? source)
        {
            if (source == null || source.Length < 3 || !source.StartsWith("${") || !source.EndsWith("}"))
            {
                return false;
            }
            var name = source[2..^1];
            return name.Length > 0
                && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
        }
    }
}
