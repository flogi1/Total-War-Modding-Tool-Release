using TotalWarModTool.GameProfiles;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.BlockFixture;
using static TotalWarModTool.Objects.Tests.ThroughFixture;

namespace TotalWarModTool.Objects.Tests;

public class ThroughDiffTests
{
    private static readonly string[] Head = ["traits t1", "  key = t1", "  icon = ic"];
    private static readonly string[] LevelSection = ["", "trait_levels", "  key = t1_1", "    rank = 1", "  key = t1_2", "    rank = 1"];

    private static readonly string[] FirstEffect = ["  level = t1_1  effect = e_a", "    scope = own", "    value = 8"];
    private static readonly string[] SecondEffect = ["  level = t1_2  effect = e_a", "    scope = own", "    value = 8"];

    private static ObjectView Start() => ThroughFixture.View(["t1_1", "t1_2"], ("t1_1", "e_a"), ("t1_2", "e_a"));

    private static ObjectChanges Changes(ObjectView view, string text, ReferenceExists? exists = null, CategoryDefinition? category = null)
    {
        category ??= ThroughFixture.Category;
        return ObjectDiff.Compute(view, ObjectTextParser.Parse(text, view, category, ThroughFixture.Graph), category, ThroughFixture.Graph, exists);
    }

    /// <summary>The unchanged head and level section, then the effect section with the given rows.</summary>
    private static string WithEffects(params string[] rows) => Lines([.. Head, .. LevelSection, "", "level_effects", .. rows]);

    private static int LineOf(string text, string line) => Array.IndexOf(text.Split('\n'), line) + 1;

    [Fact]
    public void The_unchanged_block_gives_no_change()
    {
        var view = Start();

        var changes = Changes(view, ObjectText.RenderBlock(view, ThroughFixture.Category).Text);

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_changed_value_is_a_set()
    {
        var text = WithEffects(["  level = t1_1  effect = e_a", "    scope = enemy", "    value = 8", .. SecondEffect]);

        var changes = Changes(Start(), text);

        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Set, Effects, "level", "t1_1"), (row.Kind, row.Table, row.RootField, row.RootValue));
        Assert.Equal(["scope"], row.ChangedFields);
        Assert.Equal(["t1_1", "e_a", "enemy", "8"], row.Cells);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_new_row_is_an_insert_with_the_parent_from_the_row()
    {
        var text = WithEffects([.. FirstEffect, .. SecondEffect, "  level = t1_2  effect = e_b"]);

        var changes = Changes(Start(), text);

        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Insert, Effects, "level", "t1_2"), (row.Kind, row.Table, row.RootField, row.RootValue));
        Assert.Equal(["t1_2", "e_b", "", "0"], row.Cells);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void The_same_effect_at_two_levels_is_two_rows()
    {
        var text = WithEffects([.. FirstEffect, .. SecondEffect, "  level = t1_1  effect = e_b", "  level = t1_2  effect = e_b"]);

        var changes = Changes(Start(), text);

        Assert.Equal([(RowChangeKind.Insert, "t1_1"), (RowChangeKind.Insert, "t1_2")], changes.Rows.Select(r => (r.Kind, r.RootValue!)));
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_repeated_pair_is_reported()
    {
        var text = WithEffects([.. FirstEffect, .. FirstEffect, .. SecondEffect]);

        var changes = Changes(Start(), text);

        Assert.Equal(DiagnosticKind.KeyRepeated, Assert.Single(changes.Diagnostics).Kind);
        Assert.Empty(changes.Rows);
    }

    [Fact]
    public void A_removed_row_is_a_delete()
    {
        var changes = Changes(Start(), WithEffects(FirstEffect));

        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Delete, Effects, "level", "t1_2"), (row.Kind, row.Table, row.RootField, row.RootValue));
        Assert.Equal(["t1_2", "e_a", "own", "8"], row.Cells);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_removed_section_deletes_all_its_rows()
    {
        var changes = Changes(Start(), Lines([.. Head, .. LevelSection]));

        Assert.Equal(
            [(RowChangeKind.Delete, "level", "t1_1", 0), (RowChangeKind.Delete, "level", "t1_2", 0)],
            changes.Rows.Select(r => (r.Kind, r.RootField!, r.RootValue!, r.Line)));
        Assert.Empty(changes.Diagnostics);
    }

    [Theory]
    [InlineData("  effect = e_b", "  effect = e_b")]
    [InlineData("  level =   effect = e_b", "  level =   effect = e_b")]
    public void A_row_without_a_parent_is_an_error(string head, string reportedLine)
    {
        // The second effect stands there without its level: neither it nor the row it was must become a change.
        var text = WithEffects([.. FirstEffect, head, "    scope = own"]);

        var changes = Changes(Start(), text);

        var diagnostic = Assert.Single(changes.Diagnostics);
        Assert.Equal((DiagnosticKind.ParentMissing, DiagnosticSeverity.Error, "level (trait_levels)", LineOf(text, reportedLine)),
            (diagnostic.Kind, diagnostic.Severity, diagnostic.Detail, diagnostic.Line));
        Assert.Empty(changes.Rows);
    }

    [Fact]
    public void A_parent_error_is_on_the_line_of_the_parent_field()
    {
        var text = WithEffects([.. FirstEffect, .. SecondEffect, "  effect = e_b", "    level = t1_9"]);

        var changes = Changes(Start(), text);

        var diagnostic = Assert.Single(changes.Diagnostics);
        Assert.Equal((DiagnosticKind.ParentNotInBlock, LineOf(text, "    level = t1_9")), (diagnostic.Kind, diagnostic.Line));
    }

    [Theory]
    [InlineData("typo", "t1_9")]
    [InlineData("level removed", "t1_2")]
    [InlineData("level renamed", "t1_2")]
    [InlineData("level section removed", "t1_1")]
    public void A_parent_that_is_not_in_the_block_is_an_error(string change, string value)
    {
        string[] levels = change switch
        {
            "level removed" => ["", "trait_levels", "  key = t1_1", "    rank = 1"],
            "level renamed" => ["", "trait_levels", "  key = t1_1", "    rank = 1", "  key = t1_3", "    rank = 1"],
            "level section removed" => [],
            _ => LevelSection,
        };
        string[] first = change == "typo" ? ["  level = t1_9  effect = e_a", "    scope = own", "    value = 8"] : FirstEffect;
        var text = Lines([.. Head, .. levels, "", "level_effects", .. first, .. SecondEffect]);

        var changes = Changes(Start(), text);

        Assert.True(changes.HasErrors);
        Assert.All(changes.Diagnostics, d => Assert.Equal((DiagnosticKind.ParentNotInBlock, DiagnosticSeverity.Error), (d.Kind, d.Severity)));
        Assert.Contains("'" + value + "' (trait_levels)", changes.Diagnostics.Select(d => d.Detail));
        // No effect row changes: the rows with the error take no part, and no row the user did not remove is deleted.
        Assert.DoesNotContain(changes.Rows, r => r.Table == Effects);
    }

    [Fact]
    public void A_row_with_a_parent_error_gets_no_other_diagnostic_and_no_text()
    {
        var text = WithEffects([.. FirstEffect, .. SecondEffect, "  level = t1_9", "    value = many", "    note = \"x\""]);

        var changes = Changes(Start(), text);

        Assert.Equal(DiagnosticKind.ParentNotInBlock, Assert.Single(changes.Diagnostics).Kind);
        Assert.True(changes.IsEmpty);
    }

    [Fact]
    public void A_new_level_and_its_effect_in_one_text_is_no_error()
    {
        var text = Lines([.. Head, .. LevelSection, "  key = t1_3", "    rank = 3", "", "level_effects", .. FirstEffect, .. SecondEffect,
            "  level = t1_3  effect = e_a"]);

        var changes = Changes(Start(), text, (_, _, value) => value != "t1_3");

        Assert.Equal([(RowChangeKind.Insert, Levels), (RowChangeKind.Insert, Effects)], changes.Rows.Select(r => (r.Kind, r.Table)));
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void The_other_references_of_a_passed_through_row_are_checked()
    {
        var text = WithEffects([.. FirstEffect, .. SecondEffect, "  level = t1_2  effect = ghost"]);

        var changes = Changes(Start(), text, (_, _, value) => value != "ghost");

        var diagnostic = Assert.Single(changes.Diagnostics);
        Assert.Equal(DiagnosticKind.ReferenceNotFound, diagnostic.Kind);
        Assert.Contains("ghost", diagnostic.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_renamed_level_with_its_effects_is_delete_and_insert()
    {
        var text = Lines([.. Head, "", "trait_levels", "  key = t1_1", "    rank = 1", "  key = t1_3", "    rank = 1", "", "level_effects",
            .. FirstEffect, "  level = t1_3  effect = e_a", "    scope = own", "    value = 8"]);

        var changes = Changes(Start(), text);

        Assert.Equal(
            [(RowChangeKind.Insert, Levels), (RowChangeKind.Delete, Levels), (RowChangeKind.Insert, Effects), (RowChangeKind.Delete, Effects)],
            changes.Rows.Select(r => (r.Kind, r.Table)));
        Assert.Equal(["t1_3", "t1_2"], changes.Rows.Where(r => r.Table == Effects).Select(r => r.RootValue!));
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void The_levels_may_stand_below_the_effects()
    {
        var text = Lines([.. Head, "", "level_effects", .. FirstEffect, .. SecondEffect, .. LevelSection]);

        var changes = Changes(Start(), text);

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_parent_key_with_trailing_whitespace_matches()
    {
        var view = ThroughFixture.View(["t1_1 "], ("t1_1 ", "e_a"));

        var changes = Changes(view, ObjectText.RenderBlock(view, ThroughFixture.Category).Text);

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_new_row_under_a_parent_key_with_trailing_whitespace_takes_the_stored_key()
    {
        // The block trims every value, but the built object finds the rows of a level by its exact key.
        var view = ThroughFixture.View(["t1_1 "], ("t1_1 ", "e_a"));
        var text = ObjectText.RenderBlock(view, ThroughFixture.Category).Text + "\n  level = t1_1  effect = e_b";

        var changes = Changes(view, text);

        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Insert, "t1_1 ", "t1_1 "), (row.Kind, row.Cells[0], row.RootValue));
        Assert.Empty(changes.Diagnostics);
    }

    [Theory]
    [InlineData("t1_1", "t1_2 ")]
    [InlineData("t1_1 ", "t1_2")]
    public void A_row_moved_by_a_parent_field_outside_the_key_takes_the_stored_key(string from, string to)
    {
        var graph = ReferenceGraph.Build(TestSchema.Build(
            (ThroughFixture.Root, 1, [TestSchema.Field("key", key: true), TestSchema.Field("icon")]),
            (Levels, 1, [TestSchema.Field("key", key: true), TestSchema.Field("trait", reference: ("traits", "key")), TestSchema.Field("rank", FieldType.I32)]),
            (Effects, 1, [TestSchema.Field("id", key: true), TestSchema.Field("level", reference: ("trait_levels", "key")), TestSchema.Field("value", FieldType.I32)])),
            GameTableVersions.Empty);
        var effect = new ObjectRow(
            [
                Val("id", "a", key: true),
                Val("level", from, refTable: "trait_levels", refColumn: "key", target: Id(Levels, from)),
                Val("value", "8", FieldType.I32),
            ],
            From(Vanilla), Id(Effects, "a"), null);
        var start = ThroughFixture.View([from, to]);
        var view = start with
        {
            Sections = [.. start.Sections, new ObjectSection(Effects, "level", false, [effect]) { Through = new SectionParent(Levels, "trait") }],
        };
        var text = ObjectText.RenderBlock(view, ThroughFixture.Category).Text
            .Replace("level = " + from.TrimEnd(), "level = " + to.TrimEnd(), StringComparison.Ordinal);

        var changes = ObjectDiff.Compute(view, ObjectTextParser.Parse(text, view, ThroughFixture.Category, graph), ThroughFixture.Category, graph, null);

        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Set, to), (row.Kind, row.Cells[1]));
        Assert.Equal(["level"], row.ChangedFields);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_head_without_rows_changes_nothing()
    {
        var changes = Changes(ThroughFixture.View(["t1_1", "t1_2"]), WithEffects());

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_text_of_a_passed_through_row_gets_the_key_of_all_its_key_values()
    {
        var changes = Changes(Start(), WithEffects([.. FirstEffect, "    note = \"x\"", .. SecondEffect]));

        var text = Assert.Single(changes.Texts);
        Assert.Equal((TextChangeKind.Insert, "level_effects_note_t1_1e_a", "x"), (text.Kind, text.Key, text.Text));
        Assert.Empty(changes.Rows);
    }

    [Fact]
    public void A_text_key_request_of_a_passed_through_row_wishes_the_parent_value()
    {
        var category = ThroughFixture.Category with
        {
            TextFields = [new CategoryTextField(Effects, "scope", new TextRef("scope_texts", "text"))],
        };
        var text = WithEffects([.. FirstEffect, .. SecondEffect, "  level = t1_2  effect = e_b", "    scope = \"New\""]);

        var changes = Changes(Start(), text, category: category);

        var request = Assert.Single(changes.TextKeyRequests);
        Assert.Equal(("scope", "t1_2", "New"), (request.Field, request.WishKey, request.Text));
    }
}
