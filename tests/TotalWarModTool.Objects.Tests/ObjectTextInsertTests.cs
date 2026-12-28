using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.BlockFixture;

namespace TotalWarModTool.Objects.Tests;

public class ObjectTextInsertTests
{
    private const string Garrisons = "garrisons_tables";
    private const string Allowed = "allowed_tables";
    private const string UnitsAllowed = "units_allowed_tables";

    /// <summary>
    /// The root of the block tests with a list section of an I32 key (garrisons, five fields: no junction), a sentence section whose I32 key the
    /// pattern omits (allowed), and a sentence section shaped like the game's building_units_allowed_tables (units_allowed).
    /// </summary>
    private static readonly ReferenceGraph IntGraph = ReferenceGraph.Build(TestSchema.Build(
        (Root, 1,
        [
            TestSchema.Field("level_name", key: true),
            TestSchema.Field("chain", reference: ("building_chains_tables", "key")),
            TestSchema.Field("create_cost", FieldType.I32),
            TestSchema.Field("note"),
        ]),
        (Garrisons, 1,
        [
            TestSchema.Field("building", reference: (Root, "level_name")),
            TestSchema.Field("key", FieldType.I32, key: true),
            TestSchema.Field("unit", reference: ("units_def_tables", "key")),
            TestSchema.Field("size", FieldType.I32),
            TestSchema.Field("note"),
        ]),
        (Allowed, 1,
        [
            TestSchema.Field("id", FieldType.I32, key: true),
            TestSchema.Field("building", reference: (Root, "level_name")),
            TestSchema.Field("unit", reference: ("units_def_tables", "key")),
            TestSchema.Field("xp", FieldType.I32),
        ]),
        (UnitsAllowed, 1,
        [
            TestSchema.Field("building", reference: (Root, "level_name")),
            TestSchema.Field("unit", reference: ("units_def_tables", "key")),
            TestSchema.Field("XP", FieldType.I32),
            TestSchema.Field("key", FieldType.I32, key: true),
            TestSchema.Field("conditions", FieldType.I32),
            TestSchema.Field("faction", FieldType.OptionalStringU8),
            TestSchema.Field("enabled", FieldType.Boolean),
        ]),
        ("building_chains_tables", 1, [TestSchema.Field("key", key: true)]),
        ("units_def_tables", 1, [TestSchema.Field("key", key: true)])), GameTableVersions.Empty);

    private static readonly CategoryDefinition IntCategory = new(Root, "cat",
    [
        new SectionRule(Allowed, null, null, SectionMode.Sentence, "allows {unit}", false),
        new SectionRule(UnitsAllowed, null, null, SectionMode.Sentence, "allows {unit}", false),
    ], []);

    /// <summary>The fixture's units section as a sentence that also names xp, an I32 that is no key.</summary>
    private static readonly CategoryDefinition XpCategory = new(Root, "cat",
        [new SectionRule("units_tables", null, null, SectionMode.Sentence, "allows {unit} at {xp}", false)], []);

    private static string[] Errors(IEnumerable<BlockDiagnostic> diagnostics) =>
        diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Kind + "@" + d.Line + " " + d.Detail).ToArray();

    // ---- RenderCandidateLine ----

    [Fact]
    public void A_list_row_puts_the_candidate_on_the_head_and_defaults_on_field_lines()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "effects_tables", "building", "effect", "wh_main_x");

        Assert.Equal(["effect = wh_main_x", "  scope = ", "  value = 0"], lines.Lines);
        Assert.Equal((1, 10), (lines.CursorLine, lines.CursorColumn));
    }

    // ---- templates (spec Vorbelegen 5.3) ----

    private static Dictionary<string, string> Template(params (string Field, string Value)[] values) =>
        values.ToDictionary(v => v.Field, v => v.Value, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void A_list_row_takes_the_template_values_on_its_field_lines()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "effects_tables", "building", "effect", "wh_main_x",
            Template(("scope", "building_to_building_own"), ("value", "20")));

        Assert.Equal(["effect = wh_main_x", "  scope = building_to_building_own", "  value = 20"], lines.Lines);
        // No empty field line is left: the cursor stands at the end of the head.
        Assert.Equal((0, "effect = wh_main_x".Length), (lines.CursorLine, lines.CursorColumn));
    }

    [Fact]
    public void A_template_value_that_is_missing_keeps_the_default()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "effects_tables", "building", "effect", "wh_main_x", Template(("VALUE", "20")));

        Assert.Equal(["effect = wh_main_x", "  scope = ", "  value = 20"], lines.Lines);
        Assert.Equal((1, 10), (lines.CursorLine, lines.CursorColumn));
    }

    [Fact]
    public void A_sentence_row_takes_the_template_for_its_field_lines_and_placeholders()
    {
        var lines = ObjectText.RenderCandidateLine(IntGraph, IntCategory, UnitsAllowed, "building", "unit", "u2",
            Template(("XP", "3"), ("faction", "wh_main_emp_empire"), ("enabled", "true")));

        Assert.Equal(["allows u2", "  XP = 3", "  conditions = 0", "  faction = wh_main_emp_empire", "  enabled = true"], lines.Lines);
        Assert.Equal(["allows u2 at 4"], ObjectText.RenderCandidateLine(Graph, XpCategory, "units_tables", "building", "unit", "u2", Template(("xp", "4"))).Lines);
    }

    [Fact]
    public void A_template_never_fills_keys_the_root_or_the_candidate()
    {
        var lines = ObjectText.RenderCandidateLine(IntGraph, IntCategory, Garrisons, "building", "unit", "x",
            Template(("key", "9"), ("building", "other"), ("unit", "y"), ("size", "2")));

        Assert.Equal(["key =   unit = x", "  size = 2", "  note = "], lines.Lines);
    }

    [Fact]
    public void An_empty_template_value_behaves_like_an_empty_default()
    {
        var list = ObjectText.RenderCandidateLine(Graph, Category, "effects_tables", "building", "effect", "wh_main_x", Template(("scope", "")));
        var sentence = ObjectText.RenderCandidateLine(IntGraph, IntCategory, UnitsAllowed, "building", "unit", "u2", Template(("faction", "")));

        Assert.Equal(["effect = wh_main_x", "  scope = ", "  value = 0"], list.Lines);
        Assert.Equal(["allows u2", "  XP = 0", "  conditions = 0", "  enabled = false"], sentence.Lines);
    }

    [Fact]
    public void A_short_section_table_name_renders_like_the_full_one()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "effects", "building", "effect", "wh_main_x");

        Assert.Equal(["effect = wh_main_x", "  scope = ", "  value = 0"], lines.Lines);
        Assert.Equal((1, 10), (lines.CursorLine, lines.CursorColumn));
    }

    [Fact]
    public void A_list_row_with_an_integer_key_leaves_the_key_empty_on_the_head()
    {
        var lines = ObjectText.RenderCandidateLine(IntGraph, IntCategory, Garrisons, "building", "unit", "x");

        // "key = " with its empty value, then the two-space gap, then the candidate (ParseListHead strips one space after '=').
        Assert.Equal(["key =   unit = x", "  size = 0", "  note = "], lines.Lines);
        Assert.Equal((2, 9), (lines.CursorLine, lines.CursorColumn));
    }

    [Theory]
    [InlineData("  key =  unit = x", new[] { "key" })]
    [InlineData("  key =   unit = x", new[] { "key", "unit" })]
    public void The_list_head_splits_after_an_empty_value_only_with_the_full_gap(string row, string[] fields)
    {
        var view = View(RootRow());
        var text = Lines([.. HeadAndRoot(), "", "garrisons", row]);

        var parsed = ObjectTextParser.Parse(text, view, IntCategory, IntGraph);

        Assert.Equal(fields, Assert.Single(Assert.Single(parsed.Sections).Rows).Fields.Select(f => f.Name).ToArray());
    }

    [Fact]
    public void A_sentence_row_fills_the_candidate_placeholder()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "units_tables", "building", "unit", "wh_main_emp_inf_swordsmen");

        // The field the pattern does not name comes with its default; the cursor stays behind the candidate.
        Assert.Equal(["allows wh_main_emp_inf_swordsmen", "  xp = 0"], lines.Lines);
        Assert.Equal((0, "allows wh_main_emp_inf_swordsmen".Length), (lines.CursorLine, lines.CursorColumn));
    }

    // The section of the acceptance (building_units_allowed_tables): every other field with a default text gets its field line, in schema order;
    // the open integer key and a field whose default text is empty stay out, as they stay out of a rendered row of the block.
    [Fact]
    public void A_sentence_row_carries_a_field_line_with_the_default_of_every_other_field()
    {
        var lines = ObjectText.RenderCandidateLine(IntGraph, IntCategory, UnitsAllowed, "building", "unit", "wh_main_emp_cav_reiksguard");

        Assert.Equal(["allows wh_main_emp_cav_reiksguard", "  XP = 0", "  conditions = 0", "  enabled = false"], lines.Lines);
        Assert.Equal((0, "allows wh_main_emp_cav_reiksguard".Length), (lines.CursorLine, lines.CursorColumn));
    }

    [Fact]
    public void A_sentence_fills_the_other_placeholders_with_their_defaults()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, XpCategory, "units_tables", "building", "unit", "u2");

        Assert.Equal(["allows u2 at 0"], lines.Lines);
    }

    [Fact]
    public void A_sentence_leaves_out_an_integer_key_the_pattern_omits()
    {
        var lines = ObjectText.RenderCandidateLine(IntGraph, IntCategory, Allowed, "building", "unit", "u2");

        Assert.Equal(["allows u2", "  xp = 0"], lines.Lines);
    }

    [Fact]
    public void A_sentence_rule_whose_placeholder_is_another_field_keeps_the_sentence_and_puts_the_candidate_on_a_field_line()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "units_tables", "building", "xp", "5");

        Assert.Equal(["allows ", "  xp = 5"], lines.Lines);
        Assert.Equal((0, 7), (lines.CursorLine, lines.CursorColumn));
    }

    /// <summary>Why the fallback is no list row: the parser reads every row of a sentence section with the pattern (Review Focus 5).</summary>
    [Fact]
    public void A_list_line_in_a_sentence_section_is_a_sentence_mismatch()
    {
        var parsed = ObjectTextParser.Parse(Lines([.. HeadAndRoot(), "", "units", "  xp = 5"]), Full(), Category, Graph);

        Assert.Contains(parsed.Diagnostics, d => d.Kind == DiagnosticKind.SentenceMismatch);
    }

    [Fact]
    public void A_junction_row_is_the_key_alone()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "upgrades_tables", "from", "to", "t2");

        Assert.Equal(["t2"], lines.Lines);
        Assert.Equal((0, 2), (lines.CursorLine, lines.CursorColumn));
    }

    [Fact]
    public void A_junction_with_a_key_of_its_own_gets_an_empty_key_field_line()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "perks_tables", "building", "perk", "p1");

        Assert.Equal(["p1", "  scope = "], lines.Lines);
        Assert.Equal((1, 10), (lines.CursorLine, lines.CursorColumn));
    }

    [Fact]
    public void An_unknown_table_gives_one_assignment_line()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "nope_tables", "building", "unit", "x");

        Assert.Equal(["unit = x"], lines.Lines);
        Assert.Equal((0, 8), (lines.CursorLine, lines.CursorColumn));
    }

    // ---- round trips ----

    /// <summary>
    /// The rendered block of the view with the candidate lines (at the row indent) inserted after the last line of the section; a section the
    /// block lacks gets its head appended first. Asserts a parse without errors and returns the single change of the diff. With
    /// <paramref name="headOnly"/> only line 0 of the rendered row is inserted.
    /// </summary>
    private static RowChange InsertAndDiff(ReferenceGraph graph, CategoryDefinition category, ObjectView view, string table, string rootField,
        string candidateField, string candidateKey, bool headOnly = false)
    {
        var block = ObjectText.RenderBlock(view, category);
        var all = block.Text.Split('\n').ToList();
        var lines = ObjectText.RenderCandidateLine(graph, category, table, rootField, candidateField, candidateKey).Lines;
        var rendered = lines.Take(headOnly ? 1 : lines.Count).Select(l => "  " + l).ToList();
        var range = block.Sections.FirstOrDefault(s => view.Sections[s.Section].SourceTable == table && view.Sections[s.Section].FieldName == rootField);
        if (range is null)
        {
            all.AddRange(["", ObjectText.RenderSectionHead(graph, view.Id.Table, table, rootField), .. rendered]);
        }
        else
        {
            all.InsertRange(range.LastLine + 1, rendered);
        }

        var parsed = ObjectTextParser.Parse(string.Join('\n', all), view, category, graph);
        Assert.Empty(Errors(parsed.Diagnostics));
        var changes = ObjectDiff.Compute(view, parsed, category, graph, null);
        Assert.Empty(Errors(changes.Diagnostics));
        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Insert, table), (row.Kind, row.Table));
        var definition = graph.Current(table)!;
        var index = definition.Fields.ToList().FindIndex(f => f.Name == candidateField);
        Assert.Equal(candidateKey, row.Cells[index]);
        return row;
    }

    [Fact]
    public void Inserted_lines_parse_to_exactly_one_new_row_with_the_candidate()
    {
        Assert.Equal(["b1", "wh_main_x", "", "0"], InsertAndDiff(Graph, Category, Full(), "effects_tables", "building", "effect", "wh_main_x").Cells);
        Assert.Equal(["b1", "u2", "0"], InsertAndDiff(Graph, Category, Full(), "units_tables", "building", "unit", "u2").Cells);
        Assert.Equal(["b1", "t2"], InsertAndDiff(Graph, Category, Full(), "upgrades_tables", "from", "to", "t2").Cells);
        Assert.Equal(["b1", "p1", "", "0"], InsertAndDiff(Graph, Category, Full(), "perks_tables", "building", "perk", "p1").Cells);
        Assert.Equal(["b1", "u2", "0"], InsertAndDiff(Graph, XpCategory, Full(), "units_tables", "building", "unit", "u2").Cells);
    }

    [Fact]
    public void A_sentence_fallback_row_parses_to_one_new_row_with_the_candidate()
    {
        Assert.Equal(["b1", "", "5"], InsertAndDiff(Graph, Category, Full(), "units_tables", "building", "xp", "5").Cells);
    }

    [Fact]
    public void An_inserted_row_keeps_an_open_integer_key_empty()
    {
        Assert.Equal(["b1", "", "x", "0", ""], InsertAndDiff(IntGraph, IntCategory, View(RootRow()), Garrisons, "building", "unit", "x").Cells);
        Assert.Equal(["", "b1", "u2", "0"], InsertAndDiff(IntGraph, IntCategory, View(RootRow()), Allowed, "building", "unit", "u2").Cells);
    }

    // The field lines of a new sentence row only show the defaults the head alone gets too: the same one new row, its integer key still open.
    [Fact]
    public void A_sentence_row_with_its_field_lines_parses_to_the_same_row_as_its_head_alone()
    {
        var full = InsertAndDiff(IntGraph, IntCategory, View(RootRow()), UnitsAllowed, "building", "unit", "wh_main_emp_cav_reiksguard");
        var head = InsertAndDiff(IntGraph, IntCategory, View(RootRow()), UnitsAllowed, "building", "unit", "wh_main_emp_cav_reiksguard", headOnly: true);

        Assert.Equal(["b1", "wh_main_emp_cav_reiksguard", "0", "", "0", "", "false"], full.Cells);
        Assert.Equal(head.Cells, full.Cells);
    }

    // ---- a row of a passed-through section ----

    private static CandidateLines ThroughLines(IReadOnlyDictionary<string, string>? template = null) =>
        ObjectText.RenderCandidateLine(ThroughFixture.Graph, ThroughFixture.Category, ThroughFixture.Effects, "level", "effect", "e_new",
            template, "t1_2");

    [Fact]
    public void A_row_of_a_passed_through_section_names_its_parent()
    {
        var lines = ThroughLines();

        Assert.Equal(["level = t1_2  effect = e_new", "  scope = ", "  value = 0"], lines.Lines);
        Assert.Equal((1, "  scope = ".Length), (lines.CursorLine, lines.CursorColumn));
    }

    [Fact]
    public void A_template_fills_the_fields_below_the_head()
    {
        var lines = ThroughLines(Template(("scope", "own"), ("value", "8"), ("level", "other"), ("effect", "other")));

        Assert.Equal(["level = t1_2  effect = e_new", "  scope = own", "  value = 8"], lines.Lines);
        Assert.Equal((0, "level = t1_2  effect = e_new".Length), (lines.CursorLine, lines.CursorColumn));
    }

    [Fact]
    public void A_table_in_junction_form_still_gets_the_list_form_with_a_parent()
    {
        var graph = ReferenceGraph.Build(TestSchema.Build(
            (ThroughFixture.Root, 1, [TestSchema.Field("key", key: true)]),
            (ThroughFixture.Levels, 1, [TestSchema.Field("key", key: true), TestSchema.Field("trait", reference: ("traits", "key"))]),
            (ThroughFixture.Effects, 1,
            [
                TestSchema.Field("level", key: true, reference: ("trait_levels", "key")),
                TestSchema.Field("effect", key: true, reference: ("effects", "effect")),
            ]),
            ("effects_tables", 1, [TestSchema.Field("effect", key: true)])), GameTableVersions.Empty);
        var sentence = new CategoryDefinition(ThroughFixture.Root, "cat",
            [new SectionRule(ThroughFixture.Effects, "level", null, SectionMode.Sentence, "gives {effect}", false)], []);
        Assert.True(graph.IsJunction(ThroughFixture.Effects));

        foreach (var category in new[] { ThroughFixture.Category, sentence })
        {
            var lines = ObjectText.RenderCandidateLine(graph, category, ThroughFixture.Effects, "level", "effect", "e_new", parentValue: "t1_2");

            Assert.Equal(["level = t1_2  effect = e_new"], lines.Lines);
            Assert.Equal((0, "level = t1_2  effect = e_new".Length), (lines.CursorLine, lines.CursorColumn));
        }
    }

    [Fact]
    public void A_parent_field_that_is_no_key_stands_on_the_head_too()
    {
        var graph = ReferenceGraph.Build(TestSchema.Build(
            (ThroughFixture.Effects, 1,
            [
                TestSchema.Field("id", key: true),
                TestSchema.Field("level", reference: ("trait_levels", "key")),
                TestSchema.Field("effect", reference: ("effects", "effect")),
                TestSchema.Field("value", FieldType.I32),
            ])), GameTableVersions.Empty);

        var lines = ObjectText.RenderCandidateLine(graph, null, ThroughFixture.Effects, "level", "effect", "e_new", parentValue: "t1_2");

        Assert.Equal(["id =   level = t1_2  effect = e_new", "  value = 0"], lines.Lines);
    }

    [Fact]
    public void An_unknown_table_still_names_the_parent()
    {
        var lines = ObjectText.RenderCandidateLine(Graph, Category, "nope_tables", "level", "effect", "x", parentValue: "t1_2");

        Assert.Equal(["level = t1_2  effect = x"], lines.Lines);
        Assert.Equal((0, "level = t1_2  effect = x".Length), (lines.CursorLine, lines.CursorColumn));
    }

    /// <summary>The block of the view with the rendered row at the row indent behind the effect section; the one change of the diff.</summary>
    private static RowChange InsertUnderParent(ObjectView view, string parent)
    {
        var category = ThroughFixture.Category;
        var block = ObjectText.RenderBlock(view, category);
        var all = block.Text.Split('\n').ToList();
        var lines = ObjectText.RenderCandidateLine(ThroughFixture.Graph, category, ThroughFixture.Effects, "level", "effect", "e_new",
            parentValue: parent).Lines;
        var section = block.Sections.Single(s => view.Sections[s.Section].SourceTable == ThroughFixture.Effects);
        all.InsertRange(section.LastLine + 1, lines.Select(l => new string(' ', ObjectText.RowIndentSpaces) + l));

        var parsed = ObjectTextParser.Parse(string.Join('\n', all), view, category, ThroughFixture.Graph);
        var changes = ObjectDiff.Compute(view, parsed, category, ThroughFixture.Graph, null);
        Assert.Empty(parsed.Diagnostics);
        Assert.Empty(changes.Diagnostics);
        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Insert, ThroughFixture.Effects), (row.Kind, row.Table));
        return row;
    }

    [Fact]
    public void The_inserted_row_reads_back_as_one_new_row_under_its_parent()
    {
        var row = InsertUnderParent(ThroughFixture.View(["t1_1", "t1_2"], ("t1_1", "e_a")), "t1_2");

        Assert.Equal(["t1_2", "e_new", "", "0"], row.Cells);
    }

    [Fact]
    public void A_parent_with_stored_trailing_whitespace_is_inserted_by_its_trimmed_value()
    {
        var row = InsertUnderParent(ThroughFixture.View(["t1_1 "], ("t1_1 ", "e_a")), "t1_1");

        Assert.Equal(("t1_1 ", "t1_1 "), (row.Cells[0], row.RootValue));
    }

    // ---- RenderSectionHead ----

    [Theory]
    [InlineData("effects_tables", "building", "effects")]
    [InlineData("upgrades_tables", "from", "upgrades.from")]
    [InlineData("upgrades_tables", "to", "upgrades.to")]
    public void The_section_head_carries_the_field_only_when_the_table_points_twice(string table, string field, string expected)
    {
        Assert.Equal(expected, ObjectText.RenderSectionHead(Graph, Root, table, field));
    }

    [Fact]
    public void A_short_section_table_name_gives_the_same_section_head()
    {
        Assert.Equal("upgrades.from", ObjectText.RenderSectionHead(Graph, Root, "upgrades", "from"));
        Assert.Equal("effects", ObjectText.RenderSectionHead(Graph, Root, "EFFECTS", "building"));
    }

    [Theory]
    [InlineData("notes_tables", "building")]
    [InlineData("upgrades_tables", "to")]
    public void An_inserted_empty_section_head_round_trips_without_changes(string table, string field)
    {
        var view = Full();
        var text = ObjectText.RenderBlock(view, Category).Text + "\n\n" + ObjectText.RenderSectionHead(Graph, Root, table, field);

        var parsed = ObjectTextParser.Parse(text, view, Category, Graph);
        var changes = ObjectDiff.Compute(view, parsed, Category, Graph, null);

        Assert.Empty(parsed.Diagnostics);
        Assert.Contains(parsed.Sections, s => s.SourceTable == table && s.FieldName == field && s.Rows.Count == 0);
        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }
}
