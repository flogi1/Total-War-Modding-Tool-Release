using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects;

/// <summary>
/// The merged tables of one load order for one run: every table is fetched from the store once, so a run sees one state. Not thread-safe.
/// Throws only OperationCanceledException.
/// </summary>
public sealed class OrderTables(TableStore store, ReferenceGraph graph, LoadOrder order, CancellationToken cancellationToken)
{
    private readonly Dictionary<string, MergedTable> _tables = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The table by name, ignoring case.</summary>
    public MergedTable Table(string name) =>
        _tables.TryGetValue(name, out var known) ? known : _tables[name] = store.Get(name, order, cancellationToken);

    /// <summary>A ReferenceLookup. Unknown when the target has no such column or no rows and no problem.</summary>
    public ReferenceAnswer Find(string table, string column, string value)
    {
        var target = Table(table);
        if (target.FieldIndex(column) < 0)
        {
            return ReferenceAnswer.Unknown;
        }

        if (target.FindByField(column, value).Count > 0)
        {
            return ReferenceAnswer.Found;
        }

        if (target.Problems.Count > 0)
        {
            return ReferenceAnswer.MissingUncertain;
        }

        return target.Rows.Count == 0 ? ReferenceAnswer.Unknown : ReferenceAnswer.Missing;
    }

    /// <summary>The problems of the target tables of every uncertain ReferenceNotFound, in finding order, each once.</summary>
    public IReadOnlyList<SourceProblem> ProblemsBehind(IEnumerable<RowFinding> findings) =>
        findings.Where(static f => f is { Kind: RowFindingKind.ReferenceNotFound, Certain: false })
            .SelectMany(f => Table(f.TargetTable!).Problems)
            .Distinct()
            .ToList();

    /// <summary>
    /// The objects that show a row: the row itself when rowId is given and its table has a category, then the rows its references point to,
    /// those with a category first, each in field order. No target twice, at most max.
    /// </summary>
    public IReadOnlyList<ObjectId> ObjectTargets(ObjectId? rowId, TableDefinition definition, object?[] cells,
        IReadOnlyCollection<string> categoryTables, int max)
    {
        bool HasCategory(string table) => categoryTables.Any(c => string.Equals(c, table, StringComparison.OrdinalIgnoreCase));

        var referenced = new List<ObjectId>();
        for (var index = 0; index < definition.Fields.Count; index++)
        {
            var field = definition.Fields[index];
            var value = CellText.Format(field.Type, cells[index]);
            if (field.Reference is null || value.Length == 0)
            {
                continue;
            }

            var name = graph.ResolveTableName(field.Reference.Table);
            if (graph.Current(name) is null)
            {
                continue;
            }

            var target = Table(name);
            if (target.KeyFields.Count > 0 && target.FindByField(field.Reference.Column, value).FirstOrDefault() is { } hit)
            {
                referenced.Add(new ObjectId(target.TableName, target.KeyValuesOf(hit)));
            }
        }

        var itself = rowId is not null && HasCategory(rowId.Table) ? new[] { rowId } : [];
        return itself.Concat(referenced.OrderByDescending(id => HasCategory(id.Table))).Distinct().Take(max).ToList();
    }
}
