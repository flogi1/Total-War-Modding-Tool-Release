using TotalWarModTool.Objects;
using TotalWarModTool.Schema;

namespace TotalWarModTool.App.Tests;

public class RowCandidateTests
{
    private static readonly TableDefinition Junction = new(0,
    [
        new FieldDefinition("building", FieldType.StringU8, "StringU8", true, new TableReference("building_levels", "level_name")),
        new FieldDefinition("effect", FieldType.StringU8, "StringU8", true, new TableReference("effects", "effect")),
        new FieldDefinition("effect_scope", FieldType.StringU8, "StringU8", false, null),
        new FieldDefinition("value", FieldType.I32, "I32", false, null),
    ]);

    private static readonly SectionRule Rule = new("building_effects_junction_tables", null, null, SectionMode.List, null, false, false,
        new CandidateRule("effect", null, null, null, null, []));

    // 1-based lines: the head, a blank, the section head, a row with field lines, a row whose candidate is empty.
    private static readonly string[] Text =
    [
        "building_levels b1",
        "",
        "building_effects_junction",
        "  effect = e_food",
        "    effect_scope = x",
        "",
        "    value = 5",
        "  effect = ",
        "    value = 0",
    ];

    private static string? LineAt(int number) => number >= 1 && number <= Text.Length ? Text[number - 1] : null;

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(7)]
    public void The_candidate_comes_from_the_row_head_for_every_line_of_the_row(int line)
    {
        Assert.Equal("e_food", RowCandidate.KeyAt(LineAt, line, Junction, Rule));
    }

    [Fact]
    public void An_empty_candidate_gives_none()
    {
        Assert.Null(RowCandidate.KeyAt(LineAt, 9, Junction, Rule));
    }

    [Fact]
    public void A_section_head_or_a_line_outside_any_row_gives_none()
    {
        Assert.Null(RowCandidate.KeyAt(LineAt, 3, Junction, Rule));
        Assert.Null(RowCandidate.KeyAt(LineAt, 1, Junction, Rule));
    }

    [Fact]
    public void A_candidate_on_a_field_line_is_found_too()
    {
        string[] text = ["head", "", "building_effects_junction", "  value = 5", "    effect = e_gold"];

        Assert.Equal("e_gold", RowCandidate.KeyAt(n => n >= 1 && n <= text.Length ? text[n - 1] : null, 4, Junction, Rule));
    }
}
