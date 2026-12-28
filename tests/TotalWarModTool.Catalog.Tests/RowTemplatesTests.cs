using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

public class RowTemplatesTests
{
    // building (key, root), effect (key, candidate), scope, value, damaged.
    private static readonly TableDefinition Junction = new(1,
    [
        Field("building", key: true, reference: ("building_levels", "level_name")),
        Field("effect", key: true, reference: ("effects", "effect")),
        Field("scope"),
        Field("value", FieldType.F32),
        Field("damaged", FieldType.F32),
    ]);

    private static readonly TableSource VanillaSource = new(SourceKind.Vanilla, "data.pack", "data.pack");
    private static readonly TableSource ProjectSource = new(SourceKind.Project, "proj", "proj");

    private static MergedRow Row(string building, string effect, string scope, float value, float damaged, TableSource? source = null) =>
        new([building, effect, scope, value, damaged], new RowProvenance(source ?? VanillaSource, [], false, false));

    private static IReadOnlyDictionary<string, RowTemplate> Compute(params MergedRow[] rows) =>
        RowTemplates.Compute(Junction, rows, candidateField: 1, rootField: "building");

    private static readonly MergedRow[] Five =
    [
        Row("b1", "e", "A", 20, 10),
        Row("b2", "e", "A", 20, 15),
        Row("b3", "e", "A", 30, 15),
        Row("b4", "e", "B", 20, 15),
        Row("b5", "e", "B", 20, 15),
    ];

    [Fact]
    public void The_template_narrows_field_by_field_and_is_a_real_row()
    {
        var template = Compute(Five)["e"];

        Assert.Equal(("A", "20", "10"), (template.Values["scope"], template.Values["value"], template.Values["damaged"]));
    }

    [Fact]
    public void Project_rows_do_not_count()
    {
        var template = Compute([.. Five, Row("p1", "e", "B", 30, 15, ProjectSource), Row("p2", "e", "B", 30, 15, ProjectSource)])["e"];

        Assert.Equal("A", template.Values["scope"]);
        Assert.Equal(5, template.Stats["value"].Rows);
    }

    [Fact]
    public void A_candidate_with_project_rows_only_has_no_template()
    {
        Assert.False(Compute(Row("p1", "e", "A", 20, 10, ProjectSource)).ContainsKey("e"));
    }

    [Fact]
    public void A_row_with_an_empty_candidate_does_not_count()
    {
        var templates = Compute(Row("b1", "", "A", 20, 10), Row("b2", "e", "B", 5, 5));

        Assert.False(templates.ContainsKey(""));
        Assert.Equal("B", templates["e"].Values["scope"]);
    }

    [Fact]
    public void Keys_the_candidate_and_the_root_field_are_no_template_fields()
    {
        var template = Compute(Five)["e"];

        Assert.Equal(["scope", "value", "damaged"], template.Values.Keys.ToArray());
        Assert.Equal(["scope", "value", "damaged"], template.Stats.Keys.ToArray());
    }

    [Fact]
    public void Stats_count_all_rows_of_the_candidate()
    {
        var stats = Compute(Five)["e"].Stats;

        Assert.Equal(new FieldStats("value", "20", 4, 5, "20", "30"), stats["value"]);
        Assert.Equal(new FieldStats("scope", "A", 3, 5, null, null), stats["scope"]);
    }

    [Fact]
    public void The_range_is_numeric_not_textual()
    {
        var stats = Compute(Row("b1", "e", "A", -12, 0), Row("b2", "e", "A", 3, 0), Row("b3", "e", "A", 20, 0), Row("b4", "e", "A", 0.5f, 0))["e"].Stats;

        Assert.Equal(("-12", "20"), (stats["value"].Min, stats["value"].Max));
    }

    [Fact]
    public void An_empty_most_common_value_stays_empty()
    {
        Assert.Equal(string.Empty, Compute(Row("b1", "e", "", 20, 10))["e"].Values["scope"]);
    }

    [Fact]
    public void Field_names_are_looked_up_ignoring_case()
    {
        var template = Compute(Five)["e"];

        Assert.Equal("A", template.Values["SCOPE"]);
        Assert.True(template.Stats.ContainsKey("Value"));
    }

    [Fact]
    public void Each_candidate_gets_its_own_template()
    {
        var templates = Compute([.. Five, Row("b6", "f", "C", 1, 1)]);

        Assert.Equal(["e", "f"], templates.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("C", templates["f"].Values["scope"]);
    }
}
