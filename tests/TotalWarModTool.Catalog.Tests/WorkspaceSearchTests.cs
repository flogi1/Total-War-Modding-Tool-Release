using TotalWarModTool.Objects;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

public class WorkspaceSearchTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static WorkspaceIndex Build(LoadOrder order, params string[] objectTables)
    {
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        return WorkspaceIndex.Build(MiniSchema, graph, new TableStore(MiniSchema, graph), new LocStore(), order, objectTables, null, None);
    }

    private static SearchResult Run(WorkspaceIndex index, string query, SearchScope? scope = null) =>
        WorkspaceSearch.Run(index, query, scope ?? SearchScope.All, None);

    /// <summary>Units over vanilla, a mod and a project, effects over vanilla; loc texts from the vanilla pack.</summary>
    private static WorkspaceIndex SmallIndex(TempDir tmp)
    {
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [
                Loc("main_units_onscreen_name_kaserne_v", "Barracks of the Empire"),
                Loc("other_key", "A kaserne in the text"),
                Loc("unrelated_key", "Nothing"),
            ],
            (Units, 1, [["kaserne_v", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"]]),
            (Effects, 1, [["effect_kaserne_v"], ["effect_other"]])));
        var mod = Mod(WritePack(tmp.File("mod.pack"), (Units, 1, [["kaserne_m", "lu_m", "infantry"]])));
        var folder = Path.Combine(tmp.Path, "proj");
        WriteProjectTable(folder, Units, 1, "p", [["kaserne_p", "lu_p", "infantry"]]);
        return Build(OrderWithLoc(vanilla, vanilla, mod, Project(folder)), Units);
    }

    [Fact]
    public void A_query_under_two_characters_is_too_short()
    {
        using var tmp = new TempDir();
        var index = SmallIndex(tmp);

        foreach (var query in new[] { "", "a", "  a  ", "   " })
        {
            var result = Run(index, query);

            Assert.True(result.TooShort, query);
            Assert.Empty(result.Objects);
            Assert.Empty(result.Rows);
            Assert.Empty(result.Texts);
            Assert.Equal(0, result.ObjectsTotal + result.RowsTotal + result.TextsTotal);
        }

        Assert.False(Run(index, "ka").TooShort);
        Assert.False(SearchResult.Empty.TooShort);
    }

    [Fact]
    public void Object_hits_match_key_or_name_rows_match_key_only_texts_match_key_or_text()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [
                Loc("main_units_onscreen_name_unit_a", "Swordsmen"),
                Loc("main_units_onscreen_name_unit_b", "Halberdiers"),
                Loc("text_by_key_swordsmen", "Something else"),
            ],
            (Units, 1, [["unit_a", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"]]),
            (Effects, 1, [["effect_swordsmen"], ["effect_halberdiers"]])));
        var index = Build(OrderWithLoc(vanilla, vanilla), Units);

        var byName = Run(index, "SWORDS");
        Assert.Equal([(Units, "unit_a")], byName.Objects.Select(e => (e.Table, e.Key)));
        Assert.Equal(["effect_swordsmen"], byName.Rows.Select(e => e.Key));
        Assert.Equal(["main_units_onscreen_name_unit_a", "text_by_key_swordsmen"], byName.Texts.Select(t => t.Key));

        var byKey = Run(index, "unit_b");
        Assert.Equal(["unit_b"], byKey.Objects.Select(e => e.Key));
        Assert.Empty(byKey.Rows);

        // A name is matched for objects only: "halberd" finds the object by its name and the row of the other table by its key.
        var byText = Run(index, "halberd");
        Assert.Equal(["unit_b"], byText.Objects.Select(e => e.Key));
        Assert.Equal(["effect_halberdiers"], byText.Rows.Select(e => e.Key));
        Assert.Equal(["main_units_onscreen_name_unit_b"], byText.Texts.Select(t => t.Key));

        var byLocText = Run(index, "something");
        Assert.Equal(["text_by_key_swordsmen"], byLocText.Texts.Select(t => t.Key));
        Assert.Equal(1, byLocText.TextsTotal);
        Assert.Empty(byLocText.Objects);
        Assert.Empty(byLocText.Rows);
    }

    [Fact]
    public void An_object_hit_is_not_repeated_under_rows()
    {
        using var tmp = new TempDir();
        var index = SmallIndex(tmp);

        var result = Run(index, "kaserne");

        Assert.Equal(3, result.ObjectsTotal);
        Assert.All(result.Objects, e => Assert.Equal(Units, e.Table));
        Assert.Equal(["effect_kaserne_v"], result.Rows.Select(e => e.Key));
        Assert.Equal(1, result.RowsTotal);
        Assert.DoesNotContain(result.Rows, e => e.Table == Units);
    }

    [Fact]
    public void Scope_filters_sources_and_switches_texts_off()
    {
        using var tmp = new TempDir();
        var index = SmallIndex(tmp);

        var projectOnly = Run(index, "kaserne", new SearchScope(true, false, false, false));
        Assert.Equal(["kaserne_p"], projectOnly.Objects.Select(e => e.Key));
        Assert.Empty(projectOnly.Rows);
        Assert.Empty(projectOnly.Texts);
        Assert.Equal(0, projectOnly.TextsTotal);

        var modOnly = Run(index, "kaserne", new SearchScope(false, true, false, false));
        Assert.Equal(["kaserne_m"], modOnly.Objects.Select(e => e.Key));

        var vanillaOnly = Run(index, "kaserne", new SearchScope(false, false, true, true));
        Assert.Equal(["kaserne_v"], vanillaOnly.Objects.Select(e => e.Key));
        Assert.Equal(["effect_kaserne_v"], vanillaOnly.Rows.Select(e => e.Key));
        Assert.Equal(2, vanillaOnly.TextsTotal);

        // The source filter applies to the texts too: vanilla texts need the vanilla switch, and Texts false hides them whatever the sources.
        var textsWithoutVanilla = Run(index, "kaserne", new SearchScope(true, true, false, true));
        Assert.Equal(0, textsWithoutVanilla.TextsTotal);
        Assert.Empty(textsWithoutVanilla.Texts);

        var textsOff = Run(index, "kaserne", new SearchScope(true, true, true, false));
        Assert.Equal(0, textsOff.TextsTotal);
        Assert.Empty(textsOff.Texts);
        Assert.Equal(3, textsOff.ObjectsTotal);
    }

    [Fact]
    public void Hits_are_sorted_project_mods_vanilla_then_key()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [Loc("t_b", "hit"), Loc("t_a", "hit")],
            (Effects, 1, [["hit_z"], ["hit_a"]])));
        var mod = Mod(WritePack(tmp.File("mod.pack"), (Effects, 1, [["hit_m2"], ["hit_m1"]])));
        var modText = Mod(WritePack(tmp.File("modtext.pack"), [Loc("t_c", "hit"), Loc("t_b", "hit mod")]));
        var folder = Path.Combine(tmp.Path, "proj");
        WriteProjectTable(folder, Effects, 1, "p", [["hit_p"]]);
        var index = Build(OrderWithLoc(vanilla, vanilla, mod, modText, Project(folder)));

        var result = Run(index, "hit");

        Assert.Equal(["hit_p", "hit_m1", "hit_m2", "hit_a", "hit_z"], result.Rows.Select(e => e.Key));
        Assert.Equal(
            [SourceKind.Project, SourceKind.Mod, SourceKind.Mod, SourceKind.Vanilla, SourceKind.Vanilla],
            result.Rows.Select(e => e.Source));
        Assert.Equal(["t_b", "t_c", "t_a"], result.Texts.Select(t => t.Key));
        Assert.Equal([SourceKind.Mod, SourceKind.Mod, SourceKind.Vanilla], result.Texts.Select(t => t.Source));
    }

    [Fact]
    public void Each_group_is_capped_at_200_with_the_total_counted()
    {
        using var tmp = new TempDir();
        // 250 rows and 250 texts match; written in descending order so the cap has to keep the smallest keys, not the first ones.
        var rows = Enumerable.Range(0, 250).Reverse().Select(i => new object?[] { $"cap_row_{i:D3}" }).ToArray();
        var locs = Enumerable.Range(0, 250).Reverse().Select(i => Loc($"cap_text_{i:D3}", "x")).ToArray();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), locs, (Effects, 1, rows)));
        var index = Build(OrderWithLoc(vanilla, vanilla));

        var result = Run(index, "cap_");

        Assert.Equal(WorkspaceSearch.MaxHitsPerGroup, result.Rows.Count);
        Assert.Equal(250, result.RowsTotal);
        Assert.Equal("cap_row_000", result.Rows[0].Key);
        Assert.Equal("cap_row_199", result.Rows[^1].Key);
        Assert.Equal(WorkspaceSearch.MaxHitsPerGroup, result.Texts.Count);
        Assert.Equal(250, result.TextsTotal);
        Assert.Equal("cap_text_000", result.Texts[0].Key);
        Assert.Equal("cap_text_199", result.Texts[^1].Key);
        Assert.Empty(result.Objects);
        Assert.Equal(0, result.ObjectsTotal);
    }

    [Theory]
    [InlineData("a(b")]
    [InlineData("\"x\"")]
    [InlineData("\ud83d")]
    [InlineData("\ud83dx")]
    [InlineData("ab\ud83d")]
    [InlineData("  kaserne  ")]
    public void Odd_queries_never_throw(string query)
    {
        using var tmp = new TempDir();
        var index = SmallIndex(tmp);

        var result = Run(index, query);

        Assert.Equal(query.Trim().Length < WorkspaceSearch.MinQueryLength, result.TooShort);
        if (query.Trim() == "kaserne")
        {
            Assert.Equal(3, result.ObjectsTotal);
        }
    }

    [Fact]
    public void Cancellation_throws_operation_canceled()
    {
        using var tmp = new TempDir();
        var index = SmallIndex(tmp);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => WorkspaceSearch.Run(index, "kaserne", SearchScope.All, cts.Token));
    }
}
