using ICSharpCode.AvalonEdit.Document;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.App.Tests;

public class CaretFieldTests
{
    private const string Root = "building_levels_tables";
    private static readonly TableSource Vanilla = new(SourceKind.Vanilla, "db.pack", "db.pack");
    internal static readonly SectionKey Effects = new("effects_tables", "building");
    internal static readonly SectionKey Units = new("units_tables", "building");
    internal static readonly SectionKey Allowed = new("units_allowed_tables", "building");
    private static readonly SectionKey Upgrades = new("upgrades_tables", "from");
    private static readonly SectionKey Names = new("names_tables", "building");

    private static FieldDefinition Field(string name, bool key = false, string? reference = null, FieldType type = FieldType.StringU8) =>
        new(name, type, type.ToString(), key, reference is null ? null : new TableReference(reference, "level_name"));

    // effects: one reference, four fields (no junction); units: sentence rows over the field "unit", a rendered row is the head alone;
    // units_allowed: the same sentence over the fields of the game's building_units_allowed_tables, a rendered row has field lines (XP,
    // conditions, enabled); upgrades: two references (a junction); names: one reference and a plain field, no rule.
    internal static readonly ReferenceGraph Graph = ReferenceGraph.Build(new GameSchema(new Dictionary<string, IReadOnlyList<TableDefinition>>
    {
        [Root] = [new TableDefinition(0, [Field("level_name", key: true), Field("create_cost")])],
        ["effects_tables"] = [new TableDefinition(0, [Field("building", reference: "building_levels"), Field("effect", key: true), Field("effect_scope"), Field("value")])],
        ["units_tables"] = [new TableDefinition(0, [Field("building", reference: "building_levels"), Field("unit")])],
        ["units_allowed_tables"] = [new TableDefinition(0,
        [
            Field("building", reference: "building_levels"), Field("unit"), Field("XP", type: FieldType.I32), Field("key", key: true, type: FieldType.I32),
            Field("conditions", type: FieldType.I32), Field("faction", type: FieldType.OptionalStringU8), Field("enabled", type: FieldType.Boolean),
        ])],
        ["upgrades_tables"] = [new TableDefinition(0, [Field("from", reference: "building_levels"), Field("to", reference: "building_levels")])],
        ["names_tables"] = [new TableDefinition(0, [Field("building", reference: "building_levels"), Field("name"), Field("note"), Field("extra"), Field("more")])],
    }), GameTableVersions.Empty);

    internal static readonly CategoryDefinition Category = new(Root, "cat",
    [
        new SectionRule("effects_tables", null, null, SectionMode.List, null, false, Candidates: new CandidateRule("effect", null, null, null, null, [])),
        new SectionRule("units_tables", null, null, SectionMode.Sentence, "allows {unit}", false, Candidates: new CandidateRule("unit", null, null, null, null, [])),
        new SectionRule("units_allowed_tables", null, null, SectionMode.Sentence, "allows {unit}", false,
            Candidates: new CandidateRule("unit", null, null, null, null, [])),
    ], []);

    internal static readonly ObjectView View = new(new ObjectId(Root, ["b1"]), null, [], [], [], new LoadOrder([Vanilla], null, []), [Root]);

    private static CaretField? Resolve(string line, int column, SectionKey? section, bool onHead = false, int number = 5) =>
        CaretFieldResolver.Resolve(line, column, new CaretPosition(number, section, onHead), View, Category, Graph);

    [Fact]
    public void A_root_field_gives_its_value_and_its_name()
    {
        var value = Resolve("  create_cost = 100", 17, null);
        var name = Resolve("  create_cost = 100", 5, null);

        Assert.Equal(new CaretField(CaretFieldKind.Value, Root, 1, "create_cost", 16, 3, null), value);
        Assert.Equal(new CaretField(CaretFieldKind.Name, Root, 1, "create_cost", 2, 11, null), name);
        Assert.Null(Resolve("  create_cost = 100", 13, null));
        Assert.Null(Resolve("  unknown = 100", 5, null));
    }

    [Fact]
    public void The_head_line_and_a_section_head_have_no_field()
    {
        Assert.Null(Resolve("building_levels b1", 3, null, number: 1));
        Assert.Null(Resolve("effects", 3, Effects, onHead: true));
    }

    [Fact]
    public void A_list_head_gives_the_value_of_the_second_field()
    {
        var field = Resolve("  effect = a  effect_scope = province", 30, Effects);

        Assert.Equal(new CaretField(CaretFieldKind.Value, "effects_tables", 2, "effect_scope", 29, 8, Effects), field);
    }

    [Fact]
    public void A_list_head_gives_the_name_of_the_second_field()
    {
        var field = Resolve("  effect = a  effect_scope = province", 16, Effects);

        Assert.Equal(new CaretField(CaretFieldKind.Name, "effects_tables", 2, "effect_scope", 14, 12, Effects), field);
    }

    [Fact]
    public void A_field_line_under_a_sentence_row_is_read_as_a_list_line()
    {
        var value = Resolve("    unit = wh_x", 11, Units);
        var name = Resolve("    unit = wh_x", 5, Units);

        Assert.Equal(new CaretField(CaretFieldKind.Value, "units_tables", 1, "unit", 11, 4, Units), value);
        Assert.Equal(new CaretField(CaretFieldKind.Name, "units_tables", 1, "unit", 4, 4, Units), name);
    }

    [Fact]
    public void A_sentence_row_gives_the_value_of_its_placeholder_field()
    {
        var field = Resolve("  allows wh_m", 11, Units);

        Assert.Equal(new CaretField(CaretFieldKind.Value, "units_tables", 1, "unit", 9, 4, Units), field);
    }

    [Fact]
    public void A_sentence_row_that_does_not_fit_is_a_new_row_of_the_candidate_field()
    {
        var field = Resolve("  all", 4, Units);

        Assert.Equal(new CaretField(CaretFieldKind.NewRow, "units_tables", 1, "unit", 2, 3, Units), field);
    }

    [Fact]
    public void A_complete_sentence_row_with_the_caret_on_its_fixed_text_gives_nothing()
    {
        Assert.Null(Resolve("  allows wh_main_emp_inf_swordsmen", 4, Units));
    }

    [Fact]
    public void An_empty_line_in_a_section_with_candidates_is_a_new_row()
    {
        var field = Resolve("  ", 2, Effects);

        Assert.Equal(new CaretField(CaretFieldKind.NewRow, "effects_tables", 1, "effect", 2, 0, Effects), field);
    }

    [Fact]
    public void An_empty_line_in_a_junction_without_a_rule_is_a_new_row_of_the_other_end()
    {
        var field = Resolve("", 0, Upgrades);

        Assert.Equal(new CaretField(CaretFieldKind.NewRow, "upgrades_tables", 1, "to", 0, 0, Upgrades), field);
    }

    [Fact]
    public void An_empty_line_without_candidates_and_without_a_junction_has_no_field()
    {
        Assert.Null(Resolve("  ", 2, Names));
        Assert.Null(Resolve("  ", 2, new SectionKey("unknown_tables", "building")));
    }

    // Enter behind a field line gives the new line the indent of the field line (4): typing there is a new row too.
    [Fact]
    public void A_text_that_is_no_field_is_a_new_row_at_any_indent()
    {
        Assert.Equal(CaretFieldKind.NewRow, Resolve("  eff", 3, Effects)?.Kind);
        Assert.Equal(new CaretField(CaretFieldKind.NewRow, "effects_tables", 1, "effect", 4, 3, Effects), Resolve("    Ein", 7, Effects));
        Assert.Equal(new CaretField(CaretFieldKind.NewRow, "units_tables", 1, "unit", 4, 3, Units), Resolve("    all", 6, Units));
    }

    // On a field line the user types the name of a field ("    val" on the way to "value = "): that is no new row.
    [Fact]
    public void The_start_of_a_field_name_on_a_field_line_is_no_new_row()
    {
        Assert.Null(Resolve("    val", 7, Effects));
        Assert.Null(Resolve("    EFFECT_S", 12, Effects));
        Assert.Null(Resolve("    uni", 7, Units));

        // At row indent it still is a new row; a text that starts no field name is one at any indent.
        Assert.Equal(CaretFieldKind.NewRow, Resolve("  val", 5, Effects)?.Kind);
        Assert.Equal(CaretFieldKind.NewRow, Resolve("    Ein", 7, Effects)?.Kind);
        Assert.Equal(CaretFieldKind.NewRow, Resolve("    all", 6, Units)?.Kind);
        Assert.Equal(CaretFieldKind.NewRow, Resolve("    ", 4, Effects)?.Kind);
    }

    [Fact]
    public void A_complete_sentence_row_is_no_new_row_at_any_indent()
    {
        Assert.Null(Resolve("    allows wh_main_emp_inf_swordsmen", 6, Units));
    }

    // Enter behind a field line leaves 4 spaces, and the user starts a row there (acceptance A3): the line reads as the sentence like a row line.
    [Fact]
    public void A_sentence_line_deeper_than_a_row_line_gives_the_value_of_its_placeholder_field()
    {
        var expected = new CaretField(CaretFieldKind.Value, "units_tables", 1, "unit", 11, 3, Units);

        Assert.Equal(expected, Resolve("    allows wh2", 14, Units));
        Assert.Equal(expected, Resolve("    allows wh2", 12, Units));
        Assert.Equal(expected with { Length = 0 }, Resolve("    allows ", 11, Units));
    }

    [Fact]
    public void A_new_line_of_a_passed_through_section_is_a_new_row_of_its_candidate_field()
    {
        var view = CaretSectionTests.TraitView();
        var graph = CaretSectionTests.ThroughGraph;
        var category = CaretSectionTests.ThroughCategory;
        var document = new TextDocument("traits t1\n\nlevel_effects\n  ");
        var caret = CaretSection.Resolve(document, 4, null, view, graph, category);

        var field = CaretFieldResolver.Resolve("  ", 2, caret, view, category, graph);

        Assert.Equal(new CaretField(CaretFieldKind.NewRow, CaretSectionTests.LevelEffects, 1, "effect", 2, 0,
            new SectionKey(CaretSectionTests.LevelEffects, "level")), field);
    }

    // The value field of a line of a document whose first line is the object head; line is 1-based.
    private static CaretField? ValueAt(string[] lines, int line, int column, SectionKey? section, bool onHead = false) =>
        CaretValue.At(lines[line - 1], column, new CaretPosition(line, section, onHead), number => number <= lines.Length ? lines[number - 1] : null,
            View, Category, Graph);

    [Fact]
    public void The_value_of_a_field_line_is_a_value_field()
    {
        var root = ValueAt(["building_levels b1", "  create_cost = 100"], 2, 19, null);
        var row = ValueAt(["building_levels b1", "effects", "  effect = a", "    value = 5"], 4, 13, Effects);

        Assert.Equal(new CaretField(CaretFieldKind.Value, Root, 1, "create_cost", 16, 3, null), root);
        Assert.Equal(new CaretField(CaretFieldKind.Value, "effects_tables", 3, "value", 12, 1, Effects), row);
    }

    [Fact]
    public void A_placeholder_of_a_sentence_row_with_field_lines_is_a_value_field()
    {
        var field = ValueAt(["building_levels b1", "units_allowed", "  allows wh_m", "    XP = 0"], 3, 13, Allowed);

        Assert.Equal(new CaretField(CaretFieldKind.Value, "units_allowed_tables", 1, "unit", 9, 4, Allowed), field);
    }

    [Fact]
    public void An_empty_line_a_field_name_and_the_head_line_are_no_value_field()
    {
        string[] lines = ["building_levels b1", "effects", "  ", "  effect = a", "    value = 5"];

        Assert.Null(ValueAt(lines, 3, 2, Effects));
        Assert.Null(ValueAt(lines, 5, 6, Effects));
        Assert.Null(ValueAt(lines, 1, 3, null));
        Assert.Null(ValueAt(lines, 2, 3, Effects, onHead: true));
    }

    [Fact]
    public void The_candidate_value_on_a_row_head_without_field_lines_is_no_value_field()
    {
        string[] head = ["building_levels b1", "effects", "  effect = a  effect_scope = province"];
        string[] withFieldLines = [.. head, "    value = 1"];

        Assert.Null(ValueAt(head, 3, 12, Effects));
        Assert.Equal(new CaretField(CaretFieldKind.Value, "effects_tables", 1, "effect", 11, 1, Effects), ValueAt(withFieldLines, 3, 12, Effects));
        // Only the candidate field takes a whole row; another value of the same head is a value field.
        Assert.Equal("effect_scope", ValueAt(head, 3, 37, Effects)?.FieldName);
    }

    [Fact]
    public void Names_for_the_candidate_field_are_the_rule_of_its_section()
    {
        var rule = ObjectText.RuleFor(Category, Effects.Table, Effects.FieldName)!.Candidates;

        Assert.Same(rule, EditorAssist.NamesFor(Category, Effects, "effect"));
        Assert.Null(EditorAssist.NamesFor(Category, Effects, "value"));
        Assert.Null(EditorAssist.NamesFor(Category, null, "effect"));
    }
}
