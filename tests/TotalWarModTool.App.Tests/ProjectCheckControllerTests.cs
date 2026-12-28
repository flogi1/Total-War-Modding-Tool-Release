using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.ProjectCheck;
using TotalWarModTool.Settings;
using static TotalWarModTool.App.Tests.ProjectCheckFixture;

namespace TotalWarModTool.App.Tests;

public class ProjectCheckControllerTests
{
    // Two rows with an open alert each. Two projects of one load order need different ones: the same key would override.
    private static readonly object?[] Broken = ["b_1", "missing"];
    private static readonly object?[] AlsoBroken = ["b_2", "missing"];
    private static readonly object?[] Sound = ["b_1", "solo"];

    private static string[] Names(ProjectCheckSnapshot snapshot) => [.. snapshot.Result!.Projects.Select(project => project.Project.Name)];

    private static int Alerts(ProjectCheckSnapshot snapshot) => snapshot.Result!.Projects.Sum(project => project.OpenAlerts(_ => false));

    [Fact]
    public void A_check_on_request_covers_the_playset_and_the_active_project() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Active", Broken);
        var listed = setup.AddProject("Listed", AlsoBroken);
        var playset = setup.Select(PlaysetEntry.Project(listed.Id));
        setup.Runner.Titles.Clear();
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        Assert.Null(setup.Controller.Snapshot);
        Assert.Null(setup.Controller.DisabledReason);

        await setup.Controller.CheckAsync();

        Assert.Equal([setup.Texts.ProjectCheckOperation], setup.Runner.Titles);
        Assert.NotEmpty(setup.Runner.Reports);
        Assert.Equal(["Listed", "Active"], Names(setup.Snapshot));
        Assert.Equal(2, Alerts(setup.Snapshot));
        Assert.Equal(playset, setup.Snapshot.Playset);
        Assert.Equal((ProjectCheckRun.Done, false), (setup.Snapshot.Run, setup.Snapshot.Stale));
        Assert.NotNull(setup.Snapshot.Files);
        Assert.Equal(2, setup.Controller.RunSteps);
        Assert.True(changes > 0);
    }, 40);

    [Fact]
    public void Without_a_playset_only_the_active_project_is_checked() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Active", Broken);
        setup.AddProject("Other", AlsoBroken);

        await setup.Controller.CheckAsync();

        Assert.Equal(["Active"], Names(setup.Snapshot));
        Assert.Null(setup.Snapshot.Playset);
        Assert.Equal(1, Alerts(setup.Snapshot));
    }, 40);

    [Fact]
    public void The_check_for_the_start_leaves_out_the_active_project() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Active", Broken);
        var listed = setup.AddProject("Listed", AlsoBroken);
        var playset = setup.Select(PlaysetEntry.Project(listed.Id));

        Assert.Equal(ProjectCheckRun.Done, await setup.CheckForStartAsync());

        Assert.Equal(["Listed"], Names(setup.Snapshot));
        Assert.Equal(playset, setup.Snapshot.Playset);
        Assert.Equal(ProjectCheckRun.Done, setup.Snapshot.Run);
    }, 40);

    [Theory]
    [InlineData("game")]
    [InlineData("schema")]
    [InlineData("busy")]
    [InlineData("project")]
    public void The_reason_names_what_is_missing(string missing) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        if (missing != "project")
        {
            setup.AddProject("Flo", Broken);
        }

        Assert.Equal(missing != "project", setup.Controller.DisabledReason is null);
        var expected = setup.Texts.ProjectCheckNoProject;
        switch (missing)
        {
            case "game":
                setup.Game.GameSettings.InstallPath = setup.Game.Root.File("nowhere");
                await setup.Workspace.RefreshAsync();
                expected = setup.Texts.ObjectsNoGame;
                break;
            case "schema":
                File.Delete(Path.Combine(setup.Game.Paths.SchemasDirectory, Profile.SchemaFile));
                await setup.Workspace.ReloadSchemaAsync();
                expected = setup.Objects.EnvironmentReason();
                Assert.NotNull(expected);
                break;
            case "busy":
                setup.Runner.IsRunning = true;
                expected = setup.Texts.ProjectBusy;
                break;
        }

        Assert.Equal(expected, setup.Controller.DisabledReason);
        await setup.Controller.CheckAsync();

        Assert.Equal(0, setup.CheckRuns);
        Assert.Equal(0, setup.Controller.RunSteps);
        Assert.Null(setup.Controller.Snapshot);
    }, 40);

    [Fact]
    public void Choosing_a_playset_with_a_project_frees_the_tool() => Sta.RunAsync(async () =>
    {
        // The active project cannot be loaded any more; the other one is in no playset yet.
        using var setup = await CreateAsync();
        var lost = setup.AddProject("Lost");
        var other = setup.AddProject("Other", Broken);
        Directory.Delete(lost.Folder, recursive: true);
        setup.Projects.Reload();
        Assert.Equal(lost.Id, setup.Projects.ActiveId);
        setup.Select(PlaysetEntry.Project(lost.Id));
        Assert.Equal(setup.Texts.ProjectCheckNoProject, setup.Controller.DisabledReason);
        var reasons = new List<string?>();
        setup.Controller.Changed += (_, _) => reasons.Add(setup.Controller.DisabledReason);

        setup.Select(PlaysetEntry.Project(other.Id));

        Assert.NotEmpty(reasons);
        Assert.Null(reasons[^1]);
        await setup.Controller.CheckAsync();
        Assert.Equal(["Other"], Names(setup.Snapshot));
    }, 40);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cancelled_run_keeps_the_result_and_says_so(bool afterWork) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        await setup.Controller.CheckAsync();
        var done = setup.Snapshot;
        setup.WriteRows(flo, Broken, AlsoBroken);
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;

        setup.Runner.CancelNext = !afterWork;
        setup.Runner.CancelAfterWork = afterWork;
        await setup.Controller.CheckAsync();

        Assert.Equal(done with { Run = ProjectCheckRun.Cancelled }, setup.Snapshot);
        Assert.Equal(1, changes);

        setup.Runner.CancelNext = !afterWork;
        setup.Runner.CancelAfterWork = afterWork;
        Assert.Equal(ProjectCheckRun.Cancelled, await setup.CheckForStartAsync());
        Assert.Same(done.Result, setup.Snapshot.Result);
        Assert.Equal(6, setup.Controller.RunSteps);

        // A run that ends well replaces all of it.
        await setup.Controller.CheckAsync();
        Assert.Equal((ProjectCheckRun.Done, 2), (setup.Snapshot.Run, Alerts(setup.Snapshot)));
    }, 40);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failed_run_keeps_the_result_and_says_so(bool runnerThrows) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        await setup.Controller.CheckAsync();
        var done = setup.Snapshot;
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        var failure = new InvalidOperationException("boom");
        void FailNext()
        {
            setup.Runner.ThrowNext = runnerThrows ? failure : null;
            setup.Runner.FailNext = runnerThrows ? null : failure;
        }

        FailNext();
        await setup.Controller.CheckAsync();

        Assert.Equal(done with { Run = ProjectCheckRun.Failed }, setup.Snapshot);
        Assert.Equal(1, changes);
        Assert.Equal(4, setup.Controller.RunSteps);

        // What the work throws is logged by the runner, what the runner throws by the controller.
        Assert.Equal(runnerThrows ? [failure] : [], setup.Game.Log.Exceptions);

        FailNext();
        Assert.Equal(ProjectCheckRun.Failed, await setup.CheckForStartAsync());
        Assert.Same(done.Result, setup.Snapshot.Result);
    }, 40);

    // Not one of the exceptions the other controllers expect: the start must go on whatever it is.
    [Fact]
    public void A_run_that_fails_unexpectedly_is_failed_and_logged() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        var failure = new NotSupportedException("boom");

        setup.Runner.ThrowNext = failure;
        await setup.Controller.CheckAsync();

        Assert.Equal(ProjectCheckRun.Failed, setup.Snapshot.Run);
        Assert.Equal(["The check of the projects failed."], setup.Game.Log.Errors);
        Assert.Same(failure, Assert.Single(setup.Game.Log.Exceptions));

        setup.Runner.ThrowNext = failure;
        Assert.Equal(ProjectCheckRun.Failed, await setup.CheckForStartAsync());

        Assert.Equal(2, setup.Game.Log.Errors.Count);
        Assert.Single(setup.Game.Log.Infos, info => info.StartsWith("Project check (request): Failed, ", StringComparison.Ordinal));
        Assert.Single(setup.Game.Log.Infos, info => info.StartsWith("Project check (start): Failed, ", StringComparison.Ordinal));
        Assert.Equal(4, setup.Controller.RunSteps);
    }, 40);

    [Fact]
    public void A_first_run_that_is_cancelled_has_no_result() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", Broken);

        setup.Runner.CancelAfterWork = true;
        await setup.Controller.CheckAsync();

        Assert.Equal(ProjectCheckRun.Cancelled, setup.Snapshot.Run);
        Assert.Null(setup.Snapshot.Result);
        Assert.Null(setup.Snapshot.Files);
        Assert.Empty(setup.Snapshot.Warnings);

        // Nothing is shown, so nothing can be older than the files.
        await setup.CompareAsync();
        Assert.False(setup.Snapshot.Stale);
    }, 40);

    [Fact]
    public void A_missing_store_fails_the_check_for_the_start() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        File.Delete(Path.Combine(setup.Game.Paths.SchemasDirectory, Profile.SchemaFile));
        await setup.Workspace.ReloadSchemaAsync();
        Assert.Null(setup.Objects.EnsureStores());
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;

        Assert.Equal(ProjectCheckRun.Failed, await setup.CheckForStartAsync());

        Assert.Equal(0, setup.CheckRuns);
        Assert.Equal(ProjectCheckRun.Failed, setup.Snapshot.Run);
        Assert.Null(setup.Snapshot.Result);
        Assert.Equal(1, changes);
    }, 40);

    [Fact]
    public void A_missing_mod_of_used_mods_is_a_warning_once() => Sta.RunAsync(async () =>
    {
        // The loc pack of the profile is missing too: it explains no finding and is no warning here.
        using var setup = await CreateAsync(beforeLoad: game =>
        {
            File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), "mod \"gone.pack\";\nmod \"gone.pack\";\n");
            File.Delete(Path.Combine(game.DataPath, ObjectsTestSchema.LocPackName));
        });
        setup.AddProject("Flo", Broken);

        await setup.Controller.CheckAsync();

        var warning = Assert.Single(setup.Snapshot.Warnings);
        Assert.Equal((LoadOrderProblem.ModPackMissing, "gone.pack"), (warning.Problem, warning.Name));

        File.Delete(setup.UsedMods);
        await setup.Controller.CheckAsync();

        Assert.Equal(LoadOrderProblem.UsedModsMissing, Assert.Single(setup.Snapshot.Warnings).Problem);
    }, 40);

    [Fact]
    public void A_missing_entry_of_the_playset_is_in_the_result() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Pack("gone.pack", null), PlaysetEntry.Project(flo.Id));

        await setup.Controller.CheckAsync();

        Assert.Equal("gone.pack", Assert.Single(setup.Snapshot.Result!.MissingEntries).PackName);
        Assert.Empty(setup.Snapshot.Warnings);
        Assert.Equal(1, Alerts(setup.Snapshot));
    }, 40);

    [Fact]
    public void A_row_of_a_table_without_a_key_is_known_by_its_file() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync(keyless: true);
        var flo = setup.AddProject("Flo", ["missing", 1]);

        await setup.Controller.CheckAsync();

        var row = Assert.Single(Assert.Single(setup.Snapshot.Result!.Projects).Rows);
        Assert.Empty(row.KeyValues);
        Assert.Equal(Path.GetFileName(setup.RowsFile(flo)), Path.GetFileName(Assert.Single(row.Findings).Identity.EntryPath));
    }, 40);

    [Fact]
    public void A_changed_project_file_makes_the_result_stale() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        var file = setup.RowsFile(flo);
        var (text, time) = (File.ReadAllText(file), File.GetLastWriteTimeUtc(file));
        await setup.Controller.CheckAsync();
        var done = setup.Snapshot;
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        await setup.CompareAsync();
        Assert.Same(done, setup.Snapshot);
        Assert.Equal(0, changes);

        setup.WriteRows(flo, Broken, AlsoBroken);
        await setup.CompareAsync();

        Assert.Equal(done with { Stale = true }, setup.Snapshot);
        Assert.Equal(1, changes);

        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, time);
        await setup.CompareAsync();
        Assert.False(setup.Snapshot.Stale);

        // A new run is up to date by itself.
        setup.WriteRows(flo, Broken, AlsoBroken);
        await setup.CompareAsync();
        Assert.True(setup.Snapshot.Stale);
        await setup.Controller.CheckAsync();
        Assert.False(setup.Snapshot.Stale);
        await setup.CompareAsync();
        Assert.False(setup.Snapshot.Stale);
        Assert.Equal(2, setup.CheckRuns);
    }, 40);

    [Fact]
    public void Another_playset_or_other_content_makes_it_stale() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync(beforeLoad: game => game.AddPack("m2.pack"));
        var flo = setup.AddProject("Flo", Broken);
        var first = setup.Select(PlaysetEntry.Project(flo.Id));
        await setup.Controller.CheckAsync();

        async Task<bool> IsStaleAsync()
        {
            await setup.CompareAsync();
            return setup.Snapshot.Stale;
        }

        Assert.False(await IsStaleAsync());
        setup.Select(PlaysetEntry.Project(flo.Id));
        Assert.True(await IsStaleAsync());
        setup.Playsets.Select(first.Id);
        Assert.False(await IsStaleAsync());

        var mod = PlaysetEntry.Pack("m2.pack", null);
        setup.Playsets.SetEntryActive(first.Id, mod, true);
        Assert.True(await IsStaleAsync());
        setup.Playsets.SetEntryActive(first.Id, mod, false);
        Assert.False(await IsStaleAsync());

        setup.Playsets.Rename(first.Id, "Renamed");
        Assert.True(await IsStaleAsync());
        setup.Playsets.Rename(first.Id, first.Name);
        Assert.False(await IsStaleAsync());

        setup.Playsets.Select(null);
        Assert.True(await IsStaleAsync());
    }, 40);

    [Fact]
    public void Starting_the_game_and_activating_a_project_do_not_make_it_stale() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        var other = setup.AddProject("Other", AlsoBroken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        await setup.Controller.CheckAsync();

        var report = await setup.Launch.StartAsync();

        Assert.True(report!.Started, report.Message);
        Assert.True(File.Exists(Path.Combine(setup.Game.DataPath, "flo.pack")));
        Assert.NotNull(setup.Projects.Projects[0].Installed);
        await setup.CompareAsync();
        Assert.False(setup.Snapshot.Stale);

        Assert.True(setup.Projects.SetActive(other.Id).Ok);
        await setup.CompareAsync();
        Assert.False(setup.Snapshot.Stale);
    }, 40);

    [Fact]
    public void A_comparison_overtaken_by_a_run_is_dropped() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        setup.WriteRows(flo, Broken, AlsoBroken);
        var stale = new List<bool>();
        setup.Controller.Changed += (_, _) => stale.Add(setup.Snapshot.Stale);

        // The comparison can only continue on this thread, which is busy with the run until the run has ended.
        setup.Controller.RequestStaleCheck();
        var comparison = setup.Controller.StaleCheckAsync();
        Assert.False(comparison.IsCompleted);
        await setup.Controller.CheckAsync();
        await comparison;

        Assert.Equal([false], stale);
        Assert.Equal(2, Alerts(setup.Snapshot));
    }, 40);

    [Fact]
    public void A_comparison_overtaken_by_a_cancelled_run_is_repeated() => Sta.RunAsync(async () =>
    {
        // The run leaves the old result, so the changed file still counts.
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var done = setup.Snapshot;
        var reads = CountReads(setup);
        setup.WriteRows(flo, Broken, AlsoBroken);

        setup.Controller.RequestStaleCheck();
        var comparison = setup.Controller.StaleCheckAsync();
        Assert.False(comparison.IsCompleted);
        setup.Runner.CancelNext = true;
        await setup.Controller.CheckAsync();
        Assert.Equal(done with { Run = ProjectCheckRun.Cancelled }, setup.Snapshot);
        await comparison;

        Assert.Equal(done with { Run = ProjectCheckRun.Cancelled, Stale = true }, setup.Snapshot);
        Assert.Equal(2, reads());
    }, 40);

    [Fact]
    public void A_comparison_asked_for_right_after_a_run_sees_its_result() => Sta.RunAsync(async () =>
    {
        // As with the real runner, the end of the run reaches the UI thread as posted work, and other UI work can come in between.
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        var runner = new ManualOperationRunner();
        var controller = new ProjectCheckController(setup.Workspace, setup.Projects, setup.Playsets, setup.Objects, setup.Ignored, runner,
            setup.Game.Log, setup.Texts, TimeProvider.System);
        var first = controller.CheckAsync();
        await Task.Run(runner.Complete);
        await first;
        var old = controller.Snapshot!;
        setup.WriteRows(flo, Broken, AlsoBroken);

        var second = controller.CheckAsync();
        var completing = Task.Run(runner.Complete);
        while (controller.RunSteps < 4)
        {
            // Queues this method again behind every single step of the dispatcher, so it is the first to see the end of the run.
            await Task.Yield();
        }

        controller.RequestStaleCheck();
        await completing;
        await second;
        await controller.StaleCheckAsync();

        Assert.NotSame(old.Result, controller.Snapshot!.Result);
        Assert.Equal(2, Alerts(controller.Snapshot));
        Assert.False(controller.Snapshot.Stale);
    }, 40);

    [Fact]
    public void A_subscriber_that_throws_does_not_stop_the_start() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        var playset = setup.Select(PlaysetEntry.Project(flo.Id));
        var failure = new InvalidOperationException("boom");
        setup.Controller.Changed += (_, _) => throw failure;

        Assert.Equal(ProjectCheckRun.Done, await setup.CheckForStartAsync());

        Assert.Equal((ProjectCheckRun.Done, playset), (setup.Snapshot.Run, setup.Snapshot.Playset));
        Assert.Equal(1, Alerts(setup.Snapshot));
        Assert.Same(failure, Assert.Single(setup.Game.Log.Exceptions));
        Assert.Single(setup.Game.Log.Infos, info => info.StartsWith("Project check (start): Done, ", StringComparison.Ordinal));
        Assert.Equal(2, setup.Controller.RunSteps);
    }, 40);

    [Fact]
    public void A_comparison_asked_for_during_a_run_is_made_up_for() => Sta.RunAsync(async () =>
    {
        // Already in the first run, when there is nothing to compare yet. The stamp is older than the change, although the tables are read after it.
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        var asked = false;
        setup.Runner.OnReport = (_, _) =>
        {
            if (!asked)
            {
                asked = true;
                setup.WriteRows(flo, Broken, AlsoBroken);
                setup.Controller.RequestStaleCheck();
            }
        };

        await setup.Controller.CheckAsync();
        await setup.Controller.StaleCheckAsync();

        Assert.True(asked);
        Assert.Equal(ProjectCheckRun.Done, setup.Snapshot.Run);
        Assert.True(setup.Snapshot.Stale);
        Assert.Equal(1, setup.CheckRuns);
    }, 40);

    [Fact]
    public void A_comparison_owed_during_another_operation_runs_once_after_it() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var reads = CountReads(setup);
        setup.WriteRows(flo, Broken, AlsoBroken);

        setup.Runner.IsRunning = true;
        await setup.CompareAsync();
        Assert.Equal((0, false), (reads(), setup.Snapshot.Stale));

        setup.Runner.IsRunning = false;
        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Both);
        await setup.Controller.StaleCheckAsync();
        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Popup);
        await setup.Controller.StaleCheckAsync();

        Assert.Equal((1, true), (reads(), setup.Snapshot.Stale));
    }, 40);

    [Fact]
    public void A_comparison_overlapped_by_an_operation_is_repeated_once_after_it() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var done = setup.Snapshot;
        var reads = CountReads(setup);
        var read = setup.Controller.ReadFiles;
        setup.Controller.ReadFiles = folders =>
        {
            var files = read(folders);
            if (reads() == 1)
            {
                setup.Runner.IsRunning = true;
            }

            return files;
        };
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        setup.WriteRows(flo, Broken, AlsoBroken);

        await setup.CompareAsync();

        Assert.True(setup.Runner.IsRunning);
        Assert.Same(done, setup.Snapshot);
        Assert.Equal((1, 0), (reads(), changes));

        // Events of the tool: one during the operation, two after it.
        setup.Playsets.Create();
        await setup.Controller.StaleCheckAsync();
        Assert.Equal((1, false), (reads(), setup.Snapshot.Stale));

        setup.Runner.IsRunning = false;
        setup.Playsets.Create();
        await setup.Controller.StaleCheckAsync();
        Assert.Equal((2, true), (reads(), setup.Snapshot.Stale));

        setup.Playsets.Create();
        await setup.Controller.StaleCheckAsync();
        Assert.Equal(2, reads());
    }, 40);

    [Fact]
    public void Requests_during_a_comparison_bring_one_more() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var reads = CountReads(setup);

        setup.Controller.RequestStaleCheck();
        setup.Controller.RequestStaleCheck();
        setup.Controller.RequestStaleCheck();
        await setup.Controller.StaleCheckAsync();

        Assert.Equal(2, reads());
    }, 40);

    [Fact]
    public void A_failing_comparison_is_logged_and_changes_nothing() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var done = setup.Snapshot;
        var failure = new InvalidOperationException("boom");
        setup.Controller.ReadFiles = _ => throw failure;

        await setup.CompareAsync();

        Assert.Same(done, setup.Snapshot);
        Assert.Same(failure, Assert.Single(setup.Game.Log.Exceptions));
    }, 40);

    [Fact]
    public void Events_during_a_run_start_no_second_one() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", Broken);
        var events = 0;
        setup.Controller.Changed += (_, _) =>
        {
            if (setup.Runner.IsRunning)
            {
                events++;
                _ = setup.Controller.CheckAsync();
            }
        };
        setup.Runner.OnReport = (_, _) => setup.Playsets.Create();

        await setup.Controller.CheckAsync();

        Assert.True(events > 0);
        Assert.Equal(1, setup.CheckRuns);
        Assert.Equal(2, setup.Controller.RunSteps);
    }, 40);

    [Fact]
    public void An_ignored_finding_raises_Changed_and_a_broken_file_is_logged() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var finding = setup.Snapshot.Result!.Projects[0].Rows[0].Findings[0].Identity;
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;

        setup.Ignored.Set(flo.Id, finding, true);
        Assert.Equal(1, changes);

        var damaged = Guid.NewGuid();
        var path = setup.Ignored.FilePathOf(damaged);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ broken");
        var before = setup.Game.Log.Warnings.Count;
        Assert.False(setup.Ignored.IsIgnored(damaged, finding));
        Assert.Contains("were damaged", Assert.Single(setup.Game.Log.Warnings.Skip(before)));
    }, 40);

    [Fact]
    public void The_log_has_numbers_but_no_names() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken, Sound);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(setup.RowsFile(flo))!, "raw"), [1]);
        setup.Select(PlaysetEntry.Project(flo.Id));

        await setup.Controller.CheckAsync();
        await setup.CheckForStartAsync();
        setup.Runner.CancelNext = true;
        await setup.Controller.CheckAsync();

        var lines = setup.Game.Log.Infos.Where(info => info.StartsWith("Project check", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, lines.Count);
        const string numbers = "1 passes, 1 projects, 2 rows, 1 alerts, 0 hints, 1 source problems, ";
        Assert.StartsWith("Project check (request): Done, " + numbers, lines[0]);
        Assert.StartsWith("Project check (start): Done, " + numbers, lines[1]);
        Assert.StartsWith("Project check (request): Cancelled, ", lines[2]);
        Assert.All(lines, line =>
        {
            Assert.EndsWith(" ms.", line);
            Assert.All(["Flo", "Playset", "b_1", "missing", "upgrades"], name => Assert.DoesNotContain(name, line, StringComparison.OrdinalIgnoreCase));
        });
    }, 40);

    [Fact]
    public void Ignoring_lowers_the_open_alerts_and_survives_a_new_controller() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var project = Assert.Single(setup.Snapshot.Result!.Projects);
        var finding = project.Rows[0].Findings[0].Identity;
        Assert.Null(setup.Controller.IgnoreDisabledReason(project.Project));
        Assert.False(setup.Controller.IsIgnored(flo.Id, finding));
        Assert.Equal(1, setup.Controller.OpenAlerts(project));
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;

        Assert.True(setup.Controller.SetIgnored(flo.Id, finding, true));

        Assert.True(setup.Controller.IsIgnored(flo.Id, finding));
        Assert.Equal(0, setup.Controller.OpenAlerts(project));
        Assert.Equal(1, changes);

        var next = new ProjectCheckController(setup.Workspace, setup.Projects, setup.Playsets, setup.Objects,
            new IgnoredFindingsStore(setup.Game.Paths.RoamingRoot), setup.Runner, setup.Game.Log, setup.Texts, TimeProvider.System);
        Assert.True(next.IsIgnored(flo.Id, finding));
        Assert.Equal(0, next.OpenAlerts(project));

        Assert.True(next.SetIgnored(flo.Id, finding, false));
        Assert.Equal(1, next.OpenAlerts(project));
    }, 40);

    [Fact]
    public void A_failed_save_counts_for_the_session_and_is_logged() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var project = Assert.Single(setup.Snapshot.Result!.Projects);
        var finding = project.Rows[0].Findings[0].Identity;

        // A file where the folder of the project's data belongs.
        var folder = Path.GetDirectoryName(setup.Ignored.FilePathOf(flo.Id))!;
        Assert.False(Directory.Exists(folder));
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        File.WriteAllText(folder, string.Empty);
        Assert.Null(setup.Controller.IgnoreDisabledReason(project.Project));

        Assert.False(setup.Controller.SetIgnored(flo.Id, finding, true));

        Assert.True(setup.Controller.IsIgnored(flo.Id, finding));
        Assert.Equal(0, setup.Controller.OpenAlerts(project));
        Assert.Equal("An ignored finding could not be saved.", Assert.Single(setup.Game.Log.Errors));
        Assert.True(Assert.Single(setup.Game.Log.Exceptions) is IOException or UnauthorizedAccessException);
    }, 40);

    [Fact]
    public void A_protected_file_locks_ignoring_with_a_reason() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        var path = setup.Ignored.FilePathOf(flo.Id);
        const string newer = """{ "schemaVersion": 2, "ignored": [] }""";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, newer);
        await setup.Controller.CheckAsync();
        var project = Assert.Single(setup.Snapshot.Result!.Projects);
        var finding = project.Rows[0].Findings[0].Identity;

        Assert.Equal(setup.Texts.ProjectCheckIgnoreProtected, setup.Controller.IgnoreDisabledReason(project.Project));
        Assert.Throws<InvalidOperationException>(() => setup.Controller.SetIgnored(flo.Id, finding, true));

        Assert.False(setup.Controller.IsIgnored(flo.Id, finding));
        Assert.Equal(newer, File.ReadAllText(path));
        Assert.Empty(setup.Game.Log.Errors);
    }, 40);

    [Fact]
    public void Rows_of_another_project_are_locked_until_it_is_active() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Active", Broken);
        var listed = setup.AddProject("Listed", AlsoBroken);
        setup.Select(PlaysetEntry.Project(listed.Id));
        await setup.Controller.CheckAsync();
        var other = setup.Snapshot.Result!.Projects[0].Project;
        var active = setup.Snapshot.Result!.Projects[1].Project;
        Assert.Null(setup.Controller.JumpDisabledReason(active));
        Assert.Equal(setup.Texts.ProjectCheckActivateProject("Listed"), setup.Controller.JumpDisabledReason(other));
        Assert.Contains("Listed", setup.Controller.JumpDisabledReason(other));
        Assert.Null(setup.Controller.IgnoreDisabledReason(other));
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        var runs = setup.CheckRuns;

        Assert.True(setup.Projects.SetActive(listed.Id).Ok);

        Assert.True(changes > 0);
        Assert.Null(setup.Controller.JumpDisabledReason(other));
        Assert.Equal(setup.Texts.ProjectCheckActivateProject("Active"), setup.Controller.JumpDisabledReason(active));
        Assert.Equal(runs, setup.CheckRuns);
    }, 40);

    [Fact]
    public void A_removed_project_locks_jumps_and_ignoring() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var info = Assert.Single(setup.Snapshot.Result!.Projects).Project;

        Assert.True(setup.Projects.Remove(flo.Id).Ok);

        var removed = setup.Texts.ProjectCheckProjectRemoved("Flo");
        Assert.Equal(removed, setup.Controller.JumpDisabledReason(info));
        Assert.Equal(removed, setup.Controller.IgnoreDisabledReason(info));
    }, 40);

    [Fact]
    public void A_removed_project_is_known_by_its_id() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var info = Assert.Single(setup.Snapshot.Result!.Projects).Project;
        Assert.True(setup.Projects.Create(setup.Game.NewFolder("twin"), "Flo", "twin.pack").Ok);
        Assert.Null(setup.Controller.JumpDisabledReason(info));
        Assert.Null(setup.Controller.IgnoreDisabledReason(info));

        Assert.True(setup.Projects.Remove(flo.Id).Ok);

        Assert.Equal("Flo", Assert.Single(setup.Projects.Projects).DisplayName);
        var removed = setup.Texts.ProjectCheckProjectRemoved("Flo");
        Assert.Equal(removed, setup.Controller.JumpDisabledReason(info));
        Assert.Equal(removed, setup.Controller.IgnoreDisabledReason(info));
    }, 40);

    [Fact]
    public void The_reasons_escape_the_name_of_the_project() => Sta.RunAsync(async () =>
    {
        // Made here: the fixture would name the folder like the project.
        using var setup = await CreateAsync();
        setup.AddProject("Active");
        Assert.True(setup.Projects.Create(setup.Game.NewFolder("odd"), "F\u0007", "odd.pack").Ok);
        var odd = setup.Projects.Projects[^1];
        setup.WriteRows(odd, Broken);
        setup.Select(PlaysetEntry.Project(odd.Id));
        await setup.CheckForStartAsync();
        var info = Assert.Single(setup.Snapshot.Result!.Projects).Project;
        Assert.Equal("F\u0007", info.Name);

        Assert.Equal(setup.Texts.ProjectCheckActivateProject(@"F\u0007"), setup.Controller.JumpDisabledReason(info));

        Assert.True(setup.Projects.Remove(odd.Id).Ok);
        var removed = setup.Texts.ProjectCheckProjectRemoved(@"F\u0007");
        Assert.Equal(removed, setup.Controller.JumpDisabledReason(info));
        Assert.Equal(removed, setup.Controller.IgnoreDisabledReason(info));
    }, 40);

    [Fact]
    public void A_removed_project_says_so_even_with_a_protected_file() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        var path = setup.Ignored.FilePathOf(flo.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "schemaVersion": 2, "ignored": [] }""");
        await setup.Controller.CheckAsync();
        var info = Assert.Single(setup.Snapshot.Result!.Projects).Project;
        Assert.Equal(setup.Texts.ProjectCheckIgnoreProtected, setup.Controller.IgnoreDisabledReason(info));

        Assert.True(setup.Projects.Remove(flo.Id).Ok);

        Assert.True(setup.Ignored.IsProtected(flo.Id));
        Assert.Equal(setup.Texts.ProjectCheckProjectRemoved("Flo"), setup.Controller.IgnoreDisabledReason(info));
    }, 40);

    [Fact]
    public void ShowInTable_selects_the_row_in_the_project_file() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Sound, AlsoBroken);
        await setup.Controller.CheckAsync();
        var row = Assert.Single(Assert.Single(setup.Snapshot.Result!.Projects).Rows);

        Assert.Equal(JumpOutcome.None, await setup.Controller.ShowInTableAsync(row));

        var tab = Assert.IsAssignableFrom<RowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal((TabSource.KeyOf(flo.Id), "db/upgrades_tables/flo.tsv"), (tab.PackPath, tab.EntryPath));
        Assert.Equal(new[] { 1 }, tab.SelectedRows);
    }, 40);

    [Fact]
    public void ShowInTable_after_the_row_is_gone_says_so() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var row = Assert.Single(Assert.Single(setup.Snapshot.Result!.Projects).Rows);
        setup.WriteRows(flo, Sound);

        Assert.Equal(JumpOutcome.RowNotFound, await setup.Controller.ShowInTableAsync(row));
    }, 40);

    [Fact]
    public void ShowInObject_opens_the_target_of_a_checked_row() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var row = Assert.Single(Assert.Single(setup.Snapshot.Result!.Projects).Rows);

        setup.Controller.ShowInObject(flo.Id, row);

        var tab = Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal(("levels_tables", (string?)null), (tab.Current.Table, tab.Current.RootPackPath));
        Assert.Equal(new[] { "b_1" }, tab.Current.KeyValues);
        var line = Assert.IsType<int>(tab.TakePendingBlockLine());
        Assert.Contains("missing", tab.Block!.Text.Split('\n')[line]);
    }, 40);

    [Fact]
    public void ShowInObject_goes_to_the_first_open_alert() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        await setup.Controller.CheckAsync();
        var checkedRow = Assert.Single(Assert.Single(setup.Snapshot.Result!.Projects).Rows);

        // The test schema has no row with two broken references and a target: a level with findings made by hand.
        GameCrashFixture.WriteProjectRows(flo, "levels_tables", ObjectsTestSchema.Levels, [["p_1", "missing", 0]]);
        CheckFinding Finding(string field, string value, CheckLevel level) => new(
            new RowFinding(RowFindingKind.ReferenceNotFound, field, value, "chains_tables", "key", level == CheckLevel.Alert), level,
            new FindingIdentity("levels_tables", ["p_1"], null, field, value, RowFindingKind.ReferenceNotFound));
        var hint = Finding("level", "0", CheckLevel.Hint);
        var chain = Finding("chain", "missing", CheckLevel.Alert);
        var level = Finding("level", "0", CheckLevel.Alert);
        var row = checkedRow with
        {
            Table = "levels_tables",
            KeyValues = ["p_1"],
            Findings = [chain, level],
            ObjectTargets = [new ObjectId("levels_tables", ["p_1"])],
        };

        string LineAt(CheckedRow shown)
        {
            var before = setup.Tabs.SelectedTab;
            setup.Controller.ShowInObject(flo.Id, shown);
            var tab = Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab);
            Assert.NotSame(before, tab);
            var line = Assert.IsType<int>(tab.TakePendingBlockLine());
            return tab.Block!.Text.Split('\n')[line].Trim();
        }

        Assert.Equal("chain = missing", LineAt(row));
        Assert.Equal("chain = missing", LineAt(row with { Findings = [hint, chain] }));

        // Without an open alert: past a finding about the whole row, which has no field.
        var whole = hint with { Finding = new RowFinding(RowFindingKind.DuplicateKey, null, string.Empty, null, null, true) };
        Assert.Equal("level = 0", LineAt(row with { Findings = [whole, hint] }));

        Assert.True(setup.Controller.SetIgnored(flo.Id, chain.Identity, true));
        Assert.Equal("level = 0", LineAt(row));

        Assert.True(setup.Controller.SetIgnored(flo.Id, level.Identity, true));
        Assert.Equal("chain = missing", LineAt(row));

        var opened = setup.Tabs.SelectedTab;
        setup.Controller.ShowInObject(flo.Id, row with { ObjectTargets = [] });
        Assert.Same(opened, setup.Tabs.SelectedTab);
    }, 40);

    // Counts the reads of the comparisons from now on.
    private static Func<int> CountReads(Setup setup)
    {
        var reads = 0;
        var read = setup.Controller.ReadFiles;
        setup.Controller.ReadFiles = folders =>
        {
            Interlocked.Increment(ref reads);
            return read(folders);
        };
        return () => reads;
    }
}
