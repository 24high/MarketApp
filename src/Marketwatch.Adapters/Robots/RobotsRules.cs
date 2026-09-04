using System.Text.RegularExpressions;

namespace Marketwatch.Adapters.Robots;

/// <summary>
/// Minimal robots.txt evaluation for the <c>User-agent: *</c> group, longest-match wins, with support
/// for <c>*</c> and <c>$</c>.
/// <para>
/// The result is informational only. The operator decided that robots.txt must not block a request; the
/// assessment is logged and shown in the UI so it stays visible which paths a marketplace asks crawlers
/// to avoid.
/// </para>
/// </summary>
public sealed class RobotsRules
{
    private readonly List<(bool Allow, string Pattern, int Length)> _rules;

    private RobotsRules(List<(bool Allow, string Pattern, int Length)> rules) => _rules = rules;

    public static RobotsRules Empty { get; } = new([]);

    public static RobotsRules Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        List<(bool Allow, string Pattern, int Length)> rules = [];
        bool inWildcardGroup = false;
        bool sawDirective = false;

        foreach (string rawLine in content.Split('\n'))
        {
            string line = rawLine.Split('#')[0].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            int separator = line.IndexOf(':', StringComparison.Ordinal);
            if (separator < 0)
            {
                continue;
            }

            string key = line[..separator].Trim().ToLowerInvariant();
            string value = line[(separator + 1)..].Trim();

            if (key == "user-agent")
            {
                // A new group starts once directives have been seen for the previous one.
                if (sawDirective)
                {
                    inWildcardGroup = false;
                    sawDirective = false;
                }

                inWildcardGroup |= value == "*";
                continue;
            }

            if (key is not ("allow" or "disallow") || !inWildcardGroup)
            {
                continue;
            }

            sawDirective = true;

            if (value.Length > 0)
            {
                rules.Add((key == "allow", value, value.Length));
            }
        }

        return new RobotsRules(rules);
    }

    /// <summary>Whether the path would be allowed for a well-behaved crawler; true when no rule matches.</summary>
    public bool IsPathAllowed(string pathAndQuery)
    {
        ArgumentNullException.ThrowIfNull(pathAndQuery);

        (bool Allow, string Pattern, int Length)? best = null;

        foreach ((bool allow, string pattern, int length) in _rules)
        {
            if (!Matches(pathAndQuery, pattern))
            {
                continue;
            }

            if (best is null || length > best.Value.Length)
            {
                best = (allow, pattern, length);
            }
        }

        return best?.Allow ?? true;
    }

    private static bool Matches(string path, string pattern)
    {
        string regex = "^" + Regex.Escape(pattern)
            .Replace("\\*", ".*", StringComparison.Ordinal)
            .Replace("\\$", "$", StringComparison.Ordinal);

        return Regex.IsMatch(path, regex, RegexOptions.None, TimeSpan.FromMilliseconds(200));
    }
}
