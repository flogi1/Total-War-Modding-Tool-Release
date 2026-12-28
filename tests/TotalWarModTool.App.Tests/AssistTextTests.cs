using TotalWarModTool.Catalog;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;

namespace TotalWarModTool.App.Tests;

public class AssistTextTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));

    private static FieldDescription Field(string name = "chain", FieldType type = FieldType.StringU8, bool isKey = false, string? referenceTable = null,
        string? referenceColumn = null, IReadOnlyList<string>? samples = null, Explanation? explanation = null) =>
        new("building_levels_tables", name, type, isKey, referenceTable, referenceColumn, samples ?? [], explanation);

    private static string Translate(string key) => "text of " + key;

    private static IReadOnlyList<string> Lines(FieldDescription d, bool valueIsEmpty = false) => AssistText.FieldLines(d, valueIsEmpty, Translate, Texts);

    [Fact] public void A_number_template_line_names_the_most_common_value_and_the_range()
    {
        Assert.Equal("Load order without your project: mostly 20 (12 of 63 rows), range 5 to 100",
            AssistText.TemplateLine(new FieldStats("value", "20", 12, 63, "5", "100"), Texts));
    }

    [Fact] public void A_text_template_line_has_no_range_and_an_empty_value_is_quoted()
    {
        Assert.Equal("Load order without your project: mostly building_to_building_own (62 of 84 rows)",
            AssistText.TemplateLine(new FieldStats("effect_scope", "building_to_building_own", 62, 84, null, null), Texts));
        Assert.Equal("Load order without your project: mostly \"\" (2 of 3 rows)",
            AssistText.TemplateLine(new FieldStats("effect_scope", "", 2, 3, null, null), Texts));
    }

    [Fact] public void The_head_names_the_field_and_its_type()
    {
        Assert.Equal(["chain (StringU8)"], Lines(Field()));
    }

    [Fact] public void A_key_field_says_so()
    {
        Assert.Equal(["level_name (StringU8)", "Key field"], Lines(Field("level_name", isKey: true)));
    }

    [Fact] public void A_reference_names_the_short_table_and_the_column()
    {
        var lines = Lines(Field(referenceTable: "building_chains_tables", referenceColumn: "key"));

        Assert.Equal(["chain (StringU8)", "Points to building_chains.key"], lines);
    }

    [Fact] public void Sample_values_are_listed_when_there_are_any()
    {
        Assert.Equal(["chain (StringU8)", "Values: a, b, c"], Lines(Field(samples: ["a", "b", "c"])));
    }

    [Fact] public void An_unverified_explanation_says_so()
    {
        var lines = Lines(Field(explanation: new Explanation("building_levels_tables", "chain", "explain.chain", false)));

        Assert.Equal(["chain (StringU8)", "text of explain.chain (unverified)"], lines);
    }

    [Fact] public void A_certain_explanation_is_shown_as_it_is()
    {
        var lines = Lines(Field(explanation: new Explanation("building_levels_tables", "chain", "explain.chain", true)));

        Assert.Equal(["chain (StringU8)", "text of explain.chain"], lines);
    }

    [Theory]
    [InlineData(FieldType.I32, true, true, true)]
    [InlineData(FieldType.I64, true, true, true)]
    [InlineData(FieldType.I32, true, false, false)]
    [InlineData(FieldType.I32, false, true, false)]
    [InlineData(FieldType.StringU8, true, true, false)]
    public void An_open_integer_key_says_apply_assigns_it_only_while_the_value_is_empty(FieldType type, bool isKey, bool valueIsEmpty, bool expected)
    {
        var lines = Lines(Field("id", type, isKey), valueIsEmpty);

        Assert.Equal(expected, lines.Contains(Texts.AssistFieldOpenKey));
    }

    [Fact] public void An_integer_key_with_a_reference_is_not_open()
    {
        var lines = Lines(Field("id", FieldType.I32, true, "other_tables", "id"), valueIsEmpty: true);

        Assert.DoesNotContain(Texts.AssistFieldOpenKey, lines);
    }

    [Fact] public void A_value_with_a_row_names_the_row_and_its_source()
    {
        var description = new ValueDescription("building_chains_tables", "b_chain", "Barracks", SourceKind.Mod, "mod.pack");

        Assert.Equal(["Barracks", "building_chains: b_chain", "Mod, mod.pack"], AssistText.ValueLines(description, true, Texts));
    }

    [Fact] public void The_name_is_left_out_when_not_asked_for_or_missing()
    {
        var named = new ValueDescription("building_chains_tables", "b_chain", "Barracks", SourceKind.Vanilla, "data.pack");
        var unnamed = named with { Name = null };

        Assert.Equal(["building_chains: b_chain", "Vanilla, data.pack"], AssistText.ValueLines(named, false, Texts));
        Assert.Equal(["building_chains: b_chain", "Vanilla, data.pack"], AssistText.ValueLines(unnamed, true, Texts));
    }

    [Fact] public void A_value_without_a_row_says_so()
    {
        var description = new ValueDescription("building_chains_tables", "ghost", null, null, null);

        Assert.Equal(["building_chains: ghost", "No row with this value in the load order."], AssistText.ValueLines(description, true, Texts));
    }

    [Fact] public void A_suggestion_names_the_kind_and_the_pack_of_its_source()
    {
        Assert.Equal("Mod, test_2.pack", AssistText.SuggestionSourceText(new Suggestion("a", null, SourceKind.Mod, "test_2.pack"), Texts));
        Assert.Equal("Mod", AssistText.SuggestionSourceText(new Suggestion("a", null, SourceKind.Mod), Texts));
        Assert.Null(AssistText.SuggestionSourceText(new Suggestion("true", null, null), Texts));
    }

    [Theory]
    [InlineData(SourceKind.Vanilla, "Vanilla")]
    [InlineData(SourceKind.Mod, "Mod")]
    [InlineData(SourceKind.Project, "Project")]
    public void The_source_kinds_have_texts(SourceKind kind, string expected)
    {
        Assert.Equal(expected, AssistText.SourceText(kind, Texts));
    }
}
