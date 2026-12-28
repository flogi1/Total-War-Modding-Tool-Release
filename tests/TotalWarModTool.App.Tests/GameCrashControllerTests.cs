using TotalWarModTool.GameCrash;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Projects;
using TotalWarModTool.Schema;
using TotalWarModTool.Session;
using TotalWarModTool.Settings;
using TotalWarModTool.Tables;
using static TotalWarModTool.App.Tests.GameCrashFixture;

namespace TotalWarModTool.App.Tests;

public class GameCrashControllerTests
{
    [Fact]
    public void The_badge_appears_for_a_new_report() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        Assert.True(setup.Controller.IsOffered);
        Assert.Equal(setup.ReportPath, setup.Controller.ReportPath);
        Assert.Null(setup.Controller.DisabledReason);
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");

        await setup.CheckNowAsync();

        Assert.Equal(2, setup.Controller.Badge);

        // A pack the load order knows, written after the report: the real order is built and the report is outdated.
        setup.WriteReport("data.pack", "data.pack");
        File.SetLastWriteTimeUtc(setup.ReportPath, DateTime.UtcNow.AddDays(-1));
        await setup.CheckNowAsync();

        Assert.Equal(0, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void No_check_runs_while_an_operation_runs() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.CountRuns();
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");
        await setup.CheckNowAsync();

        setup.Game.Runner.IsRunning = true;
        setup.WriteReport("unknown.pack", "a.pack", "b.pack", "c.pack");
        await setup.CheckNowAsync();

        Assert.Equal(1, setup.Runs);
        Assert.Equal(2, setup.Controller.Badge);
        Assert.Equal(setup.Game.Texts.ProjectBusy, setup.Controller.DisabledReason);

        // The first event after the operation brings the skipped check, once.
        setup.Game.Runner.IsRunning = false;
        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Both);
        await setup.Controller.CheckAsync();
        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Popup);
        await setup.Controller.CheckAsync();

        Assert.Equal(2, setup.Runs);
        Assert.Equal(3, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_check_skipped_while_the_workspace_is_busy_runs_once_it_is_free() => Sta.RunAsync(async () =>
    {
        // As the session coordinator does at the start: the first event with a catalog starts the restore, which makes the workspace busy
        // again before the controller, subscribed later, has seen the new catalog.
        Task? restore = null;
        using var setup = await CreateAsync(load: false, subscribeFirst: workspace => workspace.Changed += (_, _) =>
        {
            if (restore is null && workspace.Catalog is not null && !workspace.IsBusy)
            {
                restore = workspace.RestoreAsync(new SessionState([], -1, []));
            }
        });
        setup.CountRuns();
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");

        await setup.Workspace.LoadAsync();
        Assert.NotNull(restore);
        await restore;
        await setup.Controller.CheckAsync();

        Assert.Equal(1, setup.Runs);
        Assert.Equal(2, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_profile_without_crash_report_is_not_offered() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync(ObjectsTestSchema.Profile);
        setup.CountRuns();
        setup.WriteReport("unknown.pack", "a.pack");

        await setup.CheckNowAsync();

        Assert.False(setup.Controller.IsOffered);
        Assert.Null(setup.Controller.ReportPath);
        Assert.Equal(0, setup.Runs);
        Assert.Equal(0, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_new_catalog_starts_a_check() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync(load: false);
        setup.CountRuns();
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");

        // The start of the app.
        await setup.Workspace.LoadAsync();
        await setup.Controller.CheckAsync();

        Assert.Equal(1, setup.Runs);
        Assert.Equal(2, setup.Controller.Badge);

        // The workspace changes without a new catalog: no check, but the disabled reason may have changed.
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        await setup.Workspace.ReloadSchemaAsync();
        await setup.Controller.CheckAsync();

        Assert.Equal(1, setup.Runs);
        Assert.True(changes > 0);

        await setup.Workspace.RefreshAsync();
        await setup.Controller.CheckAsync();

        Assert.Equal(2, setup.Runs);
    }, 40);

    [Fact]
    public void Without_a_game_there_is_no_badge() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        await setup.CheckNowAsync();
        Assert.Equal(1, setup.Controller.Badge);

        setup.Game.GameSettings.InstallPath = setup.Game.Root.File("nowhere");
        await setup.Workspace.RefreshAsync();
        await setup.Controller.CheckAsync();

        Assert.Equal(0, setup.Controller.Badge);
        Assert.NotNull(setup.Controller.DisabledReason);
    }, 40);

    [Fact]
    public void A_changed_install_record_starts_a_check() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Projects, "Flo");
        await setup.Controller.CheckAsync();
        setup.CountRuns();
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");

        WriteBuiltPack(project);
        var installed = await setup.Projects.InstallOnlyAsync(project.Id);
        await setup.Controller.CheckAsync();

        Assert.True(installed is { Ok: true }, installed?.Message);
        Assert.Equal(1, setup.Runs);
        Assert.Equal(2, setup.Controller.Badge);

        var uninstalled = await setup.Projects.UninstallAsync(project.Id);
        await setup.Controller.CheckAsync();

        Assert.True(uninstalled is { Ok: true }, uninstalled?.Message);
        Assert.Equal(2, setup.Runs);
    }, 40);

    [Fact]
    public void Installing_a_project_that_is_not_active_starts_a_check() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var active = setup.Game.NewProject(setup.Projects, "Flo");
        await setup.Controller.CheckAsync();
        setup.CountRuns();

        // Another project in the list changes neither an install record nor the active project.
        var other = setup.Game.NewProject(setup.Projects, "Other");
        await setup.Controller.CheckAsync();
        Assert.Equal(active.Id, setup.Projects.ActiveId);
        Assert.Equal(0, setup.Runs);

        WriteBuiltPack(other);
        var installed = await setup.Projects.InstallOnlyAsync(other.Id);
        await setup.Controller.CheckAsync();

        Assert.True(installed is { Ok: true }, installed?.Message);
        Assert.Equal(1, setup.Runs);

        // Another active project is another load order.
        Assert.True(setup.Projects.SetActive(other.Id).Ok);
        await setup.Controller.CheckAsync();

        Assert.Equal(2, setup.Runs);
    }, 40);

    [Fact]
    public void Changed_is_raised_when_the_badge_changes() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var thread = Environment.CurrentManagedThreadId;
        var badges = new List<int>();
        setup.Controller.Changed += (_, _) =>
        {
            Assert.Equal(thread, Environment.CurrentManagedThreadId);
            badges.Add(setup.Controller.Badge);
        };
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");

        await setup.CheckNowAsync();
        await setup.CheckNowAsync();

        Assert.Equal([2], badges);

        File.Delete(setup.ReportPath);
        await setup.CheckNowAsync();

        Assert.Equal([2, 0], badges);

        setup.Objects.SetSuggestionDisplay(setup.Objects.SuggestionDisplay == SuggestionDisplay.Popup ? SuggestionDisplay.Both : SuggestionDisplay.Popup);
        Assert.Equal([2, 0, 0], badges);
    }, 40);

    [Fact]
    public void A_failing_check_is_logged_and_clears_the_badge() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        await setup.CheckNowAsync();
        var run = setup.Controller.Check;
        var failure = new InvalidOperationException("boom");
        setup.Controller.Check = (_, _, _) => throw failure;

        await setup.CheckNowAsync();

        Assert.Equal(0, setup.Controller.Badge);
        Assert.Equal("The silent check of the crash report failed.", Assert.Single(setup.Game.Log.Errors));
        Assert.Same(failure, Assert.Single(setup.Game.Log.Exceptions));

        // The next check runs again.
        setup.Controller.Check = run;
        await setup.CheckNowAsync();

        Assert.Equal(1, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_check_asked_for_during_a_check_runs_once_after_it() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        using var gate = new ManualResetEventSlim();
        setup.CountRuns(() => gate.Wait(TimeSpan.FromSeconds(20)));
        setup.WriteReport("unknown.pack", "a.pack");

        setup.Controller.RequestCheck();
        setup.Controller.RequestCheck();
        setup.Controller.RequestCheck();
        var check = setup.Controller.CheckAsync();
        Assert.False(check.IsCompleted);
        gate.Set();
        await check;

        Assert.Equal(2, setup.Runs);
        Assert.Equal(1, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_seen_report_does_not_ask_for_the_load_order() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("data.pack", "data.pack");
        var info = new FileInfo(setup.ReportPath);
        var seen = new ReportStamp(info.Length, info.LastWriteTimeUtc);
        setup.Game.GameSettings.SeenCrashReport = seen;
        var run = setup.Controller.Check;
        Func<ReportStamp?, bool>? asked = null;
        setup.Controller.Check = (path, capture, withStaleness) =>
        {
            asked = withStaleness;
            return run(path, capture, withStaleness);
        };

        await setup.CheckNowAsync();

        Assert.NotNull(asked);
        Assert.False(asked(seen));
        Assert.True(asked(seen with { Length = seen.Length + 1 }));
        Assert.Equal(0, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_report_marked_as_seen_during_a_check_gets_no_badge() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        using var gate = new ManualResetEventSlim();
        setup.CountRuns(() => gate.Wait(TimeSpan.FromSeconds(20)));
        setup.WriteReport("unknown.pack", "a.pack");

        setup.Controller.RequestCheck();
        var info = new FileInfo(setup.ReportPath);
        setup.Game.GameSettings.SeenCrashReport = new ReportStamp(info.Length, info.LastWriteTimeUtc);
        gate.Set();
        await setup.Controller.CheckAsync();

        Assert.Equal(0, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_report_that_cannot_be_used_is_warned_about_once() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(setup.ReportPath)!);
        File.WriteAllText(setup.ReportPath, "secret text");
        var before = setup.Game.Log.Warnings.Count;

        await setup.CheckNowAsync();
        await setup.CheckNowAsync();

        var warning = Assert.Single(setup.Game.Log.Warnings.Skip(before));
        Assert.Contains("NotAReport", warning);
        Assert.DoesNotContain("secret", warning);

        // Locked: no stamp, still warned once.
        using var locked = new FileStream(setup.ReportPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await setup.CheckNowAsync();
        await setup.CheckNowAsync();

        Assert.Equal(2, setup.Game.Log.Warnings.Count - before);
        Assert.Contains("Unreadable", setup.Game.Log.Warnings[^1]);
        Assert.Equal(0, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void The_measured_case_resolves_to_the_project_row() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateProjectCaseAsync();
        using var owned = setup;

        await setup.Controller.ResolveAsync();

        var snapshot = setup.Controller.Snapshot!;
        Assert.Equal(GameCrashRun.Done, snapshot.Run);
        Assert.Equal(setup.ReportPath, snapshot.ReportPath);
        Assert.Equal(ReportReadStatus.Ok, snapshot.Read!.Status);
        Assert.False(snapshot.Outdated);
        Assert.Equal(CrashResolveState.RowFound, snapshot.Result!.State);
        Assert.Equal(SourceKind.Project, snapshot.Result.Source!.Kind);
        var row = Assert.Single(snapshot.Result.Rows);
        Assert.Equal(RowFindingKind.ReferenceNotFound, Assert.Single(row.Findings).Kind);
        Assert.Equal(new[] { "b_1" }, Assert.Single(row.ObjectTargets).KeyValues);

        // The log tells state and numbers, nothing from the report.
        var line = Assert.Single(setup.Game.Log.Infos, info => info.StartsWith("Crash report", StringComparison.Ordinal));
        Assert.Contains("RowFound", line);
        Assert.Contains("1 rows, 1 findings", line);
        Assert.Contains(" ms", line);
        Assert.DoesNotContain("missing", line);
        Assert.DoesNotContain("flo", line);
    }, 40);

    [Fact]
    public void Resolving_marks_the_report_as_seen_and_clears_the_badge() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");
        await setup.CheckNowAsync();
        Assert.Equal(2, setup.Controller.Badge);
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;

        await setup.Controller.ResolveAsync();

        Assert.Equal(setup.ReportStamp(), setup.Game.GameSettings.SeenCrashReport);
        Assert.Equal(0, setup.Controller.Badge);
        Assert.False(setup.Controller.NewerReport);
        Assert.True(changes > 0);
    }, 40);

    [Fact]
    public void A_missing_report_gives_a_snapshot_without_result_and_marks_nothing() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();

        await setup.Controller.ResolveAsync();

        var snapshot = setup.Controller.Snapshot!;
        Assert.Equal(ReportReadStatus.Missing, snapshot.Read!.Status);
        Assert.Null(snapshot.Result);
        Assert.Equal(GameCrashRun.Done, snapshot.Run);
        Assert.Null(setup.Game.GameSettings.SeenCrashReport);
        Assert.Equal(0, setup.Chain.Asks);

        // A report that appears now is another one than the shown "no report".
        setup.WriteReport("unknown.pack", "a.pack");
        await setup.CheckNowAsync();
        Assert.True(setup.Controller.NewerReport);
    }, 40);

    [Fact]
    public void A_cancelled_run_keeps_the_previous_snapshot() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        await setup.Controller.ResolveAsync();
        var first = setup.Controller.Snapshot!;
        var seen = setup.Game.GameSettings.SeenCrashReport;
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");
        await setup.CheckNowAsync();
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;

        setup.Game.Runner.CancelNext = true;
        await setup.Controller.ResolveAsync();

        Assert.Equal(first with { Run = GameCrashRun.Cancelled }, setup.Controller.Snapshot);
        Assert.Equal(seen, setup.Game.GameSettings.SeenCrashReport);
        Assert.Equal(2, setup.Controller.Badge);
        Assert.True(setup.Controller.NewerReport);
        Assert.True(changes > 0);
    }, 40);

    [Fact]
    public void A_cancelled_first_run_has_no_result() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");

        setup.Game.Runner.CancelNext = true;
        await setup.Controller.ResolveAsync();

        var snapshot = setup.Controller.Snapshot!;
        Assert.Equal(GameCrashRun.Cancelled, snapshot.Run);
        Assert.Null(snapshot.Read);
        Assert.Null(snapshot.Result);
        Assert.Null(setup.Game.GameSettings.SeenCrashReport);

        // Nothing is shown, so nothing is newer than it.
        await setup.CheckNowAsync();
        Assert.False(setup.Controller.NewerReport);
        Assert.Equal(1, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_failed_run_keeps_the_previous_snapshot() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        setup.Game.Runner.FailNext = new IOException("boom");
        await setup.Controller.ResolveAsync();

        Assert.Equal(GameCrashRun.Failed, setup.Controller.Snapshot!.Run);
        Assert.Null(setup.Controller.Snapshot.Read);
        Assert.Null(setup.Game.GameSettings.SeenCrashReport);

        await setup.Controller.ResolveAsync();
        var done = setup.Controller.Snapshot;
        setup.Game.Runner.FailNext = new IOException("boom");
        await setup.Controller.ResolveAsync();

        Assert.Equal(done with { Run = GameCrashRun.Failed }, setup.Controller.Snapshot);
    }, 40);

    [Fact]
    public void Nothing_runs_while_the_tool_is_disabled() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        setup.Game.Runner.IsRunning = true;

        await setup.Controller.ResolveAsync();

        Assert.DoesNotContain(setup.Game.Texts.GameCrashOperation, setup.Game.Runner.Titles);
        Assert.Null(setup.Controller.Snapshot);
        Assert.Null(setup.Game.GameSettings.SeenCrashReport);
    }, 40);

    [Fact]
    public void The_run_uses_the_title_of_the_operation() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        setup.Game.Runner.Titles.Clear();

        await setup.Controller.ResolveAsync();

        Assert.Equal([setup.Game.Texts.GameCrashOperation], setup.Game.Runner.Titles);
    }, 40);

    [Fact]
    public void The_pack_of_another_project_is_named() => Sta.RunAsync(async () =>
    {
        // The project "Other" is not active; its pack lies in the data folder as a mod that is not in the load order.
        using var setup = await CreateAsync(buildings: true, beforeLoad: game => WriteBrokenMod(game, "other.pack"));
        var active = setup.Game.NewProject(setup.Projects, "Flo");
        setup.Game.NewProject(setup.Projects, "Other");
        Assert.Equal(active.Id, setup.Projects.ActiveId);
        await setup.Controller.CheckAsync();
        setup.WriteRowReport("other.pack");

        await setup.Controller.ResolveAsync();

        var result = setup.Controller.Snapshot!.Result!;
        Assert.Equal("Other", result.OtherProjectName);
        Assert.Equal(SourceKind.Mod, result.Source!.Kind);
        Assert.Equal(0, setup.Chain.Asks);
    }, 40);

    [Fact]
    public void A_changed_project_is_flagged() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateProjectCaseAsync();
        using var owned = setup;
        setup.Chain.State = OpenChain();
        var flags = new List<bool>();
        setup.Controller.Changed += (_, _) => flags.Add(setup.Controller.Snapshot?.ProjectChanged == true);

        await setup.Controller.ResolveAsync();

        Assert.True(setup.Controller.Snapshot!.ProjectChanged);
        Assert.Equal(1, setup.Chain.Asks);
        Assert.True(flags[^1]);
    }, 40);

    [Fact]
    public void An_installed_project_is_not_flagged() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateProjectCaseAsync();
        using var owned = setup;
        setup.Chain.State = new BuildChainState([]);

        await setup.Controller.ResolveAsync();

        Assert.False(setup.Controller.Snapshot!.ProjectChanged);
        Assert.Equal(1, setup.Chain.Asks);
    }, 40);

    [Fact]
    public void A_newer_report_is_flagged_by_the_silent_check_and_not_resolved() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        await setup.Controller.ResolveAsync();
        var shown = setup.Controller.Snapshot;
        var runs = setup.Game.Runner.Titles.Count;
        await setup.CheckNowAsync();
        Assert.False(setup.Controller.NewerReport);

        setup.WriteReport("unknown.pack", "a.pack", "b.pack");
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        await setup.CheckNowAsync();

        Assert.True(setup.Controller.NewerReport);
        Assert.Same(shown, setup.Controller.Snapshot);
        Assert.Equal(2, setup.Controller.Badge);
        Assert.Equal(runs, setup.Game.Runner.Titles.Count);
        Assert.True(changes > 0);

        await setup.Controller.ResolveAsync();
        Assert.False(setup.Controller.NewerReport);
    }, 40);

    [Fact]
    public void An_install_after_the_report_marks_the_shown_report_outdated() => Sta.RunAsync(async () =>
    {
        var (setup, _) = await CreateProjectCaseAsync();
        using var owned = setup;
        var pack = Path.Combine(setup.Game.DataPath, "flo.pack");
        var reported = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(setup.ReportPath, reported);
        File.SetLastWriteTimeUtc(pack, reported.AddHours(-1));
        await setup.Controller.ResolveAsync();
        Assert.False(setup.Controller.Snapshot!.Outdated);
        var result = setup.Controller.Snapshot.Result;
        var runs = setup.Game.Runner.Titles.Count;
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;

        // The user installs: the pack file is newer than the report.
        File.SetLastWriteTimeUtc(pack, reported.AddMinutes(30));
        await setup.CheckNowAsync();

        Assert.True(setup.Controller.Snapshot.Outdated);
        Assert.Same(result, setup.Controller.Snapshot.Result);
        Assert.False(setup.Controller.NewerReport);
        Assert.Equal(0, setup.Controller.Badge);
        Assert.Equal(runs, setup.Game.Runner.Titles.Count);
        Assert.True(changes > 0);

        // Resolved again, the run itself says it.
        await setup.Controller.ResolveAsync();
        Assert.True(setup.Controller.Snapshot.Outdated);
    }, 40);

    [Fact]
    public void A_check_that_overlaps_a_resolve_is_repeated() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        using var read = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        var run = setup.Controller.Check;
        var checks = 0;
        setup.Controller.Check = (path, capture, withStaleness) =>
        {
            var status = run(path, capture, withStaleness);
            if (Interlocked.Increment(ref checks) == 1)
            {
                read.Set();
                gate.Wait(TimeSpan.FromSeconds(20));
            }

            return status;
        };
        setup.WriteReport("unknown.pack", "a.pack");
        setup.Controller.RequestCheck();
        Assert.True(read.Wait(TimeSpan.FromSeconds(20)));

        // The check holds the old report; the user resolves the new one meanwhile.
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");
        await setup.Controller.ResolveAsync();
        gate.Set();
        await setup.Controller.CheckAsync();

        Assert.Equal(2, checks);
        Assert.False(setup.Controller.NewerReport);
        Assert.Equal(0, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_check_owed_during_an_operation_runs_after_the_resolve() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.CountRuns();
        setup.WriteReport("unknown.pack", "a.pack");
        setup.Game.Runner.IsRunning = true;
        await setup.CheckNowAsync();
        setup.Game.Runner.IsRunning = false;
        Assert.Equal(0, setup.Runs);

        await setup.Controller.ResolveAsync();
        await setup.Controller.CheckAsync();

        Assert.Equal(1, setup.Runs);
    }, 40);

    [Fact]
    public void A_check_that_ends_while_an_operation_runs_is_applied_later() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        using var gate = new ManualResetEventSlim();
        setup.CountRuns(() => gate.Wait(TimeSpan.FromSeconds(20)));
        setup.WriteReport("unknown.pack", "a.pack", "b.pack");
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        setup.Controller.RequestCheck();

        // An operation starts while the file is read: the entries would show it as their disabled reason and nothing says when it ends.
        setup.Game.Runner.IsRunning = true;
        gate.Set();
        await setup.Controller.CheckAsync();

        Assert.Equal(1, setup.Runs);
        Assert.Equal(0, setup.Controller.Badge);
        Assert.Equal(0, changes);

        setup.Game.Runner.IsRunning = false;
        setup.Objects.SetSuggestionDisplay(SuggestionDisplay.Both);
        await setup.Controller.CheckAsync();

        Assert.Equal(2, setup.Runs);
        Assert.Equal(2, setup.Controller.Badge);
    }, 40);

    [Fact]
    public void A_runner_that_throws_gives_a_failed_run_and_keeps_an_owed_check() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.WriteReport("unknown.pack", "a.pack");
        await setup.Controller.ResolveAsync();
        var done = setup.Controller.Snapshot!;
        setup.CountRuns();
        setup.Game.Runner.IsRunning = true;
        await setup.CheckNowAsync();
        setup.Game.Runner.IsRunning = false;
        var changes = 0;
        setup.Controller.Changed += (_, _) => changes++;
        var failure = new InvalidOperationException("boom");
        setup.Game.Runner.ThrowNext = failure;

        await setup.Controller.ResolveAsync();
        await setup.Controller.CheckAsync();

        Assert.Equal(done with { Run = GameCrashRun.Failed }, setup.Controller.Snapshot);
        Assert.True(changes > 0);
        Assert.Equal("Resolving the crash report of the game failed.", Assert.Single(setup.Game.Log.Errors));
        Assert.Same(failure, Assert.Single(setup.Game.Log.Exceptions));
        Assert.Equal(1, setup.Runs);
    }, 40);

    [Fact]
    public void ShowInTable_opens_the_file_of_the_named_source() => Sta.RunAsync(async () =>
    {
        var (setup, project) = await CreateProjectCaseAsync();
        using var owned = setup;
        await setup.Controller.ResolveAsync();

        var outcome = await setup.Controller.ShowInTableAsync(setup.Controller.Snapshot!.Result!.Rows[0]);

        Assert.Equal(JumpOutcome.None, outcome);
        var tab = Assert.IsAssignableFrom<RowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal(TabSource.KeyOf(project.Id), tab.PackPath);
        Assert.Equal("db/upgrades_tables/a.tsv", tab.EntryPath);
        Assert.Equal(new[] { 0 }, tab.SelectedRows);
    }, 40);

    [Fact]
    public void ShowInObject_opens_the_target_with_the_row_and_the_field_of_the_finding() => Sta.RunAsync(async () =>
    {
        // The category makes the level itself the target; its broken field "chain" is not the first line of the row.
        using var setup = await CreateAsync(buildings: true, beforeLoad: game =>
        {
            var folder = Path.Combine(game.Paths.ProfilesDirectory, ObjectsTestSchema.Profile.Id, "objects");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "levels_tables.json"),
                """{ "schemaVersion": 2, "rootTable": "levels_tables", "titleKey": "t" }""");
        });
        var project = setup.Game.NewProject(setup.Projects, "Flo");
        WriteProjectRows(project, "levels_tables", ObjectsTestSchema.Levels, [["p_1", "missing", 0]]);
        setup.WriteRowReport("flo.pack", "p_1", "levels_tables");
        await setup.Controller.ResolveAsync();
        var row = setup.Controller.Snapshot!.Result!.Rows[0];

        setup.Controller.ShowInObject(row, row.ObjectTargets[0]);

        var tab = Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal(("levels_tables", (string?)null), (tab.Current.Table, tab.Current.RootPackPath));
        Assert.Equal(new[] { "p_1" }, tab.Current.KeyValues);
        var line = Assert.IsType<int>(tab.TakePendingBlockLine());
        Assert.Contains("chain = missing", tab.Block!.Text.Split('\n')[line]);
    }, 40);

    [Fact]
    public void ShowInObject_passes_the_root_pack_when_the_pack_was_added() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync(buildings: true, beforeLoad: game => WriteBrokenMod(game, "extra.pack"));
        setup.WriteRowReport("extra.pack");
        await setup.Controller.ResolveAsync();
        var result = setup.Controller.Snapshot!.Result!;
        Assert.True(result.PackAdded);

        setup.Controller.ShowInObject(result.Rows[0], result.Rows[0].ObjectTargets[0]);

        var tab = Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal(result.Source!.Path, tab.Current.RootPackPath);
        var line = Assert.IsType<int>(tab.TakePendingBlockLine());
        Assert.Equal("missing", tab.Block!.Text.Split('\n')[line].Trim());
    }, 40);
}
