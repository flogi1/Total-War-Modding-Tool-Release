using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects;

public enum RowFindingKind { ReferenceNotFound, RequiredValueEmpty, DuplicateKey, OlderTableVersion, ReferenceUnchecked }

/// <summary>
/// One finding of a stored row. Field is null for a finding about the whole row. Value is the formatted cell text ("" for a row finding).
/// TargetTable (as the graph spells it, or as the schema field spells it when the graph does not know it) and TargetColumn are set for the
/// two reference kinds. Certain: the state itself is established; whether it crashes the game is not claimed.
/// </summary>
public sealed record RowFinding(RowFindingKind Kind, string? Field, string Value, string? TargetTable, string? TargetColumn, bool Certain);

/// <summary>What the load order says about the target of a reference.</summary>
public enum ReferenceAnswer
{
    /// <summary>The target table has the value.</summary>
    Found,

    /// <summary>The value is missing and the target table was read completely.</summary>
    Missing,

    /// <summary>The value is missing, but parts of the target table could not be read.</summary>
    MissingUncertain,

    /// <summary>There is no data of the target table to tell, or the table has no column of the target's name.</summary>
    Unknown,
}

/// <summary>Asks for the value in the column of a table that the schema knows.</summary>
public delegate ReferenceAnswer ReferenceLookup(string table, string column, string value);

public static class RowCheck
{
    /// <summary>
    /// Checks one stored row. cells are laid out like definition. requiredFields may name any table; only those of the table count
    /// (table and field ignoring case). Pure: reads nothing but its arguments and lookup, which is not asked for a target table outside
    /// the schema. Findings in field order, row findings last (DuplicateKey, then OlderTableVersion).
    /// </summary>
    public static IReadOnlyList<RowFinding> Check(string table, TableDefinition definition, object?[] cells, RowProvenance provenance,
        ReferenceGraph graph, ReferenceLookup lookup, IReadOnlyList<RequiredField> requiredFields)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(provenance);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(lookup);
        ArgumentNullException.ThrowIfNull(requiredFields);

        var findings = new List<RowFinding>();
        for (var index = 0; index < definition.Fields.Count; index++)
        {
            var field = definition.Fields[index];
            var value = CellText.Format(field.Type, cells[index]);

            if (string.IsNullOrWhiteSpace(value) && RequiredCertainty(table, field.Name, requiredFields) is { } certain)
            {
                findings.Add(new RowFinding(RowFindingKind.RequiredValueEmpty, field.Name, value, null, null, certain));
                continue;
            }

            if (field.Reference is null || value.Length == 0)
            {
                continue;
            }

            var target = graph.ResolveTableName(field.Reference.Table);
            var column = field.Reference.Column;
            var answer = graph.Current(target) is null ? ReferenceAnswer.Unknown : lookup(target, column, value);
            if (answer == ReferenceAnswer.Unknown)
            {
                findings.Add(new RowFinding(RowFindingKind.ReferenceUnchecked, field.Name, value, target, column, Certain: false));
            }
            else if (answer != ReferenceAnswer.Found)
            {
                findings.Add(new RowFinding(RowFindingKind.ReferenceNotFound, field.Name, value, target, column,
                    Certain: answer == ReferenceAnswer.Missing));
            }
        }

        if (provenance.Duplicate)
        {
            findings.Add(new RowFinding(RowFindingKind.DuplicateKey, null, "", null, null, Certain: false));
        }

        if (provenance.OlderLayout)
        {
            findings.Add(new RowFinding(RowFindingKind.OlderTableVersion, null, "", null, null, Certain: false));
        }

        return findings;
    }

    /// <summary>Null when the field is not required; otherwise true when any rule that requires it is certain.</summary>
    private static bool? RequiredCertainty(string table, string field, IReadOnlyList<RequiredField> requiredFields)
    {
        bool? certain = null;
        foreach (var required in requiredFields)
        {
            if (string.Equals(required.Table, table, StringComparison.OrdinalIgnoreCase)
                && string.Equals(required.Field, field, StringComparison.OrdinalIgnoreCase))
            {
                certain = required.Certain || certain == true;
            }
        }

        return certain;
    }
}
