using TotalWarModTool.GameProfiles;
using TotalWarModTool.Schema;
using static TotalWarModTool.Objects.Tests.BlockFixture;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects.Tests;

public class ObjectCopyTests
{
    private static ObjectRow BonusRow(string building, string culture, string other, string amount = "5", string note = "") => new(
        [
            Val("building", building, key: true, refTable: Root, refColumn: "level_name"),
            Val("culture", culture, key: true),
            Val("other", other, key: true),
            Val("amount", amount, FieldType.I32),
            Val("note", note),
        ],
        From(Vanilla), new ObjectId("bonus_tables", [building, culture, other]), null);

    private static ObjectView Source(IReadOnlyList<ObjectSection> sections, IReadOnlyList<LocEntry>? texts = null) => View(RootRow(), sections, texts);

    private static CopyResult Rename(ObjectView source, string newKey = "b9", Func<ObjectId, ObjectView>? build = null,
        CategoryDefinition? category = null) =>
        ObjectCopy.Rename(source, Id(Root, newKey), build ?? (id => throw new InvalidOperationException("unexpected build of " + id)), _ => category, Graph,
            NoIntegerKey);

    private static string NoIntegerKey(string table, string field) => throw new InvalidOperationException("unexpected integer key for " + table + "." + field);

    private static (string Name, string Text)[] Fields(ParsedRow row) => row.Fields.Select(f => (f.Name, f.Text)).ToArray();

    // ---- a section marked "copy": "owned": rows with an integer key of their own ----

    private static readonly ReferenceGraph OwnedGraph = ReferenceGraph.Build(TestSchema.Build(
        (Root, 1, [TestSchema.Field("level_name", key: true)]),
        ("units_tables", 1,
        [
            TestSchema.Field("key", FieldType.I32, key: true),
            TestSchema.Field("building", reference: (Root, "level_name")),
            TestSchema.Field("unit"),
        ])), GameTableVersions.Empty);

    private static ObjectRow OwnedUnitRow(string key, string unit) => new(
        [Val("key", key, FieldType.I32, key: true), Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("unit", unit)],
        From(Vanilla), Id("units_tables", key), null);

    private static ObjectView OwnedSource() => Source([Section("units_tables", "building", false, OwnedUnitRow("7", "u1"), OwnedUnitRow("8", "u2"))]);

    [Fact]
    public void A_section_marked_copy_owned_is_copied_with_new_integer_keys()
    {
        var asked = new List<(string Table, string Field)>();
        var values = new Queue<string>(["1000000001", "1000000002"]);
        var category = new CategoryDefinition(Root, "cat", [new SectionRule("units_tables", null, null, SectionMode.List, null, false, CopyOwned: true)], []);

        var result = ObjectCopy.Rename(OwnedSource(), Id(Root, "b9"), _ => throw new InvalidOperationException("unexpected build"), _ => category, OwnedGraph,
            (table, field) =>
            {
                asked.Add((table, field));
                return values.Dequeue();
            });

        var section = Assert.Single(Assert.Single(result.Objects).Sections);
        Assert.Equal("units_tables", section.SourceTable);
        Assert.Equal(2, section.Rows.Count);
        Assert.Equal([("key", "1000000001"), ("unit", "u1")], Fields(section.Rows[0]));
        Assert.Equal([("key", "1000000002"), ("unit", "u2")], Fields(section.Rows[1]));
        Assert.All(section.Rows, row => Assert.DoesNotContain(row.Fields, f => f.Name == "building"));
        Assert.Equal([("units_tables", "key"), ("units_tables", "key")], asked);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void An_unmarked_section_with_its_own_integer_key_stays_a_note()
    {
        var result = ObjectCopy.Rename(OwnedSource(), Id(Root, "b9"), _ => throw new InvalidOperationException("unexpected build"), _ => null, OwnedGraph, NoIntegerKey);

        Assert.Empty(Assert.Single(result.Objects).Sections);
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "units_tables", 2), Assert.Single(result.Notes));
    }

    // ---- traits: a root with prefix rows ----

    private static ObjectRow LevelRow(string key) => new(
        [Val("key", key, key: true), Val("trait", "t1", refTable: "traits_tables"), Val("rank", "1", FieldType.I32)],
        From(Vanilla), Id("trait_levels_tables", key), null);

    private static ObjectView TraitView(params string[] levels) => TraitViewWithTexts([], levels);

    private static ObjectView TraitViewWithTexts(IReadOnlyList<LocEntry> texts, params string[] levels) => new(Id("traits_tables", "t1"),
        new ObjectRow([Val("key", "t1", key: true)], From(Vanilla), Id("traits_tables", "t1"), null),
        texts,
        [Section("trait_levels_tables", "trait", false, levels.Select(LevelRow).ToArray())],
        [], Order, ["traits_tables"]);

    private static ObjectView StageView(string key, bool withNote = false, bool withTexts = false)
    {
        var effect = new ObjectRow([Val("level", key, key: true, refTable: "trait_levels_tables"), Val("effect", "eff_" + key, key: true)], From(Vanilla),
            new ObjectId("level_effects_tables", [key, "eff_" + key]), null);
        var note = new ObjectRow([Val("key", key + "_a", key: true), Val("level", key, refTable: "trait_levels_tables")], From(Vanilla),
            Id("level_notes_tables", key + "_a"), null);
        List<ObjectSection> sections = [Section("level_effects_tables", "level", false, effect)];
        if (withNote)
        {
            sections.Add(Section("level_notes_tables", "level", false, note));
        }

        IReadOnlyList<LocEntry> texts = withTexts
            ?
            [
                new LocEntry("trait_levels", "onscreen_name", "trait_levels_onscreen_name_" + key, "Brave", Vanilla, Id("trait_levels_tables", key)),
                new LocEntry("trait_levels", "description", "trait_levels_description_" + key, "Fearless", Vanilla, Id("trait_levels_tables", key)),
            ]
            : [];
        return new ObjectView(Id("trait_levels_tables", key), LevelRow(key), texts, sections, [], Order, ["trait_levels_tables"]);
    }

    // ---- passed-through sections ----

    [Fact]
    public void A_passed_through_section_is_left_to_the_copy_of_its_parent()
    {
        // The level as its own object lists its effects as an ordinary section: they are copied from there, with the new level key.
        ObjectView LevelView(ObjectId id) => new(id, ThroughFixture.LevelRow(id.KeyValues[0]), [],
            [new ObjectSection(ThroughFixture.Effects, "level", false, [ThroughFixture.EffectRow(id.KeyValues[0], "e1")])], [], Order, [ThroughFixture.Levels]);

        CopyResult Copy(ObjectView source) => ObjectCopy.Rename(source, Id(ThroughFixture.Root, "t9"), LevelView,
            table => table == ThroughFixture.Root ? ThroughFixture.Category : null, ThroughFixture.Graph, NoIntegerKey);

        static string[] Describe(CopyResult copy) => copy.Objects.SelectMany(o =>
            new[] { "object " + o.Id }
                .Concat(o.Root.Select(f => "root " + f.Name + "=" + f.Text))
                .Concat(o.Sections.SelectMany(s => s.Rows.Select(r =>
                    s.SourceTable + "." + s.FieldName + ": " + string.Join(", ", r.Fields.Select(f => f.Name + "=" + f.Text))))))
            .ToArray();

        var with = Copy(ThroughFixture.View(["t1_1"], ("t1_1", "e1")));
        var without = Copy(ThroughFixture.View(["t1_1"]));

        Assert.Equal(Describe(without), Describe(with));
        Assert.Equal(without.Notes, with.Notes);
        Assert.Contains("level_effects_tables.level: effect=e1, scope=own, value=8", Describe(with));
    }

    [Fact]
    public void The_root_gets_the_new_key_and_its_texts()
    {
        var source = Source([], [new LocEntry("building_levels", "onscreen_name", "building_levels_onscreen_name_b1", "Barracks", Mod, Id(Root, "b1")),
            new LocEntry("building_chains", "name", "building_chains_name_chain1", "Chain One", Vanilla, Id("building_chains_tables", "chain1"))]);

        var result = Rename(source);

        var copy = Assert.Single(result.Objects);
        Assert.Equal(Id(Root, "b9"), copy.Id);
        Assert.Equal([("level_name", "b9"), ("chain", "chain1"), ("create_cost", "100"), ("note", "")], copy.Root.Select(f => (f.Name, f.Text)).ToArray());
        var text = Assert.Single(copy.Texts);
        Assert.Equal(("onscreen_name", "Barracks"), (text.Column, text.Text));
        Assert.Empty(copy.Diagnostics);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void Junction_rows_and_rows_keyed_by_the_root_are_copied_without_the_root_field()
    {
        var bonus = BonusRow("b1", "emp", "x");
        var source = Source(
            [
                Section("bonus_tables", "building", false, bonus),
                Section("upgrades_tables", "from", true, UpgradeRow("b1", "t1")),
                Section("units_tables", "building", true, UnitRow("u1")),
                Section("notes_tables", "building", false, new ObjectRow([Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("a", "x"), Val("b", "")],
                    From(Vanilla), null, null)),
            ],
            [new LocEntry("bonus", "label", "bonus_label_b1empx", "Label", Vanilla, bonus.RowId!)]);

        var copy = Assert.Single(Rename(source).Objects);

        Assert.Equal(["bonus_tables", "upgrades_tables", "units_tables", "notes_tables"], copy.Sections.Select(s => s.SourceTable).ToArray());
        Assert.Equal(["building", "from", "building", "building"], copy.Sections.Select(s => s.FieldName).ToArray());
        var bonusRow = Assert.Single(copy.Sections[0].Rows);
        Assert.Equal([("culture", "emp"), ("other", "x"), ("amount", "5"), ("note", "")], Fields(bonusRow));
        Assert.Equal(("label", "Label"), (bonusRow.Texts[0].Column, bonusRow.Texts[0].Text));
        Assert.Equal([("to", "t1")], Fields(Assert.Single(copy.Sections[1].Rows)));
        Assert.Equal([("unit", "u1"), ("xp", "2")], Fields(Assert.Single(copy.Sections[2].Rows)));
        Assert.Equal([("a", "x"), ("b", "")], Fields(Assert.Single(copy.Sections[3].Rows)));
    }

    [Fact]
    public void A_composite_key_containing_the_root_key_is_replaced()
    {
        var source = Source([Section("bonus_tables", "building", false, BonusRow("b1", "emp", "b1"), BonusRow("b1", "b1", "b1_x"), BonusRow("b1", "emp", "other"))]);

        var rows = Assert.Single(Assert.Single(Rename(source).Objects).Sections).Rows;

        Assert.Equal(["emp", "b9"], [rows[0].Fields[0].Text, rows[0].Fields[1].Text]);
        Assert.Equal(["b9", "b1_x"], [rows[1].Fields[0].Text, rows[1].Fields[1].Text]);
        Assert.Equal(["emp", "other"], [rows[2].Fields[0].Text, rows[2].Fields[1].Text]);
    }

    [Fact]
    public void Foreign_key_rows_are_reported_not_copied()
    {
        var tech = (string key) => new ObjectRow([Val("key", key, key: true), Val("building", "b1", refTable: Root, refColumn: "level_name")], From(Vanilla),
            Id("technologies_tables", key), null);
        var source = Source([Section("technologies_tables", "building", false, tech("tech_a"), tech("tech_b"), tech("tech_c"))]);

        var result = Rename(source);

        Assert.Empty(Assert.Single(result.Objects).Sections);
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "technologies_tables", 3), Assert.Single(result.Notes));
    }

    [Fact]
    public void Hidden_sections_are_reported_not_copied()
    {
        var hidden = (string key) => new ObjectRow([Val("key", key, key: true), Val("building", "b1", refTable: Root, refColumn: "level_name")], From(Vanilla),
            Id("cai_x_tables", key), null);
        var source = Source([Section("cai_x_tables", "building", false, hidden("k1"), hidden("k2")), Section("cai_x_tables", "other", false)]);

        var result = Rename(source, category: Category);

        Assert.Empty(Assert.Single(result.Objects).Sections);
        Assert.Equal(new CopyNote(CopyNoteKind.HiddenSection, "cai_x_tables", 2), Assert.Single(result.Notes));
    }

    [Fact]
    public void Prefix_rows_are_copied_as_sub_objects_with_their_own_sections()
    {
        var built = new List<ObjectId>();
        var result = ObjectCopy.Rename(TraitView("t1_1", "t1_2"), Id("traits_tables", "t9"), id =>
        {
            built.Add(id);
            return StageView(id.KeyValues[0]);
        }, _ => null, Graph, NoIntegerKey);

        Assert.Equal([Id("trait_levels_tables", "t1_1"), Id("trait_levels_tables", "t1_2")], built);
        Assert.Equal(["traits_tables:t9", "trait_levels_tables:t9_1", "trait_levels_tables:t9_2"], result.Objects.Select(o => o.Id.ToString()).ToArray());
        Assert.Empty(result.Objects[0].Sections);
        var stage = result.Objects[1];
        Assert.Equal([("key", "t9_1"), ("trait", "t9"), ("rank", "1")], stage.Root.Select(f => (f.Name, f.Text)).ToArray());
        var effects = Assert.Single(stage.Sections);
        Assert.Equal(("level_effects_tables", "level"), (effects.SourceTable, effects.FieldName));
        Assert.Equal([("effect", "eff_t1_1")], Fields(Assert.Single(effects.Rows)));
        Assert.Equal("t9_2", result.Objects[2].Id.KeyValues[0]);
        Assert.Empty(result.Notes);
    }

    // ---- a section marked "copy": "owned" whose rows have a text key of their own: owned sub-objects, whatever their key looks like ----

    private static readonly CategoryDefinition OwnedLevels =
        new("traits_tables", "cat", [new SectionRule("trait_levels_tables", null, null, SectionMode.List, null, false, CopyOwned: true)], []);

    private static CopyResult RenameWithOwnedLevels(List<ObjectId> built, params string[] levels) =>
        ObjectCopy.Rename(TraitView(levels), Id("traits_tables", "t9"), id =>
        {
            built.Add(id);
            return StageView(id.KeyValues[0]);
        }, _ => OwnedLevels, Graph, NoIntegerKey);

    [Fact]
    public void An_owned_level_without_the_prefix_is_copied_as_a_sub_object_under_the_next_free_number()
    {
        var built = new List<ObjectId>();

        var result = RenameWithOwnedLevels(built, "focus", "t1_1", "frost");

        // t9_1 belongs to the level with the prefix, so the levels without it take 2 and 3 in the order of the section.
        Assert.Equal([Id("trait_levels_tables", "focus"), Id("trait_levels_tables", "t1_1"), Id("trait_levels_tables", "frost")], built);
        Assert.Equal(["traits_tables:t9", "trait_levels_tables:t9_2", "trait_levels_tables:t9_1", "trait_levels_tables:t9_3"],
            result.Objects.Select(o => o.Id.ToString()).ToArray());
        var stage = result.Objects[1];
        Assert.Equal([("key", "t9_2"), ("trait", "t9"), ("rank", "1")], stage.Root.Select(f => (f.Name, f.Text)).ToArray());
        Assert.Equal([("effect", "eff_focus")], Fields(Assert.Single(Assert.Single(stage.Sections).Rows)));
        Assert.Empty(result.Objects[0].Sections);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void An_owned_level_with_the_key_of_the_root_gets_the_new_key_of_the_root()
    {
        var result = RenameWithOwnedLevels([], "t1");

        Assert.Equal(["traits_tables:t9", "trait_levels_tables:t9"], result.Objects.Select(o => o.Id.ToString()).ToArray());
        Assert.Equal([("key", "t9"), ("trait", "t9"), ("rank", "1")], result.Objects[1].Root.Select(f => (f.Name, f.Text)).ToArray());
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void Without_the_mark_a_level_without_the_prefix_stays_a_note()
    {
        var result = ObjectCopy.Rename(TraitView("focus", "t1"), Id("traits_tables", "t9"), id => throw new InvalidOperationException("unexpected build of " + id),
            _ => null, Graph, NoIntegerKey);

        Assert.Single(result.Objects);
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "trait_levels_tables", 2), Assert.Single(result.Notes));
    }

    [Fact]
    public void An_owned_level_that_no_longer_exists_stays_a_note()
    {
        var result = ObjectCopy.Rename(TraitView("focus"), Id("traits_tables", "t9"),
            id => new ObjectView(id, null, [], [], [], Order, ["trait_levels_tables"]), _ => OwnedLevels, Graph, NoIntegerKey);

        Assert.Single(result.Objects);
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "trait_levels_tables", 1), Assert.Single(result.Notes));
    }

    [Fact]
    public void A_third_level_is_reported_not_copied()
    {
        var result = ObjectCopy.Rename(TraitView("t1_1"), Id("traits_tables", "t9"), id => StageView(id.KeyValues[0], withNote: true), _ => null, Graph, NoIntegerKey);

        Assert.Equal(2, result.Objects.Count);
        Assert.Equal(new CopyNote(CopyNoteKind.DepthExceeded, "level_notes_tables", 1), Assert.Single(result.Notes));
        Assert.DoesNotContain(result.Objects[1].Sections, s => s.SourceTable == "level_notes_tables");
    }

    [Fact]
    public void A_source_without_root_is_rejected()
    {
        var source = View(null);

        Assert.Throws<ArgumentException>(() => Rename(source));
    }

    [Fact]
    public void A_new_id_of_another_table_or_shape_is_rejected()
    {
        var source = Source([]);

        Assert.Throws<ArgumentException>(() => ObjectCopy.Rename(source, Id("other_tables", "b9"), _ => source, _ => null, Graph, NoIntegerKey));
        Assert.Throws<ArgumentException>(() => ObjectCopy.Rename(source, new ObjectId(Root, ["a", "b"]), _ => source, _ => null, Graph, NoIntegerKey));
    }

    [Fact]
    public void The_copy_parses_and_diffs_as_inserts_against_an_empty_baseline()
    {
        var bonus = BonusRow("b1", "emp", "x");
        var source = Source(
            [
                Section("bonus_tables", "building", false, bonus),
                Section("upgrades_tables", "from", true, UpgradeRow("b1", "t1")),
                Section("units_tables", "building", true, UnitRow("u1")),
            ],
            [
                new LocEntry("building_levels", "onscreen_name", "building_levels_onscreen_name_b1", "Barracks", Mod, Id(Root, "b1")),
                new LocEntry("bonus", "label", "bonus_label_b1empx", "Label", Vanilla, bonus.RowId!),
            ]);
        var copy = Assert.Single(Rename(source).Objects);
        var empty = new ObjectView(copy.Id, null, [], [], [], Order, []);

        var changes = ObjectDiff.Compute(empty, copy, Category, Graph, null);

        Assert.Empty(changes.Diagnostics);
        Assert.All(changes.Rows, r => Assert.Equal(RowChangeKind.Insert, r.Kind));
        Assert.Equal([Root, "bonus_tables", "upgrades_tables", "units_tables"], changes.Rows.Select(r => r.Table).ToArray());
        Assert.Equal(["b9", "chain1", "100", ""], changes.Rows[0].Cells);
        Assert.Equal(["b9", "emp", "x", "5", ""], changes.Rows[1].Cells);
        Assert.Equal(["building_levels_onscreen_name_b9", "bonus_label_b9empx"], changes.Texts.Select(t => t.Key).ToArray());
        Assert.All(changes.Texts, t => Assert.Equal(TextChangeKind.Insert, t.Kind));
    }

    // ---- changes and taken keys of a copy ----

    private static readonly ReferenceGraph TraitGraph = ReferenceGraph.Build(TestSchema.Build(
        ("traits_tables", 1, [TestSchema.Field("key", key: true)]),
        ("trait_levels_tables", 1,
        [
            TestSchema.Field("key", key: true),
            TestSchema.Field("trait", reference: ("traits_tables", "key")),
            TestSchema.Field("rank", FieldType.I32),
        ]),
        ("level_effects_tables", 1,
        [
            TestSchema.Field("level", key: true, reference: ("trait_levels_tables", "key")),
            TestSchema.Field("effect", key: true),
        ])), GameTableVersions.Empty);

    private static CopyResult TraitCopy(bool withTexts = false, bool rootText = false) => ObjectCopy.Rename(
        TraitViewWithTexts(rootText ? [new LocEntry("traits", "name", "traits_name_t1", "Trait", Vanilla, Id("traits_tables", "t1"))] : [], "t1_1", "t1_2"),
        Id("traits_tables", "t9"), id => StageView(id.KeyValues[0], withTexts: withTexts), _ => null, TraitGraph, NoIntegerKey);

    private static ObjectChanges InsertsOf(params (string Table, string[] Cells)[] rows) => new(
        rows.Select(r => new RowChange(RowChangeKind.Insert, r.Table, null, null, r.Cells, [], null, 1)).ToList(), [], []);

    [Fact]
    public void Changes_of_a_copy_insert_every_object_in_order()
    {
        var changes = ObjectCopy.Changes(TraitCopy(), Order, _ => null, TraitGraph, null);

        Assert.Empty(changes.Diagnostics);
        Assert.False(changes.HasErrors);
        Assert.All(changes.Rows, r => Assert.Equal(RowChangeKind.Insert, r.Kind));
        Assert.Equal(
            [("traits_tables", "t9"), ("trait_levels_tables", "t9_1"), ("level_effects_tables", "t9_1"), ("trait_levels_tables", "t9_2"), ("level_effects_tables", "t9_2")],
            changes.Rows.Select(r => (r.Table, r.Cells[0])).ToArray());
        Assert.Equal(["t9_1", "t9", "1"], changes.Rows[1].Cells);
    }

    [Fact]
    public void Changes_of_a_copy_carry_the_texts_of_the_sub_objects()
    {
        var changes = ObjectCopy.Changes(TraitCopy(withTexts: true, rootText: true), Order, _ => null, TraitGraph, null);

        Assert.Equal(
            ["traits_name_t9", "trait_levels_onscreen_name_t9_1", "trait_levels_description_t9_1", "trait_levels_onscreen_name_t9_2", "trait_levels_description_t9_2"],
            changes.Texts.Select(t => t.Key).ToArray());
        Assert.All(changes.Texts, t => Assert.Equal(TextChangeKind.Insert, t.Kind));
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_key_that_exists_in_the_load_order_is_taken()
    {
        var changes = ObjectCopy.Changes(TraitCopy(), Order, _ => null, TraitGraph, null);
        var asked = new List<string>();

        var taken = ObjectCopy.TakenKeys(changes, TraitGraph, (table, key) =>
        {
            asked.Add(table + ":" + string.Join("|", key));
            return table == "traits_tables" && key[0] == "t9";
        });

        var single = Assert.Single(taken);
        Assert.Equal("traits_tables", single.Table);
        Assert.Equal(["t9"], single.KeyValues);
        Assert.Contains("level_effects_tables:t9_1|eff_t1_1", asked);
    }

    [Fact]
    public void Two_inserts_with_the_same_key_are_taken_once()
    {
        var changes = InsertsOf(("traits_tables", ["t9"]), ("trait_levels_tables", ["a", "t9", "1"]), ("traits_tables", ["t9"]), ("traits_tables", ["t9"]));

        var taken = ObjectCopy.TakenKeys(changes, TraitGraph, (_, _) => false);

        var single = Assert.Single(taken);
        Assert.Equal("traits_tables", single.Table);
        Assert.Equal(["t9"], single.KeyValues);
    }

    [Fact]
    public void Inserts_of_a_table_without_key_fields_are_never_taken()
    {
        var changes = InsertsOf(("notes_tables", ["b1", "x", "y"]), ("notes_tables", ["b1", "x", "y"]));

        var taken = ObjectCopy.TakenKeys(changes, Graph, (_, _) => true);

        Assert.Empty(taken);
    }

    [Fact]
    public void A_suffix_is_appended_to_the_texts_of_the_column()
    {
        var copy = TraitCopy(withTexts: true, rootText: true);

        var result = ObjectCopy.AppendToTexts(copy, "trait_levels_tables", "onscreen_name", " (copy)");

        Assert.Equal(copy.Objects.Count, result.Objects.Count);
        Assert.Equal(["Trait"], result.Objects[0].Texts.Select(t => t.Text).ToArray());
        foreach (var stage in result.Objects.Skip(1))
        {
            Assert.Equal([("onscreen_name", "Brave (copy)"), ("description", "Fearless")], stage.Texts.Select(t => (t.Column, t.Text)).ToArray());
        }

        Assert.Equal("Brave", copy.Objects[1].Texts[0].Text);
    }

    [Fact]
    public void A_suffix_is_appended_to_the_texts_of_the_rows_of_the_sections()
    {
        var bonus = BonusRow("b1", "emp", "x");
        var source = Source([Section("bonus_tables", "building", false, bonus)],
            [new LocEntry("bonus", "label", "bonus_label_b1empx", "Label", Vanilla, bonus.RowId!),
                new LocEntry("building_levels", "label", "building_levels_label_b1", "Root", Vanilla, Id(Root, "b1"))]);

        var result = ObjectCopy.AppendToTexts(Rename(source), "bonus_tables", "label", " (copy)");

        var copy = Assert.Single(result.Objects);
        Assert.Equal("Label (copy)", Assert.Single(Assert.Single(Assert.Single(copy.Sections).Rows).Texts).Text);
        Assert.Equal("Root", Assert.Single(copy.Texts).Text);
    }

    // ---- identical inserts of a copy ----

    private static ParsedRow Row(params (string Name, string Text)[] fields) =>
        new(fields.Select(f => new ParsedField(f.Name, f.Text, 0)).ToList(), [], 0);

    private static ParsedObject RootWith(params ParsedSection[] sections) => Rename(Source([])).Objects[0] with { Sections = sections };

    [Fact]
    public void Identical_inserts_of_a_copy_are_written_once()
    {
        // The copy names itself at both ends of the upgrade: one row, reached from both sections.
        var root = RootWith(
            new ParsedSection("upgrades_tables", "from", [Row(("to", "b9"))], 0),
            new ParsedSection("upgrades_tables", "to", [Row(("from", "b9"))], 0));

        var changes = ObjectCopy.Changes(new CopyResult([root, root with { Sections = root.Sections.Take(1).ToList() }], []), Order, _ => null, Graph, null);

        var upgrade = Assert.Single(changes.Rows, r => r.Table == "upgrades_tables");
        Assert.Equal(["b9", "b9"], upgrade.Cells);
        Assert.Single(changes.Rows, r => r.Table == Root && r.Cells[0] == "b9");
    }

    [Fact]
    public void A_copy_whose_row_asks_for_a_text_key_is_refused()
    {
        // Copies never quote texts; the guard keeps ObjectCopy.Changes from silently dropping the requests (and shifting their RowIndex).
        var category = new CategoryDefinition(Root, "cat", [], []) { TextFields = [new CategoryTextField("effects_tables", "scope", new TextRef("scope_texts", "text"))] };
        var quoted = new ParsedRow([new ParsedField("effect", "e1", 0)], [], 0) { TextFields = [new ParsedTextField("scope", "Hello", 1)] };
        var root = RootWith(new ParsedSection("effects_tables", "building", [quoted], 0));

        Assert.Throws<InvalidOperationException>(() => ObjectCopy.Changes(new CopyResult([root], []), Order, _ => category, Graph, null));
    }

    [Fact]
    public void Inserts_that_differ_in_a_cell_are_all_kept()
    {
        var root = RootWith(
            new ParsedSection("upgrades_tables", "from", [Row(("to", "b9"))], 0),
            new ParsedSection("upgrades_tables", "to", [Row(("from", "b1"))], 0));

        var changes = ObjectCopy.Changes(new CopyResult([root], []), Order, _ => null, Graph, null);

        Assert.Equal([["b9", "b9"], ["b1", "b9"]], changes.Rows.Where(r => r.Table == "upgrades_tables").Select(r => r.Cells.ToArray()).ToArray());
    }

    // ---- references to renamed and not copied keys ----

    private static readonly ReferenceGraph RetargetGraph = ReferenceGraph.Build(TestSchema.Build(
        ("levels_tables", 1, [TestSchema.Field("level_name", key: true), TestSchema.Field("chain", reference: ("chains", "key"))]),
        ("chains_tables", 1, [TestSchema.Field("key", key: true)]),
        ("ranges_tables", 1,
        [
            TestSchema.Field("chain", key: true, reference: ("chains", "key")),
            TestSchema.Field("start", key: true, reference: ("levels", "level_name")),
            TestSchema.Field("end", key: true, reference: ("levels", "level_name")),
            TestSchema.Field("level_note", reference: ("levels", "level_name")),
            TestSchema.Field("plain"),
        ])), GameTableVersions.Empty);

    private static readonly KeyRename[] Renames = [new("levels_tables", "old_l", "new_l"), new("chains_tables", "old_c", "new_c")];

    private static readonly NotCopiedKeys StagesOfOldChain = new("levels_tables", ["old_l", "l2", "l3"]);

    private static ParsedObject LevelObject(params ParsedSection[] sections) =>
        new(Id("levels_tables", "new_l"), [new ParsedField("level_name", "new_l", 0), new ParsedField("chain", "old_c", 0)], [], sections, []);

    private static ParsedObject ChainObject(params ParsedSection[] sections) =>
        new(Id("chains_tables", "new_c"), [new ParsedField("key", "new_c", 0)], [], sections, []);

    [Fact]
    public void References_to_a_renamed_key_get_the_new_key_by_their_schema_reference()
    {
        var copy = new CopyResult(
        [
            LevelObject(new ParsedSection("ranges_tables", "start", [Row(("chain", "old_c"), ("end", "old_l"), ("level_note", "old_l"), ("plain", "old_l"))], 0)),
            ChainObject(new ParsedSection("ranges_tables", "chain", [Row(("start", "old_l"), ("end", "old_l"))], 0)),
        ],
        []);

        var result = ObjectCopy.RetargetReferences(copy, RetargetGraph, Renames, StagesOfOldChain);

        Assert.Equal([("chain", "new_c"), ("end", "new_l"), ("level_note", "new_l"), ("plain", "old_l")],
            Fields(Assert.Single(Assert.Single(result.Objects[0].Sections).Rows)));
        Assert.Equal([("start", "new_l"), ("end", "new_l")], Fields(Assert.Single(Assert.Single(result.Objects[1].Sections).Rows)));
        Assert.Equal(copy.Objects[0].Root, result.Objects[0].Root);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void A_row_that_still_points_at_a_key_not_copied_is_dropped_with_a_note()
    {
        var copy = new CopyResult(
        [
            ChainObject(new ParsedSection("ranges_tables", "chain",
            [
                Row(("start", "old_l"), ("end", "l3")),
                Row(("start", "l2"), ("end", "l2")),
                Row(("start", ""), ("end", "")),
                Row(("start", "x1"), ("end", "x2")),
            ], 0)),
        ],
        [new CopyNote(CopyNoteKind.ForeignKeyRows, "ranges_tables", 1), new CopyNote(CopyNoteKind.HiddenSection, "h_tables", 2)]);

        var result = ObjectCopy.RetargetReferences(copy, RetargetGraph, Renames, StagesOfOldChain);

        Assert.Equal([[("start", ""), ("end", "")], [("start", "x1"), ("end", "x2")]],
            Assert.Single(result.Objects[0].Sections).Rows.Select(Fields).ToArray());
        Assert.Equal([new CopyNote(CopyNoteKind.ForeignKeyRows, "ranges_tables", 3), new CopyNote(CopyNoteKind.HiddenSection, "h_tables", 2)], result.Notes);
    }

    [Fact]
    public void A_section_whose_rows_are_all_dropped_is_left_out()
    {
        var copy = new CopyResult([LevelObject(new ParsedSection("ranges_tables", "start", [Row(("end", "l2"))], 0))], []);

        var result = ObjectCopy.RetargetReferences(copy, RetargetGraph, Renames, StagesOfOldChain);

        Assert.Empty(result.Objects[0].Sections);
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "ranges_tables", 1), Assert.Single(result.Notes));
    }

    [Fact]
    public void A_field_of_a_table_the_schema_does_not_know_stays()
    {
        var copy = new CopyResult([LevelObject(new ParsedSection("unknown_tables", "x", [Row(("end", "l2"), ("start", "old_l"))], 0))], []);

        var result = ObjectCopy.RetargetReferences(copy, RetargetGraph, Renames, StagesOfOldChain);

        Assert.Equal([("end", "l2"), ("start", "old_l")], Fields(Assert.Single(Assert.Single(result.Objects[0].Sections).Rows)));
        Assert.Empty(result.Notes);
    }

    // ---- a junction by shape whose key the copy does not change (spec 2026-12-23, 5.1) ----

    private static readonly ReferenceGraph PayloadGraph = ReferenceGraph.Build(TestSchema.Build(
        ("traits_tables", 1, [TestSchema.Field("key", key: true)]),
        ("trait_levels_tables", 1,
        [
            TestSchema.Field("key", key: true),
            TestSchema.Field("trait", reference: ("traits_tables", "key")),
            TestSchema.Field("rank", FieldType.I32),
        ]),
        ("level_effects_tables", 1,
        [
            TestSchema.Field("level", key: true, reference: ("trait_levels_tables", "key")),
            TestSchema.Field("effect", key: true),
        ]),
        ("level_payloads_tables", 1,
        [
            TestSchema.Field("id", FieldType.I64, key: true),
            TestSchema.Field("level", reference: ("trait_levels_tables", "key")),
            TestSchema.Field("removal", FieldType.Boolean),
            TestSchema.Field("payload", reference: ("payloads_tables", "key")),
        ]),
        ("payloads_tables", 1, [TestSchema.Field("key", key: true)])), GameTableVersions.Empty);

    private static ObjectRow PayloadRow(string id, string level) => new(
        [
            Val("id", id, FieldType.I64, key: true),
            Val("level", level, refTable: "trait_levels_tables"),
            Val("removal", "false", FieldType.Boolean),
            Val("payload", "p1", refTable: "payloads_tables"),
        ],
        From(Vanilla), Id("level_payloads_tables", id), null);

    private static ObjectView LevelWithPayload(string key)
    {
        var level = StageView(key);
        return level with { Sections = [.. level.Sections, Section("level_payloads_tables", "level", true, PayloadRow("7", key))] };
    }

    [Fact]
    public void A_junction_row_with_an_integer_key_of_its_own_is_reported_not_copied()
    {
        var result = ObjectCopy.Rename(LevelWithPayload("l1"), Id("trait_levels_tables", "l9"), _ => throw new InvalidOperationException("unexpected build"),
            _ => null, PayloadGraph, NoIntegerKey);

        Assert.Equal(["level_effects_tables"], Assert.Single(result.Objects).Sections.Select(s => s.SourceTable).ToArray());
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "level_payloads_tables", 1), Assert.Single(result.Notes));
        var changes = ObjectCopy.Changes(result, Order, _ => null, PayloadGraph, null);
        Assert.Empty(ObjectCopy.TakenKeys(changes, PayloadGraph, (table, _) => table == "level_payloads_tables"));
    }

    [Fact]
    public void A_junction_marked_copy_owned_is_copied_with_a_new_integer_key()
    {
        var asked = new List<(string Table, string Field)>();
        var category = new CategoryDefinition("trait_levels_tables", "cat",
            [new SectionRule("level_payloads_tables", null, null, SectionMode.List, null, false, CopyOwned: true)], []);

        var result = ObjectCopy.Rename(LevelWithPayload("l1"), Id("trait_levels_tables", "l9"), _ => throw new InvalidOperationException("unexpected build"),
            _ => category, PayloadGraph,
            (table, field) =>
            {
                asked.Add((table, field));
                return "1000000001";
            });

        var section = Assert.Single(Assert.Single(result.Objects).Sections, s => s.SourceTable == "level_payloads_tables");
        Assert.Equal([("id", "1000000001"), ("removal", "false"), ("payload", "p1")], Fields(Assert.Single(section.Rows)));
        Assert.Equal([("level_payloads_tables", "id")], asked);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void Copying_a_trait_leaves_the_payload_rows_of_its_levels_to_a_note()
    {
        var result = ObjectCopy.Rename(TraitView("t1_1", "t1_2"), Id("traits_tables", "t9"), id => LevelWithPayload(id.KeyValues[0]), _ => null, PayloadGraph,
            NoIntegerKey);

        Assert.Equal(["t9", "t9_1", "t9_2"], result.Objects.Select(o => o.Id.KeyValues[0]).ToArray());
        Assert.DoesNotContain(result.Objects.SelectMany(o => o.Sections), s => s.SourceTable == "level_payloads_tables");
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "level_payloads_tables", 2), Assert.Single(result.Notes));
    }

    [Fact]
    public void A_junction_row_whose_key_holds_the_key_of_the_object_is_copied_with_the_new_key()
    {
        ObjectRow UpgradeTo(string to) => new(
            [Val("from", "b1", refTable: Root, refColumn: "level_name"), Val("to", to, key: true, refTable: Root, refColumn: "level_name")],
            From(Vanilla), null, null);

        var result = Rename(Source([Section("upgrades_tables", "from", true, UpgradeTo("b1"), UpgradeTo("t1"))]));

        var row = Assert.Single(Assert.Single(Assert.Single(result.Objects).Sections).Rows);
        Assert.Equal([("to", "b9")], Fields(row));
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "upgrades_tables", 1), Assert.Single(result.Notes));
    }

    [Fact]
    public void A_junction_row_keyed_by_its_other_reference_is_never_renamed()
    {
        // The key starts with the key of the object and "_", but it names a row of another table.
        var row = new ObjectRow(
            [Val("from", "b1", refTable: Root, refColumn: "level_name"), Val("to", "b1_guard", key: true, refTable: Root, refColumn: "level_name")],
            From(Vanilla), Id("upgrades_tables", "b1_guard"), null);

        var result = Rename(Source([Section("upgrades_tables", "from", true, row)]));

        Assert.Empty(Assert.Single(result.Objects).Sections);
        Assert.Equal(new CopyNote(CopyNoteKind.ForeignKeyRows, "upgrades_tables", 1), Assert.Single(result.Notes));
    }

    [Fact]
    public void A_junction_row_whose_key_holds_one_part_of_a_composite_key_of_the_object_is_copied()
    {
        var oldId = new ObjectId("variants_tables", ["c1", "v1"]);
        var root = new ObjectRow([Val("culture", "c1", key: true), Val("variant", "v1", key: true), Val("icon", "i")], From(Vanilla), oldId, null);
        var link = new ObjectRow([Val("owner", "c1", refTable: "variants_tables", refColumn: "culture"), Val("variant", "v1", key: true)], From(Vanilla), null, null);
        var source = new ObjectView(oldId, root, [], [Section("links_tables", "owner", true, link)], [], Order, ["variants_tables"]);

        var result = ObjectCopy.Rename(source, new ObjectId("variants_tables", ["c9", "v9"]), _ => throw new InvalidOperationException("unexpected build"),
            _ => null, Graph, NoIntegerKey);

        Assert.Equal([("variant", "v9")], Fields(Assert.Single(Assert.Single(Assert.Single(result.Objects).Sections).Rows)));
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void A_junction_row_keyed_by_a_text_with_the_prefix_of_the_object_is_a_sub_object()
    {
        var perkId = Id("perks_tables", "b1_x");
        var perk = new ObjectRow(
            [
                Val("building", "b1", refTable: Root, refColumn: "level_name"),
                Val("perk", "p1", refTable: "perk_defs_tables"),
                Val("scope", "b1_x", key: true),
                Val("rank", "1", FieldType.I32),
            ],
            From(Vanilla), perkId, null);

        var result = Rename(Source([Section("perks_tables", "building", true, perk)]),
            build: id => id.Equals(perkId) ? new ObjectView(perkId, perk, [], [], [], Order, ["perks_tables"]) : throw new InvalidOperationException("unexpected build of " + id));

        Assert.Equal(2, result.Objects.Count);
        Assert.Empty(result.Objects[0].Sections);
        Assert.Equal(Id("perks_tables", "b9_x"), result.Objects[1].Id);
        Assert.Equal("b9", result.Objects[1].Root.Single(f => f.Name == "building").Text);
        Assert.Empty(result.Notes);
    }
}
