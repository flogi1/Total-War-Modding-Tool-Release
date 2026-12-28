using System.ComponentModel;
using System.Globalization;
using TotalWarModTool.GameCrash;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;
using TotalWarModTool.Projects;
using TotalWarModTool.Settings;
using static TotalWarModTool.App.Tests.GameCrashFixture;

namespace TotalWarModTool.App.Tests;

public class GameCrashViewModelTests
{
    private const string Fixed = "probably fixed";
    private const string Unsure = "The row was not found. That does not mean the error is fixed.";
    private const string KeyUncertainHint = "The table has several key fields. Which row the game means is uncertain.";

    private static GameCrashViewModel NewViewModel(Setup setup, AppTexts? texts = null) => new(setup.Controller, texts ?? setup.Game.Texts);

    private static async Task<GameCrashViewModel> ResolvedAsync(Setup setup)
    {
        await setup.Controller.ResolveAsync();
        return NewViewModel(setup);
    }

    // The case of the spec resolved: one row of upgrades_tables with one broken reference.
    private static async Task<(Setup Setup, ProjectState Project)> CreateResolvedCaseAsync()
    {
        var (setup, project) = await CreateProjectCaseAsync();
        await setup.Controller.ResolveAsync();
        return (setup, project);
    }

    // Shows the current snapshot with another result, for states a run of the fixture cannot produce.
    private static void Change(Setup setup, Func<CrashResolveResult, CrashResolveResult> change) =>
        setup.Controller.SetSnapshotForTest(setup.Controller.Snapshot! with { Result = change(setup.Controller.Snapshot!.Result!) });

    private static void ChangeRow(Setup setup, Func<ResolvedRow, ResolvedRow> change) =>
        Change(setup, result => result with { Rows = [change(result.Rows[0])] });

    private static void AssertNothingResolved(GameCrashViewModel model)
    {
        Assert.False(model.HasReported);
        Assert.Equal(string.Empty, model.Header);
        Assert.Equal(string.Empty, model.OrderText);
        Assert.Equal(string.Empty, model.ReportedPack);
        Assert.Equal(string.Empty, model.ReportedTable);
        Assert.Equal(string.Empty, model.ReportedRow);
        Assert.Equal(string.Empty, model.BadModsText);
        Assert.Equal(string.Empty, model.RawText);
        Assert.Empty(model.Hints);
        Assert.Empty(model.Rows);
        Assert.Empty(model.Problems);
    }

    [Fact]
    public void Before_the_first_run_everything_is_empty() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();

        var model = NewViewModel(setup);

        AssertNothingResolved(model);
        Assert.Equal(string.Empty, model.StateText);
        Assert.Equal(string.Empty, model.JumpMessage);
        Assert.Same(setup.Game.Texts, model.Texts);
    }, 40);

    [Fact]
    public void A_report_without_row_shows_the_named_packs_and_the_text() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");

        var model = await ResolvedAsync(setup);

        Assert.Equal("The report names no row, so there is nothing to jump to.", model.StateText);
        Assert.True(model.HasReported);
        Assert.Equal("unknown.pack", model.ReportedPack);
        Assert.Equal(string.Empty, model.ReportedTable);
        Assert.Equal(string.Empty, model.ReportedRow);
        Assert.Equal("Packs the game names: a.pack, b.pack", model.BadModsText);
        Assert.Equal("first_invalid_packfile: unknown.pack\nBadMods\na.pack\nb.pack\n", model.RawText);
        var written = File.GetLastWriteTime(setup.ReportPath).ToString("g", CultureInfo.CurrentCulture);
        Assert.Equal($"Report of {written}", model.Header);
        Assert.StartsWith("Checked against: Vanilla", model.OrderText);
        Assert.Empty(model.Rows);
    }, 40);

    [Fact]
    public void A_report_without_row_and_packs_has_no_pack_line() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack");

        var model = await ResolvedAsync(setup);

        Assert.Equal(string.Empty, model.BadModsText);
    }, 40);

    [Fact]
    public void An_unknown_pack_is_named() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteRowReport("unknown.pack", "k1", "x_tables");

        var model = await ResolvedAsync(setup);

        Assert.Equal("The pack unknown.pack was not found: it belongs to no project and is neither in the data folder nor in the Workshop.",
            model.StateText);
        Assert.Equal("unknown.pack", model.ReportedPack);
        Assert.Equal("x", model.ReportedTable);
        Assert.Equal("k1", model.ReportedRow);
        Assert.Equal(string.Empty, model.BadModsText);
        Assert.Empty(model.Rows);
    }, 40);

    [Fact]
    public void A_table_outside_the_schema_is_named_without_suffix() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteRowReport("data.pack", "k1", "nothing_tables");

        var model = await ResolvedAsync(setup);

        Assert.Equal("The schema does not know the table nothing. Check the schema folder in the settings.", model.StateText);
        Assert.Equal("nothing", model.ReportedTable);
        Assert.Equal("data.pack", model.ReportedPack);
        Assert.Empty(model.Rows);
    }, 40);

    [Fact]
    public void A_table_without_key_is_said() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteRowReport("data.pack", "k1", "y_tables");

        var model = await ResolvedAsync(setup);

        Assert.Equal("The table has no key, so the row cannot be found.", model.StateText);
        Assert.Empty(model.Rows);
    }, 40);

    [Fact]
    public void A_found_row_has_no_state_text() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;

        var model = NewViewModel(setup);

        Assert.Equal(string.Empty, model.StateText);
        Assert.Equal("flo.pack (project “Flo”)", model.ReportedPack);
        Assert.Equal("upgrades", model.ReportedTable);
        Assert.Equal("b_1missing", model.ReportedRow);
        Assert.Single(model.Rows);
    }, 40);

    // A row of a level the project does not have, in the installed pack of the project.
    private static async Task<Setup> CreateMissingProjectRowAsync()
    {
        var (setup, project) = await CreateProjectCaseAsync();
        WriteProjectRows(project, "levels_tables", ObjectsTestSchema.Levels, [["p_1", "missing", 0]]);
        setup.WriteRowReport("flo.pack", "gone", "levels_tables");
        return setup;
    }

    // Sets the time of the report relative to the time of a pack of the data folder.
    private static void DateReport(Setup setup, string pack, TimeSpan afterPack) =>
        File.SetLastWriteTimeUtc(setup.ReportPath, File.GetLastWriteTimeUtc(Path.Combine(setup.Game.DataPath, pack)) + afterPack);

    [Fact]
    public void A_row_not_found_in_a_changed_project_says_probably_fixed() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateMissingProjectRowAsync();
        setup.Chain.State = OpenChain();

        var model = await ResolvedAsync(setup);

        Assert.True(setup.Controller.Snapshot!.ProjectChanged);
        Assert.False(setup.Controller.Snapshot.Outdated);
        Assert.Equal("The project no longer has this row. The error is probably fixed; build and install the project again.", model.StateText);
        Assert.Equal(new[] { "The report is about the installed pack. The current state of the project is checked." }, model.Hints);
    }, 40);

    [Fact]
    public void A_row_not_found_in_the_project_of_an_outdated_report_says_probably_fixed() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateMissingProjectRowAsync();
        DateReport(setup, "flo.pack", TimeSpan.FromHours(-1));

        var model = await ResolvedAsync(setup);

        Assert.True(setup.Controller.Snapshot!.Outdated);
        Assert.False(setup.Controller.Snapshot.ProjectChanged);
        Assert.Equal("The project no longer has this row. The error is probably fixed; build and install the project again.", model.StateText);
    }, 40);

    [Fact]
    public void A_row_not_found_in_an_unchanged_project_does_not_say_fixed() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateMissingProjectRowAsync();
        setup.Chain.State = new BuildChainState([]);

        var model = await ResolvedAsync(setup);

        Assert.False(setup.Controller.Snapshot!.Outdated);
        Assert.False(setup.Controller.Snapshot.ProjectChanged);
        Assert.Equal(Unsure, model.StateText);
        Assert.Empty(model.Hints);
    }, 40);

    [Fact]
    public void A_report_that_becomes_outdated_later_changes_the_hint_but_not_the_sentence() => Sta.RunAsync(async () =>
    {
        const string outdated = "The report is outdated: the pack was written again after it, or is gone.";
        using var setup = await CreateMissingProjectRowAsync();
        setup.Chain.State = new BuildChainState([]);
        var model = await ResolvedAsync(setup);
        Assert.Equal(Unsure, model.StateText);

        // The user installs: the pack file is newer than the report, and the silent check says so without looking the row up again.
        var pack = Path.Combine(setup.Game.DataPath, "flo.pack");
        File.SetLastWriteTimeUtc(pack, File.GetLastWriteTimeUtc(setup.ReportPath).AddMinutes(30));
        await setup.CheckNowAsync();

        Assert.Equal(new[] { outdated }, model.Hints);
        Assert.Equal(Unsure, model.StateText);

        model.RefreshCommand.Execute(null);

        Assert.Equal("The project no longer has this row. The error is probably fixed; build and install the project again.", model.StateText);
        Assert.Equal(new[] { outdated }, model.Hints);
    }, 40);

    [Fact]
    public void A_row_not_found_in_a_rewritten_pack_says_probably_fixed() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteRowReport("data.pack", "gone", "x_tables");
        DateReport(setup, "data.pack", TimeSpan.FromHours(-1));

        var model = await ResolvedAsync(setup);

        Assert.True(setup.Controller.Snapshot!.Outdated);
        Assert.Equal("The pack no longer has this row. The error is probably fixed.", model.StateText);
    }, 40);

    [Fact]
    public void A_row_not_found_in_an_unchanged_pack_does_not_say_fixed() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteRowReport("data.pack", "gone", "x_tables");
        DateReport(setup, "data.pack", TimeSpan.FromMinutes(1));

        var model = await ResolvedAsync(setup);

        Assert.False(setup.Controller.Snapshot!.Outdated);
        Assert.Equal(Unsure, model.StateText);
    }, 40);

    [Fact]
    public void A_row_not_found_with_source_problems_does_not_say_fixed() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteRowReport("data.pack", "gone", "x_tables");
        await setup.Controller.ResolveAsync();
        var source = setup.Controller.Snapshot!.Result!.Source!;
        Change(setup, result => result with
        {
            Problems =
            [
                new SourceProblem(source, "db/x_tables/bad\u0007", SourceProblemKind.Unreadable, "boom"),
                new SourceProblem(source with { Name = "gone\r.pack" }, string.Empty, SourceProblemKind.Unreadable, "boom"),
            ],
        });

        var model = NewViewModel(setup);

        Assert.Equal(Unsure, model.StateText);
        Assert.DoesNotContain(Fixed, model.StateText);
        Assert.Equal(new[] { "data.pack: db/x_tables/bad\\u0007", "gone\\u000D.pack" }, model.Problems);

        // Not even for an outdated report.
        setup.Controller.SetSnapshotForTest(setup.Controller.Snapshot! with { Outdated = true, OutdatedWhenResolved = true });
        Assert.Equal(Unsure, model.StateText);
    }, 40);

    [Fact]
    public void A_row_not_found_with_an_uncertain_key_does_not_say_fixed() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateProjectCaseAsync();
        using var owned = setup;
        setup.WriteRowReport("flo.pack", "gone");

        var model = await ResolvedAsync(setup);

        Assert.Equal(Unsure, model.StateText);
        Assert.Equal(new[] { KeyUncertainHint }, model.Hints);

        // Not even for an outdated report.
        setup.Controller.SetSnapshotForTest(setup.Controller.Snapshot! with { Outdated = true, OutdatedWhenResolved = true });
        Assert.Equal(Unsure, model.StateText);
    }, 40);

    [Fact]
    public void A_missing_report_names_the_expected_path() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();

        var model = await ResolvedAsync(setup);

        Assert.Equal($"The game has not written a crash report. Expected at: {setup.ReportPath}", model.StateText);
        AssertNothingResolved(model);
    }, 40);

    [Fact]
    public void An_unreadable_report_is_said() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        using var locked = new FileStream(setup.ReportPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var model = await ResolvedAsync(setup);

        Assert.Equal("The crash report cannot be read right now; another program may hold it. Choose “Refresh” to try again.", model.StateText);
        AssertNothingResolved(model);
    }, 40);

    [Fact]
    public void A_too_large_report_is_said() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", new string('a', BadModsReportFile.MaxBytes));

        var model = await ResolvedAsync(setup);

        Assert.Equal("The file is too large to be a crash report.", model.StateText);
        AssertNothingResolved(model);
    }, 40);

    [Fact]
    public void A_file_that_is_no_report_is_said() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(setup.ReportPath)!);
        File.WriteAllText(setup.ReportPath, "something else");

        var model = await ResolvedAsync(setup);

        Assert.Equal("The file does not contain a crash report.", model.StateText);
        AssertNothingResolved(model);
    }, 40);

    [Fact]
    public void A_cancelled_first_run_is_said() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        setup.Game.Runner.CancelNext = true;

        var model = await ResolvedAsync(setup);

        Assert.Equal("Cancelled.", model.StateText);
        AssertNothingResolved(model);
    }, 40);

    [Fact]
    public void A_cancelled_later_run_keeps_what_was_shown() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteRowReport("unknown.pack", "k1", "x_tables");
        var model = await ResolvedAsync(setup);
        var state = model.StateText;
        setup.Game.Runner.CancelNext = true;

        await setup.Controller.ResolveAsync();

        Assert.Equal(state, model.StateText);
        Assert.Equal("unknown.pack", model.ReportedPack);
    }, 40);

    [Fact]
    public void A_failed_run_is_said_and_keeps_the_rows() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var model = NewViewModel(setup);
        setup.Game.Runner.FailNext = new IOException("boom");

        await setup.Controller.ResolveAsync();

        Assert.Equal("Resolving failed. The log has the details.", model.StateText);
        Assert.Single(model.Rows);
    }, 40);

    [Fact]
    public void The_measured_case_shows_field_value_and_sentence() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;

        var model = NewViewModel(setup);

        var row = Assert.Single(model.Rows);
        Assert.Equal(new FindingLine("to = missing", "This value does not exist in levels.level_name.", false),
            Assert.Single(row.Findings));
        Assert.Equal(string.Empty, row.UncheckedText);
        Assert.Equal(string.Empty, row.NoFindingsText);
        Assert.Equal(new[] { KeyUncertainHint }, row.Hints);
        Assert.Equal(new[] { "Show in object: levels b_1" }, row.Targets.Select(target => target.Label));
    }, 40);

    [Fact]
    public void An_uncertain_finding_is_marked() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        ChangeRow(setup, row => row with { Findings = [row.Findings[0] with { Certain = false }] });

        var line = Assert.Single(NewViewModel(setup).Rows[0].Findings);

        Assert.True(line.Uncertain);
        Assert.Equal("uncertain: This value does not exist in levels.level_name.", line.Sentence);
    }, 40);

    [Fact]
    public void Unchecked_references_are_one_line_with_their_number() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var open = new RowFinding(RowFindingKind.ReferenceUnchecked, "to", "missing", "levels_tables", "level_name", false);
        ChangeRow(setup, row => row with { Findings = [open, open with { Field = "from" }] });

        var row = NewViewModel(setup).Rows[0];

        Assert.Empty(row.Findings);
        Assert.Equal("References not checked: 2. The target table is not in the schema, lacks the target column or has no data.", row.UncheckedText);
        Assert.Equal(string.Empty, row.NoFindingsText);
    }, 40);

    [Fact]
    public void A_row_without_findings_says_so() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteRowReport("data.pack", "k1", "x_tables");

        var row = Assert.Single((await ResolvedAsync(setup)).Rows);

        Assert.Empty(row.Findings);
        Assert.Empty(row.Hints);
        Assert.Equal(string.Empty, row.UncheckedText);
        Assert.Equal("Row found. The check finds nothing. References and required fields were checked.", row.NoFindingsText);
    }, 40);

    [Fact]
    public void Row_findings_have_no_field() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var duplicate = new RowFinding(RowFindingKind.DuplicateKey, null, string.Empty, null, null, true);
        ChangeRow(setup, row => row with
        {
            Findings =
            [
                duplicate,
                duplicate with { Kind = RowFindingKind.OlderTableVersion },
                new RowFinding(RowFindingKind.RequiredValueEmpty, "to", string.Empty, null, null, true),
            ],
        });

        var lines = NewViewModel(setup).Rows[0].Findings;

        Assert.Equal(
            [
                new FindingLine(string.Empty, "The key occurs more than once in this source.", false),
                new FindingLine(string.Empty, "The file has an older table version than the game.", false),
                new FindingLine("to = ", "This field must not be empty.", false),
            ], lines);
    }, 40);

    [Fact]
    public void Hints_appear_in_order_and_only_when_they_apply() => Sta.RunAsync(async () =>
    {
        const string newer = "There is a newer report. Choose “Refresh”.";
        const string outdated = "The report is outdated: the pack was written again after it, or is gone.";
        const string changed = "The report is about the installed pack. The current state of the project is checked.";
        const string other = "The pack belongs to project “Other\\u0007”, which is not active. Activate the project to edit the row.";
        const string added = "The pack is not in the active mod list. It was added for this check.";
        using var setup = await CreateAsync();
        setup.WriteRowReport("data.pack", "k1", "x_tables");
        var model = await ResolvedAsync(setup);
        Assert.Empty(model.Hints);
        var snapshot = setup.Controller.Snapshot!;
        var result = snapshot.Result! with { OtherProjectName = "Other\u0007", PackAdded = true, KeyUncertain = true };

        setup.Controller.SetSnapshotForTest(snapshot with { Result = result, Outdated = true, ProjectChanged = true }, newerReport: true);
        Assert.Equal([newer, outdated, other, added, KeyUncertainHint], model.Hints);

        setup.Controller.SetSnapshotForTest(snapshot with { Result = result, ProjectChanged = true }, newerReport: true);
        Assert.Equal([newer, changed, other, added, KeyUncertainHint], model.Hints);

        setup.Controller.SetSnapshotForTest(snapshot);
        Assert.Empty(model.Hints);
    }, 40);

    [Fact]
    public void A_changed_project_adds_its_hint_with_the_second_update() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateProjectCaseAsync();
        using var owned = setup;
        setup.Chain.State = OpenChain();
        var model = NewViewModel(setup);

        await setup.Controller.ResolveAsync();

        Assert.Contains("The report is about the installed pack. The current state of the project is checked.", model.Hints);
    }, 40);

    [Fact]
    public void An_overridden_row_names_the_later_source() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Projects, "Flo");
        WriteProjectRows(project, "x_tables", ObjectsTestSchema.X, [["k1", "Mine"]]);
        setup.WriteRowReport("data.pack", "k1", "x_tables");

        var row = Assert.Single((await ResolvedAsync(setup)).Rows);

        Assert.Equal(new[] { "A later source overrides this row: Flo" }, row.Hints);
    }, 40);

    [Fact]
    public void The_order_text_is_the_status_text_of_the_object_tab() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var model = NewViewModel(setup);

        model.Rows[0].Targets[0].Command.Execute(null);

        var tab = Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal(new[] { "b_1" }, tab.Current.KeyValues);
        Assert.Equal($"Checked against: {tab.Status}", model.OrderText);
        Assert.Contains("project", model.OrderText);
    }, 40);

    [Fact]
    public void Foreign_text_is_shown_with_control_characters_escaped() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("bad\u0007\rname.pack", "one\u0007\rtwo.pack");

        var model = await ResolvedAsync(setup);

        Assert.Equal("bad\\u0007\\u000Dname.pack", model.ReportedPack);
        Assert.Equal("Packs the game names: one\\u0007\\u000Dtwo.pack", model.BadModsText);
        // The text keeps its lines; everything else is escaped.
        Assert.Equal("first_invalid_packfile: bad\\u0007\\u000Dname.pack\nBadMods\none\\u0007\\u000Dtwo.pack\n", model.RawText);

        // A line break inside a name, which the parser never yields, is escaped too.
        var snapshot = setup.Controller.Snapshot!;
        var report = snapshot.Read!.Report! with { PackFile = "a\nb.pack", Table = "t\u0007_tables", Record = "r\ns" };
        setup.Controller.SetSnapshotForTest(snapshot with { Read = snapshot.Read with { Report = report } });

        Assert.Equal("a\\u000Ab.pack", model.ReportedPack);
        Assert.Equal("t\\u0007", model.ReportedTable);
        Assert.Equal("r\\u000As", model.ReportedRow);
    }, 40);

    [Fact]
    public void Foreign_text_of_tables_is_escaped_in_rows_and_targets() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        ChangeRow(setup, row => row with
        {
            Findings = [new RowFinding(RowFindingKind.ReferenceNotFound, "to\n", "x\u0007", "a\n_tables", "c\n", true)],
            ObjectTargets = [new ObjectId("o\n_tables", ["k\u0007"])],
            OverriddenBy = row.Row.Provenance.Source with { Name = "s\n" },
        });

        var view = NewViewModel(setup).Rows[0];

        Assert.Equal(new FindingLine("to\\u000A = x\\u0007", "This value does not exist in a\\u000A.c\\u000A.", false),
            Assert.Single(view.Findings));
        Assert.Equal("Show in object: o\\u000A k\\u0007", Assert.Single(view.Targets).Label);
        Assert.Equal("A later source overrides this row: s\\u000A", view.Hints[0]);
    }, 40);

    [Fact]
    public void Refresh_is_disabled_with_the_reason_of_the_tool() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var model = NewViewModel(setup);
        var changes = 0;
        model.RefreshCommand.CanExecuteChanged += (_, _) => changes++;
        Assert.True(model.RefreshCommand.CanExecute(null));
        Assert.Null(model.RefreshDisabledReason);

        setup.Game.Runner.IsRunning = true;
        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Both);

        Assert.False(model.RefreshCommand.CanExecute(null));
        Assert.Equal(setup.Game.Texts.ProjectBusy, model.RefreshDisabledReason);
        Assert.True(changes > 0);
    }, 40);

    [Fact]
    public void Refresh_resolves_again() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        var model = await ResolvedAsync(setup);
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");
        var changed = 0;
        model.PropertyChanged += (_, _) => changed++;

        model.RefreshCommand.Execute(null);

        Assert.Equal("Packs the game names: a.pack, b.pack", model.BadModsText);
        Assert.True(changed > 0);
    }, 40);

    [Fact]
    public void ShowInTable_opens_the_row_without_a_message() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var model = NewViewModel(setup);

        model.Rows[0].ShowInTableCommand.Execute(null);

        Assert.IsAssignableFrom<RowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal(string.Empty, model.JumpMessage);
    }, 40);

    [Fact]
    public void A_failed_jump_shows_its_message_and_the_next_run_clears_it() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var model = NewViewModel(setup);

        setup.Game.Runner.IsRunning = true;
        model.Rows[0].ShowInTableCommand.Execute(null);
        Assert.Equal(setup.Game.Texts.ProjectBusy, model.JumpMessage);

        // Other changes of the tool keep the message.
        setup.Game.Runner.IsRunning = false;
        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Both);
        Assert.Equal(setup.Game.Texts.ProjectBusy, model.JumpMessage);

        // A run started from outside the window clears it, and so does Refresh, and a cancelled run.
        await setup.Controller.ResolveAsync();
        Assert.Equal(string.Empty, model.JumpMessage);

        setup.Game.Runner.IsRunning = true;
        model.Rows[0].ShowInTableCommand.Execute(null);
        setup.Game.Runner.IsRunning = false;
        setup.Game.Runner.CancelNext = true;
        model.RefreshCommand.Execute(null);
        Assert.Equal(string.Empty, model.JumpMessage);

        // Another jump clears it too.
        setup.Game.Runner.IsRunning = true;
        model.Rows[0].ShowInTableCommand.Execute(null);
        setup.Game.Runner.IsRunning = false;
        model.Rows[0].Targets[0].Command.Execute(null);
        Assert.Equal(string.Empty, model.JumpMessage);
    }, 40);

    [Fact]
    public void A_jump_to_a_source_that_is_gone_says_so() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var model = NewViewModel(setup);
        var other = setup.Game.NewProject(setup.Projects, "Other");
        Assert.True(setup.Projects.SetActive(other.Id).Ok);

        model.Rows[0].ShowInTableCommand.Execute(null);

        Assert.Equal(setup.Game.Texts.ObjectsNoticeRowSourceGone, model.JumpMessage);
    }, 40);

    [Fact]
    public void A_jump_to_a_row_that_is_gone_says_so() => Sta.RunAsync(async () =>
    {
        var (setup, project) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var model = NewViewModel(setup);
        WriteProjectRows(project, "upgrades_tables", ObjectsTestSchema.Upgrades, [["b_2", "other"]]);

        model.Rows[0].ShowInTableCommand.Execute(null);

        Assert.Equal(setup.Game.Texts.ObjectsNoticeRowNotFound, model.JumpMessage);
    }, 40);

    [Fact]
    public void The_view_model_follows_a_language_switch() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateResolvedCaseAsync();
        using var owned = setup;
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales"));
        var model = NewViewModel(setup, new AppTexts(ui));
        setup.Game.Runner.IsRunning = true;
        model.Rows[0].ShowInTableCommand.Execute(null);
        setup.Game.Runner.IsRunning = false;
        var names = new List<string?>();
        model.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        ui.Load("de");

        Assert.NotEmpty(names);
        Assert.StartsWith("Bericht vom ", model.Header);
        Assert.StartsWith("Geprüft gegen: ", model.OrderText);
        Assert.Equal("flo.pack (Projekt „Flo“)", model.ReportedPack);
        Assert.Equal("Diesen Wert gibt es in levels.level_name nicht.", model.Rows[0].Findings[0].Sentence);
        Assert.Equal("Im Objekt zeigen: levels b_1", model.Rows[0].Targets[0].Label);
        Assert.Equal("Eine andere Operation läuft noch.", model.JumpMessage);
    }, 40);

    [Fact]
    public void Detach_stops_listening() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales"));
        var model = NewViewModel(setup, new AppTexts(ui));
        var changes = 0;
        PropertyChangedEventHandler count = (_, _) => changes++;
        model.PropertyChanged += count;

        model.Detach();
        setup.WriteReport("unknown.pack", "a.pack");
        await setup.Controller.ResolveAsync();
        ui.Load("de");

        Assert.Equal(0, changes);
        AssertNothingResolved(model);
    }, 40);
}
