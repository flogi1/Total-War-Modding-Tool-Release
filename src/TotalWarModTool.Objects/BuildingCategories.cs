using System.Text.RegularExpressions;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects;

/// <summary>Works out the category names of the building levels from the building sets of the game. Reads only.</summary>
internal static partial class BuildingCategories
{
    private const string TableSuffix = "_tables";
    private const string UntranslatedMarker = "{{tr:";

    /// <summary>
    /// Level key to the names of its visible sets, each once and sorted; levels without a set are absent. A junction row with a level counts for
    /// that level, one with only a chain for every level of the chain; an exclude row takes its set from its level again. A table or field the
    /// schema lacks gives no category.
    /// </summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Of(BuildingSetDefinition definition, Func<string, MergedTable> table, LocTable loc,
        IReadOnlyList<(string Key, string Chain, long Number)> levels)
    {
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var names = VisibleSets(definition, table(definition.SetTable), loc);
        var junctions = table(definition.JunctionTable);
        var levelField = junctions.FieldIndex(definition.JunctionLevelField);
        var chainField = junctions.FieldIndex(definition.JunctionChainField);
        var setField = junctions.FieldIndex(definition.JunctionSetField);
        var excludeField = junctions.FieldIndex(definition.JunctionExcludeField);
        if (names.Count == 0 || levelField < 0 || chainField < 0 || setField < 0 || excludeField < 0)
        {
            return result;
        }

        var levelsOfChain = levels.Where(l => l.Chain.Length > 0).ToLookup(l => l.Chain, l => l.Key, StringComparer.Ordinal);
        var assigned = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var excluded = new HashSet<(string Level, string Set)>();
        foreach (var row in junctions.Rows)
        {
            var level = Text(junctions, row, levelField);
            var set = Text(junctions, row, setField);
            if (string.Equals(Text(junctions, row, excludeField), "true", StringComparison.Ordinal))
            {
                if (level.Length > 0)
                {
                    excluded.Add((level, set));
                }

                continue;
            }

            if (level.Length > 0)
            {
                Assign(assigned, level, set);
                continue;
            }

            foreach (var key in levelsOfChain[Text(junctions, row, chainField)])
            {
                Assign(assigned, key, set);
            }
        }

        foreach (var (level, _, _) in levels)
        {
            if (!assigned.TryGetValue(level, out var sets))
            {
                continue;
            }

            var categories = Sorted(sets.Where(s => names.ContainsKey(s) && !excluded.Contains((level, s))).Select(s => names[s]));
            if (categories.Count > 0)
            {
                result[level] = categories;
            }
        }

        return result;
    }

    /// <summary>Each name once (ordinal), sorted ignoring case, then ordinal.</summary>
    internal static IReadOnlyList<string> Sorted(IEnumerable<string> names) => names
        .Distinct(StringComparer.Ordinal)
        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
        .ThenBy(n => n, StringComparer.Ordinal)
        .ToList();

    private static Dictionary<string, string> VisibleSets(BuildingSetDefinition definition, MergedTable sets, LocTable loc)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var shownField = sets.FieldIndex(definition.SetShownField);
        if (shownField < 0 || sets.KeyFields.Count == 0)
        {
            return names;
        }

        var table = definition.SetTable;
        var prefix = (table.EndsWith(TableSuffix, StringComparison.OrdinalIgnoreCase) ? table[..^TableSuffix.Length] : table)
            + "_" + definition.NameText.Column + "_";
        foreach (var row in sets.Rows)
        {
            if (!string.Equals(Text(sets, row, shownField), "true", StringComparison.Ordinal))
            {
                continue;
            }

            var key = Text(sets, row, sets.KeyFields[0]);
            names[key] = NameOf(key, loc.TryGet(prefix + key, out var text) ? text.Text : string.Empty);
        }

        return names;
    }

    // Set names carry icon markup; a name that says nothing is replaced by the set key.
    private static string NameOf(string key, string text)
    {
        var name = ImageMarkup().Replace(text, string.Empty).Trim();
        return name.Length == 0 || name == "-" || name.Contains(UntranslatedMarker, StringComparison.Ordinal) ? key : name;
    }

    private static void Assign(Dictionary<string, HashSet<string>> assigned, string level, string set)
    {
        if (!assigned.TryGetValue(level, out var sets))
        {
            sets = new HashSet<string>(StringComparer.Ordinal);
            assigned[level] = sets;
        }

        sets.Add(set);
    }

    private static string Text(MergedTable table, MergedRow row, int field) => CellText.Format(table.Definition!.Fields[field].Type, row.Cells[field]);

    [GeneratedRegex(@"\[\[img:[^\]]*\]\]\[\[/img\]\]")]
    private static partial Regex ImageMarkup();
}
