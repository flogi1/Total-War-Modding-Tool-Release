using System.Diagnostics;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.Objects.Tests;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;
using Xunit.Abstractions;

namespace TotalWarModTool.ProjectCheck.Tests;

/// <summary>
/// Checks a project of copied vanilla rows against the installed game. The game folder is only read, the project lives in a temp folder.
/// Prints the measured times to the test output; they are not asserted.
/// </summary>
public class ProjectCheckRealDataTests
{
    private const string UnitsAllowedTable = "building_units_allowed_tables";
    private const string PayloadsTable = "cdir_events_mission_payloads_tables";
    private const string UnitField = "unit";
    private const string MissionField = "mission_key";
    private const string NoSuchUnit = "twmt_no_such_unit";
    private const string NoSuchMission = "twmt_no_such_mission";

    // Not the name of a vanilla file: a project file with the pack path of a vanilla entry would replace that whole file.
    private const string TsvName = "twmt_check";

    private readonly ITestOutputHelper _output;

    public ProjectCheckRealDataTests(ITestOutputHelper output) => _output = output;

    [RealDataFact] public void A_small_project_of_vanilla_rows_is_rated_as_the_game_data_says()
    {
        using var tmp = new TempDir();
        var root = RepoRoot.Find();
        var profile = GameProfileLoader.LoadAll(Path.Combine(root, "profiles")).Profiles.Single(p => p.Id == "warhammer_3");
        var catalog = PackCatalog.Scan(profile, RealData.Wh3Dir!, RealData.Wh3Workshop, null, CancellationToken.None);
        var schema = SchemaLoader.Load(Path.Combine(root, "schemas", "schema_wh3.ron")).Schema!;
        var versions = GameTableVersionsReader.Read(catalog.Packs, CancellationToken.None);
        Assert.NotNull(versions.Versions);
        var graph = ReferenceGraph.Build(schema, versions.Versions);
        var categories = CategoryDefinitions.LoadAll(Path.Combine(root, "profiles", profile.Id, "objects")).ByRootTable;
        var requiredFields = categories.Values.SelectMany(c => c.RequiredFields).ToList();

        // An empty playset, so the mods of this machine take no part.
        var project = new LaunchProjectInfo(Guid.NewGuid(), "twmt_check", Path.Combine(tmp.Path, "project"), "twmt_check.pack", null);
        CheckPlan Plan() => CheckPlanner.Plan(new CheckPlanRequest(profile, RealData.Wh3Dir!, catalog,
            new Playset(Guid.NewGuid(), "empty", []), [project], project, IncludeActive: true));
        void Write(string table, params object?[][] rows) =>
            TestSources.WriteProjectTable(project.Folder, schema, table, graph.Current(table)!.Version, TsvName, rows);

        var order = Assert.Single(Plan().Passes).Order;
        Assert.DoesNotContain(order.Sources, s => s.Kind == SourceKind.Mod);
        var vanillaOrder = order with { Sources = order.Sources.Where(s => s.Kind == SourceKind.Vanilla).ToList() };

        // Preparation with its own store: find the vanilla rows to copy.
        var prepared = new OrderTables(new TableStore(schema, graph), graph, vanillaOrder, CancellationToken.None);
        var allowed = prepared.Table(UnitsAllowedTable);
        var payloads = prepared.Table(PayloadsTable);
        var unitColumn = allowed.FieldIndex(UnitField);
        var missionColumn = payloads.FieldIndex(MissionField);
        Assert.True(unitColumn >= 0 && missionColumn >= 0, "A field of this test is not in the schema.");
        Assert.NotEmpty(allowed.KeyFields);
        var reference = payloads.Definition!.Fields[missionColumn].Reference!;
        var missionTarget = graph.ResolveTableName(reference.Table);
        var target = prepared.Table(missionTarget);
        Assert.Empty(allowed.Problems);
        Assert.Empty(payloads.Problems);
        Assert.Empty(target.Problems);

        string Unit(MergedRow row) => CellText.Format(allowed.Definition!.Fields[unitColumn].Type, row.Cells[unitColumn]);
        string Mission(MergedRow row) => CellText.Format(payloads.Definition!.Fields[missionColumn].Type, row.Cells[missionColumn]);
        ReferenceAnswer MissionAnswer(MergedRow row) => prepared.Find(missionTarget, reference.Column, Mission(row));
        bool SameKey(MergedTable table, MergedRow a, MergedRow b) => table.KeyValuesOf(a).SequenceEqual(table.KeyValuesOf(b));

        var unchangedUnit = allowed.Rows.First(r => Unit(r).Length > 0);
        var otherUnit = allowed.Rows.First(r => Unit(r).Length > 0 && !SameKey(allowed, r, unchangedUnit));

        var dangling = payloads.Rows.Where(r => Mission(r).Length > 0 && MissionAnswer(r) == ReferenceAnswer.Missing).ToList();
        _output.WriteLine($"{PayloadsTable}.{MissionField} -> {missionTarget}.{reference.Column}: {dangling.Count} dangling of {payloads.Rows.Count} vanilla rows");
        var danglingRow = dangling.FirstOrDefault();
        if (danglingRow is null)
        {
            _output.WriteLine("No dangling vanilla value (game update?): only the invented value is checked.");
        }

        var otherMission = payloads.Rows.First(r => Mission(r).Length > 0 && MissionAnswer(r) == ReferenceAnswer.Found
            && (danglingRow is null || payloads.KeyFields.Count == 0 || !SameKey(payloads, r, danglingRow)));

        // The cells are shared with the cache of the store: change copies only.
        static object?[] With(MergedRow row, int column, string value)
        {
            var cells = (object?[])row.Cells.Clone();
            cells[column] = value;
            return cells;
        }

        // Measurement with a fresh store, so nothing of the preparation is cached in it.
        var store = new TableStore(schema, graph);
        (ProjectCheckResult Result, long Milliseconds) Run()
        {
            var plan = Plan();
            var watch = Stopwatch.StartNew();
            var checkedResult = ProjectChecker.Run(plan, store, graph, requiredFields, categories.Keys.ToList(), null, CancellationToken.None);
            return (checkedResult, watch.ElapsedMilliseconds);
        }

        Write(UnitsAllowedTable, unchangedUnit.Cells);
        var (cold, coldTime) = Run();
        var (warm, warmTime) = Run();

        var vanillaWatch = Stopwatch.StartNew();
        var vanillaView = new OrderTables(store, graph, vanillaOrder, CancellationToken.None);
        vanillaView.Table(PayloadsTable);
        vanillaView.Table(missionTarget);
        var vanillaTime = vanillaWatch.ElapsedMilliseconds;

        var missionRows = new List<object?[]> { With(otherMission, missionColumn, NoSuchMission) };
        if (danglingRow is not null)
        {
            missionRows.Add(danglingRow.Cells);
        }

        Write(UnitsAllowedTable, unchangedUnit.Cells, With(otherUnit, unitColumn, NoSuchUnit));
        Write(PayloadsTable, missionRows.ToArray());
        var (result, fullTime) = Run();

        _output.WriteLine($"Check with one row, cold table store: {coldTime} ms");
        _output.WriteLine($"Check with one row, warm: {warmTime} ms");
        _output.WriteLine($"Vanilla view of {PayloadsTable} and {missionTarget}: {vanillaTime} ms");
        _output.WriteLine($"Check with all rows (vanilla view of the mission tables cached): {fullTime} ms");
        Print(result);

        // A silent result proves nothing unless the rows were read.
        Assert.Equal(1, Assert.Single(cold.Projects).RowCount);
        Assert.Equal(1, Assert.Single(warm.Projects).RowCount);
        var checkedProject = Assert.Single(result.Projects);
        Assert.Equal(2 + missionRows.Count, checkedProject.RowCount);
        Assert.DoesNotContain(result.Problems, p => p.Source.Kind == SourceKind.Project);

        Assert.DoesNotContain(FindingsOf(cold.Projects[0], UnitsAllowedTable), f => f.Level == CheckLevel.Alert);
        var unitAlert = Assert.Single(FindingsOf(checkedProject, UnitsAllowedTable), f => f.Level == CheckLevel.Alert);
        Assert.Equal((UnitField, NoSuchUnit), (unitAlert.Finding.Field, unitAlert.Finding.Value));

        var missionFindings = FindingsOf(checkedProject, PayloadsTable).Where(f => f.Finding.Field == MissionField).ToList();
        if (danglingRow is not null)
        {
            Assert.DoesNotContain(missionFindings, f => f.Finding.Value == Mission(danglingRow));
        }

        var invented = Assert.Single(missionFindings, f => f.Finding.Value == NoSuchMission);
        Assert.Equal(CheckLevel.Alert, invented.Level);
    }

    private static IEnumerable<CheckFinding> FindingsOf(CheckedProject project, string table) =>
        project.Rows.Where(r => r.Table == table).SelectMany(r => r.Findings);

    private void Print(ProjectCheckResult result)
    {
        _output.WriteLine($"Source problems: {result.Problems.Count}");
        foreach (var row in result.Projects.SelectMany(p => p.Rows))
        {
            foreach (var finding in row.Findings)
            {
                _output.WriteLine($"  {finding.Level} {finding.Finding.Kind}: {row.Table} [{string.Join(", ", row.KeyValues)}] {finding.Finding.Field ?? "(row)"} = '{finding.Finding.Value}'");
            }
        }
    }
}
