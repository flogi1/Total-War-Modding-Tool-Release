using System.Globalization;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Catalog;

/// <summary>
/// How the values of one template field spread over the rows of a candidate: the most common value (cell text), how often it occurs, how many
/// rows there are, and for a number field its smallest and largest value (cell text; null for other types).
/// </summary>
public sealed record FieldStats(string Field, string MostCommon, int MostCommonCount, int Rows, string? Min, string? Max);

/// <summary>The template of one candidate: the values a new row takes (field name → cell text) and the spread of every template field.</summary>
public sealed record RowTemplate(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, FieldStats> Stats);

/// <summary>Templates for new rows of a section, taken from rows that already exist (spec Vorbelegen 5.2). Pure.</summary>
public static class RowTemplates
{
    /// <summary>
    /// One template per candidate key. Rows of the project and rows with an empty candidate do not count. The template fields are the fields
    /// that are no key, except the candidate field and <paramref name="rootField"/>, in schema order. The values are chosen field by field: the
    /// most common value among the rows left, which then narrows the rows to it; so the result is the values of a row that exists. A tie goes to
    /// the value of the row that comes first in <paramref name="rows"/>. The stats count all rows of the candidate.
    /// </summary>
    public static IReadOnlyDictionary<string, RowTemplate> Compute(TableDefinition definition, IReadOnlyList<MergedRow> rows, int candidateField,
        string? rootField)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfNegative(candidateField);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(candidateField, definition.Fields.Count);

        var fields = new List<int>();
        for (var i = 0; i < definition.Fields.Count; i++)
        {
            var field = definition.Fields[i];
            if (!field.IsKey && i != candidateField && !string.Equals(field.Name, rootField, StringComparison.OrdinalIgnoreCase))
            {
                fields.Add(i);
            }
        }

        // The cells as text, grouped by candidate in the order of the rows.
        var groups = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.Provenance.Source.Kind == SourceKind.Project)
            {
                continue;
            }

            var key = Text(definition.Fields[candidateField].Type, row.Cells[candidateField]);
            if (key.Length == 0)
            {
                continue;
            }

            var cells = new string[definition.Fields.Count];
            foreach (var i in fields)
            {
                cells[i] = Text(definition.Fields[i].Type, row.Cells[i]);
            }

            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups[key] = group;
            }

            group.Add(cells);
        }

        var result = new Dictionary<string, RowTemplate>(StringComparer.Ordinal);
        foreach (var (key, group) in groups)
        {
            result[key] = Template(definition, fields, group);
        }

        return result;
    }

    private static RowTemplate Template(TableDefinition definition, List<int> fields, List<string[]> group)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stats = new Dictionary<string, FieldStats>(StringComparer.OrdinalIgnoreCase);
        var left = group;
        foreach (var i in fields)
        {
            var field = definition.Fields[i];
            var (common, count) = MostCommon(group, i);
            var (min, max) = IsNumber(field.Type) ? Range(group, i) : (null, null);
            stats[field.Name] = new FieldStats(field.Name, common, count, group.Count, min, max);

            var chosen = MostCommon(left, i).Value;
            values[field.Name] = chosen;
            left = left.Where(cells => string.Equals(cells[i], chosen, StringComparison.Ordinal)).ToList();
        }

        return new RowTemplate(values, stats);
    }

    // The most common text of the field; a tie goes to the text that occurs first.
    private static (string Value, int Count) MostCommon(List<string[]> rows, int field)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var cells in rows)
        {
            if (counts.TryGetValue(cells[field], out var count))
            {
                counts[cells[field]] = count + 1;
            }
            else
            {
                counts[cells[field]] = 1;
                order.Add(cells[field]);
            }
        }

        var best = order[0];
        foreach (var value in order)
        {
            if (counts[value] > counts[best])
            {
                best = value;
            }
        }

        return (best, counts[best]);
    }

    private static (string? Min, string? Max) Range(List<string[]> rows, int field)
    {
        string? min = null;
        string? max = null;
        double low = double.MaxValue;
        double high = double.MinValue;
        foreach (var cells in rows)
        {
            if (!double.TryParse(cells[field], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                continue;
            }

            if (number < low)
            {
                low = number;
                min = cells[field];
            }

            if (number > high)
            {
                high = number;
                max = cells[field];
            }
        }

        return (min, max);
    }

    private static bool IsNumber(FieldType type) => type is FieldType.I16 or FieldType.I32 or FieldType.I64 or FieldType.F32 or FieldType.F64;

    private static string Text(FieldType type, object? cell) => type == FieldType.Unsupported ? string.Empty : CellText.Format(type, cell);
}
