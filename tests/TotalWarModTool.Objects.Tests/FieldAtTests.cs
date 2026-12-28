using TotalWarModTool.Schema;

namespace TotalWarModTool.Objects.Tests;

public class FieldAtTests
{
    private static readonly TableDefinition Effects = new(1,
    [
        TestSchema.Field("key", key: true),
        TestSchema.Field("effect", reference: ("effects_tables", "effect")),
        TestSchema.Field("effect_scope"),
        TestSchema.Field("value", FieldType.I32),
    ]);

    private static readonly TableDefinition Units = new(1,
    [
        TestSchema.Field("building", reference: ("building_levels_tables", "level_name")),
        TestSchema.Field("unit", reference: ("units_def_tables", "key")),
    ]);

    private static readonly SectionRule Sentence = new("t", null, null, SectionMode.Sentence, "allows {unit}", false);

    [Theory]
    [InlineData("    effect = wh_main_x  effect_scope = province", 13, "effect", 13, 9)]
    [InlineData("    effect = wh_main_x  effect_scope = province", 22, "effect", 13, 9)]
    [InlineData("    effect = wh_main_x  effect_scope = province", 40, "effect_scope", 39, 8)]
    [InlineData("    value = ", 12, "value", 12, 0)]
    [InlineData("      effect_scope = ", 21, "effect_scope", 21, 0)]
    public void List_lines_give_the_field_under_the_column(string line, int column, string name, int start, int length)
    {
        var hit = ObjectText.FieldAt(line, column, Effects, null);

        Assert.NotNull(hit);
        Assert.Equal(name, hit.Name);
        Assert.Equal(Effects.Fields.Select(f => f.Name).ToList().IndexOf(name), hit.FieldIndex);
        Assert.Equal((start, length), (hit.ValueStart, hit.ValueLength));
    }

    [Theory]
    [InlineData("    effect = wh_main_x", 6)]
    [InlineData("    effect = wh_main_x", 11)]
    [InlineData("    effect = wh_main_x", 2)]
    [InlineData("    unknown = x", 14)]
    [InlineData("    just text", 6)]
    public void List_lines_give_null_outside_a_value(string line, int column)
    {
        Assert.Null(ObjectText.FieldAt(line, column, Effects, null));
    }

    /// <summary>An empty section line (only indent) holds no field; the App maps it to the section's candidate field (spec 5.5).</summary>
    [Theory]
    [InlineData("    ", 4)]
    [InlineData("", 0)]
    public void An_empty_line_gives_null(string line, int column)
    {
        Assert.Null(ObjectText.FieldAt(line, column, Effects, null));
        Assert.Null(ObjectText.FieldAt(line, column, Units, Sentence));
    }

    [Theory]
    [InlineData("    allows wh_main_emp_inf_swordsmen", 15, "unit", 11, 25)]
    [InlineData("    allows ", 11, "unit", 11, 0)]
    [InlineData("    allows wh_main_emp_inf_swordsmen", 6, null, 0, 0)]
    public void Sentence_lines_give_the_placeholder_field(string line, int column, string? name, int start, int length)
    {
        var hit = ObjectText.FieldAt(line, column, Units, Sentence);

        if (name is null)
        {
            Assert.Null(hit);
            return;
        }

        Assert.NotNull(hit);
        Assert.Equal(new FieldHit(name, 1, start, length), hit);
    }

    [Fact]
    public void A_sentence_rule_with_a_broken_pattern_falls_back_to_the_list_form()
    {
        var broken = Sentence with { Pattern = "allows {unit" };

        var hit = ObjectText.FieldAt("    unit = wh_main_x", 12, Units, broken);

        Assert.Equal(new FieldHit("unit", 1, 11, 9), hit);
    }

    [Theory]
    [InlineData(2, "effect", 1, 2, 6)]
    [InlineData(7, "effect", 1, 2, 6)]
    [InlineData(14, "effect_scope", 2, 14, 12)]
    [InlineData(25, "effect_scope", 2, 14, 12)]
    public void Field_name_at_finds_each_name_of_a_list_head(int column, string name, int index, int start, int length)
    {
        const string line = "  effect = a  effect_scope = b";

        var hit = ObjectText.FieldNameAt(line, column, Effects);

        Assert.Equal(new FieldNameHit(name, index, start, length), hit);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(13)]
    [InlineData(26)]
    [InlineData(29)]
    [InlineData(40)]
    public void Field_name_at_is_null_on_equals_value_indent_and_unknown_names(int column)
    {
        Assert.Null(ObjectText.FieldNameAt("  effect = a  effect_scope = b", column, Effects));
        Assert.Null(ObjectText.FieldNameAt("  unknown = x", column, Effects));
    }

    [Theory]
    [InlineData("  allows wh_main_emp_inf_swordsmen", 4)]
    [InlineData("  allows ", 4)]
    [InlineData("  all", 3)]
    [InlineData("", 0)]
    public void Field_name_at_is_null_for_a_sentence_line(string line, int column)
    {
        Assert.Null(ObjectText.FieldNameAt(line, column, Units));
    }

    [Theory]
    [InlineData("    allows wh_main_emp_inf_swordsmen", true)]
    [InlineData("allows wh_main_x", true)]
    [InlineData("    all", false)]
    [InlineData("", false)]
    public void Matches_sentence_tells_whether_the_line_reads_as_the_sentence(string line, bool expected)
    {
        Assert.Equal(expected, ObjectText.MatchesSentence(line, Sentence));
    }

    [Fact]
    public void Matches_sentence_is_false_without_a_valid_sentence_rule()
    {
        const string line = "    allows wh_main_x";

        Assert.False(ObjectText.MatchesSentence(line, null));
        Assert.False(ObjectText.MatchesSentence(line, Sentence with { Mode = SectionMode.List }));
        Assert.False(ObjectText.MatchesSentence(line, Sentence with { Pattern = "allows {unit" }));
    }
}
