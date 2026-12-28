using TotalWarModTool.Schema;

namespace TotalWarModTool.Objects;

/// <summary>
/// Spec 5.10: an inserted row whose integer key cell is left empty gets a fresh key before the write plan is computed, so a row copied
/// into the object block no longer collides with the key it was copied from. A pure function apart from the <c>newKey</c> callback.
/// </summary>
public static class IntegerKeyAssignment
{
    /// <summary>
    /// Replaces every empty (null, empty or whitespace) cell of an I32/I64 key field without reference of an Insert row with
    /// <c>newKey(table, field)</c>. Set and Delete rows, string keys, keys that reference another table (a fresh value would point nowhere),
    /// full cells and rows of tables unknown to the graph stay as they are. Returns the very same
    /// <paramref name="changes"/> instance when nothing was replaced.
    /// </summary>
    public static ObjectChanges Assign(ObjectChanges changes, ReferenceGraph graph, NewIntegerKey newKey)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(newKey);

        List<RowChange>? rows = null;
        for (var i = 0; i < changes.Rows.Count; i++)
        {
            var assigned = AssignRow(changes.Rows[i], graph, newKey);
            if (ReferenceEquals(assigned, changes.Rows[i]))
            {
                continue;
            }

            rows ??= [.. changes.Rows];
            rows[i] = assigned;
        }

        return rows is null ? changes : changes with { Rows = rows };
    }

    private static RowChange AssignRow(RowChange change, ReferenceGraph graph, NewIntegerKey newKey)
    {
        if (change.Kind != RowChangeKind.Insert || graph.Current(change.Table) is not { } definition)
        {
            return change;
        }

        string[]? cells = null;
        for (var i = 0; i < definition.Fields.Count && i < change.Cells.Count; i++)
        {
            var field = definition.Fields[i];
            if (!field.IsKey || field.Type is not (FieldType.I32 or FieldType.I64) || field.Reference is not null
                || !string.IsNullOrWhiteSpace(change.Cells[i]))
            {
                continue;
            }

            cells ??= [.. change.Cells];
            cells[i] = newKey(change.Table, field.Name);
        }

        return cells is null ? change : change with { Cells = cells };
    }
}
