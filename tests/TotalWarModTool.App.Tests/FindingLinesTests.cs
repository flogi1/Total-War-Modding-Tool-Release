using TotalWarModTool.Localization;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App.Tests;

public class FindingLinesTests
{
    private static readonly AppTexts Texts = new(new UiText(Path.Combine(RepoRoot.Find(), "locales")));

    private static readonly TableSource Source = new(SourceKind.Project, "Flo", "flo");

    [Fact]
    public void A_missing_reference_names_field_value_and_short_target()
    {
        var finding = new RowFinding(RowFindingKind.ReferenceNotFound, "to", "missing", "levels_tables", "level_name", true);

        Assert.Equal(new FindingLine("to = missing", "This value does not exist in levels.level_name.", false),
            FindingLines.Of(finding, Texts));
    }

    [Fact]
    public void An_uncertain_finding_is_marked()
    {
        var finding = new RowFinding(RowFindingKind.RequiredValueEmpty, "to", string.Empty, null, null, false);

        Assert.Equal(new FindingLine("to = ", "uncertain: This field must not be empty.", true), FindingLines.Of(finding, Texts));
    }

    [Fact]
    public void A_row_finding_has_no_field()
    {
        var finding = new RowFinding(RowFindingKind.DuplicateKey, null, string.Empty, null, null, true);

        Assert.Equal(new FindingLine(string.Empty, "The key occurs more than once in this source.", false), FindingLines.Of(finding, Texts));
    }

    [Fact]
    public void A_problem_without_file_names_the_source_only()
    {
        Assert.Equal("Flo", FindingLines.ProblemText(new SourceProblem(Source, string.Empty, SourceProblemKind.Unreadable, "boom"), Texts));
        Assert.Equal("Flo: db/x_tables/a",
            FindingLines.ProblemText(new SourceProblem(Source, "db/x_tables/a", SourceProblemKind.Unreadable, "boom"), Texts));
    }

    [Fact]
    public void Control_characters_are_escaped()
    {
        var finding = new RowFinding(RowFindingKind.ReferenceNotFound, "to\n", "x\u0007", "a\n_tables", "c\n", true);

        Assert.Equal(new FindingLine("to\\u000A = x\\u0007", "This value does not exist in a\\u000A.c\\u000A.", false),
            FindingLines.Of(finding, Texts));
        Assert.Equal("s\\u000A: e\\u0007", FindingLines.ProblemText(
            new SourceProblem(Source with { Name = "s\n" }, "e\u0007", SourceProblemKind.Unreadable, "boom"), Texts));
        Assert.Equal("Show in object: o\\u000A k\\u0007", FindingLines.TargetLabel(new ObjectId("o\n_tables", ["k\u0007"]), Texts));
        Assert.Equal(string.Empty, FindingLines.Safe(null));
        Assert.Equal(string.Empty, FindingLines.ShortTable(null));
        Assert.Equal("t\\u0007", FindingLines.ShortTable("t\u0007_tables"));
    }

    [Fact]
    public void Every_jump_outcome_but_None_has_a_text()
    {
        Assert.Equal(string.Empty, FindingLines.JumpText(JumpOutcome.None, Texts));
        Assert.All(Enum.GetValues<JumpOutcome>().Where(outcome => outcome != JumpOutcome.None),
            outcome => Assert.NotEmpty(FindingLines.JumpText(outcome, Texts)));
    }
}
