using TotalWarModTool.Editing;
using TotalWarModTool.Objects;
using TotalWarModTool.Tables;
using TotalWarModTool.UndoRedo;
using TotalWarModTool.Workspace;
using static TotalWarModTool.App.Tests.ObjectApplySetup;

namespace TotalWarModTool.App.Tests;

public class ObjectApplyControllerTests
{
    private const string ProjectFileA = @"db\x_tables\a.tsv";

    // The text of x_tables:k1 in the fixture, line by line (1-based line numbers of the diagnostics):
    //   1 x k1 / 2   key = k1 / 3   label = First / 4 (blank) / 5 y / 6   value = 1 / 7 (blank) / 8   value = 2
    private const string LabelLine = "  label = First";
    private const string ValueOne = "  value = 1";
    private const string SecondRow = "\n\n  value = 2";

    private static (string RelativeFile, string Table, object?[][] Rows) AFile(params object?[][] rows) => (ProjectFileA, "x_tables", rows);

    private static void AssertNothingWritten(Setup setup, ObjectTabViewModel tab)
    {
        Assert.False(setup.History.CanUndo);
        Assert.True(tab.HasUnappliedText);
        Assert.Null(tab.ResultLine);
        Assert.Contains(setup.Texts.ObjectsApplyChecking, setup.Runner.Titles);
        Assert.DoesNotContain(setup.Texts.ObjectsApplyWriting, setup.Runner.Titles);
    }

    [Fact] public async Task Applying_a_changed_field_writes_an_override_row_rebuilds_the_tab_and_records_one_step()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        var changedFor = new List<Guid>();
        setup.Apply.FilesChanged += (_, id) => changedFor.Add(id);
        Edit(tab, LabelLine, "  label = Changed");

        await ApplyAsync(tab);

        Assert.Contains(setup.Texts.ObjectsApplyChecking, setup.Runner.Titles);
        Assert.Contains(setup.Texts.ObjectsApplyWriting, setup.Runner.Titles);
        Assert.Equal(setup.Texts.ObjectsBuilding("k1"), setup.Runner.Titles[^1]);
        var rows = setup.RowsOf(ProjectFileA);
        Assert.Equal(["k2", "k1"], rows.Select(row => (string)row[0]!));
        Assert.Equal("Changed", rows[1][1]);
        var step = Assert.IsType<FileContentsStep>(setup.History.NextUndo);
        Assert.Equal([ProjectFileA], step.Files);
        Assert.Equal(SourceKind.Project, tab.Result!.View.Root!.Provenance.Source.Kind);
        Assert.False(tab.HasUnappliedText);
        Assert.StartsWith("1 rows in 1 files changed", tab.ResultLine);
        Assert.Empty(setup.Dialogs.Messages);
        Assert.Empty(setup.Dialogs.TargetAsks);
        Assert.Equal([setup.Project.Id], changedFor);
        Assert.Contains("label = Changed", tab.Text);
    }

    [Fact] public async Task Applying_without_a_project_file_creates_one_named_after_the_project_and_the_result_line_names_it()
    {
        using var setup = await CreateAsync();
        var tab = await ShowK1Async(setup);
        var changedFor = new List<Guid>();
        setup.Apply.FilesChanged += (_, id) => changedFor.Add(id);
        Edit(tab, LabelLine, "  label = Changed");

        await ApplyAsync(tab);

        var created = Assert.Single(Directory.GetFiles(Path.Combine(setup.Project.Folder, "pack", "db", "x_tables")));
        Assert.Equal(".tsv", Path.GetExtension(created));
        Assert.Contains(@"db\x_tables\" + Path.GetFileName(created), tab.ResultLine);
        Assert.Contains("1 files created", tab.ResultLine);
        Assert.Equal([setup.Project.Id], changedFor);
        Assert.False(tab.HasUnappliedText);
    }

    // The check before the run finds what the text cannot be written with: the apply refuses at once, with no dialog and no run.
    private static void AssertRefusedByTheCheck(Setup setup, ObjectTabViewModel tab)
    {
        Assert.Empty(setup.Dialogs.Messages);
        Assert.False(setup.History.CanUndo);
        Assert.True(tab.HasUnappliedText);
        Assert.Null(tab.ResultLine);
        Assert.DoesNotContain(setup.Texts.ObjectsApplyChecking, setup.Runner.Titles);
        Assert.DoesNotContain(setup.Texts.ObjectsApplyWriting, setup.Runner.Titles);
    }

    [Fact] public async Task Apply_checks_first_and_refuses_without_a_dialog_when_the_check_has_errors()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        var before = File.ReadAllText(setup.ProjectFile(ProjectFileA));
        Edit(tab, LabelLine, LabelLine + "\n  garbage");
        Assert.Equal(0, tab.ErrorCount);

        await ApplyAsync(tab);

        Assert.True(tab.ErrorCount > 0);
        Assert.Contains(tab.Diagnostics, d => d.Kind == DiagnosticKind.UnknownLineForm && d.Line == 4);
        Assert.Contains(setup.Game.Log.Infos, entry => entry.Contains(setup.Texts.ObjectsApplyErrors(tab.ErrorCount), StringComparison.Ordinal));
        Assert.Equal(before, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
        AssertRefusedByTheCheck(setup, tab);
    }

    [Fact] public async Task A_type_error_is_refused_by_the_check_with_its_line_and_kind()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, ValueOne, "  value = abc");

        await ApplyAsync(tab);

        var error = Assert.Single(tab.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal((6, DiagnosticKind.InvalidValue), (error.Line, error.Kind));
        AssertRefusedByTheCheck(setup, tab);
    }

    [Fact] public async Task A_text_that_differs_only_in_trailing_whitespace_is_refused_as_nothing_changed()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        var before = File.ReadAllText(setup.ProjectFile(ProjectFileA));
        Edit(tab, LabelLine, LabelLine + "   ");

        await ApplyAsync(tab);

        Assert.True(tab.IsDiffEmpty);
        Assert.Equal(setup.Texts.ObjectsApplyNoChanges, tab.ApplyDisabledReason);
        Assert.Equal(before, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
        AssertRefusedByTheCheck(setup, tab);
    }

    [Fact] public async Task Several_project_files_ask_which_one_and_cancelling_the_target_question_writes_nothing()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]), (@"db\x_tables\b.tsv", "x_tables", [["k3", "Other"]]));
        var tab = await ShowK1Async(setup);
        var beforeA = File.ReadAllText(setup.ProjectFile(ProjectFileA));
        var beforeB = File.ReadAllText(setup.ProjectFile(@"db\x_tables\b.tsv"));
        Edit(tab, LabelLine, "  label = Changed");

        await ApplyAsync(tab);

        var ask = Assert.Single(setup.Dialogs.TargetAsks);
        Assert.Equal(("x_tables", false), (ask.TableOrLoc, ask.IsLoc));
        Assert.Equal([ProjectFileA, @"db\x_tables\b.tsv"], ask.Candidates);
        Assert.Equal(beforeA, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
        Assert.Equal(beforeB, File.ReadAllText(setup.ProjectFile(@"db\x_tables\b.tsv")));
        AssertNothingWritten(setup, tab);

        setup.Dialogs.TargetAnswer = candidates => candidates.Single(candidate => candidate.EndsWith("b.tsv", StringComparison.Ordinal));
        await ApplyAsync(tab);

        Assert.Equal(2, setup.Dialogs.TargetAsks.Count);
        Assert.Equal(["k3", "k1"], setup.RowsOf(@"db\x_tables\b.tsv").Select(row => (string)row[0]!));
        Assert.Equal(beforeA, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
        Assert.False(tab.HasUnappliedText);
    }

    [Fact] public async Task Deleting_a_vanilla_row_asks_for_the_copy_and_cancelling_the_copy_question_writes_nothing()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, SecondRow, string.Empty);

        await ApplyAsync(tab);

        var copy = Assert.Single(setup.Dialogs.CopyAsks);
        var line = Assert.Single(copy);
        Assert.Contains("data__", line);
        Assert.Contains("2 rows", line);
        Assert.False(File.Exists(setup.ProjectFile(@"db\y_tables\data__.tsv")));
        AssertNothingWritten(setup, tab);

        setup.Dialogs.CopiesAnswer = true;
        await ApplyAsync(tab);

        Assert.Equal(2, setup.Dialogs.CopyAsks.Count);
        Assert.Single(setup.RowsOf(@"db\y_tables\data__.tsv"));
        Assert.Single(Assert.Single(tab.Result!.View.Sections).Rows);
        Assert.False(tab.HasUnappliedText);

        setup.History.Undo();
        await setup.Objects.BuildAsync(tab);

        Assert.Equal(2, Assert.Single(tab.Result!.View.Sections).Rows.Count);
        Assert.False(File.Exists(setup.ProjectFile(@"db\y_tables\data__.tsv")));
    }

    [Fact] public async Task An_unsaved_grid_tab_of_a_target_file_blocks_the_apply()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        await setup.Main.Main.OpenProjectFileAsync(setup.Project.Id, ProjectFileA);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        grid.Rows[0][1] = "Edited in the grid";
        Assert.True(grid.IsModified);
        var tab = await ShowK1Async(setup);
        var before = File.ReadAllText(setup.ProjectFile(ProjectFileA));
        Edit(tab, LabelLine, "  label = Changed");

        await ApplyAsync(tab);

        var (title, message) = Assert.Single(setup.Dialogs.Messages);
        Assert.Equal(setup.Texts.ObjectsApplyErrorsTitle, title);
        Assert.Equal(setup.Texts.ObjectsApplyGridUnsaved("db/x_tables/a.tsv"), message);
        Assert.Same(grid, setup.Tabs.SelectedTab);
        Assert.Equal(before, File.ReadAllText(setup.ProjectFile(ProjectFileA)));

        // The edit of the grid is the only step in the history; the apply recorded none.
        Assert.IsNotType<FileContentsStep>(setup.History.NextUndo);
        Assert.True(tab.HasUnappliedText);
        Assert.Null(tab.ResultLine);
        Assert.Contains(setup.Texts.ObjectsApplyChecking, setup.Runner.Titles);
        Assert.DoesNotContain(setup.Texts.ObjectsApplyWriting, setup.Runner.Titles);
    }

    [Fact] public async Task A_file_changed_between_snapshot_and_write_is_reported_and_nothing_is_written()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        const string Foreign = "someone else wrote a longer text than the file had before";
        setup.Runner.BeforeRun = title =>
        {
            if (title == setup.Texts.ObjectsApplyWriting)
            {
                File.WriteAllText(setup.ProjectFile(ProjectFileA), Foreign);
            }
        };
        Edit(tab, LabelLine, "  label = Changed");

        await ApplyAsync(tab);

        var (title, message) = Assert.Single(setup.Dialogs.Messages);
        Assert.Equal(setup.Texts.ObjectsApplyFailedTitle, title);
        Assert.Equal(setup.Texts.ObjectsApplyFileChanged(ProjectFileA), message);
        Assert.Equal(Foreign, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
        Assert.Contains(setup.Texts.ObjectsApplyWriting, setup.Runner.Titles);
        Assert.False(setup.History.CanUndo);
        Assert.True(tab.HasUnappliedText);
        Assert.Null(tab.ResultLine);
    }

    [Fact] public async Task A_file_that_cannot_be_written_restores_the_written_ones_and_names_the_problem()
    {
        // Two changed files: the label goes into a.tsv, the new y row into p.tsv. p.tsv is held open for reading, so it can be read but not written.
        using var setup = await CreateAsync(AFile(["k2", "Project label"]), (@"db\y_tables\p.tsv", "y_tables", [["k9", 5]]));
        var tab = await ShowK1Async(setup);
        var beforeA = File.ReadAllText(setup.ProjectFile(ProjectFileA));
        var beforeP = File.ReadAllText(setup.ProjectFile(@"db\y_tables\p.tsv"));
        FileStream? hold = null;
        setup.Runner.BeforeRun = title =>
        {
            if (title == setup.Texts.ObjectsApplyWriting)
            {
                hold = new FileStream(setup.ProjectFile(@"db\y_tables\p.tsv"), FileMode.Open, FileAccess.Read, FileShare.Read);
            }
        };
        Edit(tab, LabelLine, "  label = Changed");
        Edit(tab, "  value = 2", "  value = 2\n\n  value = 5");

        try
        {
            await ApplyAsync(tab);
        }
        finally
        {
            hold?.Dispose();
        }

        var (title, message) = Assert.Single(setup.Dialogs.Messages);
        Assert.Equal(setup.Texts.ObjectsApplyFailedTitle, title);
        Assert.StartsWith(setup.Texts.ObjectsApplyWriteFailed(string.Empty).TrimEnd(), message, StringComparison.Ordinal);
        Assert.Equal(beforeA, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
        Assert.Equal(beforeP, File.ReadAllText(setup.ProjectFile(@"db\y_tables\p.tsv")));
        Assert.False(setup.History.CanUndo);
        Assert.True(tab.HasUnappliedText);
        Assert.False(tab.IsStale);
    }

    [Fact] public async Task A_rollback_failure_names_every_file_and_its_state()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var failure = new WriteFailure(WriteFailureKind.RollbackFailed, null, "could not restore",
            [(ProjectFileA, WrittenFileState.RollbackFailed), (@"db\y_tables\p.tsv", WrittenFileState.RolledBack), (@"db\x_tables\z.tsv", WrittenFileState.Unchanged)]);

        var message = setup.Apply.FailureMessage(failure);

        Assert.StartsWith(setup.Texts.ObjectsApplyRollbackFailed("could not restore"), message);
        Assert.Contains(setup.Texts.ObjectsApplyFileState(ProjectFileA, setup.Texts.ObjectsFileStateRollbackFailed), message);
        Assert.Contains(setup.Texts.ObjectsApplyFileState(@"db\y_tables\p.tsv", setup.Texts.ObjectsFileStateRolledBack), message);
        Assert.Contains(setup.Texts.ObjectsApplyFileState(@"db\x_tables\z.tsv", setup.Texts.ObjectsFileStateUnchanged), message);
        Assert.Equal(setup.Texts.ObjectsApplyFileChanged("a"), setup.Apply.FailureMessage(new WriteFailure(WriteFailureKind.FileChanged, "a", "x", [])));
        Assert.Equal(setup.Texts.ObjectsApplyFileUnknown("a", "why"), setup.Apply.FailureMessage(new WriteFailure(WriteFailureKind.FileUnknown, "a", "why", [])));
    }

    [Fact] public async Task A_cancelled_write_leaves_the_text_unapplied()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        var before = File.ReadAllText(setup.ProjectFile(ProjectFileA));
        setup.Runner.BeforeRun = title =>
        {
            if (title == setup.Texts.ObjectsApplyWriting)
            {
                setup.Runner.CancelNext = true;
            }
        };
        Edit(tab, LabelLine, "  label = Changed");

        await ApplyAsync(tab);

        Assert.Contains(setup.Texts.ObjectsApplyWriting, setup.Runner.Titles);
        Assert.Equal(before, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
        Assert.False(setup.History.CanUndo);
        Assert.True(tab.HasUnappliedText);
        Assert.Null(tab.ResultLine);
        Assert.Empty(setup.Dialogs.Messages);
    }

    [Fact] public async Task An_apply_whose_tab_moved_on_meanwhile_writes_nothing()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        var before = File.ReadAllText(setup.ProjectFile(ProjectFileA));
        Edit(tab, LabelLine, "  label = Changed");
        setup.Dialogs.UnappliedAnswer = SaveChoice.Discard;
        var moved = false;
        setup.Runner.OnReport = (_, _) =>
        {
            if (!moved)
            {
                moved = true;
                tab.NavigateTo(new ObjectId("x_tables", ["k2"]), newTab: false);          // while the check of k1 runs
            }
        };

        await ApplyAsync(tab);

        Assert.True(moved);
        Assert.Equal("k2", tab.Current.JoinedKey);
        Assert.DoesNotContain(setup.Texts.ObjectsApplyWriting, setup.Runner.Titles);
        Assert.Equal(before, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
        Assert.False(setup.History.CanUndo);
        Assert.Contains(setup.Game.Log.Infos, entry => entry.Contains("moved on", StringComparison.Ordinal));
    }

    [Fact] public async Task Apply_is_disabled_without_an_active_project_and_the_reason_says_so()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        Assert.Null(tab.ApplyDisabledReason);

        Assert.True(setup.Main.Projects.Remove(setup.Project.Id).Ok);

        Assert.Equal(setup.Texts.ObjectsApplyNoProject, tab.ApplyDisabledReason);
        var titles = setup.Runner.Titles.Count;
        await setup.Apply.ApplyAsync(tab);
        Assert.Equal(titles, setup.Runner.Titles.Count);
        Assert.True(tab.HasUnappliedText);
        Assert.False(setup.History.CanUndo);
    }

    [Fact] public async Task Leave_asks_and_applies_discards_or_cancels()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Assert.True(await setup.Apply.LeaveAsync(tab));                         // nothing unapplied: no question
        Assert.Empty(setup.Dialogs.UnappliedAsks);

        Edit(tab, LabelLine, "  label = Changed");
        var changed = tab.Text;

        setup.Dialogs.UnappliedAnswer = SaveChoice.Cancel;
        Assert.False(await setup.Apply.LeaveAsync(tab));
        Assert.Equal(changed, tab.Text);
        Assert.Equal(["k1"], setup.Dialogs.UnappliedAsks);

        setup.Dialogs.UnappliedAnswer = SaveChoice.Discard;
        Assert.True(await setup.Apply.LeaveAsync(tab));
        Assert.Equal(tab.BaselineText, tab.Text);
        Assert.False(setup.History.CanUndo);

        Edit(tab, LabelLine, "  label = Changed");
        setup.Dialogs.UnappliedAnswer = SaveChoice.Save;
        Assert.True(await setup.Apply.LeaveAsync(tab));
        Assert.False(tab.HasUnappliedText);
        Assert.Equal("Changed", setup.RowsOf(ProjectFileA)[1][1]);
        Assert.True(setup.History.CanUndo);
    }

    [Fact] public async Task A_stale_tab_keeps_its_text_through_a_refresh_and_applies_it_afterwards()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        var edited = tab.Text;
        tab.MarkStale();
        Assert.Equal(setup.Texts.ObjectsApplyStale, tab.ApplyDisabledReason);

        tab.RefreshCommand.Execute(null);

        Assert.Empty(setup.Dialogs.UnappliedAsks);
        Assert.Equal((ObjectTabState.Ready, false, edited, true), (tab.State, tab.IsStale, tab.Text, tab.HasUnappliedText));
        Assert.Null(tab.ApplyDisabledReason);

        await setup.Apply.ApplyAsync(tab);

        Assert.False(tab.HasUnappliedText);
        Assert.Equal("Changed", setup.RowsOf(ProjectFileA)[1][1]);
    }

    [Fact] public async Task Leave_with_save_tells_the_reason_when_the_text_cannot_be_applied()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        tab.MarkStale();
        setup.Dialogs.UnappliedAnswer = SaveChoice.Save;

        Assert.False(await setup.Apply.LeaveAsync(tab));

        var (title, message) = Assert.Single(setup.Dialogs.Messages);
        Assert.Equal((setup.Texts.ObjectsApplyErrorsTitle, setup.Texts.ObjectsApplyStale), (title, message));
        Assert.True(tab.HasUnappliedText);
        Assert.False(setup.History.CanUndo);
    }

    [Fact] public async Task Warnings_of_the_diff_are_counted_in_the_result_line()
    {
        // A missing root field is a warning ("the field keeps its value"); the new y row is the real change.
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine + "\n", string.Empty);
        Edit(tab, "  value = 2", "  value = 2\n\n  value = 5");

        await ApplyAsync(tab);

        Assert.Empty(setup.Dialogs.Messages);
        Assert.EndsWith(setup.Texts.ObjectsApplyResultWarnings(1), tab.ResultLine);
        Assert.True(setup.History.CanUndo);
    }

    // An applied label change of k1 with the object tab and the step in the history; returns the tab.
    private static async Task<ObjectTabViewModel> AppliedAsync(Setup setup)
    {
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        await ApplyAsync(tab);
        Assert.IsType<FileContentsStep>(setup.History.NextUndo);
        return tab;
    }

    [Fact] public async Task Undo_of_an_apply_selects_and_rebuilds_the_tab_it_came_from()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await AppliedAsync(setup);
        await setup.Main.Main.OpenProjectFileAsync(setup.Project.Id, ProjectFileA);
        Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        var builds = setup.Builds("k1");

        setup.Main.Documents!.UndoCommand.Execute(null);

        Assert.Single(setup.RowsOf(ProjectFileA));
        Assert.Same(tab, setup.Tabs.SelectedTab);
        Assert.Equal(builds + 1, setup.Builds("k1"));
        Assert.Equal(SourceKind.Vanilla, tab.Result!.View.Root!.Provenance.Source.Kind);

        await setup.Main.Main.OpenProjectFileAsync(setup.Project.Id, ProjectFileA);
        setup.Main.Documents.RedoCommand.Execute(null);

        Assert.Equal(2, setup.RowsOf(ProjectFileA).Count);
        Assert.Same(tab, setup.Tabs.SelectedTab);
        Assert.Equal(builds + 2, setup.Builds("k1"));
        Assert.Equal(SourceKind.Project, tab.Result!.View.Root!.Provenance.Source.Kind);
    }

    [Fact] public async Task Undo_of_an_apply_whose_tab_is_closed_runs_and_selects_nothing()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await AppliedAsync(setup);
        setup.Tabs.CloseWithoutAsking(tab);
        Assert.Empty(setup.Objects.ObjectTabs);
        Assert.True(setup.History.CanUndo);
        var selected = setup.Tabs.SelectedTab;

        setup.Main.Documents!.UndoCommand.Execute(null);

        Assert.Single(setup.RowsOf(ProjectFileA));
        Assert.Empty(setup.Objects.ObjectTabs);
        Assert.Same(selected, setup.Tabs.SelectedTab);
        Assert.False(setup.History.CanUndo);
    }

    [Fact] public async Task Undo_of_an_apply_whose_tab_moved_on_to_another_object_rebuilds_nothing()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await AppliedAsync(setup);
        tab.NavigateTo(new ObjectId("x_tables", ["k2"]), newTab: false);
        Assert.Equal(ObjectTabState.Ready, tab.State);
        var builds = (setup.Builds("k1"), setup.Builds("k2"));

        setup.Main.Documents!.UndoCommand.Execute(null);

        Assert.Single(setup.RowsOf(ProjectFileA));
        Assert.Equal("k2", tab.Current.JoinedKey);
        Assert.Equal(builds, (setup.Builds("k1"), setup.Builds("k2")));
    }

    [Fact] public async Task Undo_of_an_apply_keeps_text_typed_since_and_marks_the_tab_stale()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await AppliedAsync(setup);
        Edit(tab, "  label = Changed", "  label = Typed after the apply");
        var typed = tab.Text;
        var builds = setup.Builds("k1");

        setup.Main.Documents!.UndoCommand.Execute(null);

        Assert.Single(setup.RowsOf(ProjectFileA));
        Assert.Equal(typed, tab.Text);
        Assert.True(tab.IsStale);
        Assert.Equal(builds, setup.Builds("k1"));
    }

    [Fact] public async Task Undo_of_an_apply_is_blocked_by_an_unsaved_grid_tab()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        await AppliedAsync(setup);
        await setup.Main.Main.OpenProjectFileAsync(setup.Project.Id, ProjectFileA);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        grid.Rows[0][1] = "Edited in the grid";
        Assert.True(grid.IsModified);

        // The edit of the grid sits on top of the apply in the history; leave only the apply there, as it is when that edit was discarded.
        setup.History.RemoveWhere(step => step is DocumentEdit);
        var applyStep = Assert.IsType<FileContentsStep>(setup.History.NextUndo);

        setup.Main.Documents!.UndoCommand.Execute(null);

        var (_, message) = Assert.Single(setup.Main.EditDialogs!.Messages);
        Assert.Equal(setup.Texts.FileTabUnsaved("db/x_tables/a.tsv"), message);
        Assert.Same(applyStep, setup.History.NextUndo);
        Assert.Equal(2, setup.RowsOf(ProjectFileA).Count);
        Assert.Same(grid, setup.Tabs.SelectedTab);
    }

    [Fact] public async Task Undo_of_an_apply_marks_the_open_grid_tab_of_the_file_as_changed_outside()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        await AppliedAsync(setup);
        await setup.Main.Main.OpenProjectFileAsync(setup.Project.Id, ProjectFileA);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.False(grid.IsStaleOutside);

        setup.Main.Documents!.UndoCommand.Execute(null);

        // The undo starts the check of the open files itself; it runs on a pool thread, so wait for its mark.
        for (var i = 0; i < 100 && !grid.IsStaleOutside; i++)
        {
            await Task.Delay(20);
        }

        Assert.True(grid.IsStaleOutside);
    }

    [Fact] public async Task Undo_of_an_apply_whose_file_changed_since_keeps_the_step_and_names_the_file()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        await AppliedAsync(setup);
        var foreign = File.ReadAllText(setup.ProjectFile(ProjectFileA)) + "# written by another program\n";
        File.WriteAllText(setup.ProjectFile(ProjectFileA), foreign);
        var step = setup.History.NextUndo;

        setup.Main.Documents!.UndoCommand.Execute(null);

        var (_, message) = Assert.Single(setup.Main.EditDialogs!.Messages);
        Assert.Contains(setup.Texts.FileContentsStepChanged(ProjectFileA), message);
        Assert.Same(step, setup.History.NextUndo);
        Assert.Equal(foreign, File.ReadAllText(setup.ProjectFile(ProjectFileA)));
    }

    [Fact] public async Task Closing_a_tab_with_unapplied_text_asks_first()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");

        setup.Dialogs.UnappliedAnswer = SaveChoice.Cancel;
        setup.Tabs.Close(tab);
        Assert.Contains(tab, setup.Tabs.Tabs);
        Assert.Equal(["k1"], setup.Dialogs.UnappliedAsks);
        Assert.True(tab.HasUnappliedText);

        setup.Dialogs.UnappliedAnswer = SaveChoice.Discard;
        setup.Tabs.Close(tab);
        Assert.DoesNotContain(tab, setup.Tabs.Tabs);
        Assert.Single(setup.RowsOf(ProjectFileA));
        Assert.False(setup.History.CanUndo);

        var again = await ShowK1Async(setup);
        Edit(again, LabelLine, "  label = Changed");
        setup.Dialogs.UnappliedAnswer = SaveChoice.Save;
        setup.Tabs.Close(again);

        // The apply ends with a check on a pool thread (no UI thread in the test), so the close follows a moment later.
        for (var i = 0; i < 100 && setup.Tabs.Tabs.Contains(again); i++)
        {
            await Task.Delay(20);
        }

        Assert.DoesNotContain(again, setup.Tabs.Tabs);
        Assert.Equal(2, setup.RowsOf(ProjectFileA).Count);
        Assert.True(setup.History.CanUndo);
        Assert.Equal(3, setup.Dialogs.UnappliedAsks.Count);
    }

    [Fact] public async Task Closing_a_tab_without_unapplied_text_and_a_grid_tab_do_not_ask_the_object_question()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        setup.Tabs.Close(tab);
        Assert.DoesNotContain(tab, setup.Tabs.Tabs);

        await setup.Main.Main.OpenProjectFileAsync(setup.Project.Id, ProjectFileA);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        grid.Rows[0][1] = "Edited in the grid";

        setup.Tabs.Close(grid);

        Assert.Empty(setup.Dialogs.UnappliedAsks);
        Assert.Single(setup.Main.EditDialogs!.UnsavedAsks);                     // the guard of the documents still answers for the grid
        Assert.Contains(grid, setup.Tabs.Tabs);
    }

    [Fact] public async Task Closing_the_app_asks_for_unapplied_text_before_the_documents_do()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        await setup.Main.Main.OpenProjectFileAsync(setup.Project.Id, ProjectFileA);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        grid.Rows[0][1] = "Edited in the grid";
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        var closes = 0;

        // Cancel: nothing is closed and the documents are not asked.
        setup.Dialogs.UnappliedAnswer = SaveChoice.Cancel;
        Assert.False(setup.Apply.RequestAppClose(() => closes++));
        Assert.Equal((0, 1), (closes, setup.Dialogs.UnappliedAsks.Count));
        Assert.Empty(setup.Main.EditDialogs!.UnsavedAsks);

        // Discard: the close is asked for; the next request passes and the documents are asked next.
        setup.Dialogs.UnappliedAnswer = SaveChoice.Discard;
        Assert.False(setup.Apply.RequestAppClose(() => closes++));
        Assert.Equal(1, closes);
        Assert.Equal(tab.BaselineText, tab.Text);
        Assert.True(setup.Apply.RequestAppClose(() => closes++));
        Assert.False(setup.Main.Documents!.RequestAppClose(() => closes++));
        Assert.Single(setup.Main.EditDialogs.UnsavedAsks);
        Assert.Equal(2, setup.Dialogs.UnappliedAsks.Count);
    }

    [Fact] public async Task Closing_the_app_without_unapplied_text_passes_without_asking()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        await ShowK1Async(setup);

        Assert.True(setup.Apply.RequestAppClose(() => { }));
        Assert.Empty(setup.Dialogs.UnappliedAsks);
    }

    [Fact] public async Task HasUnappliedText_tells_about_unapplied_text_without_asking()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Assert.False(setup.Apply.HasUnappliedText);

        Edit(tab, LabelLine, "  label = Changed");

        Assert.True(setup.Apply.HasUnappliedText);
        Assert.Empty(setup.Dialogs.UnappliedAsks);
        Assert.True(tab.HasUnappliedText);                                      // nothing was applied or discarded
    }

    [Fact] public async Task Closing_the_app_while_an_operation_runs_is_refused_without_asking()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        setup.Runner.IsRunning = true;

        Assert.False(setup.Apply.RequestAppClose(() => { }));

        Assert.Empty(setup.Dialogs.UnappliedAsks);
    }

    // ---- discarding a restored text ---------------------------------------------------------------------------------------------

    private static RestoredBase Restored() => new(string.Empty, null, null, new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));

    private static async Task<ObjectTabViewModel> RestoredTabAsync(Setup setup)
    {
        var tab = await ShowK1Async(setup);
        tab.RestoreText(tab.BaselineText + "\n  x = 1", Restored());
        return tab;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Discarding_a_restored_text_asks_first(bool yes)
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await RestoredTabAsync(setup);
        var (text, source) = (tab.Text, tab.RestoredBase);
        var waiting = setup.Objects.CreateTab([new ObjectRef("x_tables", ["k2"], null)], 0);
        waiting.RestoreText("x k2", Restored());
        setup.Dialogs.DiscardRestoredAnswer = yes;
        var during = new List<bool>();
        setup.Dialogs.WhileAsking = () => during.Add(setup.Apply.IsDeciding);

        tab.DiscardRestoredCommand.Execute(null);
        waiting.DiscardRestoredCommand.Execute(null);

        Assert.Equal(["k1", "k2"], setup.Dialogs.DiscardRestoredAsks);
        Assert.Equal([true, true], during);
        Assert.False(setup.Apply.IsDeciding);
        Assert.Equal(yes ? tab.BaselineText : text, tab.Text);
        Assert.Equal(yes ? string.Empty : "x k2", waiting.Text);
        Assert.Equal(!yes, tab.HasRestoredText);
        Assert.Equal(!yes, waiting.HasRestoredText);
        Assert.Same(yes ? null : source, tab.RestoredBase);
    }

    // The dialog pumps messages: what was there when it was asked may be gone.
    [Theory]
    [InlineData("build")]
    [InlineData("close")]
    [InlineData("applied")]
    public async Task A_yes_that_comes_too_late_discards_nothing(string meanwhile)
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await RestoredTabAsync(setup);
        var text = tab.Text;
        var settled = 0;
        setup.Dialogs.DiscardRestoredAnswer = true;
        setup.Dialogs.WhileAsking = () =>
        {
            switch (meanwhile)
            {
                case "build":
                    tab.BeginBuild();
                    break;
                case "close":
                    setup.Tabs.CloseWithoutAsking(tab);
                    break;
                default:
                    tab.TextApplied();
                    break;
            }

            tab.TextSettled += (_, _) => settled++;
        };

        setup.Apply.DiscardRestored(tab);

        Assert.Single(setup.Dialogs.DiscardRestoredAsks);
        Assert.Equal(text, tab.Text);
        Assert.Equal(0, settled);
        Assert.False(setup.Apply.IsDeciding);
    }

    [Fact] public async Task A_restored_text_is_not_asked_about_during_another_decision_or_a_build()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await RestoredTabAsync(setup);
        setup.Dialogs.WhileAsking = () => setup.Apply.DiscardRestored(tab);

        Assert.False(await setup.Apply.LeaveAsync(tab));                              // the default answer is Cancel
        Assert.Empty(setup.Dialogs.DiscardRestoredAsks);

        setup.Apply.DiscardRestored(tab);                                             // and not a second time over its own question
        Assert.Single(setup.Dialogs.DiscardRestoredAsks);

        setup.Dialogs.WhileAsking = null;
        tab.BeginBuild();
        setup.Apply.DiscardRestored(tab);
        Assert.Single(setup.Dialogs.DiscardRestoredAsks);
    }

    [Fact] public async Task A_discard_question_that_fails_is_logged_and_keeps_the_text()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await RestoredTabAsync(setup);
        var text = tab.Text;
        setup.Dialogs.WhileAsking = () => throw new InvalidOperationException("no window");

        tab.DiscardRestoredCommand.Execute(null);

        Assert.IsType<InvalidOperationException>(Assert.Single(setup.Game.Log.Exceptions));
        Assert.Equal((text, true, false), (tab.Text, tab.HasRestoredText, setup.Apply.IsDeciding));
    }

    // ---- who else has to wait ---------------------------------------------------------------------------------------------------

    [Fact] public async Task A_question_and_a_close_are_deciding_until_they_are_over()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        var during = new List<bool>();
        setup.Dialogs.WhileAsking = () => during.Add(setup.Apply.IsDeciding);
        Assert.False(setup.Apply.IsDeciding);

        Assert.False(await setup.Apply.LeaveAsync(tab));                              // the default answer is Cancel
        Assert.False(setup.Apply.IsDeciding);
        setup.Tabs.Close(tab);
        Assert.False(setup.Apply.IsDeciding);
        setup.Dialogs.UnappliedAnswer = SaveChoice.Discard;
        Assert.False(setup.Apply.RequestAppClose(() => { }));

        Assert.Equal([true, true, true], during);
        Assert.True(setup.Apply.IsDeciding);                                          // confirmed, the window has not closed yet
        Assert.True(setup.Apply.RequestAppClose(() => { }));
        Assert.False(setup.Apply.IsDeciding);
    }

    [Fact] public async Task An_apply_is_deciding_until_it_is_over()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        var during = new List<bool>();
        setup.Runner.BeforeRun = _ => during.Add(setup.Apply.IsDeciding);

        await ApplyAsync(tab);

        Assert.True(during.Count >= 2);
        Assert.DoesNotContain(false, during);
        Assert.False(setup.Apply.IsDeciding);
    }

    // ---- reporting a refused close ---------------------------------------------------------------------------------------------

    [Fact] public async Task A_cancelled_question_reports_the_refused_close_once()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        var refused = 0;

        Assert.False(setup.Apply.RequestAppClose(() => { }, () => refused++));   // the default answer is Cancel

        Assert.Equal(1, refused);
    }

    [Fact] public async Task A_close_while_an_operation_runs_is_reported_as_refused()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        setup.Runner.IsRunning = true;
        var refused = 0;

        Assert.False(setup.Apply.RequestAppClose(() => { }, () => refused++));

        Assert.Equal(1, refused);
    }

    [Theory]
    [InlineData(SaveChoice.Save)]
    [InlineData(SaveChoice.Discard)]
    public async Task Save_or_discard_reports_no_refusal(SaveChoice answer)
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        setup.Dialogs.UnappliedAnswer = answer;
        var closed = 0;
        var refused = 0;
        var asked = new TaskCompletionSource();                                 // the apply ends after the request has returned
        void Close()
        {
            closed++;
            asked.TrySetResult();
        }


        Assert.False(setup.Apply.RequestAppClose(Close, () => refused++));
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(setup.Apply.RequestAppClose(Close, () => refused++));   // the second Closing event

        Assert.Equal((1, 0), (closed, refused));
    }

    [Fact] public async Task An_open_question_reports_nothing_yet()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        setup.Dialogs.UnappliedAnswer = SaveChoice.Save;
        var closed = 0;
        var refused = 0;
        var asked = new TaskCompletionSource();                                 // the apply ends after the request has returned
        void Close()
        {
            closed++;
            asked.TrySetResult();
        }

        var nested = 0;
        setup.Runner.OnReport = (_, _) =>                                        // while the apply of the answer runs
        {
            if (nested++ == 0)
            {
                Assert.True(setup.Runner.IsRunning);
                Assert.False(setup.Apply.RequestAppClose(Close, () => refused++));
                Assert.Equal(0, refused);
            }
        };

        Assert.False(setup.Apply.RequestAppClose(Close, () => refused++));

        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(nested > 0);
        Assert.Equal((1, 0), (closed, refused));
    }

    [Fact] public async Task An_apply_that_did_not_work_reports_the_refused_close()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        setup.Dialogs.UnappliedAnswer = SaveChoice.Save;
        setup.Runner.FailNext = new IOException("disk");
        var closed = 0;
        var refused = 0;

        Assert.False(setup.Apply.RequestAppClose(() => closed++, () => refused++));

        Assert.Equal((0, 1), (closed, refused));
    }

    [Fact] public async Task A_failure_while_asking_reports_the_refused_close()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        setup.Dialogs.WhileAsking = () => throw new InvalidOperationException("no window");
        var closed = 0;
        var refused = 0;

        Assert.False(setup.Apply.RequestAppClose(() => closed++, () => refused++));

        Assert.Equal((0, 1), (closed, refused));
    }

    [Fact] public async Task A_close_that_throws_reports_the_refused_close()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        setup.Dialogs.UnappliedAnswer = SaveChoice.Discard;
        var refused = 0;
        var context = new CollectingContext();
        var previous = SynchronizationContext.Current;

        // The close runs outside the handled part, so its exception goes to the context of the caller (in the app: the global handler).
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            Assert.False(setup.Apply.RequestAppClose(() => throw new InvalidOperationException("gone"), () => refused++));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.Equal(1, refused);
        context.RunAll(out var thrown);
        Assert.IsType<InvalidOperationException>(Assert.Single(thrown));
    }

    private sealed class CollectingContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = new();

        public override void Post(SendOrPostCallback d, object? state) => _posted.Enqueue((d, state));

        public void RunAll(out List<Exception> thrown)
        {
            thrown = [];
            while (_posted.TryDequeue(out var work))
            {
                try
                {
                    work.Callback(work.State);
                }
                catch (Exception ex)
                {
                    thrown.Add(ex);
                }
            }
        }
    }

    // ---- a restored text that was never built, or whose question is open -------------------------------------------------------

    private const string RestoredText = "x k1\n  key = k1\n  label = Restored";

    private static RestoredBase OldSource() => new("x k1\n  key = k1", null, null, new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));

    // A tab with a restored text in front of its first build, and a table tab. The start is one of "idle", "idle and selected", "cancelled".
    private static async Task<ObjectTabViewModel> WaitingTabAsync(Setup setup, string start, params string[] history)
    {
        var pack = setup.Workspace.Catalog!.Packs.Single(p => string.Equals(p.Path, setup.VanillaPath, StringComparison.OrdinalIgnoreCase));
        await setup.Main.Main.OpenEntryAsync(pack, XEntry);
        var table = setup.Tabs.SelectedTab;
        var keys = history.Length == 0 ? ["k1"] : history;
        var tab = setup.Objects.CreateTab(keys.Select(key => new ObjectRef("x_tables", [key], null)).ToList(), Array.IndexOf(keys, "k1"));
        tab.RestoreText(RestoredText, OldSource());
        setup.Tabs.AddTab(tab, select: false);
        if (start == "idle and selected")
        {
            setup.Runner.IsRunning = true;                                            // the build of the selection finds the runner busy
            setup.Tabs.SelectedTab = tab;
            setup.Runner.IsRunning = false;
        }
        else if (start == "cancelled")
        {
            setup.Runner.CancelNext = true;
            setup.Tabs.SelectedTab = tab;
            setup.Tabs.SelectedTab = table;
        }

        Assert.Equal(start == "cancelled" ? ObjectTabState.Cancelled : ObjectTabState.Idle, tab.State);
        Assert.True(tab.IsTextWaiting);
        setup.Runner.Titles.Clear();
        return tab;
    }

    [Theory]
    [InlineData(false, "idle")]
    [InlineData(false, "idle and selected")]
    [InlineData(false, "cancelled")]
    [InlineData(true, "idle")]
    [InlineData(true, "idle and selected")]
    [InlineData(true, "cancelled")]
    public async Task Apply_on_a_waiting_text_says_so_and_builds_the_tab(bool app, string start)
    {
        using var setup = await CreateAsync();
        var tab = await WaitingTabAsync(setup, start);
        setup.Dialogs.UnappliedAnswer = SaveChoice.Save;
        var (closed, refused) = (0, 0);
        var atBuild = new List<(bool Deciding, int Refused, int Messages)>();
        setup.Objects.BuildStarting += (_, _) => atBuild.Add((setup.Apply.IsDeciding, refused, setup.Dialogs.Messages.Count));

        if (app)
        {
            Assert.False(setup.Apply.RequestAppClose(() => closed++, () => refused++));
        }
        else
        {
            setup.Tabs.Close(tab);
        }

        Assert.Equal([(setup.Texts.ObjectsApplyErrorsTitle, setup.Texts.RecoveryWaitingText)], setup.Dialogs.Messages);
        Assert.Equal((0, app ? 1 : 0), (closed, refused));
        Assert.Equal([(false, app ? 1 : 0, 1)], atBuild);                             // one build, when the close is over
        Assert.Same(tab, setup.Tabs.SelectedTab);
        Assert.Equal((ObjectTabState.Ready, RestoredText, true), (tab.State, tab.Text, tab.HasUnappliedText));
        Assert.NotNull(tab.RestoredBase);
        Assert.False(setup.Apply.IsDeciding);
        Assert.False(setup.History.CanUndo);
    }

    // The build that the selection starts may end without a result: that is no reason for a second one.
    [Fact] public async Task A_cancelled_build_of_a_waiting_text_is_not_started_again()
    {
        using var setup = await CreateAsync();
        var tab = await WaitingTabAsync(setup, "idle");
        setup.Dialogs.UnappliedAnswer = SaveChoice.Save;
        setup.Runner.CancelNext = true;

        setup.Tabs.Close(tab);

        Assert.Equal((ObjectTabState.Cancelled, RestoredText), (tab.State, tab.Text));
        Assert.Equal(1, setup.Builds("k1"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Discard_on_a_waiting_text_closes_and_settles(bool app)
    {
        using var setup = await CreateAsync();
        var tab = await WaitingTabAsync(setup, "idle");
        setup.Dialogs.UnappliedAnswer = SaveChoice.Discard;
        var settled = 0;
        setup.Objects.TextSettled += (_, _) => settled++;
        var closed = 0;

        if (app)
        {
            Assert.False(setup.Apply.RequestAppClose(() => closed++));
            Assert.Equal((1, 1), (closed, settled));
        }
        else
        {
            setup.Tabs.Close(tab);
            Assert.DoesNotContain(tab, setup.Tabs.Tabs);
            Assert.True(settled > 0);
        }

        Assert.False(tab.HasUnappliedText);
        Assert.Null(tab.RestoredBase);
        Assert.Empty(setup.Dialogs.Messages);
        Assert.Equal(0, setup.Builds("k1"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_with_an_open_question_stays_and_selects_the_tab(bool app)
    {
        using var setup = await CreateAsync();
        var tab = await ShowK1Async(setup);
        tab.RestoreText(RestoredText, OldSource());
        setup.Tabs.SelectedTab = setup.Tabs.Tabs.OfType<TableTabViewModel>().First();
        setup.Dialogs.UnappliedAnswer = SaveChoice.Save;
        var (closed, refused) = (0, 0);
        bool? decidingAtSelect = null;
        setup.Tabs.Changed += (_, _) => decidingAtSelect = setup.Apply.IsDeciding;

        if (app)
        {
            Assert.False(setup.Apply.RequestAppClose(() => closed++, () => refused++));
        }
        else
        {
            setup.Tabs.Close(tab);
        }

        Assert.Equal([(setup.Texts.ObjectsApplyErrorsTitle, setup.Texts.RecoveryQuestionOpen)], setup.Dialogs.Messages);
        Assert.Equal((0, app ? 1 : 0), (closed, refused));
        Assert.Same(tab, setup.Tabs.SelectedTab);
        Assert.False(decidingAtSelect);
        Assert.Equal((RestoredText, true, 1), (tab.Text, tab.HasUnappliedText, setup.Builds("k1")));
        Assert.NotNull(tab.RestoredBase);
    }

    [Theory]
    [InlineData("back", SaveChoice.Save)]
    [InlineData("forward", SaveChoice.Save)]
    [InlineData("link", SaveChoice.Save)]
    [InlineData("back", SaveChoice.Cancel)]
    [InlineData("forward", SaveChoice.Discard)]
    public async Task Moving_on_in_the_history_asks_for_a_waiting_text(string way, SaveChoice answer)
    {
        using var setup = await CreateAsync();
        var tab = await WaitingTabAsync(setup, "cancelled", "k2", "k1", "k2");
        setup.Tabs.SelectedTab = tab;
        setup.Dialogs.UnappliedAnswer = answer;

        switch (way)
        {
            case "back":
                tab.BackCommand.Execute(null);
                break;
            case "forward":
                tab.ForwardCommand.Execute(null);
                break;
            default:
                tab.NavigateTo(new ObjectId("x_tables", ["k2"]), newTab: false);
                break;
        }

        Assert.Equal(["k1"], setup.Dialogs.UnappliedAsks);
        if (answer == SaveChoice.Discard)
        {
            Assert.Equal((2, ObjectTabState.Ready, false), (tab.Position, tab.State, tab.HasUnappliedText));
            return;
        }

        Assert.Equal((1, 3, RestoredText), (tab.Position, tab.History.Count, tab.Text));
        Assert.Equal(answer == SaveChoice.Save ? ObjectTabState.Ready : ObjectTabState.Cancelled, tab.State);
        Assert.Equal(answer == SaveChoice.Save ? [setup.Texts.RecoveryWaitingText] : [], setup.Dialogs.Messages.Select(shown => shown.Message));
        Assert.Equal((answer == SaveChoice.Save ? 1 : 0, 0), (setup.Builds("k1"), setup.Builds("k2")));
    }

    // The second object tab: k2 of the same table, built and ready, selected afterwards.
    private static async Task<ObjectTabViewModel> ShowK2Async(Setup setup)
    {
        var table = Assert.IsType<TableTabViewModel>(setup.Tabs.Tabs.OfType<TableTabViewModel>().First());
        var index = Enumerable.Range(0, 100).First(i => table.KeyOfRow(i) is { } rowKey && rowKey.KeyValues.SequenceEqual(new[] { "k2" }));
        setup.Objects.Show(table, table.KeyOfRow(index)!);
        var tab = Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal("k2", tab.Current.JoinedKey);
        Assert.Equal(ObjectTabState.Ready, tab.State);
        await Task.CompletedTask;
        return tab;
    }

    [Fact] public async Task Other_object_tabs_are_marked_stale_after_an_apply_and_after_its_undo()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var first = await ShowK1Async(setup);
        var other = await ShowK2Async(setup);
        Assert.False(other.IsStale);
        Edit(first, LabelLine, "  label = Changed");

        await ApplyAsync(first);

        Assert.True(other.IsStale);                                             // the apply wrote the file that k2 was built from
        await setup.Objects.BuildAsync(other);
        Assert.False(other.IsStale);

        setup.Main.Documents!.UndoCommand.Execute(null);
        for (var i = 0; i < 100 && !other.IsStale; i++)
        {
            await Task.Delay(20);
        }

        Assert.True(other.IsStale);                                             // and so did the undo
    }

    [Fact] public async Task A_written_text_is_settled_before_the_rebuild()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        var events = new List<string>();
        setup.Objects.TextSettled += (_, of) => events.Add(of == tab ? "settled" : "other");
        setup.Objects.BuildStarting += (_, _) => events.Add("build");

        await ApplyAsync(tab);

        Assert.Equal(["settled", "build"], events);
    }

    [Fact] public async Task A_refused_or_failed_apply_settles_nothing()
    {
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        var tab = await ShowK1Async(setup);
        var settled = 0;
        setup.Objects.TextSettled += (_, _) => settled++;

        Edit(tab, ValueOne, "  value = not a number");
        await tab.ApplyHandler!(tab);                                               // refused by the check
        tab.Text = tab.BaselineText.Replace(LabelLine, "  label = Changed");
        setup.Runner.BeforeRun = title =>
        {
            if (title == setup.Texts.ObjectsApplyWriting)
            {
                setup.Runner.FailNext = new IOException("disk full");
            }
        };
        await ApplyAsync(tab);

        Assert.Contains(setup.Texts.ObjectsApplyWriting, setup.Runner.Titles);
        Assert.True(tab.HasUnappliedText);
        Assert.Equal(0, settled);
    }

    [Fact] public async Task The_rebuild_after_an_apply_starts_before_the_open_files_are_checked()
    {
        // Between the end of the write and the start of the rebuild the window is not locked: nothing slow may run in between.
        using var setup = await CreateAsync(AFile(["k2", "Project label"]));
        await setup.Main.Main.OpenProjectFileAsync(setup.Project.Id, ProjectFileA);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        var tab = await ShowK1Async(setup);
        Edit(tab, LabelLine, "  label = Changed");
        bool? checkedBeforeBuild = null;
        setup.Runner.BeforeRun = title =>
        {
            if (title == setup.Texts.ObjectsBuilding("k1") && checkedBeforeBuild is null && setup.History.CanUndo)
            {
                checkedBeforeBuild = grid.IsStaleOutside;
            }
        };

        await ApplyAsync(tab);

        Assert.False(checkedBeforeBuild);
    }
}
