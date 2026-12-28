using TotalWarModTool.Objects;
using TotalWarModTool.Schema;

namespace TotalWarModTool.GameCrash;

/// <summary>Finds the source and the row a crash report names. Reads only.</summary>
public static class CrashReportResolver
{
    public const int MaxObjectTargets = 5;

    /// <summary>Reads tables through the store; throws only OperationCanceledException.</summary>
    public static CrashResolveResult Resolve(CrashResolveRequest request, TableStore tables, ReferenceGraph graph, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(graph);
        cancellationToken.ThrowIfCancellationRequested();

        var report = request.Report;
        var result = new CrashResolveResult(CrashResolveState.NoRow, report, request.Order, null, null, null, false,
            RowNotFoundReason.None, false, [], []);
        if (!report.NamesRow)
        {
            return result;
        }

        var packName = report.PackFile!;
        var order = request.Order;
        var packAdded = false;
        var sourceIndex = OwnProjectIndex(order, request.OwnPackNames, packName);
        if (sourceIndex < 0)
        {
            sourceIndex = PackIndex(order, packName);
        }

        if (sourceIndex < 0 && request.OrderWithPack(packName) is { } extended && PackIndex(extended, packName) is var added and >= 0)
        {
            order = extended;
            sourceIndex = added;
            packAdded = true;
        }

        var source = sourceIndex < 0 ? null : order.Sources[sourceIndex];
        var otherProject = source?.Kind == SourceKind.Project
            ? null
            : request.OtherProjectPacks.FirstOrDefault(p => string.Equals(p.Key, packName, StringComparison.OrdinalIgnoreCase)).Value;
        result = result with { Order = order, Source = source, OtherProjectName = otherProject, PackAdded = packAdded };
        if (source is null)
        {
            return result with { State = CrashResolveState.PackNotFound };
        }

        var table = graph.CanonicalTableName(report.Table!);
        if (graph.Current(table) is null)
        {
            return result with { State = CrashResolveState.TableNotInSchema };
        }

        // Both views are read before anything can return: a source that cannot be read may be why the row is missing, and a file that
        // a later source replaces is only read, and only reported, in the view that ends at the named source.
        var orderTables = new OrderTables(tables, graph, order, cancellationToken);
        var full = orderTables.Table(table);
        var upToSource = tables.Get(table, order with { Sources = order.Sources.Take(sourceIndex + 1).ToList() }, cancellationToken);
        result = result with { State = CrashResolveState.RowNotFound, Table = table, KeyUncertain = full.KeyFields.Count > 1,
            Problems = full.Problems.Concat(upToSource.Problems).Distinct().ToList() };
        if (full.KeyFields.Count == 0)
        {
            return result with { NotFoundReason = RowNotFoundReason.TableWithoutKey };
        }

        var later = order.Sources.Skip(sourceIndex + 1).ToList();
        var rows = Find(upToSource, source, report.Record!).Select(row =>
        {
            var resolved = Resolved(full, row, later);
            return resolved with
            {
                Findings = RowCheck.Check(table, full.Definition!, row.Cells, row.Provenance, graph, orderTables.Find, request.RequiredFields),
                ObjectTargets = orderTables.ObjectTargets(resolved.RowId, full.Definition!, row.Cells, request.CategoryTables, MaxObjectTargets),
            };
        }).ToList();
        var behind = orderTables.ProblemsBehind(rows.SelectMany(static r => r.Findings));
        return rows.Count == 0
            ? result with { NotFoundReason = RowNotFoundReason.NoSuchKey }
            : result with { State = CrashResolveState.RowFound, Rows = rows, Problems = result.Problems.Concat(behind).Distinct().ToList() };
    }

    /// <summary>The active project when it installs a pack of this name, otherwise -1.</summary>
    private static int OwnProjectIndex(LoadOrder order, IReadOnlyCollection<string> ownPackNames, string packName) =>
        ownPackNames.Any(own => string.Equals(own, packName, StringComparison.OrdinalIgnoreCase))
            ? LastIndex(order, static s => s.Kind == SourceKind.Project)
            : -1;

    /// <summary>The source of the order that loads the pack of this file name (ignoring case), otherwise -1. A project is no pack.</summary>
    internal static int PackIndex(LoadOrder order, string packName) =>
        LastIndex(order, s => s.Kind != SourceKind.Project && string.Equals(s.Name, packName, StringComparison.OrdinalIgnoreCase));

    /// <summary>The later source wins, so the search runs from the end.</summary>
    private static int LastIndex(LoadOrder order, Func<TableSource, bool> matches)
    {
        for (var index = order.Sources.Count - 1; index >= 0; index--)
        {
            if (matches(order.Sources[index]))
            {
                return index;
            }
        }

        return -1;
    }

    private static IEnumerable<MergedRow> Find(MergedTable table, TableSource source, string record)
    {
        var candidates = table.KeyFields.Count == 1
            ? table.FindByKey([record])
            : table.Rows.Where(row => string.Concat(table.KeyValuesOf(row)) == record);
        return candidates.Where(row => row.Provenance.Source == source);
    }

    /// <summary>A winner before the named source is no override: a later source then replaced the file without the key.</summary>
    private static ResolvedRow Resolved(MergedTable full, MergedRow row, IReadOnlyList<TableSource> later)
    {
        var key = full.KeyValuesOf(row);
        var winner = full.FindByKey(key).FirstOrDefault()?.Provenance.Source;
        return new ResolvedRow(row, new ObjectId(full.TableName, key), key.Count > 1,
            winner is not null && later.Contains(winner) ? winner : null, [], []);
    }
}
