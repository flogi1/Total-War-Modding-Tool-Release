using TotalWarModTool.Objects;
using TotalWarModTool.Objects.Tests;
using static TotalWarModTool.GameCrash.Tests.CrashFixture;

namespace TotalWarModTool.GameCrash.Tests;

public class CrashReportResolverTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly TableSource _vanilla;
    private readonly TableSource _mod;
    private readonly LoadOrder _order;
    private readonly TableStore _store = NewStore();

    public CrashReportResolverTests()
    {
        _vanilla = TestSources.Vanilla(Pack("vanilla.pack",
            ("buildings_tables", 1, [["b1", "c1"]]),
            ("chains_tables", 1, [["c1"]]),
            ("units_tables", 1, [["u1", "melee"]])));
        _mod = TestSources.Mod(Pack("mod.pack", ("allowed_tables", 1, [Allowed("u1", 7)])));
        _order = TestSources.Order(_vanilla, _mod);
    }

    public void Dispose() => _dir.Dispose();

    private static object?[] Allowed(string unit, int key) => ["b1", unit, key, ""];

    private string Pack(string relativePath, params (string Table, int Version, object?[][] Rows)[] tables)
    {
        var path = _dir.File(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return TestSources.WritePack(path, CrashFixture.Schema, tables);
    }

    private TableSource Project(int key)
    {
        var folder = _dir.File("Schmiede");
        TestSources.WriteProjectTable(folder, CrashFixture.Schema, "allowed_tables", 1, "mine", [Allowed("u1", key)]);
        return TestSources.Project(folder);
    }

    private CrashResolveResult Resolve(CrashResolveRequest request) =>
        CrashReportResolver.Resolve(request, _store, Graph, CancellationToken.None);

    private CrashResolveResult Resolve(string record, string table, string pack, LoadOrder? order = null) =>
        Resolve(Request(Report(record, table, pack), order ?? _order));

    private static void AssertNotFound(CrashResolveResult result, RowNotFoundReason reason)
    {
        Assert.Equal(CrashResolveState.RowNotFound, result.State);
        Assert.Equal(reason, result.NotFoundReason);
        Assert.Empty(result.Rows);
    }

    private static ResolvedRow SingleRow(CrashResolveResult result)
    {
        Assert.Equal(CrashResolveState.RowFound, result.State);
        Assert.Equal(RowNotFoundReason.None, result.NotFoundReason);
        return Assert.Single(result.Rows);
    }

    [Theory]
    [InlineData(null, "allowed_tables", "mod.pack")]
    [InlineData("7", null, "mod.pack")]
    [InlineData("7", "allowed_tables", null)]
    public void A_report_that_names_no_row_resolves_to_NoRow(string? record, string? table, string? pack)
    {
        var result = Resolve(Request(new BadModsReport(record, table, pack, [], ""), _order));

        Assert.Equal(CrashResolveState.NoRow, result.State);
        Assert.Null(result.Source);
        Assert.Empty(result.Rows);
        Assert.Equal(0, _store.CachedTables);
    }

    [Fact]
    public void An_unknown_pack_is_not_found()
    {
        var asked = new List<string>();
        var request = Request(Report("7", "allowed_tables", "gone.pack"), _order) with
        {
            OrderWithPack = name =>
            {
                asked.Add(name);
                return null;
            },
        };

        var result = Resolve(request);

        Assert.Equal(CrashResolveState.PackNotFound, result.State);
        Assert.Equal(["gone.pack"], asked);
        Assert.Null(result.Source);
        Assert.False(result.PackAdded);
        Assert.Same(_order, result.Order);
    }

    [Fact]
    public void An_order_with_pack_that_lacks_the_pack_is_not_found()
    {
        var request = Request(Report("7", "allowed_tables", "gone.pack"), _order) with
        {
            OrderWithPack = _ => TestSources.Order(_vanilla),
        };

        var result = Resolve(request);

        Assert.Equal(CrashResolveState.PackNotFound, result.State);
        Assert.False(result.PackAdded);
        Assert.Same(_order, result.Order);
    }

    [Fact]
    public void The_row_of_a_mod_pack_is_found()
    {
        var result = Resolve("7", "allowed_tables", "mod.pack");

        var row = SingleRow(result);
        Assert.Equal("allowed_tables", result.Table);
        Assert.Equal(_mod, result.Source);
        Assert.Equal(new ObjectId("allowed_tables", ["7"]), row.RowId);
        Assert.False(row.KeyUncertain);
        Assert.Null(row.OverriddenBy);
        Assert.False(result.PackAdded);
        Assert.Same(_order, result.Order);
        Assert.Null(result.OtherProjectName);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void The_pack_name_is_matched_ignoring_case()
    {
        var result = Resolve("7", "allowed_tables", "MOD.PACK");

        SingleRow(result);
        Assert.Equal(_mod, result.Source);
    }

    [Theory]
    [InlineData("allowed")]
    [InlineData("ALLOWED_TABLES")]
    public void A_table_name_without_suffix_is_resolved(string table)
    {
        var result = Resolve("7", table, "mod.pack");

        var row = SingleRow(result);
        Assert.Equal("allowed_tables", result.Table);
        Assert.Equal("allowed_tables", row.RowId.Table);
    }

    [Fact]
    public void The_active_project_is_the_source_for_its_own_pack()
    {
        var project = Project(7);
        var installed = TestSources.Mod(Pack("schmiede.pack", ("allowed_tables", 1, [Allowed("u1", 7)])));
        var request = Request(Report("7", "allowed_tables", "SCHMIEDE.pack"), TestSources.Order(_vanilla, installed, project)) with
        {
            OwnPackNames = ["schmiede.pack"],
        };

        var result = Resolve(request);

        var row = SingleRow(result);
        Assert.Equal(SourceKind.Project, result.Source!.Kind);
        Assert.Equal(Path.Combine("pack", "db", "allowed_tables", "mine.tsv"), row.Row.Provenance.EntryPath);
    }

    [Fact]
    public void An_own_pack_name_without_a_project_source_is_treated_as_a_pack()
    {
        var request = Request(Report("7", "allowed_tables", "schmiede.pack"), _order) with { OwnPackNames = ["schmiede.pack"] };

        var result = Resolve(request);

        Assert.Equal(CrashResolveState.PackNotFound, result.State);
    }

    [Fact]
    public void A_pack_outside_the_order_is_added_as_root_pack()
    {
        var extra = TestSources.Mod(Pack("extra.pack", ("allowed_tables", 1, [Allowed("u1", 9)])));
        var withExtra = TestSources.Order(_vanilla, _mod, extra);
        var request = Request(Report("9", "allowed_tables", "extra.pack"), _order) with { OrderWithPack = _ => withExtra };

        var result = Resolve(request);

        var row = SingleRow(result);
        Assert.True(result.PackAdded);
        Assert.Same(withExtra, result.Order);
        Assert.Equal(extra, row.Row.Provenance.Source);
    }

    [Fact]
    public void The_pack_of_a_project_that_is_not_active_is_named()
    {
        var others = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["mod.pack"] = "Other" };
        var found = Resolve(Request(Report("7", "allowed_tables", "MOD.pack"), _order) with { OtherProjectPacks = others });
        var missing = Resolve(Request(Report("7", "allowed_tables", "mod.pack"), TestSources.Order(_vanilla)) with
        {
            OtherProjectPacks = others,
        });

        Assert.Equal("Other", found.OtherProjectName);
        Assert.Equal(SourceKind.Mod, found.Source!.Kind);
        Assert.Equal(CrashResolveState.PackNotFound, missing.State);
        Assert.Equal("Other", missing.OtherProjectName);
    }

    [Fact]
    public void The_pack_of_another_project_is_matched_ignoring_case_whatever_the_dictionary_compares()
    {
        var others = new Dictionary<string, string> { ["Mod.pack"] = "Other" };

        var result = Resolve(Request(Report("7", "allowed_tables", "MOD.PACK"), _order) with { OtherProjectPacks = others });

        Assert.Equal("Other", result.OtherProjectName);
    }

    [Fact]
    public void The_active_project_is_not_named_as_another_project()
    {
        var request = Request(Report("7", "allowed_tables", "schmiede.pack"), TestSources.Order(_vanilla, Project(7))) with
        {
            OwnPackNames = ["schmiede.pack"],
            OtherProjectPacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["schmiede.pack"] = "Other" },
        };

        var result = Resolve(request);

        SingleRow(result);
        Assert.Null(result.OtherProjectName);
    }

    [Fact]
    public void The_last_of_two_sources_with_the_same_file_name_is_taken()
    {
        var first = TestSources.Mod(Pack(Path.Combine("a", "mod.pack"), ("allowed_tables", 1, [Allowed("first", 7)])));
        var second = TestSources.Mod(Pack(Path.Combine("b", "mod.pack"), ("allowed_tables", 1, [Allowed("second", 7)])));

        var result = Resolve("7", "allowed_tables", "mod.pack", TestSources.Order(_vanilla, first, second));

        var row = SingleRow(result);
        Assert.Equal(second.Path, result.Source!.Path);
        Assert.Equal("second", row.Row.Cells[1]);
    }

    [Fact]
    public void A_table_outside_the_schema_is_reported()
    {
        var result = Resolve("7", "nope_tables", "mod.pack");

        Assert.Equal(CrashResolveState.TableNotInSchema, result.State);
        Assert.Equal(_mod, result.Source);
        Assert.Null(result.Table);
    }

    [Fact]
    public void A_table_without_key_has_no_row()
    {
        var result = Resolve("7", "plain_tables", "mod.pack");

        AssertNotFound(result, RowNotFoundReason.TableWithoutKey);
        Assert.Equal("plain_tables", result.Table);
    }

    [Fact]
    public void A_key_the_source_does_not_have_is_not_found()
    {
        var result = Resolve("8", "allowed_tables", "mod.pack");

        AssertNotFound(result, RowNotFoundReason.NoSuchKey);
    }

    [Fact]
    public void A_row_with_the_key_in_another_source_is_no_substitute()
    {
        var vanilla = TestSources.Vanilla(Pack(Path.Combine("v", "vanilla.pack"), ("allowed_tables", 1, [Allowed("u1", 7)])));
        var mod = TestSources.Mod(Pack(Path.Combine("m", "mod.pack"), ("allowed_tables", 1, [Allowed("u1", 8)])));

        var result = Resolve("7", "allowed_tables", "mod.pack", TestSources.Order(vanilla, mod));

        AssertNotFound(result, RowNotFoundReason.NoSuchKey);
    }

    [Fact]
    public void A_row_overridden_by_a_later_source_is_still_found()
    {
        var late = TestSources.Mod(Pack("late.pack", ("allowed_tables", 1, [Allowed("later", 7)])));

        var result = Resolve("7", "allowed_tables", "mod.pack", TestSources.Order(_vanilla, _mod, late));

        var row = SingleRow(result);
        Assert.Equal("u1", row.Row.Cells[1]);
        Assert.Equal(late, row.OverriddenBy);
    }

    [Fact]
    public void A_later_file_that_drops_the_key_does_not_name_an_earlier_source_as_override()
    {
        TableSource Source(string pack, string entry, int key) => TestSources.Mod(TestSources.WritePackEntries(
            _dir.File(pack), CrashFixture.Schema, (entry, "allowed_tables", 1, [Allowed("u1", key)])));

        var earlier = Source("earlier.pack", "own", 7);
        var named = Source("named.pack", "shared", 7);
        var late = Source("late.pack", "shared", 8);

        var result = Resolve("7", "allowed_tables", "named.pack", TestSources.Order(_vanilla, earlier, named, late));

        Assert.Null(SingleRow(result).OverriddenBy);
    }

    [Fact]
    public void Several_key_fields_match_the_joined_values_as_uncertain()
    {
        var pairs = TestSources.Mod(Pack("pairs.pack", ("pairs_tables", 1, [["ab", "c", 1]])));

        var result = Resolve("abc", "pairs_tables", "pairs.pack", TestSources.Order(_vanilla, pairs));

        var row = SingleRow(result);
        Assert.True(row.KeyUncertain);
        Assert.Equal(["ab", "c"], row.RowId.KeyValues);
    }

    [Theory]
    [InlineData("abc", CrashResolveState.RowFound)]
    [InlineData("ab|c", CrashResolveState.RowNotFound)]
    public void A_table_with_several_key_fields_makes_the_result_uncertain_with_or_without_a_row(string record, CrashResolveState state)
    {
        var pairs = TestSources.Mod(Pack("pairs.pack", ("pairs_tables", 1, [["ab", "c", 1]])));

        var result = Resolve(record, "pairs_tables", "pairs.pack", TestSources.Order(_vanilla, pairs));

        Assert.Equal(state, result.State);
        Assert.True(result.KeyUncertain);
    }

    [Theory]
    [InlineData("7", "allowed_tables", "mod.pack", CrashResolveState.RowFound)]
    [InlineData("8", "allowed_tables", "mod.pack", CrashResolveState.RowNotFound)]
    [InlineData("7", "plain_tables", "mod.pack", CrashResolveState.RowNotFound)]
    [InlineData("7", "nope_tables", "mod.pack", CrashResolveState.TableNotInSchema)]
    [InlineData("abc", "pairs_tables", "gone.pack", CrashResolveState.PackNotFound)]
    [InlineData(null, "pairs_tables", "mod.pack", CrashResolveState.NoRow)]
    public void Without_a_compared_key_of_several_fields_the_result_is_not_uncertain(string? record, string table, string pack,
        CrashResolveState state)
    {
        var result = Resolve(Request(new BadModsReport(record, table, pack, [], ""), _order));

        Assert.Equal(state, result.State);
        Assert.False(result.KeyUncertain);
    }

    [Fact]
    public void Every_row_with_the_same_joined_key_is_given_with_its_own_override()
    {
        var pairs = TestSources.Mod(Pack("pairs.pack", ("pairs_tables", 1, [["ab", "c", 1], ["a", "bc", 2]])));
        var late = TestSources.Mod(Pack("late.pack", ("pairs_tables", 1, [["a", "bc", 3]])));

        var result = Resolve("abc", "pairs_tables", "pairs.pack", TestSources.Order(_vanilla, pairs, late));

        Assert.Equal(CrashResolveState.RowFound, result.State);
        Assert.Equal(2, result.Rows.Count);
        Assert.All(result.Rows, static r => Assert.True(r.KeyUncertain));
        Assert.Null(result.Rows[0].OverriddenBy);
        Assert.Equal(late, result.Rows[1].OverriddenBy);
    }

    [Fact]
    public void A_duplicated_key_gives_every_row()
    {
        var path = TestSources.WritePackEntries(_dir.File("twice.pack"), CrashFixture.Schema,
            ("one", "allowed_tables", 1, [Allowed("u1", 7)]),
            ("two", "allowed_tables", 1, [Allowed("u2", 7)]));

        var result = Resolve("7", "allowed_tables", "twice.pack", TestSources.Order(_vanilla, TestSources.Mod(path)));

        Assert.Equal(CrashResolveState.RowFound, result.State);
        Assert.Equal(["u1", "u2"], result.Rows.Select(static r => (string?)r.Row.Cells[1]));
    }

    [Fact]
    public void Source_problems_of_the_table_are_passed_on()
    {
        var broken = _dir.File("broken.pack");
        File.WriteAllText(broken, "not a pack file");
        var order = TestSources.Order(_vanilla, _mod, TestSources.Mod(broken));

        var found = Resolve("7", "allowed_tables", "mod.pack", order);
        var missing = Resolve("8", "allowed_tables", "mod.pack", order);

        SingleRow(found);
        Assert.Equal(broken, Assert.Single(found.Problems).Source.Path);
        AssertNotFound(missing, RowNotFoundReason.NoSuchKey);
        Assert.NotEmpty(missing.Problems);
    }

    [Fact]
    public void Cancellation_is_passed_through()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            CrashReportResolver.Resolve(Request(Report("7", "allowed_tables", "mod.pack"), _order), _store, Graph, source.Token));
    }
}
