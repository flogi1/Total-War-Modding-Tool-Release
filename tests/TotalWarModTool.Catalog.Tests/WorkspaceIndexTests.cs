using TotalWarModTool.Objects;
using TotalWarModTool.Operations;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

public class WorkspaceIndexTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static WorkspaceIndex Build(LoadOrder order, IEnumerable<string>? objectTables = null, IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        return WorkspaceIndex.Build(MiniSchema, graph, new TableStore(MiniSchema, graph), new LocStore(), order, objectTables ?? [], progress, ct);
    }

    [Fact]
    public void The_index_holds_one_entry_per_keyed_row_and_skips_tables_without_key()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Units, 1, [["unit_a", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"]]),
            (Notes, 1, [["a note without key"]]),
            (LandUnits, 1, [])));
        var mod = Mod(WritePack(tmp.File("mod.pack"), (Units, 1, [["unit_m", "lu_m", "infantry"]])));
        var folder = Path.Combine(tmp.Path, "proj");
        WriteProjectTable(folder, Units, 1, "p", [["unit_p", "lu_p", "infantry"]]);

        var index = Build(Order(vanilla, mod, Project(folder)));

        Assert.Equal(
            [
                new IndexEntry(Units, "unit_a", SourceKind.Vanilla, "vanilla.pack", null),
                new IndexEntry(Units, "unit_b", SourceKind.Vanilla, "vanilla.pack", null),
                new IndexEntry(Units, "unit_m", SourceKind.Mod, "mod.pack", null),
                new IndexEntry(Units, "unit_p", SourceKind.Project, "proj", null),
            ],
            index.Entries);
        Assert.Equal(1, index.TableCount);
        Assert.Empty(index.Texts);
    }

    [Fact]
    public void A_composite_key_is_joined_with_pipes()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (SetItems, 1, [["set_a", "item_1"], ["set_a", "item_2"]])));

        var index = Build(Order(vanilla));

        Assert.Equal(["set_a | item_1", "set_a | item_2"], index.Entries.Select(e => e.Key));
        Assert.All(index.Entries, e => Assert.Equal(SetItems, e.Table));
    }

    [Fact]
    public void IdOf_gives_back_the_object_id_of_single_and_composite_keys()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Units, 1, [["unit_a", "lu_a", "infantry"]]),
            (SetItems, 1, [["set_a", "item_1"], ["", "item_2"]])));
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        var index = WorkspaceIndex.Build(MiniSchema, graph, new TableStore(MiniSchema, graph), new LocStore(), Order(vanilla), [], null, None);

        Assert.Equal(
            [new ObjectId(Units, ["unit_a"]), new ObjectId(SetItems, ["set_a", "item_1"]), new ObjectId(SetItems, ["", "item_2"])],
            index.Entries.Select(e => index.IdOf(e, graph)));
    }

    [Fact]
    public void IdOf_gives_null_when_the_key_does_not_split_into_the_key_fields()
    {
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        using var tmp = new TempDir();
        var index = Build(Order(Vanilla(WritePack(tmp.File("vanilla.pack"), (Units, 1, [["unit_a", "lu_a", "infantry"]])))));

        Assert.Null(index.IdOf(new IndexEntry(SetItems, "set_a", SourceKind.Vanilla, "vanilla.pack", null), graph));
        Assert.Null(index.IdOf(new IndexEntry(SetItems, "a | b | c", SourceKind.Vanilla, "vanilla.pack", null), graph));
        Assert.Null(index.IdOf(new IndexEntry("unknown_tables", "x", SourceKind.Vanilla, "vanilla.pack", null), graph));
    }

    [Fact]
    public void Object_tables_get_a_display_name_other_tables_null()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [
                Loc("main_units_onscreen_name_unit_a", "Swordsmen"),
                Loc("unit_set_items_onscreen_name_set_aitem_1", "First item"),
                // Effects is no object table here: its loc text is not asked.
                Loc("effects_onscreen_name_effect_x", "Effect X"),
            ],
            (Units, 1, [["unit_a", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"]]),
            (SetItems, 1, [["set_a", "item_1"]]),
            (Effects, 1, [["effect_x"]])));

        var index = Build(OrderWithLoc(vanilla, vanilla), [Units.ToUpperInvariant(), SetItems]);

        Assert.Equal(
            [
                new IndexEntry(Effects, "effect_x", SourceKind.Vanilla, "vanilla.pack", null),
                new IndexEntry(Units, "unit_a", SourceKind.Vanilla, "vanilla.pack", "Swordsmen"),
                new IndexEntry(Units, "unit_b", SourceKind.Vanilla, "vanilla.pack", null),
                new IndexEntry(SetItems, "set_a | item_1", SourceKind.Vanilla, "vanilla.pack", "First item"),
            ],
            index.Entries);
        Assert.True(index.ObjectTables.Contains(Units));
        Assert.True(index.ObjectTables.Contains(SetItems.ToUpperInvariant()));
        Assert.False(index.ObjectTables.Contains(Effects));
    }

    [Fact]
    public void Loc_entries_carry_key_text_and_source()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), [Loc("b_key", "Vanilla B"), Loc("a_key", "Vanilla A")]));
        var mod = Mod(WritePack(tmp.File("mod.pack"), [Loc("b_key", "Mod B"), Loc("c_key", "Mod C")]));

        var index = Build(OrderWithLoc(vanilla, vanilla, mod));

        Assert.Equal(
            [
                new LocIndexEntry("a_key", "Vanilla A", SourceKind.Vanilla),
                new LocIndexEntry("b_key", "Mod B", SourceKind.Mod),
                new LocIndexEntry("c_key", "Mod C", SourceKind.Mod),
            ],
            index.Texts);
        Assert.Empty(index.Entries);
        Assert.Equal(0, index.TableCount);
    }

    [Fact]
    public void The_table_name_is_shared_between_the_entries_of_a_table()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Units, 1, [["unit_a", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"]])));
        var mod = Mod(WritePack(tmp.File("mod.pack"), (Units, 1, [["unit_m", "lu_m", "infantry"]])));

        var index = Build(Order(vanilla, mod));

        Assert.Equal(3, index.Entries.Count);
        Assert.True(ReferenceEquals(index.Entries[0].Table, index.Entries[1].Table));
        Assert.True(ReferenceEquals(index.Entries[0].Table, index.Entries[2].Table));
        Assert.True(ReferenceEquals(index.Entries[0].Table, MiniSchema.Tables.Keys.Single(k => k == Units)));
    }

    [Fact]
    public void The_signature_changes_with_a_pack_file_and_with_a_project_file()
    {
        using var tmp = new TempDir();
        var vanillaPath = WritePack(tmp.File("vanilla.pack"), (Units, 1, [["unit_a", "lu_a", "infantry"]]));
        var folder = Path.Combine(tmp.Path, "proj");
        WriteProjectTable(folder, Units, 1, "p", [["unit_p", "lu_p", "infantry"]]);
        var order = Order(Vanilla(vanillaPath), Project(folder));

        var index = Build(order);
        var first = WorkspaceIndex.SignatureOf(order);

        Assert.Equal(first, WorkspaceIndex.SignatureOf(order));
        Assert.Equal(first, index.Signature);
        Assert.True(index.IsCurrent(order));

        WritePack(vanillaPath, (Units, 1, [["unit_a", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"]]));
        var afterPack = WorkspaceIndex.SignatureOf(order);
        Assert.NotEqual(first, afterPack);
        Assert.False(index.IsCurrent(order));

        WriteProjectTable(folder, Units, 1, "q", [["unit_q", "lu_q", "infantry"]]);
        Assert.NotEqual(afterPack, WorkspaceIndex.SignatureOf(order));
    }

    [Fact]
    public void The_signature_tells_a_source_from_the_loc_pack()
    {
        using var tmp = new TempDir();
        var a = Vanilla(WritePack(tmp.File("a.pack"), (Units, 1, [["unit_a", "lu_a", "infantry"]])));
        var b = Vanilla(WritePack(tmp.File("b.pack"), [Loc("b_key", "B")]));

        var withoutLoc = WorkspaceIndex.SignatureOf(Order(a, b));
        var withLoc = WorkspaceIndex.SignatureOf(OrderWithLoc(b, a));

        Assert.EndsWith("\nloc|none", withoutLoc, StringComparison.Ordinal);
        Assert.NotEqual(withoutLoc, withLoc);
    }

    [Theory]
    [InlineData("no folder", "missing")]
    [InlineData("no pack folder", "missing")]
    [InlineData("empty pack folder", "empty")]
    public void A_missing_or_empty_project_folder_builds_without_entries_and_a_stable_signature(string state, string expected)
    {
        using var tmp = new TempDir();
        var folder = Path.Combine(tmp.Path, "proj");
        if (state != "no folder")
        {
            Directory.CreateDirectory(folder);
        }

        if (state == "empty pack folder")
        {
            Directory.CreateDirectory(Path.Combine(folder, "pack"));
        }

        var order = Order(Project(folder));

        var index = Build(order);

        Assert.Empty(index.Entries);
        Assert.Empty(index.Texts);
        Assert.Equal(0, index.TableCount);
        Assert.Equal($"project|{folder}|{expected}\nloc|none", index.Signature);
        Assert.Equal(index.Signature, WorkspaceIndex.SignatureOf(order));
        Assert.True(index.IsCurrent(order));
    }

    [Fact]
    public void Progress_reports_every_table_and_cancellation_throws()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Units, 1, [["unit_a", "lu_a", "infantry"]])));
        var progress = new FakeProgress();

        Build(Order(vanilla), progress: progress);

        var names = MiniSchema.Tables.Keys.Order(StringComparer.Ordinal).ToList();
        long total = names.Count;
        Assert.Equal(
            [.. names.Select((name, i) => new OperationProgress(i + 1, total, name)), new OperationProgress(total, total, "loc")],
            progress.Reports);

        using var cts = new CancellationTokenSource();
        var cancelling = new FakeProgress(cts.Cancel);
        Assert.ThrowsAny<OperationCanceledException>(() => Build(Order(vanilla), progress: cancelling, ct: cts.Token));
        Assert.Single(cancelling.Reports);
    }

    [Fact]
    public void Estimated_bytes_grow_with_the_entries()
    {
        using var tmp = new TempDir();
        var small = Vanilla(WritePack(tmp.File("small.pack"), [Loc("main_units_onscreen_name_unit_a", "Swordsmen")],
            (Units, 1, [["unit_a", "lu_a", "infantry"]]),
            (SetItems, 1, [["set_a", "item_1"]])));
        var large = Vanilla(WritePack(tmp.File("large.pack"), [Loc("main_units_onscreen_name_unit_a", "Swordsmen"), Loc("other", "Other text")],
            (Units, 1, [["unit_a", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"]]),
            (SetItems, 1, [["set_a", "item_1"]])));

        var smallIndex = Build(OrderWithLoc(small, small), [Units]);
        var largeIndex = Build(OrderWithLoc(large, large), [Units]);

        // 48 bytes per entry (record and list slot), 26 bytes plus 2 per character per string (key, name, loc key, text); every table name once.
        static long Size(string? text) => text is null ? 0 : 26 + 2L * text.Length;
        var expected = 48L * (smallIndex.Entries.Count + smallIndex.Texts.Count)
            + smallIndex.Entries.Sum(e => Size(e.Key) + Size(e.Name))
            + smallIndex.Texts.Sum(t => Size(t.Key) + Size(t.Text))
            + Size(Units) + Size(SetItems);
        Assert.Equal(expected, smallIndex.EstimatedBytes);
        Assert.Equal(2, smallIndex.TableCount);
        Assert.True(largeIndex.EstimatedBytes > smallIndex.EstimatedBytes, $"{largeIndex.EstimatedBytes} <= {smallIndex.EstimatedBytes}");
    }

    private sealed class FakeProgress(Action? onReport = null) : IProgress<OperationProgress>
    {
        public List<OperationProgress> Reports { get; } = [];

        public void Report(OperationProgress value)
        {
            Reports.Add(value);
            onReport?.Invoke();
        }
    }
}
