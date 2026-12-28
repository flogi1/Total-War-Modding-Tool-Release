using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace TotalWarModTool.Categories;

/// <summary>Assigns tab paths to categories and repairs category lists.</summary>
public static class TabCategoryMatcher
{
    private static readonly ConcurrentDictionary<string, Regex> RuleCache = new();

    /// <summary>
    /// The id of the category for a tab. First hit wins: an object path goes to <c>objects</c>, a vanilla origin to
    /// <c>vanilla</c> (both only if the list has them), then the first category in list order whose rule matches the
    /// path (<c>other</c> is skipped), and finally <c>other</c>.
    /// </summary>
    public static string Match(IReadOnlyList<TabCategory> categories, FileOrigin origin, string path)
    {
        var normalized = (path ?? string.Empty).Replace('\\', '/');
        if (normalized.StartsWith(TabCategoryDefaults.ObjectPrefix, StringComparison.OrdinalIgnoreCase) && Has(categories, TabCategoryIds.Objects))
        {
            return TabCategoryIds.Objects;
        }

        if (origin == FileOrigin.Vanilla && Has(categories, TabCategoryIds.Vanilla))
        {
            return TabCategoryIds.Vanilla;
        }

        if (normalized.Length > 0)
        {
            foreach (var category in categories)
            {
                if (category.Id != TabCategoryIds.Other && category.Rules.Any(rule => RuleMatches(rule, normalized)))
                {
                    return category.Id;
                }
            }
        }

        return TabCategoryIds.Other;
    }

    /// <summary>
    /// True when the rule matches the whole path. <c>**</c> is any run of characters including <c>/</c>, <c>*</c> any
    /// run without <c>/</c>, <c>?</c> exactly one character except <c>/</c>. Case is ignored; an empty rule never matches.
    /// The path must already use <c>/</c>.
    /// </summary>
    public static bool RuleMatches(string rule, string normalizedPath)
    {
        var trimmed = rule.Trim().Replace('\\', '/');
        if (trimmed.Length == 0)
        {
            return false;
        }

        return RuleCache.GetOrAdd(trimmed, static r => new Regex(ToRegex(r), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .IsMatch(normalizedPath);
    }

    /// <summary>
    /// Repairs a category list and notes every repair: entries without id or with a duplicate id (first wins) are
    /// dropped, an empty name becomes the id, an invalid colour the default colour, rules are cleaned, a missing
    /// <c>other</c> is added from the defaults. <c>other</c> ends up last and without rules. Null gives the default list.
    /// </summary>
    public static NormalizeResult Normalize(IEnumerable<TabCategory>? source)
    {
        if (source is null)
        {
            return new NormalizeResult(TabCategoryDefaults.Create(), []);
        }

        var notes = new List<string>();
        var result = new List<TabCategory>();
        var seen = new HashSet<string>();
        foreach (var item in source)
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                notes.Add($"A category without an id ('{item.Name}') was dropped.");
                continue;
            }

            if (!seen.Add(item.Id))
            {
                notes.Add($"Category id '{item.Id}' is used twice; the later entry was dropped.");
                continue;
            }

            var name = item.Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                name = item.Id;
                notes.Add($"Category '{item.Id}' has an empty name; the id is used.");
            }

            var colour = item.ColorHex;
            if (!IsValidHex(colour))
            {
                notes.Add($"Category '{item.Id}' has an invalid colour '{colour}'; '{TabCategoryDefaults.DefaultColorHex}' is used.");
                colour = TabCategoryDefaults.DefaultColorHex;
            }

            result.Add(new TabCategory(item.Id, name.Trim(), colour, CleanRules(item.Rules)));
        }

        var other = result.FirstOrDefault(c => c.Id == TabCategoryIds.Other);
        if (other is null)
        {
            notes.Add("The fallback category 'other' is missing; it was added.");
            other = TabCategoryDefaults.Create().First(c => c.Id == TabCategoryIds.Other);
        }

        result.RemoveAll(c => c.Id == TabCategoryIds.Other);
        result.Add(other with { Rules = [] });
        return new NormalizeResult(result, notes);
    }

    /// <summary>True for <c>#</c> followed by exactly six hex digits.</summary>
    public static bool IsValidHex(string? hex) =>
        hex is { Length: 7 } && hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit);

    /// <summary>Rules from text, one per line, cleaned like in <see cref="Normalize"/>.</summary>
    public static IReadOnlyList<string> ParseRules(string text) =>
        CleanRules(text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

    private static bool Has(IReadOnlyList<TabCategory> categories, string id) => categories.Any(c => c.Id == id);

    private static List<string> CleanRules(IEnumerable<string>? rules) =>
        (rules ?? [])
            .Select(r => (r ?? string.Empty).Trim().Replace('\\', '/'))
            .Where(r => r.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string ToRegex(string rule)
    {
        var builder = new StringBuilder("^");
        for (var i = 0; i < rule.Length; i++)
        {
            switch (rule[i])
            {
                case '*' when i + 1 < rule.Length && rule[i + 1] == '*':
                    builder.Append(".*");
                    i++;
                    break;
                case '*':
                    builder.Append("[^/]*");
                    break;
                case '?':
                    builder.Append("[^/]");
                    break;
                default:
                    builder.Append(Regex.Escape(rule[i].ToString()));
                    break;
            }
        }

        return builder.Append('$').ToString();
    }
}
