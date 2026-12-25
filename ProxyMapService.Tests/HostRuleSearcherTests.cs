using ProxyMapService.Proxy;
using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Proxy.Network;
using System.Text.RegularExpressions;

namespace ProxyMapService.Tests
{
    /// <summary>
    /// Verifies that HostRuleSearcher (VectorscanSet + exact-name dictionary + Regex fallback)
    /// finds exactly the same first matching rule as the original linear scan in HostRule.FindRule.
    /// </summary>
    public class HostRuleSearcherTests
    {
        // Reference implementation of the original HostRule.FindRule linear scan.
        private static HostRule? FindRuleLinear(HostAddress host, List<HostRule>? rules)
        {
            if (rules == null)
            {
                return null;
            }
            foreach (var rule in rules)
            {
                if (rule.HostPort == null || rule.HostPort == host.Port)
                {
                    if (rule.PatternRegEx != null && rule.PatternRegEx.Match(host.Hostname).Success)
                    {
                        return rule;
                    }
                    else if (rule.HostName != null && rule.HostName.Equals(host.Hostname, StringComparison.OrdinalIgnoreCase))
                    {
                        return rule;
                    }
                }
            }
            return null;
        }

        private static HostRule MakeRule(string? pattern = null, string? hostName = null, int? hostPort = null)
        {
            return new HostRule
            {
                Pattern = pattern,
                HostName = hostName,
                HostPort = hostPort,
            };
        }

        private static void AssertSameResult(List<HostRule> rules, string hostname, int port)
        {
            var host = new HostAddress(hostname, port);
            using var searcher = new HostRuleSearcher(rules);
            var expected = FindRuleLinear(host, rules);
            var actual = searcher.FindRule(host);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void NoRules_ReturnsNull()
        {
            AssertSameResult([], "example.com", 80);
        }

        [Fact]
        public void NoCandidateRules_ReturnsNull()
        {
            AssertSameResult([MakeRule(pattern: "never-matches-\\d+", hostName: "other.example.com")], "example.com", 80);
        }

        [Fact]
        public void FirstMatchingRuleWins_OrderPreserved()
        {
            var rules = new List<HostRule>
            {
                MakeRule(pattern: "later\\.com"),
                MakeRule(hostName: "first.com"),
                MakeRule(pattern: "first\\.com"),
            };
            // The exact-name rule comes before the pattern rule: it must win.
            AssertSameResult(rules, "first.com", 80);
        }

        [Fact]
        public void PatternMatching_SingleVectorscanScan()
        {
            var rules = new List<HostRule>
            {
                MakeRule(pattern: "^www\\.(sub\\d+)?\\.example\\.(com|org)$"),
                MakeRule(pattern: ".*\\.example\\.com"),
                MakeRule(pattern: "example"),
            };
            AssertSameResult(rules, "www.example.com", 80);
            AssertSameResult(rules, "www.sub42.example.com", 80);
            AssertSameResult(rules, "other.example.com", 80);
            AssertSameResult(rules, "notexample.org", 80);
        }

        [Fact]
        public void ExactHostName_IsCaseInsensitive()
        {
            var rules = new List<HostRule>
            {
                MakeRule(hostName: "Example.COM"),
            };
            AssertSameResult(rules, "example.com", 80);
            AssertSameResult(rules, "EXAMPLE.com", 80);
            AssertSameResult(rules, "example.com.", 80);
        }

        [Fact]
        public void HostPortFilter_AppliesToBothPatternAndExactNameRules()
        {
            var rules = new List<HostRule>
            {
                MakeRule(pattern: "example\\.com", hostPort: 443),
                MakeRule(hostName: "example.com", hostPort: 80),
            };
            AssertSameResult(rules, "example.com", 443);
            AssertSameResult(rules, "example.com", 80);
            AssertSameResult(rules, "example.com", 8080);
        }

        [Fact]
        public void RuleWithoutPatternAndHostName_NeverMatches()
        {
            var rules = new List<HostRule> { MakeRule() };
            AssertSameResult(rules, "example.com", 80);
        }

        [Fact]
        public void PortOnlyRule_WithoutMatcher_NeverMatches()
        {
            // HostPort alone does not make a rule match: a pattern or exact HostName is required.
            var rules = new List<HostRule> { MakeRule(hostPort: 80) };
            AssertSameResult(rules, "example.com", 80);
        }

        [Fact]
        public void UnsupportedRegexPattern_FallsBackToRegex()
        {
            // Lookarounds and backreferences are not supported by Vectorscan;
            // the searcher must fall back to .NET Regex and keep the same results.
            var rules = new List<HostRule>
            {
                MakeRule(pattern: "^(?=.*\\.com$)unsupported-lookahead"), // lookahead: not supported by Vectorscan
                MakeRule(pattern: "(back)\\1reference"),                   // backreference: not supported by Vectorscan
                MakeRule(pattern: "plain\\.com"),
            };
            AssertSameResult(rules, "plain.com", 80);
            AssertSameResult(rules, "backbackreference.com", 80);
            AssertSameResult(rules, "unsupported-lookahead.com", 80);
        }

        [Fact]
        public void AllPatternsUnsupported_StillWorksViaFallback()
        {
            var rules = new List<HostRule> { MakeRule(pattern: "(a)\\1") };
            AssertSameResult(rules, "aa.com", 80);
            AssertSameResult(rules, "ab.com", 80);
        }

        [Fact]
        public void RandomizedRules_MatchReferenceImplementation()
        {
            const int ruleCount = 120;
            const int hostCount = 500;
            var random = new Random(42);
            string[] nameParts = ["www", "api", "cdn", "mail", "test", "sub", "v1", "edge"];
            string[] tlds = ["com", "org", "net", "io", "dev"];
            string[] patterns =
            [
                @"^www\d*\.host{0}\.{1}$",
                @"^(api|cdn)\.host{0}\.{1}$",
                @"host{0}\.{1}",
                @"^.*\.host{0}\.{1}$",
                @"ho..t{0}\.{1}",
                @"(www|mail)host{0}\.{1}",
                @"[a-z]+{0}\.(org|io)$",
                @"^mail",
            ];

            for (int trial = 0; trial < 20; trial++)
            {
                var rules = new List<HostRule>();
                for (int i = 0; i < ruleCount; i++)
                {
                    int? hostPort = random.Next(4) == 0 ? random.Next(2) == 0 ? 80 : 443 : null;
                    switch (random.Next(3))
                    {
                        case 0:
                            rules.Add(MakeRule(
                                pattern: string.Format(patterns[random.Next(patterns.Length)],
                                    random.Next(3), tlds[random.Next(tlds.Length)]),
                                hostPort: hostPort));
                            break;
                        case 1:
                            rules.Add(MakeRule(
                                hostName: $"{nameParts[random.Next(nameParts.Length)]}.host{random.Next(3)}.{tlds[random.Next(tlds.Length)]}",
                                hostPort: hostPort));
                            break;
                        default:
                            rules.Add(MakeRule(hostPort: hostPort));
                            break;
                    }
                }

                using var searcher = new HostRuleSearcher(rules);
                for (int i = 0; i < hostCount; i++)
                {
                    var hostname = $"{nameParts[random.Next(nameParts.Length)]}.host{random.Next(3)}.{tlds[random.Next(tlds.Length)]}";
                    var port = random.Next(3) == 0 ? 443 : 80;
                    var host = new HostAddress(hostname, port);
                    Assert.Equal(FindRuleLinear(host, rules), searcher.FindRule(host));
                }
            }
        }
    }
}
