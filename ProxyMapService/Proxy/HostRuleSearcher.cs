using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.Network;
using VectorscanSet;

namespace ProxyMapService.Proxy
{
    /// <summary>
    /// Fast lookup of the first matching HostRule for a host.
    /// <para>
    /// Instead of scanning all rules in order, rules are indexed by:
    /// <list type="bullet">
    /// <item>a <see cref="VectorscanSet"/> — all regex patterns compiled into a single database,
    /// so a hostname is scanned once against every pattern;</item>
    /// <item>a dictionary keyed by the rule's exact <c>HostName</c> (case-insensitive);</item>
    /// <item>a fallback list of rules whose patterns Vectorscan cannot compile
    /// (e.g. lookarounds or backreferences) — these keep using .NET Regex.</item>
    /// </list>
    /// The original semantics are preserved: among the candidate rules that pass the port filter,
    /// the rule that appears first in the list wins.
    /// </para>
    /// </summary>
    public sealed class HostRuleSearcher : IDisposable
    {
        private readonly IReadOnlyList<HostRule> _rules;
        private readonly VectorscanSet.VectorscanSet? _vectorscanSet;
        /// <summary>Maps a Vectorscan pattern id to the index of the rule it came from.</summary>
        private readonly int[] _patternRuleIndexes = [];
        /// <summary>Rule indexes whose patterns had to fall back to .NET Regex.</summary>
        private readonly List<int> _fallbackRuleIndexes = [];
        /// <summary>Exact HostName (case-insensitive) to rule indexes, in list order.</summary>
        private readonly Dictionary<string, List<int>> _exactRules = new(StringComparer.OrdinalIgnoreCase);

        public HostRuleSearcher(IReadOnlyList<HostRule> rules)
        {
            _rules = rules;
            for (int i = 0; i < rules.Count; i++)
            {
                var hostName = rules[i].HostName;
                if (hostName == null)
                {
                    continue;
                }
                if (!_exactRules.TryGetValue(hostName, out var indexes))
                {
                    indexes = [];
                    _exactRules.Add(hostName, indexes);
                }
                indexes.Add(i);
            }

            List<int> pending = [];
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i].PatternRegEx != null)
                {
                    pending.Add(i);
                }
            }
            if (pending.Count == 0)
            {
                return;
            }
            // Compile all patterns at once; if Vectorscan rejects one (lookarounds,
            // backreferences, etc.), drop it into the .NET Regex fallback and retry.
            while (true)
            {
                try
                {
                    _vectorscanSet = new VectorscanSet.VectorscanSet(pending.Select(idx => rules[idx].Pattern!));
                    _patternRuleIndexes = [.. pending];
                    return;
                }
                catch (VectorscanCompileException ex)
                {
                    if (ex.PatternIndex < 0 || ex.PatternIndex >= pending.Count)
                    {
                        throw;
                    }
                    _fallbackRuleIndexes.Add(pending[ex.PatternIndex]);
                    pending.RemoveAt(ex.PatternIndex);
                    if (pending.Count == 0)
                    {
                        return;
                    }
                }
            }
        }

        public HostRule? FindRule(HostAddress host)
        {
            if (_rules.Count == 0)
            {
                return null;
            }
            int best = -1;
            foreach (var ruleIndex in _fallbackRuleIndexes)
            {
                if (_rules[ruleIndex].PatternRegEx!.Match(host.Hostname).Success)
                {
                    Consider(ruleIndex, host.Port, ref best);
                }
            }
            if (_vectorscanSet != null)
            {
                foreach (var patternIndex in _vectorscanSet.Match(host.Hostname))
                {
                    Consider(_patternRuleIndexes[patternIndex], host.Port, ref best);
                }
            }
            if (_exactRules.TryGetValue(host.Hostname, out var exactIndexes))
            {
                foreach (var ruleIndex in exactIndexes)
                {
                    Consider(ruleIndex, host.Port, ref best);
                }
            }
            return best >= 0 ? _rules[best] : null;
        }

        private void Consider(int ruleIndex, int port, ref int best)
        {
            if (best >= 0 && ruleIndex >= best)
            {
                return;
            }
            var rule = _rules[ruleIndex];
            if (rule.HostPort == null || rule.HostPort == port)
            {
                best = ruleIndex;
            }
        }

        public void Dispose()
        {
            _vectorscanSet?.Dispose();
        }
    }
}
