using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

/// <summary>The suggestions for the parent field of a passed-through section: a trait with levels, and effects that point at a level.</summary>
public class ThroughSuggestionsTests
{
    private const string Root = "traits_tables", LevelTable = "trait_levels_tables", EffectTable = "level_effects_tables";

    private static readonly ReferenceGraph Graph = ReferenceGraph.Build(Build(
        (Root, 1, [Field("key", key: true), Field("icon")]),
        (LevelTable, 1, [Field("key", key: true), Field("trait", reference: ("traits", "key")), Field("rank", FieldType.I32)]),
        (EffectTable, 1, [Field("level", key: true, reference: ("trait_levels", "key")), Field("effect", key: true, reference: ("effects", "effect"))]),
        ("effects_tables", 1, [Field("effect", key: true)])), GameTableVersions.Empty);

    private static readonly CategoryDefinition Category = new(Root, "cat",
    [
        new SectionRule(LevelTable, null, null, SectionMode.List, null, false, CopyOwned: true),
        new SectionRule(EffectTable, "level", null, SectionMode.List, null, false) { Through = new ThroughRule(LevelTable, null) },
    ], []);

    private static readonly SectionKey Effects = new(EffectTable, "level");

    private static readonly TableSource Source = Vanilla("db.pack");

    private static FieldValue Value(string name, string text, FieldType type = FieldType.StringU8, bool key = false,
        (string Table, string Column)? reference = null, ObjectId? target = null) =>
        new(name, type, text, reference is { } r ? new TableReference(r.Table, r.Column) : null,
            target is null ? ReferenceResolution.None : ReferenceResolution.Found, target, null, key);

    private static ObjectRow Row(ObjectId id, params FieldValue[] fields) => new(fields, new RowProvenance(Source, [], false, false), id, null);

    /// <summary>Trait t1 with the given levels, each with one effect.</summary>
    private static ObjectView View(params string[] levels)
    {
        var id = new ObjectId(Root, ["t1"]);
        var root = Row(id, Value("key", "t1", key: true), Value("icon", "ic"));
        var levelRows = levels.Select(level => Row(new ObjectId(LevelTable, [level]),
            Value("key", level, key: true),
            Value("trait", "t1", reference: ("traits", "key"), target: id),
            Value("rank", "1", FieldType.I32))).ToList();
        var effectRows = levels.Select(level => Row(new ObjectId(EffectTable, [level, "e_a"]),
            Value("level", level, key: true, reference: ("trait_levels", "key"), target: new ObjectId(LevelTable, [level])),
            Value("effect", "e_a", key: true, reference: ("effects", "effect")))).ToList();
        List<ObjectSection> sections = levels.Length == 0
            ? []
            :
            [
                new ObjectSection(LevelTable, "trait", false, levelRows),
                new ObjectSection(EffectTable, "level", false, effectRows) { Through = new SectionParent(LevelTable, "trait") },
            ];
        return new ObjectView(id, root, [], sections, [], Order(Source), [Root]);
    }

    private static string Render(ObjectView view) => ObjectText.RenderBlock(view, Category).Text;

    private static Suggestions? Suggest(string text, ObjectView view, SectionKey? section = null, string field = "level") =>
        ThroughSuggestions.ForParentField(Category, Graph, section ?? Effects, field, text, view);

    private static IEnumerable<string> Texts(Suggestions? suggestions) => Assert.IsType<Suggestions>(suggestions).Items.Select(i => i.Text);

    [Fact]
    public void The_parent_field_offers_the_levels_of_the_text_in_text_order()
    {
        // The view holds the levels in another order than the text.
        var view = View("t1_1", "t1_2");
        var text = Render(View("t1_2", "t1_1"));

        var suggestions = Suggest(text, view);

        Assert.NotNull(suggestions);
        Assert.Equal(SuggestionKind.Reference, suggestions.Kind);
        Assert.Equal([new Suggestion("t1_2", null, null), new Suggestion("t1_1", null, null)], suggestions.Items);
    }

    [Fact]
    public void The_names_of_table_and_field_ignore_case()
    {
        var view = View("t1_1");

        var suggestions = Suggest(Render(view), view, new SectionKey(EffectTable.ToUpperInvariant(), "LEVEL"), "Level");

        Assert.Equal(["t1_1"], Texts(suggestions));
    }

    [Fact]
    public void A_level_typed_into_the_text_is_offered()
    {
        var view = View("t1_1");
        var lines = Render(view).Split('\n').ToList();
        lines.InsertRange(lines.IndexOf("  key = t1_1"), ["  key = t1_9", "    rank = 2"]);

        Assert.Equal(["t1_9", "t1_1"], Texts(Suggest(string.Join('\n', lines), view)));
    }

    [Fact]
    public void A_level_removed_from_the_text_is_not()
    {
        var view = View("t1_1", "t1_2");
        var text = Render(View("t1_1"));

        Assert.Equal(["t1_1"], Texts(Suggest(text, view)));
    }

    [Fact]
    public void Another_field_of_the_section_gives_null()
    {
        var view = View("t1_1");

        Assert.Null(Suggest(Render(view), view, field: "effect"));
    }

    [Fact]
    public void A_field_of_an_ordinary_section_gives_null()
    {
        var view = View("t1_1");

        Assert.Null(Suggest(Render(view), view, new SectionKey(LevelTable, "trait"), "trait"));
        // Also when the field has the name of the parent field.
        Assert.Null(Suggest(Render(view), view, new SectionKey(LevelTable, "trait")));
    }

    [Fact]
    public void Without_a_section_or_a_category_gives_null()
    {
        var view = View("t1_1");
        var text = Render(view);

        Assert.Null(ThroughSuggestions.ForParentField(Category, Graph, null, "level", text, view));
        Assert.Null(ThroughSuggestions.ForParentField(null, Graph, Effects, "level", text, view));
    }

    [Fact]
    public void Without_a_parent_row_the_list_is_empty()
    {
        var view = View();

        var suggestions = Suggest(Render(view) + "\n\nlevel_effects\n  ", view);

        Assert.NotNull(suggestions);
        Assert.Equal(SuggestionKind.Reference, suggestions.Kind);
        Assert.Empty(suggestions.Items);
    }

    [Fact]
    public void A_text_with_errors_still_gives_the_levels()
    {
        var view = View("t1_1", "t1_2");
        var lines = Render(view).Split('\n').ToList();
        lines.Insert(lines.IndexOf("  key = t1_2"), "  ???");
        lines.AddRange([string.Empty, "nonsense_table"]);
        var text = string.Join('\n', lines);

        Assert.True(ObjectTextParser.Parse(text, view, Category, Graph).HasErrors);
        Assert.Equal(["t1_1", "t1_2"], Texts(Suggest(text, view)));
    }
}
