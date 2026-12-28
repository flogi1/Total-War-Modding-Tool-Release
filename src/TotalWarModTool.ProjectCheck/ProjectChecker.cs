using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.Operations;

namespace TotalWarModTool.ProjectCheck;

/// <summary>Checks every row of the projects of a plan. Reads only.</summary>
public static class ProjectChecker
{
    private sealed class ProjectState(LaunchProjectInfo info)
    {
        public LaunchProjectInfo Info { get; } = info;
        public int RowCount { get; set; }
        public int Unchecked { get; set; }
        public List<CheckedRow> Rows { get; } = [];
    }

    /// <summary>Projects are keyed by folder: a cached table may still name a source as it was called earlier.</summary>
    private sealed record PassState(LoadOrder Order, IReadOnlyDictionary<string, ProjectState> Projects,
        IReadOnlyList<ProjectState> InSourceOrder, IReadOnlyList<string> Tables);

    private sealed record Problems(List<SourceProblem> Listing, List<SourceProblem> Tables, List<SourceProblem> Uncertain);

    /// <summary>
    /// Reads tables through the store; problems of data and files are part of the result. Throws OperationCanceledException, and
    /// ArgumentException for a plan that names a project without a source in its pass. Progress counts the tables of all passes.
    /// </summary>
    public static ProjectCheckResult Run(CheckPlan plan, TableStore tables, ReferenceGraph graph, IReadOnlyList<RequiredField> requiredFields,
        IReadOnlyCollection<string> categoryTables, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(requiredFields);
        ArgumentNullException.ThrowIfNull(categoryTables);

        var problems = new Problems([], [], []);
        var passes = plan.Passes.Select(pass => Prepare(pass, graph, problems.Listing, cancellationToken)).ToList();
        var total = passes.Sum(static p => p.Tables.Count);
        var done = 0;
        foreach (var pass in passes)
        {
            var merged = new OrderTables(tables, graph, pass.Order, cancellationToken);
            // Reads nothing until a missing reference turns up.
            var vanillaSources = pass.Order.Sources.Where(static s => s.Kind == SourceKind.Vanilla).ToList();
            var vanilla = new OrderTables(tables, graph, pass.Order with { Sources = vanillaSources }, cancellationToken);
            foreach (var name in pass.Tables)
            {
                progress?.Report(new OperationProgress(++done, total, name));
                cancellationToken.ThrowIfCancellationRequested();
                var table = merged.Table(name);
                problems.Tables.AddRange(table.Problems);
                foreach (var row in table.Rows)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (row.Provenance.Source.Kind != SourceKind.Project
                        || !pass.Projects.TryGetValue(FolderKey(row.Provenance.Source.Path), out var project))
                    {
                        continue;
                    }

                    project.RowCount++;
                    var findings = RowCheck.Check(name, table.Definition!, row.Cells, row.Provenance, graph, merged.Find, requiredFields);
                    project.Unchecked += findings.Count(static f => f.Kind == RowFindingKind.ReferenceUnchecked);
                    var left = findings
                        .Where(f => f.Kind != RowFindingKind.ReferenceUnchecked && !IsAcquitted(name, f, vanilla))
                        .ToList();
                    if (left.Count == 0)
                    {
                        continue;
                    }

                    problems.Uncertain.AddRange(merged.ProblemsBehind(left));
                    project.Rows.Add(Checked(name, table, row, left, merged, categoryTables));
                }
            }
        }

        var projects = passes.SelectMany(static p => p.InSourceOrder)
            .Select(static p => new CheckedProject(p.Info, p.RowCount, p.Unchecked, p.Rows))
            .ToList();
        return new ProjectCheckResult(projects, problems.Listing.Concat(problems.Tables).Concat(problems.Uncertain).Distinct().ToList(),
            problems.Uncertain.Distinct().ToList(), plan.MissingEntries);
    }

    /// <summary>Matches the projects of the pass to their sources and lists the tables they have files for.</summary>
    private static PassState Prepare(CheckPass pass, ReferenceGraph graph, List<SourceProblem> listingProblems,
        CancellationToken cancellationToken)
    {
        var infos = pass.Projects.DistinctBy(static p => FolderKey(p.Folder), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static p => FolderKey(p.Folder), StringComparer.OrdinalIgnoreCase);
        var projects = new Dictionary<string, ProjectState>(StringComparer.OrdinalIgnoreCase);
        var inSourceOrder = new List<ProjectState>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in pass.Order.Sources.Where(static s => s.Kind == SourceKind.Project))
        {
            var key = FolderKey(source.Path);
            if (!infos.Remove(key, out var info))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var state = new ProjectState(info);
            projects.Add(key, state);
            inSourceOrder.Add(state);
            var (found, problems) = ProjectTables.List(source);
            listingProblems.AddRange(problems);
            names.UnionWith(found.Select(name => SchemaSpelling(graph, name)));
        }

        // Its rows would be left out without a word.
        if (infos.Count > 0)
        {
            throw new ArgumentException(
                "A project of the pass is no source of its load order: " + string.Join(", ", infos.Values.Select(static p => p.Name)),
                nameof(pass));
        }

        return new PassState(pass.Order, projects, inSourceOrder, names.Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// A vanilla pair (spec 5.3): vanilla uses the same value in the same field, and it points at nothing there either. vanilla sees only
    /// the vanilla sources and is not read for other findings.
    /// </summary>
    private static bool IsAcquitted(string table, RowFinding finding, OrderTables vanilla) =>
        finding.Kind == RowFindingKind.ReferenceNotFound
        && vanilla.Table(table).FindByField(finding.Field!, finding.Value).Count > 0
        && vanilla.Find(finding.TargetTable!, finding.TargetColumn!, finding.Value) is ReferenceAnswer.Missing or ReferenceAnswer.Unknown;

    /// <summary>The rating of spec 5.3. ReferenceUnchecked has no level: it is only counted.</summary>
    private static CheckLevel LevelOf(RowFinding finding) => finding.Kind switch
    {
        RowFindingKind.RequiredValueEmpty => CheckLevel.Alert,
        RowFindingKind.ReferenceNotFound when finding.Certain => CheckLevel.Alert,
        _ => CheckLevel.Hint,
    };

    /// <summary>Only the case is corrected: any other difference stays, so the store reports the folder.</summary>
    private static string SchemaSpelling(ReferenceGraph graph, string folder)
    {
        var canonical = graph.CanonicalTableName(folder);
        return string.Equals(canonical, folder, StringComparison.OrdinalIgnoreCase) ? canonical : folder;
    }

    private static string FolderKey(string folder) => Path.TrimEndingDirectorySeparator(folder);

    private static CheckedRow Checked(string name, MergedTable table, MergedRow row, IReadOnlyList<RowFinding> findings,
        OrderTables merged, IReadOnlyCollection<string> categoryTables)
    {
        var keys = table.KeyValuesOf(row);
        var keyless = table.KeyFields.Count == 0;
        var entryPath = keyless ? row.Provenance.EntryPath : null;
        var rated = findings.Select(f => new CheckFinding(f, LevelOf(f),
            new FindingIdentity(name, keys, entryPath, f.Field, f.Value, f.Kind))).ToList();
        var targets = merged.ObjectTargets(keyless ? null : new ObjectId(name, keys), table.Definition!, row.Cells, categoryTables, max: 1);
        return new CheckedRow(name, keys, row, rated, targets);
    }
}
