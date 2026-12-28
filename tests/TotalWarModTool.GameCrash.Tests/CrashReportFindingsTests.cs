using TotalWarModTool.Objects;
using TotalWarModTool.Objects.Tests;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Tables;
using static TotalWarModTool.GameCrash.Tests.CrashFixture;

namespace TotalWarModTool.GameCrash.Tests;

public class CrashReportFindingsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly TableSource _vanilla;
    private readonly TableStore _store = NewStore();

    public CrashReportFindingsTests()
    {
        _vanilla = TestSources.Vanilla(Pack("vanilla.pack",
            ("buildings_tables", 1, [["b1", "c1"]]),
            ("chains_tables", 1, [["c1"]]),
            ("units_tables", 1, [["u1", "melee"], ["u2", ""], ["u3", ""], ["u4", ""], ["u5", ""], ["u6", ""], ["x1", ""]])));
    }

    public void Dispose() => _dir.Dispose();

    private static object?[] Allowed(string unit, string building = "b1", string note = "") => [building, unit, 7, note];

    private string Pack(string name, params (string Table, int Version, object?[][] Rows)[] tables) =>
        TestSources.WritePack(_dir.File(name), CrashFixture.Schema, tables);

    private TableSource Mod(string name, params (string Table, int Version, object?[][] Rows)[] tables) =>
        TestSources.Mod(Pack(name, tables));

    private CrashResolveRequest AllowedRequest(params object?[][] rows) =>
        Request(Report("7", "allowed_tables", "mod.pack"), TestSources.Order(_vanilla, Mod("mod.pack", ("allowed_tables", 1, rows))));

    private CrashResolveResult Resolve(CrashResolveRequest request) =>
        CrashReportResolver.Resolve(request, _store, Graph, CancellationToken.None);

    private ResolvedRow Row(CrashResolveRequest request)
    {
        var result = Resolve(request);
        Assert.Equal(CrashResolveState.RowFound, result.State);
        return Assert.Single(result.Rows);
    }

    private static ObjectId Id(string table, string key) => new(table, [key]);

    private static RowFinding Missing(string field, string value, string table, string column) =>
        new(RowFindingKind.ReferenceNotFound, field, value, table, column, true);

    [Fact]
    public void The_measured_case_names_the_missing_unit()
    {
        var folder = _dir.File("Schmiede");
        TestSources.WriteProjectTable(folder, CrashFixture.Schema, "allowed_tables", 1, "mine", [Allowed("u_gone")]);
        var request = Request(Report("7", "allowed_tables", "schmiede.pack"),
            TestSources.Order(_vanilla, TestSources.Project(folder))) with
        {
            OwnPackNames = ["schmiede.pack"],
        };

        var row = Row(request);

        Assert.Equal([Missing("unit", "u_gone", "units_tables", "unit")], row.Findings);
        Assert.Equal([Id("buildings_tables", "b1")], row.ObjectTargets);
    }

    [Fact]
    public void A_reference_that_only_a_later_source_satisfies_is_found()
    {
        var mod = Mod("mod.pack", ("allowed_tables", 1, [Allowed("u9")]));
        var late = Mod("late.pack", ("units_tables", 1, [["u9", ""]]));

        var row = Row(Request(Report("7", "allowed_tables", "mod.pack"), TestSources.Order(_vanilla, mod, late)));

        Assert.Empty(row.Findings);
        Assert.Equal([Id("buildings_tables", "b1"), Id("units_tables", "u9")], row.ObjectTargets);
    }

    [Fact]
    public void A_reference_that_only_the_added_root_pack_satisfies_is_found()
    {
        var extra = Mod("extra.pack", ("allowed_tables", 1, [Allowed("u9")]), ("units_tables", 1, [["u9", ""]]));
        var order = TestSources.Order(_vanilla);
        var request = Request(Report("7", "allowed_tables", "extra.pack"), order) with
        {
            OrderWithPack = _ => TestSources.Order(_vanilla, extra),
        };

        var row = Row(request);

        Assert.Empty(row.Findings);
        Assert.Equal([Id("buildings_tables", "b1"), Id("units_tables", "u9")], row.ObjectTargets);
    }

    [Fact]
    public void A_row_without_findings_has_an_empty_list_and_keeps_its_targets()
    {
        var row = Row(AllowedRequest(Allowed("u1")));

        Assert.Empty(row.Findings);
        Assert.Equal([Id("buildings_tables", "b1"), Id("units_tables", "u1")], row.ObjectTargets);
    }

    [Fact]
    public void Required_fields_reach_the_check()
    {
        var request = AllowedRequest(Allowed("u1")) with { RequiredFields = [new RequiredField("allowed_tables", "note", false)] };

        var row = Row(request);

        Assert.Equal([new RowFinding(RowFindingKind.RequiredValueEmpty, "note", "", null, null, false)], row.Findings);
    }

    [Fact]
    public void An_unchecked_reference_is_passed_on()
    {
        var row = Row(AllowedRequest(Allowed("u1", note: "n1")));

        Assert.Equal([new RowFinding(RowFindingKind.ReferenceUnchecked, "note", "n1", "note_texts", "key", false)], row.Findings);
        Assert.Equal([Id("buildings_tables", "b1"), Id("units_tables", "u1")], row.ObjectTargets);
    }

    [Fact]
    public void The_row_itself_is_the_first_target_when_its_table_has_a_category()
    {
        var request = Request(Report("b1", "buildings_tables", "mod.pack"),
            TestSources.Order(_vanilla, Mod("mod.pack", ("buildings_tables", 1, [["b1", "c1"]])))) with
        {
            CategoryTables = ["BUILDINGS_TABLES", "chains_tables"],
        };

        var row = Row(request);

        Assert.Equal([Id("buildings_tables", "b1"), Id("chains_tables", "c1")], row.ObjectTargets);
    }

    [Fact]
    public void The_row_itself_is_no_target_without_a_category()
    {
        var row = Row(AllowedRequest(Allowed("u1")));

        Assert.Equal([Id("buildings_tables", "b1"), Id("units_tables", "u1")], row.ObjectTargets);
    }

    [Fact]
    public void Targets_with_a_category_come_before_the_others()
    {
        var row = Row(AllowedRequest(Allowed("u1")) with { CategoryTables = ["units_tables"] });

        Assert.Equal([Id("units_tables", "u1"), Id("buildings_tables", "b1")], row.ObjectTargets);
    }

    [Fact]
    public void A_target_row_that_does_not_exist_is_no_target()
    {
        var row = Row(AllowedRequest(Allowed("u_gone")));

        Assert.Equal([Missing("unit", "u_gone", "units_tables", "unit")], row.Findings);
        Assert.Equal([Id("buildings_tables", "b1")], row.ObjectTargets);
    }

    [Fact]
    public void The_same_target_appears_once()
    {
        var mod = Mod("mod.pack", ("many_tables", 1, [["m", "x1", "x1", "", "", "", ""]]));

        var row = Row(Request(Report("m", "many_tables", "mod.pack"), TestSources.Order(_vanilla, mod)));

        Assert.Equal([Id("units_tables", "x1")], row.ObjectTargets);
    }

    [Fact]
    public void At_most_five_targets_are_returned()
    {
        var mod = Mod("mod.pack", ("many_tables", 1, [["m", "u1", "u2", "u3", "u4", "u5", "u6"]]));

        var row = Row(Request(Report("m", "many_tables", "mod.pack"), TestSources.Order(_vanilla, mod)));

        Assert.Equal(new[] { "u1", "u2", "u3", "u4", "u5" }.Select(static u => Id("units_tables", u)), row.ObjectTargets);
    }

    /// <summary>A later mod whose only units file cannot be decoded: a problem of the units table alone.</summary>
    private TableSource BrokenUnits() => TestSources.Mod(
        new PackBuilder().AddEntry("db/units_tables/broken", [1, 2, 3]).WriteTo(_dir.File("broken_units.pack")));

    private CrashResolveResult ResolveWithLater(TableSource later, params object?[][] rows) =>
        Resolve(Request(Report("7", "allowed_tables", "mod.pack"),
            TestSources.Order(_vanilla, Mod("mod.pack", ("allowed_tables", 1, rows)), later)));

    [Fact]
    public void A_missing_reference_is_uncertain_when_the_target_table_has_a_problem()
    {
        var broken = BrokenUnits();

        var result = ResolveWithLater(broken, Allowed("u_gone"));

        Assert.Equal([Missing("unit", "u_gone", "units_tables", "unit") with { Certain = false }],
            Assert.Single(result.Rows).Findings);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(broken, problem.Source);
        Assert.Equal("db/units_tables/broken", problem.EntryPath);
    }

    [Fact]
    public void Problems_of_a_target_table_are_not_passed_on_when_its_reference_is_found()
    {
        var result = ResolveWithLater(BrokenUnits(), Allowed("u1"));

        Assert.Empty(Assert.Single(result.Rows).Findings);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void A_problem_of_the_reported_and_the_target_table_appears_once()
    {
        var path = _dir.File("broken.pack");
        File.WriteAllText(path, "not a pack file");

        var result = ResolveWithLater(TestSources.Mod(path), Allowed("u_gone"));

        Assert.False(Assert.Single(Assert.Single(result.Rows).Findings).Certain);
        Assert.Equal(path, Assert.Single(result.Problems).Source.Path);
    }

    /// <summary>A mod whose file db/allowed_tables/shared cannot be decoded, plus the given readable files of that table.</summary>
    private TableSource BrokenShared(string pack, params (string Name, object?[] Row)[] files)
    {
        var definition = CrashFixture.Schema.Find("allowed_tables", 1)!;
        var builder = new PackBuilder().AddEntry("db/allowed_tables/shared", [1, 2, 3]);
        foreach (var (name, row) in files)
        {
            builder.AddEntry("db/allowed_tables/" + name, DbTableEncoder.Encode(definition, 1, guid: null, [row]));
        }

        return TestSources.Mod(builder.WriteTo(_dir.File(pack)));
    }

    /// <summary>A later mod that replaces db/allowed_tables/shared with a readable file without the key 7.</summary>
    private TableSource ReadableShared() => TestSources.Mod(TestSources.WritePackEntries(_dir.File("late.pack"), CrashFixture.Schema,
        ("shared", "allowed_tables", 1, [["b1", "u1", 8, ""]])));

    [Fact]
    public void A_problem_of_the_named_source_is_passed_on_when_a_later_source_replaces_its_file()
    {
        var named = BrokenShared("mod.pack");

        var result = Resolve(Request(Report("7", "allowed_tables", "mod.pack"), TestSources.Order(_vanilla, named, ReadableShared())));

        Assert.Equal(RowNotFoundReason.NoSuchKey, result.NotFoundReason);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(named, problem.Source);
        Assert.Equal("db/allowed_tables/shared", problem.EntryPath);
    }

    [Fact]
    public void A_found_row_gives_the_problems_of_the_whole_order_first_then_those_up_to_the_source_then_the_targets_each_once()
    {
        var replaced = BrokenShared("mod.pack", ("own", Allowed("u_gone")));
        var inBoth = TestSources.Mod(new PackBuilder().AddEntry("db/allowed_tables/early", [1, 2, 3]).WriteTo(_dir.File("early.pack")));
        var target = BrokenUnits();

        var result = Resolve(Request(Report("7", "allowed_tables", "mod.pack"),
            TestSources.Order(_vanilla, inBoth, replaced, ReadableShared(), target)));

        Assert.Equal(CrashResolveState.RowFound, result.State);
        Assert.Equal([inBoth, replaced, target], result.Problems.Select(static p => p.Source));
    }

    [Fact]
    public void A_reference_into_a_table_without_any_rows_is_unchecked()
    {
        var mod = Mod("mod.pack", ("allowed_tables", 1, [Allowed("u1", building: "")]));

        var result = Resolve(Request(Report("7", "allowed_tables", "mod.pack"), TestSources.Order(mod)));

        Assert.Equal([new RowFinding(RowFindingKind.ReferenceUnchecked, "unit", "u1", "units_tables", "unit", false)],
            Assert.Single(result.Rows).Findings);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void A_reference_to_a_column_the_target_table_does_not_have_is_unchecked()
    {
        var mod = Mod("mod.pack", ("lost_tables", 1, [["l1", "u1"]]));

        var row = Row(Request(Report("l1", "lost_tables", "mod.pack"), TestSources.Order(_vanilla, mod)));

        Assert.Equal([new RowFinding(RowFindingKind.ReferenceUnchecked, "unit", "u1", "units_tables", "nope", false)], row.Findings);
    }

    [Fact]
    public void Every_row_of_a_duplicated_key_is_checked()
    {
        var path = TestSources.WritePackEntries(_dir.File("mod.pack"), CrashFixture.Schema,
            ("one", "allowed_tables", 1, [Allowed("gone1")]),
            ("two", "allowed_tables", 1, [Allowed("gone2")]));

        var result = Resolve(Request(Report("7", "allowed_tables", "mod.pack"),
            TestSources.Order(_vanilla, TestSources.Mod(path))));

        Assert.Equal(2, result.Rows.Count);
        var duplicate = new RowFinding(RowFindingKind.DuplicateKey, null, "", null, null, false);
        Assert.Equal([Missing("unit", "gone1", "units_tables", "unit"), duplicate], result.Rows[0].Findings);
        Assert.Equal([Missing("unit", "gone2", "units_tables", "unit"), duplicate], result.Rows[1].Findings);
    }
}
