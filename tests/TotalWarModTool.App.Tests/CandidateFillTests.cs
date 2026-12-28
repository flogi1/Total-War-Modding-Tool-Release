using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App.Tests;

// The catalog insert at the caret line, over the schema of CaretFieldTests: units are sentence rows "allows {unit}" (the head alone), allowed
// the same sentence with three field lines ("  XP = 0", "  conditions = 0", "  enabled = false"), effects list rows with two field lines
// ("effect = key", "  effect_scope = ", "  value = ").
public class CandidateFillTests
{
    private const int CaretLine = 5;

    private static CandidateInsert Unit(string key) =>
        new(key, "unit", ObjectText.RenderCandidateLine(CaretFieldTests.Graph, CaretFieldTests.Category, "units_tables", "building", "unit", key));

    private static CandidateInsert Allowed(string key) =>
        new(key, "unit", ObjectText.RenderCandidateLine(CaretFieldTests.Graph, CaretFieldTests.Category, "units_allowed_tables", "building", "unit", key));

    private static CandidateInsert Effect(string key) =>
        new(key, "effect", ObjectText.RenderCandidateLine(CaretFieldTests.Graph, CaretFieldTests.Category, "effects_tables", "building", "effect", key));

    private static LineFill Whole(string lineText, CandidateInsert candidate) => CandidateFill.WholeRow(lineText, candidate.Lines);

    // lines[0] is the caret line, the others follow it.
    private static CandidateFillPlan Plan(IReadOnlyList<CandidateInsert> candidates, string[] lines, int column, SectionKey? section, bool onHead = false)
    {
        string? LineAt(int number) => number >= CaretLine && number - CaretLine < lines.Length ? lines[number - CaretLine] : null;
        return CandidateFill.Plan(candidates, LineAt, column, new CaretPosition(CaretLine, section, onHead), CaretFieldTests.View, CaretFieldTests.Category,
            CaretFieldTests.Graph);
    }

    // The line of the user's report: one blank of indent, its field lines below.
    [Fact]
    public void An_empty_place_of_a_row_with_field_lines_below_takes_the_key_and_nothing_else_on_the_line_changes()
    {
        CandidateInsert[] units = [Unit("wh_b")];
        CandidateInsert[] effects = [Effect("e_b")];

        AssertFill(new LineFill(8, 0, "wh_b", 4), Plan(units, [" allows ", "    XP = 0", "    key = 1"], 8, CaretFieldTests.Units));
        AssertFill(new LineFill(11, 0, "e_b", 3), Plan(effects, ["  effect = ", "    value = 1"], 11, CaretFieldTests.Effects));
        // A blank line between the row head and its field lines belongs to the row.
        AssertFill(new LineFill(9, 0, "wh_b", 4), Plan(units, ["  allows ", "", "    XP = 0"], 9, CaretFieldTests.Units));
    }

    // Spec 5.7: without field lines below, the row head takes the whole row, as the typed suggestion writes it.
    [Fact]
    public void A_row_head_without_field_lines_takes_the_whole_row()
    {
        var unit = Unit("wh_b");
        var effect = Effect("e_b");

        AssertFill(Whole("  allows ", unit), Plan([unit], ["  allows "], 9, CaretFieldTests.Units));
        AssertFill(Whole(" allows ", unit), Plan([unit], [" allows ", "  allows wh_a"], 8, CaretFieldTests.Units));
        AssertFill(Whole("  effect = ", effect), Plan([effect], ["  effect = ", "  effect = e_a", "    value = 1"], 11, CaretFieldTests.Effects));
        // A blank line before the next row line does not belong to the row.
        AssertFill(Whole("  effect = ", effect), Plan([effect], ["  effect = ", "", "  effect = e_a"], 11, CaretFieldTests.Effects));
    }

    [Fact]
    public void A_list_form_field_line_takes_the_key_only()
    {
        AssertFill(new LineFill(13, 0, "e_b", 3), Plan([Effect("e_b")], ["    effect = "], 13, CaretFieldTests.Effects));
    }

    [Fact]
    public void The_row_head_check_wants_the_candidate_field_a_row_head_and_no_field_lines()
    {
        var rule = new SectionRule("units_tables", null, null, SectionMode.Sentence, "allows {unit}", false,
            Candidates: new CandidateRule("unit", null, null, null, null, []));
        var field = new CaretField(CaretFieldKind.Value, "units_tables", 1, "unit", 9, 0, CaretFieldTests.Units);
        string? None(int number) => null;
        string? Below(int number) => number == CaretLine + 1 ? "    XP = 0" : null;

        Assert.True(CandidateFill.IsRowHeadWithoutFieldLines("  allows ", None, CaretLine, field, rule));
        Assert.True(CandidateFill.IsRowHeadWithoutFieldLines("  allows wh_m", None, CaretLine, field with { Length = 4 }, rule));
        // A started row deeper than a row line (Enter behind a field line) is a row head when it reads as the sentence.
        Assert.True(CandidateFill.IsRowHeadWithoutFieldLines("    allows wh2", None, CaretLine, field with { Start = 11, Length = 3 }, rule));
        Assert.True(CandidateFill.IsRowHeadWithoutFieldLines("    allows ", None, CaretLine, field with { Start = 11 }, rule));
        Assert.False(CandidateFill.IsRowHeadWithoutFieldLines("    allows wh2", Below, CaretLine, field with { Start = 11, Length = 3 }, rule));
        Assert.False(CandidateFill.IsRowHeadWithoutFieldLines("  allows ", Below, CaretLine, field, rule));
        Assert.False(CandidateFill.IsRowHeadWithoutFieldLines("    unit = ", None, CaretLine, field, rule));
        Assert.False(CandidateFill.IsRowHeadWithoutFieldLines("    effect = ", None, CaretLine, field with { FieldName = "effect" },
            rule with { Mode = SectionMode.List, Pattern = null, Candidates = new CandidateRule("effect", null, null, null, null, []) }));
        Assert.False(CandidateFill.IsRowHeadWithoutFieldLines("  allows ", None, CaretLine, field with { FieldName = "other" }, rule));
        Assert.False(CandidateFill.IsRowHeadWithoutFieldLines("  allows ", None, CaretLine, field with { Kind = CaretFieldKind.Name }, rule));
        Assert.False(CandidateFill.IsRowHeadWithoutFieldLines("  allows ", None, CaretLine, field, rule with { Candidates = null }));
        Assert.False(CandidateFill.IsRowHeadWithoutFieldLines("  allows ", None, CaretLine, field, null));
    }

    // Acceptance A3: a started row head without field lines below, also at the 4 spaces Enter leaves behind a field line, is replaced by the whole
    // row at row indent, field lines included, whether its value is empty or typed.
    [Fact]
    public void A_started_row_head_without_field_lines_is_replaced_by_the_whole_row_with_its_field_lines()
    {
        var unit = Allowed("wh_b");
        string[] rest = ["  allows wh_main_emp_cha_balthasar_gelt_0"];

        Assert.Equal(["allows wh_b", "  XP = 0", "  conditions = 0", "  enabled = false"], unit.Lines.Lines);
        AssertFill(Whole("    allows wh2", unit), Plan([unit], ["    allows wh2", .. rest], 14, CaretFieldTests.Allowed));
        AssertFill(Whole("    allows wh2", unit), Plan([unit], ["    allows wh2", .. rest], 12, CaretFieldTests.Allowed));
        AssertFill(Whole("  allows wh2", unit), Plan([unit], ["  allows wh2", .. rest], 12, CaretFieldTests.Allowed));
        AssertFill(Whole("  allows ", unit), Plan([unit], ["  allows "], 9, CaretFieldTests.Allowed));
        AssertFill(Whole("    allows ", unit), Plan([unit], ["    allows ", "", .. rest], 11, CaretFieldTests.Allowed));
        Assert.Equal("  allows wh_b\n    XP = 0\n    conditions = 0\n    enabled = false", Whole("    allows wh2", unit).Text);
        Assert.Equal(new LineFill(0, 14, Whole("    allows wh2", unit).Text, "  allows wh_b".Length), Whole("    allows wh2", unit));
    }

    // With field lines below, a typed value stays and the row goes below (after an insert the caret stands on such a row, so the next one adds a
    // row); a field line is no row head; a section whose rows render as the head alone keeps a typed value too.
    [Fact]
    public void A_typed_value_with_field_lines_below_a_field_line_or_a_one_line_row_goes_below()
    {
        CandidateInsert[] allowed = [Allowed("wh_b")];
        CandidateInsert[] units = [Unit("wh_b")];

        AssertBelow(allowed, Plan(allowed, ["  allows wh2", "    XP = 0", "    enabled = false"], 12, CaretFieldTests.Allowed));
        AssertBelow(allowed, Plan(allowed, ["  allows wh_b", "    XP = 0"], 13, CaretFieldTests.Allowed));
        AssertBelow(allowed, Plan(allowed, ["    XP = "], 9, CaretFieldTests.Allowed));
        AssertBelow(units, Plan(units, ["    allows wh2"], 14, CaretFieldTests.Units));
        AssertBelow(units, Plan(units, ["  allows wh2"], 12, CaretFieldTests.Units));
    }

    // Enter behind "    XP = 0" of a row and "allows " typed there: the line stands inside the block of the row above, whose field lines follow it.
    // It is no place for the candidate, empty or typed; a valid row goes below the block, as for any other line inside a row.
    [Fact]
    public void A_sentence_line_inside_the_block_of_a_row_goes_below()
    {
        CandidateInsert[] allowed = [Allowed("wh_b")];
        CandidateInsert[] units = [Unit("wh_b")];

        AssertBelow(allowed, Plan(allowed, ["    allows ", "    key = 1", "    enabled = false"], 11, CaretFieldTests.Allowed));
        AssertBelow(allowed, Plan(allowed, ["    allows wh2", "    key = 1"], 14, CaretFieldTests.Allowed));
        AssertBelow(units, Plan(units, ["    allows ", "", "    XP = 0"], 11, CaretFieldTests.Units));
    }

    // A complete or partly typed value whose row renders as the head alone (units), or with field lines below: the catalog adds a row, so that
    // one double-click after another adds one row each (typing suggestions complete a partly typed value).
    [Fact]
    public void A_value_that_is_not_empty_goes_below()
    {
        CandidateInsert[] units = [Unit("wh_b")];
        CandidateInsert[] effects = [Effect("e_b")];

        AssertBelow(units, Plan(units, ["  allows wh_m"], 13, CaretFieldTests.Units));
        AssertBelow(units, Plan(units, ["  allows wh_a"], 13, CaretFieldTests.Units));
        AssertBelow(effects, Plan(effects, ["  effect = e_a", "    value = 1"], 14, CaretFieldTests.Effects));
    }

    [Fact]
    public void A_new_row_with_field_lines_below_gets_only_the_row_head()
    {
        CandidateInsert[] candidates = [Effect("e_b")];

        AssertFill(new LineFill(0, 5, "  effect = e_b", 14), Plan(candidates, ["  eff", "    effect_scope = p", "    value = 1"], 5, CaretFieldTests.Effects));
        // A blank line between the row and its field lines belongs to the row.
        AssertFill(new LineFill(0, 2, "  effect = e_b", 14), Plan(candidates, ["  ", "", "    value = 1"], 2, CaretFieldTests.Effects));
    }

    [Fact]
    public void A_new_row_without_field_lines_gets_the_whole_row_as_the_typed_suggestion_does()
    {
        var candidate = Effect("e_b");
        var row = InsertText.Row(candidate.Lines, ObjectText.RowIndentSpaces);
        var whole = new LineFill(0, 5, row.Text, row.CursorOffset);

        Assert.Equal("  effect = e_b\n    effect_scope = \n    value = ", row.Text);
        Assert.Equal(whole, CandidateFill.WholeRow("  eff", candidate.Lines));
        AssertFill(whole, Plan([candidate], ["  eff", "  effect = e_a"], 5, CaretFieldTests.Effects));
        AssertFill(whole with { Length = 2 }, Plan([candidate], ["  "], 2, CaretFieldTests.Effects));
    }

    [Fact]
    public void Every_other_place_goes_below()
    {
        CandidateInsert[] units = [Unit("wh_b")];
        CandidateInsert[] effects = [Effect("e_b")];

        // A section head, the fixed text of a complete sentence row, the empty value of another field, a root field.
        AssertBelow(units, Plan(units, ["units"], 3, CaretFieldTests.Units, onHead: true));
        AssertBelow(units, Plan(units, ["  allows wh_a"], 4, CaretFieldTests.Units));
        AssertBelow(effects, Plan(effects, ["    effect_scope = "], 19, CaretFieldTests.Effects));
        AssertBelow(effects, Plan(effects, ["  create_cost = "], 16, null));
        // A candidate of another field than the one the line has room for.
        AssertBelow(units, Plan(units, ["  eff"], 5, CaretFieldTests.Effects));
    }

    [Fact]
    public void Of_several_candidates_the_first_fills_the_line_and_the_others_go_below()
    {
        var a = Unit("wh_a");
        var b = Unit("wh_b");
        var c = Unit("wh_c");

        // With field lines below the first takes the key, without them the whole row.
        var withLines = Plan([a, b, c], ["  allows ", "    XP = 0"], 9, CaretFieldTests.Units);
        var without = Plan([a, b, c], ["  allows "], 9, CaretFieldTests.Units);

        Assert.Equal(new LineFill(9, 0, "wh_a", 4), withLines.Fill);
        Assert.Equal([b, c], withLines.Below);
        Assert.Equal(Whole("  allows ", a), without.Fill);
        Assert.Equal([b, c], without.Below);
    }

    private static void AssertBelow(IReadOnlyList<CandidateInsert> candidates, CandidateFillPlan plan)
    {
        Assert.Null(plan.Fill);
        Assert.Equal(candidates, plan.Below);
    }

    private static void AssertFill(LineFill expected, CandidateFillPlan plan)
    {
        Assert.Equal(expected, plan.Fill);
        Assert.Empty(plan.Below);
    }
}
