using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.ThroughFixture;
using static TotalWarModTool.Objects.Tests.TestSchema;

namespace TotalWarModTool.Objects.Tests;

public class ThroughSectionsTests
{
    private static readonly ThroughSection Confirmed = new(Category.Sections[1], Effects, "level", Levels, "trait");

    [Fact]
    public void The_fixture_rule_is_confirmed()
    {
        var problems = new List<string>();

        var sections = ThroughSections.Resolve(Category, Graph, problems);

        Assert.Equal(Confirmed, Assert.Single(sections));
        Assert.Empty(problems);
    }

    [Fact]
    public void Without_a_category_there_is_nothing_to_resolve()
    {
        Assert.Empty(ThroughSections.Resolve(null, Graph));
        Assert.Null(ThroughSections.Find(null, Graph, Effects, null));
    }

    [Theory]
    [InlineData("level_effects", null)]
    [InlineData("LEVEL_EFFECTS_TABLES", null)]
    [InlineData("level_effects", "level")]
    [InlineData(Effects, "LEVEL")]
    public void A_confirmed_section_is_found_by_its_table_and_field(string table, string? field) =>
        Assert.Equal(Confirmed, ThroughSections.Find(Category, Graph, table, field));

    [Theory]
    [InlineData("level_effects", "effect")]
    [InlineData(Levels, null)]
    public void Another_field_or_table_is_not_found(string table, string? field) =>
        Assert.Null(ThroughSections.Find(Category, Graph, table, field));

    [Fact]
    public void Rule_names_are_resolved_to_the_spelling_of_the_graph()
    {
        var category = new CategoryDefinition("TRAITS", "cat",
        [
            new SectionRule("Level_Effects", "LEVEL", null, SectionMode.List, null, false) { Through = new ThroughRule("trait_levels", "TRAIT") },
        ], []);

        var section = Assert.Single(ThroughSections.Resolve(category, Graph));

        Assert.Equal((Effects, "level", Levels, "trait"), (section.Table, section.FieldName, section.ParentTable, section.ParentField));
    }

    [Theory]
    [InlineData("table missing")]
    [InlineData("field missing")]
    [InlineData("field points elsewhere")]
    [InlineData("parent table missing")]
    [InlineData("parent key is a number")]
    [InlineData("parent has two keys")]
    [InlineData("root has two keys")]
    [InlineData("parent does not point at the root")]
    [InlineData("parent points at the root twice")]
    [InlineData("through table points at the root itself")]
    [InlineData("parent is the root")]
    [InlineData("parent key is its field on the root")]
    public void A_rule_the_schema_does_not_confirm_is_left_out_with_a_problem(string flaw)
    {
        var problems = new List<string>();
        var (category, graph) = Flawed(flaw);

        var sections = ThroughSections.Resolve(category, graph, problems);

        Assert.Empty(sections);
        var rule = category.Sections.Single(r => r.Through is not null);
        var prefix = "through rule for '" + rule.Table + "." + rule.FieldName + "' skipped: ";
        var problem = Assert.Single(problems);
        Assert.StartsWith(prefix, problem, StringComparison.Ordinal);
        if (flaw == "parent key is its field on the root")
        {
            Assert.Equal(prefix + "the key of the parent table is its field on the root.", problem);
        }
    }

    [Fact]
    public void A_parent_that_points_at_the_root_twice_is_confirmed_with_through_field()
    {
        var (category, graph) = Flawed("parent points at the root twice");
        var rule = category.Sections[1] with { Through = new ThroughRule(Levels, "other") };

        var section = Assert.Single(ThroughSections.Resolve(category with { Sections = [rule] }, graph));

        Assert.Equal("other", section.ParentField);
    }

    [Fact]
    public void Only_the_first_through_rule_of_a_section_counts()
    {
        var later = new SectionRule("LEVEL_EFFECTS", "LEVEL", null, SectionMode.List, null, false) { Through = new ThroughRule(Levels, null) };
        var problems = new List<string>();

        var sections = ThroughSections.Resolve(Category with { Sections = [.. Category.Sections, later] }, Graph, problems);

        Assert.Equal(Confirmed, Assert.Single(sections));
        Assert.StartsWith("through rule for 'LEVEL_EFFECTS.LEVEL' skipped: ", Assert.Single(problems), StringComparison.Ordinal);
    }

    /// <summary>The fixture game and category with one flaw.</summary>
    private static (CategoryDefinition Category, ReferenceGraph Graph) Flawed(string flaw)
    {
        List<FieldDefinition> root = [Field("key", key: true), Field("icon")];
        List<FieldDefinition> levels = [Field("key", key: true), Field("trait", reference: ("traits", "key")), Field("rank", FieldType.I32)];
        List<FieldDefinition> effects = [Field("level", key: true, reference: ("trait_levels", "key")), Field("effect", key: true)];
        var effectsTable = Effects;
        var levelsTable = Levels;
        var category = Category;

        switch (flaw)
        {
            case "table missing":
                effectsTable = "unrelated_tables";
                break;
            case "field missing":
                effects[0] = Field("other", key: true);
                break;
            case "field points elsewhere":
                effects[0] = Field("level", key: true, reference: ("traits_of_others", "key"));
                break;
            case "parent table missing":
                levelsTable = "unrelated_tables";
                break;
            case "parent key is a number":
                levels[0] = Field("key", FieldType.I32, key: true);
                break;
            case "parent has two keys":
                levels[2] = Field("rank", FieldType.I32, key: true);
                break;
            case "root has two keys":
                root[1] = Field("icon", key: true);
                break;
            case "parent does not point at the root":
                levels[1] = Field("trait");
                break;
            case "parent points at the root twice":
                levels.Add(Field("other", reference: ("traits", "key")));
                break;
            case "through table points at the root itself":
                effects.Add(Field("trait", reference: ("traits", "key")));
                break;
            case "parent is the root":
                effects[0] = Field("level", key: true, reference: ("traits", "key"));
                category = category with
                {
                    Sections = [new SectionRule(Effects, "level", null, SectionMode.List, null, false) { Through = new ThroughRule(Root, null) }],
                };
                break;
            case "parent key is its field on the root":
                levels[0] = Field("key", key: true, reference: ("traits", "key"));
                levels[1] = Field("trait");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(flaw), flaw, "Unknown flaw.");
        }

        var schema = TestSchema.Build((Root, 1, [.. root]), (levelsTable, 1, [.. levels]), (effectsTable, 1, [.. effects]));
        return (category, ReferenceGraph.Build(schema, GameTableVersions.Empty));
    }
}
