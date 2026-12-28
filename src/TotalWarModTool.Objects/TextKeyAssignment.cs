namespace TotalWarModTool.Objects;

/// <summary>
/// Spec 5.4 (key assignment): gives every <see cref="TextKeyRequest"/> a free key, fills the cell of its field and adds the loc entry.
/// A pure function apart from the two delegates.
/// </summary>
public static class TextKeyAssignment
{
    /// <summary>The highest suffix tried: candidates are wish, wish_2 up to wish_999.</summary>
    public const int MaxSuffix = 999;

    /// <summary>
    /// A candidate is free when no sharing field of the table uses it in any row (<paramref name="rowExists"/>), no loc entry
    /// prefix + candidate exists (<paramref name="locKeyExists"/>) and this call has not given it to another request with the same prefix.
    /// A request without a free candidate leaves its cell empty and adds a NoFreeTextKey error; the other requests are still assigned.
    /// Returns the very same instance when there are no requests.
    /// </summary>
    public static ObjectChanges Assign(ObjectChanges changes, ReferenceGraph graph, ReferenceExists rowExists, Func<string, bool> locKeyExists)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(rowExists);
        ArgumentNullException.ThrowIfNull(locKeyExists);
        if (changes.TextKeyRequests.Count == 0)
        {
            return changes;
        }

        var rows = changes.Rows.ToList();
        var texts = changes.Texts.ToList();
        var diagnostics = changes.Diagnostics.ToList();
        var taken = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var request in changes.TextKeyRequests)
        {
            var row = rows[request.RowIndex];
            var cell = graph.Current(row.Table)?.Fields.ToList().FindIndex(f => string.Equals(f.Name, request.Field, StringComparison.OrdinalIgnoreCase)) ?? -1;
            if (cell < 0 || cell >= row.Cells.Count)
            {
                diagnostics.Add(new BlockDiagnostic(request.Line, DiagnosticSeverity.Error, DiagnosticKind.NoFreeTextKey, request.WishKey));
                continue;
            }

            if (!taken.TryGetValue(request.Prefix, out var used))
            {
                used = new HashSet<string>(StringComparer.Ordinal);
                taken[request.Prefix] = used;
            }

            var key = FirstFree(request, row.Table, used, rowExists, locKeyExists);
            if (key is null)
            {
                diagnostics.Add(new BlockDiagnostic(request.Line, DiagnosticSeverity.Error, DiagnosticKind.NoFreeTextKey, request.WishKey));
                continue;
            }

            used.Add(key);
            var cells = row.Cells.ToArray();
            cells[cell] = key;
            rows[request.RowIndex] = row with { Cells = cells };
            texts.Add(new TextChange(TextChangeKind.Insert, request.Prefix + key, request.Text, null, request.Line));
        }

        return new ObjectChanges(rows, texts, diagnostics) { TextKeyRequests = [] };
    }

    private static string? FirstFree(TextKeyRequest request, string table, HashSet<string> used, ReferenceExists rowExists, Func<string, bool> locKeyExists)
    {
        for (var n = 1; n <= MaxSuffix; n++)
        {
            var candidate = n == 1 ? request.WishKey : $"{request.WishKey}_{n}";
            if (!used.Contains(candidate) && !request.SharingFields.Any(f => rowExists(table, f, candidate)) && !locKeyExists(request.Prefix + candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
