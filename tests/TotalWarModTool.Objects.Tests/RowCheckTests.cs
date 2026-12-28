using static TotalWarModTool.Objects.Tests.TestSchema;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects.Tests;

public class RowCheckTests
{
    private static readonly ReferenceGraph Graph = ReferenceGraph.Build(
        Build(
            ("units_tables", 1, [Field("unit", key: true)]),
            ("buildings_tables", 1, [Field("key", key: true)]),
            ("allowed_tables", 1,
            [
                Field("building", reference: ("buildings", "key")),
                Field("unit", reference: ("units", "unit")),
                Field("key", FieldType.I32, key: true),
                Field("note", reference: ("note_texts", "key")),
                Field("scope"),
            ])),
        GameTableVersions.Empty);

    private readonly HashSet<(string, string, string)> _existing =
    [
        ("buildings_tables", "key", "b1"),
        ("units_tables", "unit", "u1"),
    ];

    private readonly List<(string, string, string)> _asked = [];

    private ReferenceAnswer Lookup(string table, string column, string value)
    {
        _asked.Add((table, column, value));
        return _existing.Contains((table, column, value)) ? ReferenceAnswer.Found : ReferenceAnswer.Missing;
    }

    private static RowProvenance P(bool duplicate = false, bool older = false) =>
        new(new TableSource(SourceKind.Mod, "mod.pack", "mod.pack"), [], older, duplicate);

    private IReadOnlyList<RowFinding> Check(object?[] cells, RowProvenance? provenance = null, params RequiredField[] required) =>
        RowCheck.Check("allowed_tables", Graph.Current("allowed_tables")!, cells, provenance ?? P(), Graph, Lookup, required);

    private static RowFinding Missing(string field, string value, string table, string column) =>
        new(RowFindingKind.ReferenceNotFound, field, value, table, column, Certain: true);

    private static RowFinding Required(string field, string value, bool certain) =>
        new(RowFindingKind.RequiredValueEmpty, field, value, null, null, certain);

    [Fact]
    public void A_row_with_resolving_references_has_no_findings()
    {
        Assert.Empty(Check(["b1", "u1", 7, "", "x"]));
    }

    [Fact]
    public void A_missing_reference_is_a_certain_finding()
    {
        var findings = Check(["b1", "u_gone", 7, "", "x"]);

        Assert.Equal([Missing("unit", "u_gone", "units_tables", "unit")], findings);
        Assert.Contains(("units_tables", "unit", "u_gone"), _asked);
    }

    [Theory]
    [InlineData(ReferenceAnswer.Found, null, false)]
    [InlineData(ReferenceAnswer.Missing, RowFindingKind.ReferenceNotFound, true)]
    [InlineData(ReferenceAnswer.MissingUncertain, RowFindingKind.ReferenceNotFound, false)]
    [InlineData(ReferenceAnswer.Unknown, RowFindingKind.ReferenceUnchecked, false)]
    public void Each_answer_of_the_lookup_gives_its_finding(ReferenceAnswer answer, RowFindingKind? kind, bool certain)
    {
        var findings = RowCheck.Check("allowed_tables", Graph.Current("allowed_tables")!, ["", "u1", 7, "", "x"], P(), Graph,
            (_, _, _) => answer, []);

        RowFinding[] expected = kind is { } k ? [new(k, "unit", "u1", "units_tables", "unit", certain)] : [];
        Assert.Equal(expected, findings);
    }

    [Fact]
    public void An_empty_reference_is_no_finding()
    {
        Assert.Empty(Check(["", "", 7, "", "x"]));
        Assert.Empty(_asked);
    }

    [Fact]
    public void A_reference_to_a_table_outside_the_schema_is_unchecked()
    {
        var findings = Check(["b1", "u1", 7, "n1", "x"]);

        Assert.Equal([new RowFinding(RowFindingKind.ReferenceUnchecked, "note", "n1", "note_texts", "key", false)], findings);
        Assert.DoesNotContain(_asked, a => a.Item3 == "n1");
    }

    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "")]
    [InlineData(true, "  ")]
    [InlineData(false, "  ")]
    public void An_empty_required_field_inherits_certain(bool certain, string value)
    {
        var findings = Check(["b1", "u1", 7, "", value], null, new RequiredField("ALLOWED_TABLES", "Scope", certain));

        Assert.Equal([Required("scope", value, certain)], findings);
    }

    [Fact]
    public void A_required_field_of_another_table_does_not_count()
    {
        Assert.Empty(Check(["b1", "u1", 7, "", ""], null, new RequiredField("units_tables", "scope", true)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_field_required_more_than_once_is_reported_once_and_certain_when_any_rule_is(bool first, bool second)
    {
        var findings = Check(["b1", "u1", 7, "", ""], null,
            new RequiredField("allowed_tables", "scope", first),
            new RequiredField("Allowed_Tables", "SCOPE", second));

        Assert.Equal([Required("scope", "", true)], findings);
    }

    [Fact]
    public void An_empty_required_reference_is_only_reported_as_required()
    {
        var findings = Check(["b1", "", 7, "", "x"], null, new RequiredField("allowed_tables", "unit", true));

        Assert.Equal([Required("unit", "", true)], findings);
    }

    [Fact]
    public void Duplicate_and_older_layout_are_uncertain_row_findings_at_the_end()
    {
        var findings = Check(["b1", "u_gone", 7, "", "x"], P(duplicate: true, older: true));

        Assert.Equal(
            [
                Missing("unit", "u_gone", "units_tables", "unit"),
                new RowFinding(RowFindingKind.DuplicateKey, null, "", null, null, false),
                new RowFinding(RowFindingKind.OlderTableVersion, null, "", null, null, false),
            ],
            findings);
    }

    [Fact]
    public void Findings_follow_the_field_order()
    {
        var findings = Check(["b_gone", "u_gone", 7, "", "x"]);

        Assert.Equal(
            [Missing("building", "b_gone", "buildings_tables", "key"), Missing("unit", "u_gone", "units_tables", "unit")],
            findings);
    }

    [Fact]
    public void An_integer_reference_is_compared_as_formatted_text()
    {
        var graph = ReferenceGraph.Build(
            Build(
                ("numbers_tables", 1, [Field("id", FieldType.I32, key: true)]),
                ("users_tables", 1, [Field("number", FieldType.I32, reference: ("numbers", "id"))])),
            GameTableVersions.Empty);

        RowCheck.Check("users_tables", graph.Current("users_tables")!, [42], P(), graph, Lookup, []);

        Assert.Equal([("numbers_tables", "id", "42")], _asked);
    }
}
