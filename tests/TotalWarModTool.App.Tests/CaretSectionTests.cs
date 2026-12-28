using ICSharpCode.AvalonEdit.Document;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.App.Tests;

public class CaretSectionTests
{
    private const string Root = "building_levels_tables";
    private static readonly TableSource Vanilla = new(SourceKind.Vanilla, "db.pack", "db.pack");
    private static readonly LoadOrder Order = new([Vanilla], null, []);
    private static readonly SectionKey Effects = new("effects_tables", "building");

    private static FieldDefinition Field(string name, bool key = false, string? reference = null) =>
        new(name, FieldType.StringU8, nameof(FieldType.StringU8), key, reference is null ? null : new TableReference(reference, "level_name"));

    // The mini game of the block tests of the objects library: effects point at the root once, upgrades twice (from and to).
    private static readonly ReferenceGraph Graph = ReferenceGraph.Build(new GameSchema(new Dictionary<string, IReadOnlyList<TableDefinition>>
    {
        [Root] = [new TableDefinition(0, [Field("level_name", key: true), Field("create_cost")])],
        ["effects_tables"] = [new TableDefinition(0, [Field("building", reference: "building_levels"), Field("effect", key: true), Field("scope"), Field("value")])],
        ["upgrades_tables"] = [new TableDefinition(0, [Field("from", reference: "building_levels"), Field("to", reference: "building_levels")])],
    }), GameTableVersions.Empty);

    // A second mini game with a passed-through section: levels point at the trait, effects point at a level instead of at the trait.
    internal const string Traits = "traits_tables", Levels = "trait_levels_tables", LevelEffects = "level_effects_tables";
    private static readonly SectionKey PassedThrough = new(LevelEffects, "level");

    private static FieldDefinition Text(string name, bool key = false, string? table = null) =>
        new(name, FieldType.StringU8, nameof(FieldType.StringU8), key, table is null ? null : new TableReference(table, "key"));

    internal static readonly ReferenceGraph ThroughGraph = ReferenceGraph.Build(new GameSchema(new Dictionary<string, IReadOnlyList<TableDefinition>>
    {
        [Traits] = [new TableDefinition(0, [Text("key", key: true), Text("icon")])],
        [Levels] = [new TableDefinition(0, [Text("key", key: true), Text("trait", table: "traits")])],
        [LevelEffects] = [new TableDefinition(0, [Text("level", key: true, table: "trait_levels"), Text("effect", key: true), Text("value")])],
    }), GameTableVersions.Empty);

    internal static readonly CategoryDefinition ThroughCategory = new(Traits, "cat",
    [
        new SectionRule(Levels, null, null, SectionMode.List, null, false, CopyOwned: true),
        new SectionRule(LevelEffects, "level", null, SectionMode.List, null, false, Candidates: new CandidateRule("effect", null, null, null, null, []))
        {
            Through = new ThroughRule(Levels, null),
        },
    ], []);

    internal static ObjectView TraitView()
    {
        var root = new ObjectRow([Val("key", "t1", key: true), Val("icon", "ic")], From(), Id(Traits, "t1"), null);
        var level = new ObjectRow([Val("key", "l1", key: true), Val("trait", "t1")], From(), Id(Levels, "l1"), null);
        var effect = new ObjectRow([Val("level", "l1", key: true), Val("effect", "e1", key: true), Val("value", "8")], From(),
            new ObjectId(LevelEffects, ["l1", "e1"]), null);
        var effects = new ObjectSection(LevelEffects, "level", false, [effect]) { Through = new SectionParent(Levels, "trait") };
        return new ObjectView(Id(Traits, "t1"), root, [], [new ObjectSection(Levels, "trait", false, [level]), effects], [], Order, [Traits]);
    }

    private static CaretPosition ResolveTrait(TextDocument document, int line, BlockLineMap? map = null) =>
        CaretSection.Resolve(document, line, map, TraitView(), ThroughGraph, ThroughCategory);

    private static ObjectId Id(string table, string key) => new(table, [key]);

    private static FieldValue Val(string name, string text, bool key = false) =>
        new(name, FieldType.StringU8, text, null, ReferenceResolution.None, null, null, key);

    private static RowProvenance From() => new(Vanilla, [], false, false);

    private static ObjectRow RootRow() => new([Val("level_name", "b1", key: true), Val("create_cost", "100")], From(), Id(Root, "b1"), null);

    private static ObjectRow EffectRow(string effect) =>
        new([Val("building", "b1"), Val("effect", effect, key: true), Val("scope", "province"), Val("value", "10")], From(), Id("effects_tables", effect), null);

    private static ObjectRow UpgradeRow(string to)
    {
        var other = Val("to", to);
        return new ObjectRow([Val("from", "b1"), other], From(), null, other);
    }

    private static ObjectSection EffectsSection() => new("effects_tables", "building", false, [EffectRow("e1"), EffectRow("e2")]);

    private static ObjectSection UpgradesSection() => new("upgrades_tables", "from", true, [UpgradeRow("t1")]);

    private static ObjectView View(params ObjectSection[] sections) => new(Id(Root, "b1"), RootRow(), [], sections, [], Order, [Root]);

    // The rendered block in a document, with its map.
    private static (TextDocument Document, BlockLineMap Map, ObjectView View) Create(ObjectView view)
    {
        var block = ObjectText.RenderBlock(view, null);
        var document = new TextDocument(block.Text);
        return (document, BlockLineMap.Create(document, block), view);
    }

    private static int LineOf(TextDocument document, string text, int after = 0) =>
        document.Lines.First(line => line.LineNumber > after && document.GetText(line) == text).LineNumber;

    private static CaretPosition Resolve((TextDocument Document, BlockLineMap Map, ObjectView View) setup, int line) =>
        CaretSection.Resolve(setup.Document, line, setup.Map, setup.View, Graph, null);

    [Fact]
    public void A_row_line_gives_the_section_of_the_row()
    {
        var setup = Create(View(EffectsSection(), UpgradesSection()));
        var row = LineOf(setup.Document, "  effect = e1");

        Assert.Equal(new CaretPosition(row, Effects, false), Resolve(setup, row));
        Assert.Equal(new CaretPosition(row + 1, Effects, false), Resolve(setup, row + 1));
        Assert.Equal(new SectionKey("upgrades_tables", "from"), Resolve(setup, LineOf(setup.Document, "  t1")).Section);
    }

    [Fact]
    public void The_section_head_gives_the_section_and_says_so()
    {
        var setup = Create(View(EffectsSection(), UpgradesSection()));
        var head = LineOf(setup.Document, "effects");

        Assert.Equal(new CaretPosition(head, Effects, true), Resolve(setup, head));
    }

    [Fact]
    public void The_head_the_root_fields_and_the_blank_line_before_a_section_give_no_section()
    {
        var setup = Create(View(EffectsSection(), UpgradesSection()));
        var head = LineOf(setup.Document, "effects");

        Assert.Equal(new CaretPosition(1, null, false), Resolve(setup, 1));
        Assert.Null(Resolve(setup, LineOf(setup.Document, "  level_name = b1")).Section);
        Assert.Equal(string.Empty, setup.Document.GetText(setup.Document.GetLineByNumber(head - 1)));
        Assert.Null(Resolve(setup, head - 1).Section);
    }

    [Fact]
    public void The_blank_line_between_two_rows_belongs_to_their_section()
    {
        var setup = Create(View(EffectsSection()));
        var second = LineOf(setup.Document, "  effect = e2");

        Assert.Equal(string.Empty, setup.Document.GetText(setup.Document.GetLineByNumber(second - 1)));
        Assert.Equal(new CaretPosition(second - 1, Effects, false), Resolve(setup, second - 1));
    }

    [Fact]
    public void An_edited_row_line_still_belongs_to_its_section_also_without_a_map()
    {
        var setup = Create(View(EffectsSection(), UpgradesSection()));
        var row = setup.Document.GetLineByNumber(LineOf(setup.Document, "  effect = e1"));
        setup.Document.Replace(row.Offset, row.Length, "  effect = e9");

        Assert.Equal(new CaretPosition(row.LineNumber, Effects, false), Resolve(setup, row.LineNumber));
        Assert.Equal(Effects, CaretSection.Resolve(setup.Document, row.LineNumber + 1, null, setup.View, Graph, null).Section);
    }

    [Fact]
    public void A_freshly_typed_section_head_is_resolved_through_the_graph()
    {
        var setup = Create(View(UpgradesSection()));
        setup.Document.Insert(setup.Document.TextLength, "\n\neffects\n  ");
        var head = setup.Document.LineCount - 1;

        Assert.Equal(new CaretPosition(head + 1, Effects, false), Resolve(setup, head + 1));
        Assert.Equal(new CaretPosition(head, Effects, true), Resolve(setup, head));
    }

    [Fact]
    public void A_typed_head_of_a_table_with_two_references_takes_the_field_of_the_filled_section()
    {
        var setup = Create(View(EffectsSection(), UpgradesSection()));
        setup.Document.Insert(setup.Document.TextLength, "\n\nupgrades\n  ");

        Assert.Equal(new SectionKey("upgrades_tables", "from"), Resolve(setup, setup.Document.LineCount).Section);
    }

    [Fact]
    public void A_typed_head_of_a_table_with_two_references_and_no_hint_gives_no_section_unless_it_names_the_field()
    {
        var setup = Create(View(EffectsSection()));
        setup.Document.Insert(setup.Document.TextLength, "\n\nupgrades\n  ");
        Assert.Null(Resolve(setup, setup.Document.LineCount).Section);

        setup.Document.Insert(setup.Document.TextLength, "\n\nupgrades.to\n  ");
        Assert.Equal(new SectionKey("upgrades_tables", "to"), Resolve(setup, setup.Document.LineCount).Section);
    }

    [Fact]
    public void An_unknown_head_or_a_missing_graph_gives_no_section_for_typed_lines_only()
    {
        var setup = Create(View(EffectsSection()));
        var row = LineOf(setup.Document, "  effect = e1");
        setup.Document.Insert(setup.Document.TextLength, "\n\nnothing_here\n  ");
        Assert.Null(Resolve(setup, setup.Document.LineCount).Section);

        setup.Document.Insert(setup.Document.TextLength, "\n\neffects\n  ");
        Assert.Null(CaretSection.Resolve(setup.Document, setup.Document.LineCount, setup.Map, setup.View, null, null).Section);
        Assert.Equal(Effects, CaretSection.Resolve(setup.Document, row, setup.Map, setup.View, null, null).Section);
    }

    [Fact]
    public void A_line_outside_the_document_gives_no_section()
    {
        var setup = Create(View(EffectsSection()));

        Assert.Null(Resolve(setup, 0).Section);
        Assert.Null(Resolve(setup, setup.Document.LineCount + 1).Section);
    }

    [Fact]
    public void A_typed_line_below_the_head_of_a_passed_through_section_belongs_to_it()
    {
        var block = ObjectText.RenderBlock(TraitView(), ThroughCategory);
        var document = new TextDocument(block.Text);
        var map = BlockLineMap.Create(document, block);
        // The effect section is the last one of the block: the new line stands below its last effect line.
        document.Insert(document.TextLength, "\n  ");

        Assert.Equal(new CaretPosition(document.LineCount, PassedThrough, false), ResolveTrait(document, document.LineCount, map));
    }

    [Fact]
    public void An_appended_head_of_a_passed_through_section_is_found()
    {
        var document = new TextDocument("traits t1\n  icon = ic\n\nlevel_effects\n  ");

        Assert.Equal(new CaretPosition(5, PassedThrough, false), ResolveTrait(document, 5));
        Assert.Equal(new CaretPosition(4, PassedThrough, true), ResolveTrait(document, 4));
    }

    [Fact]
    public void A_head_that_names_the_parent_field_is_found()
    {
        var document = new TextDocument("traits t1\n\nlevel_effects.level\n  ");

        Assert.Equal(PassedThrough, ResolveTrait(document, document.LineCount).Section);
    }

    [Fact]
    public void A_head_that_names_another_field_is_not()
    {
        var document = new TextDocument("traits t1\n\nlevel_effects.effect\n  ");

        Assert.Null(ResolveTrait(document, document.LineCount).Section);
    }

    [Fact]
    public void Without_the_category_the_head_resolves_to_nothing()
    {
        var document = new TextDocument("traits t1\n\nlevel_effects\n  ");

        Assert.Null(CaretSection.Resolve(document, document.LineCount, null, TraitView(), ThroughGraph, null).Section);
    }

    [Fact]
    public void A_table_that_points_at_the_root_is_read_as_before()
    {
        var document = new TextDocument("traits t1\n\ntrait_levels\n  ");

        Assert.Equal(new SectionKey(Levels, "trait"), ResolveTrait(document, document.LineCount).Section);
    }
}
