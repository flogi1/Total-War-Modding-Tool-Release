using System.ComponentModel;
using System.Globalization;
using TotalWarModTool.Launch;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;
using TotalWarModTool.ProjectCheck;
using TotalWarModTool.Projects;
using TotalWarModTool.Settings;
using static TotalWarModTool.App.Tests.ProjectCheckFixture;

namespace TotalWarModTool.App.Tests;

public class ProjectCheckViewModelTests
{
    private const string File1 = @"pack\db\upgrades_tables\a.tsv";
    private const string NoKeyMessage = "The file is open. The table has no key, so the row cannot be selected.";
    private const string NotSavedMessage = "This could not be saved. It applies until you close the tool. The log has the details.";

    private static readonly DateTimeOffset CheckedAt = new(2026, 12, 23, 13, 32, 0, TimeSpan.Zero);

    private static ProjectCheckViewModel NewViewModel(Setup setup, AppTexts? texts = null) => new(setup.Controller, setup.Projects, texts ?? setup.Texts);

    private static LaunchProjectInfo InfoOf(Setup setup, ProjectState project) =>
        LaunchProjectInfos.From(setup.Projects.Projects).Single(info => info.Id == project.Id);

    private static CheckFinding Finding(string key, string field, CheckLevel level, string value = "missing") => new(
        new RowFinding(RowFindingKind.ReferenceNotFound, field, value, "levels_tables", "level_name", level == CheckLevel.Alert), level,
        new FindingIdentity("upgrades_tables", [key], null, field, value, RowFindingKind.ReferenceNotFound));

    private static CheckFinding Alert(string key, string field = "to", string value = "missing") => Finding(key, field, CheckLevel.Alert, value);

    private static CheckFinding Hint(string key, string field = "to") => Finding(key, field, CheckLevel.Hint);

    private static CheckedRow Row(string key, params CheckFinding[] findings) => new("upgrades_tables", [key],
        new MergedRow([], new RowProvenance(new TableSource(SourceKind.Project, "Flo", @"C:\flo"), [], false, false, File1)), findings, []);

    private static CheckedProject Checked(Setup setup, ProjectState project, params CheckedRow[] rows) =>
        new(InfoOf(setup, project), Math.Max(rows.Length, 1), 0, rows);

    private static ProjectCheckResult ResultOf(params CheckedProject[] projects) => new(projects, [], [], []);

    private static void Show(Setup setup, ProjectCheckResult? result, ProjectCheckRun run = ProjectCheckRun.Done, params LoadOrderWarning[] warnings) =>
        setup.Controller.SetSnapshotForTest(new ProjectCheckSnapshot(CheckedAt, null, result, warnings, null, false, run));

    private static IReadOnlyList<ProjectCheckRowItem> Rows(ProjectCheckViewModel model) => [.. model.Items.OfType<ProjectCheckRowItem>()];

    private static ProjectCheckFindingItem OnlyFinding(ProjectCheckRowItem row) => Assert.Single(row.Findings);

    private static string HeadingOf(ProjectCheckViewModel model) => Assert.Single(model.Items.OfType<ProjectCheckProjectHeading>()).Text;

    // The list as text, one line per item.
    private static string[] Lines(ProjectCheckViewModel model) => [.. model.Items.Select(item => item switch
    {
        ProjectCheckProjectHeading heading => "# " + heading.Text,
        ProjectCheckNote note => note.Kind + ": " + note.Text,
        ProjectCheckRowItem row => row.Table + " " + row.Key + " ("
            + string.Join(", ", row.Findings.Select(found => (found.IsIgnored ? "ignored " : found.CanIgnore ? "open " : "hint ") + found.Line.Field)) + ")",
        _ => throw new InvalidOperationException(item.GetType().Name),
    })];

    // Makes saving the ignored findings of the project fail: a file where the folder of the project's data belongs.
    private static string BlockSaving(Setup setup, ProjectState project)
    {
        var folder = Path.GetDirectoryName(setup.Ignored.FilePathOf(project.Id))!;
        Assert.False(Directory.Exists(folder));
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        File.WriteAllText(folder, string.Empty);
        return folder;
    }

    [Fact]
    public void Before_the_first_run_everything_is_empty() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();

        var model = NewViewModel(setup);

        Assert.Same(setup.Texts, model.Texts);
        Assert.Empty(model.Items);
        Assert.Equal(("", "", "", ""), (model.Header, model.RunText, model.StaleText, model.Message));
        Assert.Equal(setup.Texts.ProjectCheckNoProject, model.RefreshDisabledReason);
        Assert.False(model.RefreshCommand.CanExecute(null));
        var freed = 0;
        model.RefreshCommand.CanExecuteChanged += (_, _) => freed++;

        setup.AddProject("Flo", ["b_1", "missing"]);

        Assert.Null(model.RefreshDisabledReason);
        Assert.True(model.RefreshCommand.CanExecute(null));
        Assert.True(freed > 0);

        model.RefreshCommand.Execute(null);

        Assert.Equal(["# Flo: 1 open, 0 ignored", "upgrades b_1 | missing (open to = missing)"], Lines(model));
    }, 40);

    [Fact]
    public void Rows_are_ordered_open_ignored_hints_and_each_stands_once() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var ignored = Alert("i");
        var ignoredInMixed = Alert("m", "from");
        Assert.True(setup.Controller.SetIgnored(flo.Id, ignored.Identity, true));
        Assert.True(setup.Controller.SetIgnored(flo.Id, ignoredInMixed.Identity, true));
        Show(setup, ResultOf(Checked(setup, flo,
            Row("h", Hint("h")),
            Row("ih", Hint("ih", "from"), Alert("ih")),
            Row("i", ignored),
            Row("m", Hint("m", "extra"), ignoredInMixed, Alert("m")),
            Row("o", Alert("o")))));
        Assert.True(setup.Controller.SetIgnored(flo.Id, Alert("ih").Identity, true));

        var model = NewViewModel(setup);

        Assert.Equal(
        [
            "# Flo: 2 open, 3 ignored",
            "upgrades m (open to = missing, ignored from = missing, hint extra = missing)",
            "upgrades o (open to = missing)",
            "upgrades ih (ignored to = missing, hint from = missing)",
            "upgrades i (ignored to = missing)",
            "Heading: Hints",
            "upgrades h (hint to = missing)",
        ], Lines(model));
        Assert.Equal("uncertain: This value does not exist in levels.level_name.", OnlyFinding(Rows(model)[4]).Line.Sentence);
    }, 40);

    [Theory]
    [InlineData("noRows", "Flo: no rows to check")]
    [InlineData("none", "Flo: no findings. References and required fields were checked.")]
    [InlineData("hints", "Flo: hints only")]
    [InlineData("counts", "Flo: 2 open, 1 ignored")]
    [InlineData("ignored", "Flo: 0 open, 1 ignored")]
    public void The_heading_says_what_was_found(string found, string expected) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        Assert.True(setup.Controller.SetIgnored(flo.Id, Alert("i").Identity, true));
        var project = Checked(setup, flo);
        Show(setup, ResultOf(found switch
        {
            "noRows" => project with { RowCount = 0 },
            "none" => project,
            "hints" => project with { Rows = [Row("h", Hint("h"))] },
            "ignored" => project with { Rows = [Row("i", Alert("i"))] },
            _ => project with { Rows = [Row("a", Alert("a"), Alert("a", "from")), Row("i", Alert("i"), Hint("i", "from"))] },
        }));

        Assert.Equal(expected, HeadingOf(NewViewModel(setup)));
    }, 40);

    [Fact]
    public void Ignoring_greys_the_finding_in_place() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        Show(setup, ResultOf(Checked(setup, flo, Row("a", Alert("a")), Row("b", Alert("b")), Row("c", Alert("c")))));
        var model = NewViewModel(setup);
        var items = model.Items;
        var before = items.ToList();
        var row = Rows(model)[0];
        var finding = OnlyFinding(row);
        Assert.Equal((true, false, "Ignore"), (finding.CanIgnore, finding.IsIgnored, finding.IgnoreLabel));
        var raised = new List<string?>();
        PropertyChangedEventHandler note = (_, e) => raised.Add(e.PropertyName);
        finding.PropertyChanged += note;
        var heading = Assert.IsType<ProjectCheckProjectHeading>(items[0]);
        heading.PropertyChanged += note;

        finding.IgnoreCommand.Execute(null);

        Assert.Same(items, model.Items);
        Assert.Equal(before, model.Items);
        Assert.Same(row, model.Items[1]);
        Assert.Equal((true, true, "Stop ignoring"), (finding.CanIgnore, finding.IsIgnored, finding.IgnoreLabel));
        Assert.Equal("Flo: 2 open, 1 ignored", heading.Text);
        Assert.Contains(nameof(ProjectCheckFindingItem.IsIgnored), raised);
        Assert.Contains(nameof(ProjectCheckFindingItem.IgnoreLabel), raised);
        Assert.Contains(nameof(ProjectCheckProjectHeading.Text), raised);
        Assert.True(setup.Controller.IsIgnored(flo.Id, Alert("a").Identity));
        Assert.Equal(["b", "c", "a"], Rows(NewViewModel(setup)).Select(shown => shown.Key));

        finding.IgnoreCommand.Execute(null);

        Assert.Equal((false, "Ignore"), (finding.IsIgnored, finding.IgnoreLabel));
        Assert.Equal("Flo: 3 open, 0 ignored", heading.Text);
        Assert.False(setup.Controller.IsIgnored(flo.Id, Alert("a").Identity));
    }, 40);

    [Fact]
    public void A_new_result_sorts_anew() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", ["b_1", "missing"], ["b_2", "missing"]);
        await setup.Controller.CheckAsync();
        var model = NewViewModel(setup);
        var items = model.Items;
        Assert.Equal(["b_1 | missing", "b_2 | missing"], Rows(model).Select(row => row.Key));
        OnlyFinding(Rows(model)[0]).IgnoreCommand.Execute(null);
        Assert.Equal(["b_1 | missing", "b_2 | missing"], Rows(model).Select(row => row.Key));

        model.RefreshCommand.Execute(null);

        Assert.NotSame(items, model.Items);
        Assert.Equal(["b_2 | missing", "b_1 | missing"], Rows(model).Select(row => row.Key));
    }, 40);

    [Fact]
    public void Two_equal_rows_without_a_key_are_ignored_together() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync(keyless: true);
        setup.AddProject("Flo", ["missing", 1], ["missing", 2]);
        await setup.Controller.CheckAsync();
        var model = NewViewModel(setup);
        Assert.Equal("Flo: 2 open, 0 ignored", HeadingOf(model));
        Assert.Equal(2, Rows(model).Count);

        OnlyFinding(Rows(model)[1]).IgnoreCommand.Execute(null);

        Assert.All(Rows(model), row => Assert.True(OnlyFinding(row).IsIgnored));
        Assert.Equal("Flo: 0 open, 2 ignored", HeadingOf(model));

        OnlyFinding(Rows(model)[0]).IgnoreCommand.Execute(null);

        Assert.Equal("Flo: 2 open, 0 ignored", HeadingOf(model));
    }, 40);

    [Fact]
    public void Hints_have_no_ignore_button() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");

        // Ignored while it was an alert: as a hint it is not grey.
        Assert.True(setup.Controller.SetIgnored(flo.Id, Hint("h").Identity, true));
        Show(setup, ResultOf(Checked(setup, flo, Row("h", Hint("h")))));

        var hint = OnlyFinding(Assert.Single(Rows(NewViewModel(setup))));

        Assert.Equal((false, false), (hint.CanIgnore, hint.IsIgnored));
        Assert.False(hint.IgnoreCommand.CanExecute(null));
        Assert.True(hint.Line.Uncertain);
    }, 40);

    [Fact]
    public void A_protected_file_locks_the_ignore_button_with_its_reason() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var path = setup.Ignored.FilePathOf(flo.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "schemaVersion": 2, "ignored": [] }""");
        Show(setup, ResultOf(Checked(setup, flo, Row("a", Alert("a")))));
        var model = NewViewModel(setup);
        var finding = OnlyFinding(Assert.Single(Rows(model)));

        Assert.True(finding.CanIgnore);
        Assert.Equal(setup.Texts.ProjectCheckIgnoreProtected, finding.IgnoreDisabledReason);
        Assert.False(finding.IgnoreCommand.CanExecute(null));

        // A command does not check CanExecute itself; the store would throw.
        finding.IgnoreCommand.Execute(null);

        Assert.False(finding.IsIgnored);
        Assert.Equal(string.Empty, model.Message);
    }, 40);

    [Fact]
    public void Removing_the_project_locks_the_ignore_button_in_place() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        Show(setup, ResultOf(Checked(setup, flo, Row("a", Alert("a")))));
        var model = NewViewModel(setup);
        var finding = OnlyFinding(Assert.Single(Rows(model)));
        Assert.Null(finding.IgnoreDisabledReason);
        Assert.True(finding.IgnoreCommand.CanExecute(null));
        var raised = new List<string?>();
        finding.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var locked = 0;
        finding.IgnoreCommand.CanExecuteChanged += (_, _) => locked++;

        Assert.True(setup.Projects.Remove(flo.Id).Ok);

        Assert.Same(finding, OnlyFinding(Assert.Single(Rows(model))));
        Assert.Equal([nameof(ProjectCheckFindingItem.IgnoreDisabledReason)], raised);
        Assert.Equal(1, locked);
        Assert.Equal(setup.Texts.ProjectCheckProjectRemoved("Flo"), finding.IgnoreDisabledReason);
        Assert.False(finding.IgnoreCommand.CanExecute(null));
    }, 40);

    [Fact]
    public void A_failed_save_shows_its_message_until_the_next_click() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", ["b_1", "missing"]);
        await setup.Controller.CheckAsync();
        var blocked = BlockSaving(setup, flo);
        var model = NewViewModel(setup);
        var row = Assert.Single(Rows(model));
        var finding = OnlyFinding(row);

        finding.IgnoreCommand.Execute(null);

        Assert.Equal(NotSavedMessage, model.Message);
        Assert.True(finding.IsIgnored);
        Assert.Equal("Flo: 0 open, 1 ignored", HeadingOf(model));

        // Other changes of the tool keep it.
        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Popup);
        Assert.Equal(NotSavedMessage, model.Message);

        row.ShowInObjectCommand.Execute(null);
        Assert.Equal(string.Empty, model.Message);

        finding.IgnoreCommand.Execute(null);
        Assert.Equal(NotSavedMessage, model.Message);
        File.Delete(blocked);
        finding.IgnoreCommand.Execute(null);
        Assert.Equal(string.Empty, model.Message);
    }, 40);

    [Fact]
    public void A_failed_jump_shows_its_message_until_the_next_run() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", ["b_1", "missing"]);
        await setup.Controller.CheckAsync();
        var model = NewViewModel(setup);
        void Jump()
        {
            setup.Runner.IsRunning = true;
            Rows(model)[0].ShowInTableCommand.Execute(null);
            setup.Runner.IsRunning = false;
            Assert.Equal(setup.Texts.ProjectBusy, model.Message);
        }

        Jump();
        await setup.Controller.CheckAsync();
        Assert.Equal(string.Empty, model.Message);

        Jump();
        setup.Runner.CancelNext = true;
        model.RefreshCommand.Execute(null);
        Assert.Equal(string.Empty, model.Message);

        setup.WriteRows(flo, ["b_2", "other"]);
        Rows(model)[0].ShowInTableCommand.Execute(null);
        Assert.Equal(setup.Texts.ObjectsNoticeRowNotFound, model.Message);
    }, 40);

    [Fact]
    public void A_row_without_a_key_shows_its_file_and_its_own_jump_message() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync(keyless: true);
        var flo = setup.AddProject("Flo", ["missing", 1]);
        await setup.Controller.CheckAsync();
        var model = NewViewModel(setup);
        var row = Assert.Single(Rows(model));
        Assert.Equal("y", row.Table);
        Assert.Equal(Path.GetRelativePath(flo.Folder, setup.RowsFile(flo)), row.Key);

        row.ShowInTableCommand.Execute(null);

        Assert.Equal(NoKeyMessage, model.Message);
        var tab = Assert.IsAssignableFrom<RowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal("db/y_tables/flo.tsv", tab.EntryPath);

        // Only the answer "not found" means the missing key.
        setup.Runner.IsRunning = true;
        row.ShowInTableCommand.Execute(null);
        setup.Runner.IsRunning = false;
        Assert.Equal(setup.Texts.ProjectBusy, model.Message);
    }, 40);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_answer_of_an_overtaken_jump_is_dropped(bool byRun) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync(keyless: true);
        setup.AddProject("Flo", ["missing", 1]);
        await setup.Controller.CheckAsync();
        var model = NewViewModel(setup);
        var row = Assert.Single(Rows(model));
        var overtaken = 0;

        // While the file is opened.
        setup.Runner.BeforeRun = title =>
        {
            setup.Runner.BeforeRun = null;
            overtaken++;
            if (byRun)
            {
                _ = setup.Controller.CheckAsync();
            }
            else
            {
                OnlyFinding(row).IgnoreCommand.Execute(null);
            }
        };

        row.ShowInTableCommand.Execute(null);

        Assert.Equal(1, overtaken);
        Assert.IsAssignableFrom<RowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal(string.Empty, model.Message);
    }, 40);

    [Fact]
    public void A_row_without_a_target_has_no_object_button() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", ["b_1", "missing"]);
        await setup.Controller.CheckAsync();
        var project = Assert.Single(setup.Snapshot.Result!.Projects);
        var model = NewViewModel(setup);
        Assert.Equal("Show in object: levels b_1", Assert.Single(Rows(model)).ObjectLabel);

        Rows(model)[0].ShowInObjectCommand.Execute(null);
        Assert.Equal("levels_tables", Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab).Current.Table);

        Show(setup, ResultOf(project with { Rows = [project.Rows[0] with { ObjectTargets = [] }] }));
        Assert.Equal(string.Empty, Assert.Single(Rows(model)).ObjectLabel);
    }, 40);

    [Fact]
    public void Activating_the_project_frees_the_buttons_in_place() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var active = setup.AddProject("Active");
        var listed = setup.AddProject("Listed");
        Show(setup, ResultOf(Checked(setup, active, Row("a", Alert("a"))), Checked(setup, listed, Row("b", Alert("b")))));
        var model = NewViewModel(setup);
        var items = model.Items;
        var (first, second) = (Rows(model)[0], Rows(model)[1]);
        Assert.Null(first.JumpDisabledReason);
        Assert.Equal(setup.Texts.ProjectCheckActivateProject("Listed"), second.JumpDisabledReason);
        Assert.All(new[] { second.ShowInObjectCommand, second.ShowInTableCommand }, command => Assert.False(command.CanExecute(null)));
        Assert.Null(OnlyFinding(second).IgnoreDisabledReason);
        var freed = new List<object?>();
        second.ShowInObjectCommand.CanExecuteChanged += (sender, _) => freed.Add(sender);
        second.ShowInTableCommand.CanExecuteChanged += (sender, _) => freed.Add(sender);
        var raised = new List<string?>();
        second.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.True(setup.Projects.SetActive(listed.Id).Ok);

        Assert.Same(items, model.Items);
        Assert.Null(second.JumpDisabledReason);
        Assert.All(new[] { second.ShowInObjectCommand, second.ShowInTableCommand }, command => Assert.True(command.CanExecute(null)));
        Assert.Equal<object?>([second.ShowInObjectCommand, second.ShowInTableCommand], freed.Distinct());
        Assert.Contains(nameof(ProjectCheckRowItem.JumpDisabledReason), raised);
        Assert.Equal(setup.Texts.ProjectCheckActivateProject("Active"), first.JumpDisabledReason);
        Assert.False(first.ShowInTableCommand.CanExecute(null));

        Assert.True(setup.Projects.Remove(listed.Id).Ok);
        Assert.Equal(setup.Texts.ProjectCheckProjectRemoved("Listed"), second.JumpDisabledReason);
        Assert.Equal(setup.Texts.ProjectCheckProjectRemoved("Listed"), OnlyFinding(second).IgnoreDisabledReason);
        Assert.False(OnlyFinding(second).IgnoreCommand.CanExecute(null));
    }, 40);

    [Fact]
    public void The_jump_reason_has_the_current_name_of_the_project() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Active");
        var listed = setup.AddProject("Listed", ["b_1", "missing"]);
        setup.Select(PlaysetEntry.Project(listed.Id));
        await setup.Controller.CheckAsync();
        var model = NewViewModel(setup);
        var items = model.Items;
        var row = Assert.Single(Rows(model));
        Assert.Equal(setup.Texts.ProjectCheckActivateProject("Listed"), row.JumpDisabledReason);

        Assert.Equal(ProjectProblem.None, ProjectFile.Save(listed.Folder, listed.Project! with { Name = "Renamed" }).Problem);
        setup.Projects.Reload();

        Assert.Same(items, model.Items);
        Assert.Equal(setup.Texts.ProjectCheckActivateProject("Renamed"), row.JumpDisabledReason);
        Assert.False(row.ShowInTableCommand.CanExecute(null));

        // Once it left the list, only the result still has a name for it.
        Assert.True(setup.Projects.Remove(listed.Id).Ok);
        Assert.Equal(setup.Texts.ProjectCheckProjectRemoved("Listed"), row.JumpDisabledReason);
    }, 40);

    [Fact]
    public void Other_changes_of_the_tool_leave_the_items_alone() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        Show(setup, ResultOf(Checked(setup, flo, Row("a", Alert("a")), Row("h", Hint("h")))));
        var model = NewViewModel(setup);
        var items = model.Items;
        var raised = new List<string?>();
        PropertyChangedEventHandler note = (_, e) => raised.Add(e.PropertyName);
        model.PropertyChanged += note;
        foreach (var item in items.OfType<INotifyPropertyChanged>().Concat(Rows(model).SelectMany(row => row.Findings)))
        {
            item.PropertyChanged += note;
        }

        var commands = Rows(model).SelectMany(row => row.Findings.Select(found => found.IgnoreCommand)
            .Concat([row.ShowInObjectCommand, row.ShowInTableCommand]));
        foreach (var command in commands)
        {
            command.CanExecuteChanged += (_, _) => raised.Add("command");
        }

        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;

        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Popup);
        setup.Playsets.Create();

        Assert.True(changes > 0);
        Assert.Same(items, model.Items);
        Assert.Empty(raised);
    }, 40);

    [Fact]
    public void Missing_entries_and_mods_come_first_and_problems_last() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var gone = Guid.NewGuid();
        var source = new TableSource(SourceKind.Mod, "bad.pack", @"C:\bad.pack");
        var result = ResultOf(Checked(setup, flo)) with
        {
            MissingEntries =
            [
                new ResolvedEntry(PlaysetEntry.Pack("lost.pack", null), "lost.pack", null, null, LaunchEntryProblem.PackMissing),
                new ResolvedEntry(PlaysetEntry.Project(gone), string.Empty, null, null, LaunchEntryProblem.ProjectMissing),
                new ResolvedEntry(PlaysetEntry.Project(flo.Id), string.Empty, null, null, LaunchEntryProblem.ProjectMissing),
            ],
            Problems =
            [
                new SourceProblem(source, string.Empty, SourceProblemKind.Unreadable, "detail"),
                new SourceProblem(source, "db/x_tables/a", SourceProblemKind.DecodeFailed, "detail"),
            ],
        };
        Show(setup, result, ProjectCheckRun.Done, new LoadOrderWarning(LoadOrderProblem.UsedModsUnreadable, "used_mods.txt", "detail"),
            new LoadOrderWarning(LoadOrderProblem.ModPackMissing, "gone.pack", "detail"));

        Assert.Equal(
        [
            "Heading: Not found and left out of the check. This can cause findings:",
            "Warning: lost.pack: pack not found",
            $"Warning: {gone}: project is not in the list or cannot be loaded",
            "Warning: Flo: project is not in the list or cannot be loaded",
            "Warning: gone.pack: pack not found",
            "Warning: " + setup.Texts.ObjectsNoticeNoUsedMods,
            "# Flo: no findings. References and required fields were checked.",
            "Heading: Sources that could not be read",
            "Plain: bad.pack",
            "Plain: bad.pack: db/x_tables/a",
        ], Lines(NewViewModel(setup)));
    }, 40);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_active_project_that_cannot_be_loaded_is_named(bool inPlayset) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var lost = setup.AddProject("Lost");
        var listed = setup.AddProject("Listed", ["b_1", "missing"]);
        PlaysetEntry[] entries = [PlaysetEntry.Project(listed.Id), PlaysetEntry.Project(lost.Id)];
        setup.Select(inPlayset ? entries : entries[..1]);
        Directory.Delete(lost.Folder, recursive: true);
        setup.Projects.Reload();
        Assert.Equal(lost.Id, setup.Projects.ActiveId);
        Assert.Null(setup.Controller.DisabledReason);
        var model = NewViewModel(setup);

        await setup.Controller.CheckAsync();

        // Once, also as an entry of the playset. Without its file a project has the name of its folder.
        string[] found = ["# Listed: 1 open, 0 ignored", "upgrades b_1 | missing (open to = missing)"];
        string[] named =
        [
            "Heading: Not found and left out of the check. This can cause findings:",
            "Warning: lost: project is not in the list or cannot be loaded",
            .. found,
        ];
        Assert.Equal(named, Lines(model));

        // The name neither makes the result stale nor the list anew.
        var items = model.Items;
        await setup.CompareAsync();
        setup.Playsets.Create();
        Assert.Equal(string.Empty, model.StaleText);
        Assert.Same(items, model.Items);

        // A cancelled run keeps it with the result.
        setup.Runner.CancelNext = true;
        await setup.Controller.CheckAsync();
        Assert.Same(items, model.Items);
        Assert.Equal(named, Lines(NewViewModel(setup)));

        // The check for the start does not cover the active project, so it misses it only as an entry.
        await setup.CheckForStartAsync();
        Assert.Equal(inPlayset ? named : found, Lines(model));
    }, 40);

    [Theory]
    [InlineData(LoadOrderProblem.UsedModsMissing)]
    [InlineData(LoadOrderProblem.UsedModsUnreadable)]
    public void Without_the_mod_list_only_that_is_said(LoadOrderProblem problem) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        Show(setup, ResultOf(), ProjectCheckRun.Done, new LoadOrderWarning(problem, "used_mods.txt", "detail"));

        Assert.Equal(["Warning: " + setup.Texts.ObjectsNoticeNoUsedMods], Lines(NewViewModel(setup)));
    }, 40);

    [Fact]
    public void Unchecked_references_are_one_line_per_project() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var other = setup.AddProject("Other");
        var third = setup.AddProject("Third");
        Show(setup, ResultOf(
            Checked(setup, flo, Row("h", Hint("h"))) with { UncheckedReferences = 8 },
            Checked(setup, other) with { UncheckedReferences = 1 },
            Checked(setup, third)));

        Assert.Equal(
        [
            "# Flo: hints only",
            "Heading: Hints",
            "upgrades h (hint to = missing)",
            "Muted: " + setup.Texts.FindingUnchecked(8),
            "# Other: no findings. References and required fields were checked.",
            "Muted: " + setup.Texts.FindingUnchecked(1),
            "# Third: no findings. References and required fields were checked.",
        ], Lines(NewViewModel(setup)));
    }, 40);

    [Fact]
    public void The_header_names_playset_projects_and_rows() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var other = setup.AddProject("Other");
        Show(setup, ResultOf(Checked(setup, flo) with { RowCount = 200 }, Checked(setup, other) with { RowCount = 5 }));
        var model = NewViewModel(setup);
        var time = CheckedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        Assert.Equal($"Checked {time}: no playset, projects: 2, rows: 205", model.Header);

        setup.Controller.SetSnapshotForTest(setup.Snapshot with { Playset = new Playset(Guid.NewGuid(), "Playset\u0007 1", []) });
        Assert.Equal($"Checked {time}: playset “Playset\\u0007 1”, projects: 2, rows: 205", model.Header);
    }, 40);

    [Fact]
    public void A_cancelled_or_failed_run_keeps_the_list_and_says_so() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", ["b_1", "missing"]);
        var model = NewViewModel(setup);

        // A first run without an end has nothing to show but how it ended.
        setup.Runner.CancelNext = true;
        model.RefreshCommand.Execute(null);
        Assert.Equal(("", "The last check was cancelled."), (model.Header, model.RunText));
        Assert.Empty(model.Items);

        model.RefreshCommand.Execute(null);
        Assert.Equal(string.Empty, model.RunText);
        var (header, items) = (model.Header, model.Items);
        Assert.NotEmpty(header);
        Assert.NotEmpty(items);

        setup.Runner.CancelNext = true;
        model.RefreshCommand.Execute(null);
        Assert.Equal((header, "The last check was cancelled."), (model.Header, model.RunText));
        Assert.Same(items, model.Items);

        setup.Runner.FailNext = new InvalidOperationException("boom");
        model.RefreshCommand.Execute(null);
        Assert.Equal((header, "The last check failed. The log has the details."), (model.Header, model.RunText));
        Assert.Same(items, model.Items);
    }, 40);

    [Fact]
    public void The_stale_text_follows_the_snapshot() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", ["b_1", "missing"]);
        await setup.Controller.CheckAsync();
        var model = NewViewModel(setup);
        var items = model.Items;
        Assert.Equal(string.Empty, model.StaleText);
        setup.WriteRows(flo, ["b_1", "missing"], ["b_2", "missing"]);

        model.RequestStaleCheck();
        await setup.Controller.StaleCheckAsync();

        Assert.Equal("Changed since the check. Choose “Refresh”.", model.StaleText);
        Assert.Same(items, model.Items);

        model.RefreshCommand.Execute(null);
        Assert.Equal(string.Empty, model.StaleText);
    }, 40);

    [Fact]
    public void Foreign_text_is_escaped() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var other = setup.AddProject("Other");
        var project = Checked(setup, flo, Row("k\u0007", Alert("k\u0007", "to", "v\u0007"))) with { Project = InfoOf(setup, flo) with { Name = "F\u0007" } };
        var keyless = Row("x", Alert("x")) with { KeyValues = [] };
        keyless = keyless with { Row = keyless.Row with { Provenance = keyless.Row.Provenance with { EntryPath = "f\u0007.tsv" } } };
        var result = ResultOf(project, Checked(setup, other, keyless)) with
        {
            MissingEntries = [new ResolvedEntry(PlaysetEntry.Pack("p\u0007", null), "p\u0007", null, null, LaunchEntryProblem.PackMissing)],
            Problems = [new SourceProblem(new TableSource(SourceKind.Mod, "s\u0007", "s"), string.Empty, SourceProblemKind.Unreadable, "detail")],
        };
        Show(setup, result, ProjectCheckRun.Done, new LoadOrderWarning(LoadOrderProblem.ModPackMissing, "m\u0007", "detail"));

        Assert.Equal(
        [
            "Heading: " + setup.Texts.ProjectCheckMissing,
            @"Warning: p\u0007: pack not found",
            @"Warning: m\u0007: pack not found",
            @"# F\u0007: 1 open, 0 ignored",
            @"upgrades k\u0007 (open to = v\u0007)",
            "# Other: 1 open, 0 ignored",
            @"upgrades f\u0007.tsv (open to = missing)",
            "Heading: " + setup.Texts.FindingProblems,
            @"Plain: s\u0007",
        ], Lines(NewViewModel(setup)));
    }, 40);

    [Fact]
    public void A_language_switch_rebuilds_the_texts() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", ["b_1", "missing"], ["b_2", "missing"]);
        await setup.Controller.CheckAsync();
        setup.Controller.SetSnapshotForTest(setup.Snapshot with { Stale = true, Run = ProjectCheckRun.Cancelled });
        BlockSaving(setup, flo);
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales"));
        var model = NewViewModel(setup, new AppTexts(ui));
        var items = model.Items;
        OnlyFinding(Rows(model)[0]).IgnoreCommand.Execute(null);
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        ui.Load("de");

        Assert.NotSame(items, model.Items);
        Assert.StartsWith("Geprüft ", model.Header);
        Assert.Equal("Die letzte Prüfung wurde abgebrochen.", model.RunText);
        Assert.Equal("Seit der Prüfung geändert. Wähle „Aktualisieren“.", model.StaleText);
        Assert.Equal("Das ließ sich nicht speichern. Es gilt, bis du das Tool schließt. Die Einzelheiten stehen im Log.", model.Message);
        Assert.Equal(
        [
            "# Flo: 1 offen, 1 ignoriert",
            "upgrades b_2 | missing (open to = missing)",
            "upgrades b_1 | missing (ignored to = missing)",
        ], Lines(model));
        Assert.Equal("Nicht mehr ignorieren", OnlyFinding(Rows(model)[1]).IgnoreLabel);
        Assert.Equal("Im Objekt zeigen: levels b_2", Rows(model)[0].ObjectLabel);
        string[] expected = [nameof(model.Items), nameof(model.Header), nameof(model.RunText), nameof(model.StaleText), nameof(model.Message)];
        Assert.All(expected, name => Assert.Contains(name, raised));
    }, 40);

    [Fact]
    public void Detach_stops_listening() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", ["b_1", "missing"]);
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales"));
        var model = NewViewModel(setup, new AppTexts(ui));
        var changes = 0;
        model.PropertyChanged += (_, _) => changes++;

        model.Detach();
        await setup.Controller.CheckAsync();
        ui.Load("de");

        Assert.Equal(0, changes);
        Assert.Empty(model.Items);
        Assert.Equal(string.Empty, model.Header);
    }, 40);
}
