using System.Globalization;
using System.Text.Json.Nodes;
using TotalWarModTool.Projects;
using static TotalWarModTool.App.Tests.ObjectApplySetup;

namespace TotalWarModTool.App.Tests;

public class BuildChainViewModelTests
{
    private const string ProjectFileA = @"db\x_tables\a.tsv";
    private const string LabelLine = "  label = First";
    private const int TimeoutSeconds = 30;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    private sealed record ChainSetup(Setup Setup, BuildChainViewModel Chain) : IDisposable
    {
        public AppTexts Texts => Setup.Texts;

        public ProjectsViewModel Commands => Setup.Main.Main.Projects!;

        public FakeProjectDialogs Dialogs => Setup.Main.Dialogs;

        public Guid Id => Setup.Project.Id;

        public string BuiltPack => Path.Combine(Setup.Project.Folder, "build", "flo.pack");

        public void Dispose() => Setup.Dispose();
    }

    // The project "Flo" (pack flo.pack) of the apply tests with one table file, and the chain over it as the composition root wires it.
    private static async Task<ChainSetup> CreateAsync()
    {
        var setup = await ObjectApplySetup.CreateAsync((ProjectFileA, "x_tables", [["k2", "Project label"]]));
        return new ChainSetup(setup, NewChain(setup, setup.Main.Projects, setup.Main.Main.Projects!));
    }

    private static BuildChainViewModel NewChain(Setup setup, ProjectsController projects, ProjectsViewModel commands) =>
        new(projects, commands, setup.Workspace, setup.Tabs, setup.Main.Documents!, setup.Apply.ApplyAsync, null, setup.Game.Log, setup.Texts);

    // Completes with the next Refreshed of the chain; fails when none comes in time.
    private static Task NextRefresh(BuildChainViewModel chain)
    {
        var done = new TaskCompletionSource();
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            chain.Refreshed -= handler;
            done.TrySetResult();
        };
        chain.Refreshed += handler;
        return done.Task.WaitAsync(WaitLimit);
    }

    // Lets the dispatcher run until the condition holds (an async void command ended); fails when it does not in time.
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var end = DateTime.UtcNow + WaitLimit;
        while (!condition())
        {
            if (DateTime.UtcNow > end)
            {
                throw new TimeoutException("The condition did not hold in time.");
            }

            await Task.Delay(10);
        }
    }

    private static string Fingerprint(AppTexts texts, InstalledPack pack) =>
        texts.ChainFingerprint(pack.Length, pack.LastWriteTimeUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));

    private static ChainStatus[] Statuses(BuildChainViewModel chain) => chain.Steps.Select(step => step.Status).ToArray();

    [Fact] public void Without_an_active_project_the_chain_is_hidden() => Sta.RunAsync(async () =>
    {
        using var game = new TestGame();
        game.EnsureTableVersions();
        var workspace = game.NewController();
        await workspace.LoadAsync();
        var main = game.NewMain(workspace, withDocuments: true);
        var chain = new BuildChainViewModel(main.Projects, main.Main.Projects!, workspace, main.Main.Tabs, main.Documents!, _ => Task.CompletedTask, null,
            game.Log, game.Texts);
        var refreshed = NextRefresh(chain);

        await chain.RefreshAsync();

        await refreshed;
        Assert.False(chain.IsVisible);
        Assert.Null(chain.State);
        Assert.False(chain.AllDone);
        Assert.Equal([ChainStep.Apply, ChainStep.Save, ChainStep.Build, ChainStep.Install], chain.Steps.Select(step => step.Step));
    }, TimeoutSeconds);

    [Fact] public void A_fresh_project_shows_apply_and_save_done_and_build_open_as_next() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);

        await chain.RefreshAsync();

        Assert.True(chain.IsVisible);
        Assert.False(chain.AllDone);
        Assert.Equal([ChainStatus.Done, ChainStatus.Done, ChainStatus.Open, ChainStatus.Open], Statuses(chain));
        Assert.Equal([false, false, true, false], chain.Steps.Select(step => step.IsNext));
        Assert.Equal([true, true, true, false], chain.Steps.Select(step => step.HasNext));
        Assert.Equal(texts.ChainStepText(ChainStep.Build, ChainStatus.Open), chain.Steps[2].Text);
        Assert.Equal(texts.ChainNoBuiltPack("flo.pack"), chain.Steps[2].ToolTip);
        Assert.Equal(texts.ChainStepText(ChainStep.Apply, ChainStatus.Done), chain.Steps[0].ToolTip);
        Assert.Equal(texts.ChainNotInstalled, chain.Steps[3].ToolTip);
        Assert.True(chain.Steps.All(step => step.IsEnabled));
    }, TimeoutSeconds);

    [Fact] public void An_object_tab_with_unapplied_text_opens_apply_and_the_click_selects_it_and_applies() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        var tab = await ShowK1Async(setup.Setup);
        await chain.RefreshAsync();
        Assert.Equal(ChainStatus.Done, chain.Steps[0].Status);

        // The change of the text alone starts the refresh.
        var refreshed = NextRefresh(chain);
        Edit(tab, LabelLine, "  label = Changed");
        await refreshed;
        await chain.RefreshAsync();

        Assert.Equal(ChainStatus.Open, chain.Steps[0].Status);
        Assert.True(chain.Steps[0].IsNext);
        Assert.Equal(texts.ChainUnappliedTabs(tab.Title), chain.Steps[0].ToolTip);

        // Another tab is selected; the click selects the object tab and applies it.
        setup.Setup.Tabs.SelectedTab = setup.Setup.Tabs.Tabs[0];
        Assert.NotSame(tab, setup.Setup.Tabs.SelectedTab);
        Assert.True(chain.Steps[0].Command.CanExecute(null));
        chain.Steps[0].Command.Execute(null);
        await WaitUntilAsync(() => !tab.HasUnappliedText && setup.Setup.Runner.Titles.Contains(texts.ObjectsApplyWriting));
        await chain.RefreshAsync();

        Assert.Same(tab, setup.Setup.Tabs.SelectedTab);
        Assert.Equal(ChainStatus.Done, chain.Steps[0].Status);
    }, TimeoutSeconds);

    [Fact] public void The_apply_click_stops_when_the_object_tab_cannot_be_selected() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        var tab = await ShowK1Async(setup.Setup);
        Edit(tab, LabelLine, "  label = Changed");
        setup.Setup.Tabs.SelectedTab = setup.Setup.Tabs.Tabs[0];
        await chain.RefreshAsync();
        Assert.Equal(ChainStatus.Open, chain.Steps[0].Status);

        // The selected tab refuses to be left (as a cell with an invalid value does).
        setup.Setup.Tabs.CanLeave = _ => false;
        chain.Steps[0].Command.Execute(null);
        await Task.Delay(200);
        await chain.RefreshAsync();

        Assert.NotSame(tab, setup.Setup.Tabs.SelectedTab);
        Assert.DoesNotContain(texts.ObjectsApplyChecking, setup.Setup.Runner.Titles);
        Assert.True(tab.HasUnappliedText);
        Assert.Equal(ChainStatus.Open, chain.Steps[0].Status);
    }, TimeoutSeconds);

    [Fact] public void A_modified_table_tab_opens_save_and_the_click_saves_all() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        await setup.Setup.Main.Main.OpenProjectFileAsync(setup.Id, ProjectFileA);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.Setup.Tabs.SelectedTab);
        await chain.RefreshAsync();
        Assert.Equal(ChainStatus.Done, chain.Steps[1].Status);

        var refreshed = NextRefresh(chain);
        grid.Rows[0][1] = "Edited in the grid";
        Assert.True(grid.IsModified);
        await refreshed;
        await chain.RefreshAsync();

        Assert.Equal([ChainStatus.Done, ChainStatus.Open], Statuses(chain)[..2]);
        Assert.True(chain.Steps[1].IsNext);
        Assert.Equal(texts.ChainUnsavedTabs("db/x_tables/a.tsv"), chain.Steps[1].ToolTip);

        chain.Steps[1].Command.Execute(null);
        await WaitUntilAsync(() => !grid.IsModified);
        await chain.RefreshAsync();

        Assert.Contains("Edited in the grid", File.ReadAllText(setup.Setup.ProjectFile(ProjectFileA)));
        Assert.Equal(ChainStatus.Done, chain.Steps[1].Status);
    }, TimeoutSeconds);

    [Fact] public void After_build_and_install_everything_is_done_and_the_tooltips_say_so() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);

        await setup.Commands.BuildAsync(setup.Id, install: true);
        await chain.RefreshAsync();

        Assert.True(chain.AllDone);
        Assert.True(chain.State!.AllDone);
        Assert.All(chain.Steps, step => Assert.Equal(ChainStatus.Done, step.Status));
        Assert.All(chain.Steps, step => Assert.Equal(texts.ChainAllDone, step.ToolTip));
        Assert.All(chain.Steps, step => Assert.False(step.IsNext));
    }, TimeoutSeconds);

    [Fact] public void A_newer_source_file_makes_build_stale_and_install_asks_before_installing() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        await setup.Commands.BuildAsync(setup.Id, install: true);
        File.SetLastWriteTimeUtc(setup.Setup.ProjectFile(ProjectFileA), File.GetLastWriteTimeUtc(setup.BuiltPack).AddMinutes(1));

        await chain.RefreshAsync();

        Assert.Equal([ChainStatus.Done, ChainStatus.Done, ChainStatus.Stale, ChainStatus.Done], Statuses(chain));
        Assert.Equal(texts.ChainStepText(ChainStep.Build, ChainStatus.Stale), chain.Steps[2].Text);
        Assert.Equal(texts.ChainSourceNewer(ProjectFileA), chain.Steps[2].ToolTip);

        // Cancel: asked once, nothing ran.
        var runs = setup.Setup.Runner.Titles.Count;
        Assert.True(chain.Steps[3].IsEnabled);
        chain.Steps[3].Command.Execute(null);
        await WaitUntilAsync(() => setup.Dialogs.InstallOlderAsks.Count == 1);
        await chain.RefreshAsync();
        Assert.Equal("flo.pack", Assert.Single(setup.Dialogs.InstallOlderAsks));
        Assert.Equal(runs, setup.Setup.Runner.Titles.Count);

        setup.Dialogs.InstallOlderAnswers.Enqueue(true);
        chain.Steps[3].Command.Execute(null);
        await WaitUntilAsync(() => setup.Setup.Runner.Titles.Contains(texts.OperationInstall("Flo")));
        await chain.RefreshAsync();
        Assert.Equal(2, setup.Dialogs.InstallOlderAsks.Count);
    }, TimeoutSeconds);

    [Fact] public void A_rebuilt_pack_makes_install_stale_with_both_fingerprints_in_the_tooltip() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        await setup.Commands.BuildAsync(setup.Id, install: true);
        var installedFrom = setup.Setup.Main.Projects.Active!.InstalledFrom!;
        File.SetLastWriteTimeUtc(setup.BuiltPack, installedFrom.LastWriteTimeUtc.AddMinutes(1));
        var built = new FileInfo(setup.BuiltPack);

        await chain.RefreshAsync();

        Assert.Equal([ChainStatus.Done, ChainStatus.Done, ChainStatus.Done, ChainStatus.Stale], Statuses(chain));
        Assert.True(chain.Steps[3].IsNext);
        Assert.Equal(texts.ChainStepText(ChainStep.Install, ChainStatus.Stale), chain.Steps[3].Text);
        Assert.Equal(texts.ChainBuildChanged(Fingerprint(texts, new InstalledPack("flo.pack", built.Length, built.LastWriteTimeUtc)), Fingerprint(texts, installedFrom)),
            chain.Steps[3].ToolTip);
        Assert.Equal(texts.ChainStepText(ChainStep.Build, ChainStatus.Done), chain.Steps[2].ToolTip);
    }, TimeoutSeconds);

    [Fact] public void After_a_pack_rename_and_a_build_install_is_older_and_the_click_replaces_the_old_pack() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        var projects = setup.Setup.Main.Projects;
        var oldPack = Path.Combine(setup.Setup.Game.DataPath, "flo.pack");
        var newPack = Path.Combine(setup.Setup.Game.DataPath, "renamed.pack");
        await setup.Commands.BuildAsync(setup.Id, install: true);
        Assert.True(File.Exists(oldPack));
        var installedFrom = projects.Active!.InstalledFrom!;

        // The pack is renamed in the project file and built, not installed: the data folder still holds flo.pack, as the record says.
        Assert.Equal(ProjectProblem.None, ProjectFile.Save(projects.Active.Folder, projects.Active.Project! with { PackName = "renamed.pack" }).Problem);
        projects.Reload();
        Assert.True((await projects.BuildAsync(setup.Id, install: false))!.Built);
        var built = new FileInfo(Path.Combine(projects.Active!.Folder, "build", "renamed.pack"));

        await chain.RefreshAsync();

        Assert.Equal([ChainStatus.Done, ChainStatus.Done, ChainStatus.Done, ChainStatus.Stale], Statuses(chain));
        Assert.Equal(ChainReason.BuildChanged, chain.State![ChainStep.Install].Reason);
        Assert.Equal(texts.ChainBuildChanged(Fingerprint(texts, new InstalledPack("renamed.pack", built.Length, built.LastWriteTimeUtc)), Fingerprint(texts, installedFrom)),
            chain.Steps[3].ToolTip);

        // Build is done, so the click installs without asking: the new pack comes in, the old one goes.
        chain.Steps[3].Command.Execute(null);
        await WaitUntilAsync(() => File.Exists(newPack) && !File.Exists(oldPack) && projects.Active?.Installed?.FileName == "renamed.pack");
        await chain.RefreshAsync();

        Assert.Empty(setup.Dialogs.InstallOlderAsks);
        Assert.True(chain.AllDone);
    }, TimeoutSeconds);

    [Fact] public void A_failure_of_the_chain_save_is_logged_and_shown_like_one_of_save_all() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        await setup.Setup.Main.Main.OpenProjectFileAsync(setup.Id, ProjectFileA);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.Setup.Tabs.SelectedTab);
        grid.Rows[0][1] = "Edited in the grid";
        await chain.RefreshAsync();
        Assert.Equal(ChainStatus.Open, chain.Steps[1].Status);
        var log = setup.Setup.Game.Log;
        var errors = log.Errors.Count;
        setup.Setup.Runner.BeforeRun = _ => throw new InvalidOperationException("the runner broke");

        await chain.RunAsync(ChainStep.Save);                                   // does not throw: the guard of "Save all" caught it

        setup.Setup.Runner.BeforeRun = null;
        Assert.Equal(errors + 1, log.Errors.Count);
        Assert.Equal((texts.ActionFailedTitle, texts.ActionFailedMessage("the runner broke")), setup.Setup.Main.EditDialogs!.Messages[^1]);
        Assert.True(grid.IsModified);
    }, TimeoutSeconds);

    [Fact] public void A_version_1_record_shows_install_unknown_with_the_hint() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var texts = setup.Texts;
        await setup.Commands.BuildAsync(setup.Id, install: true);

        // The list as a version 1 file wrote it: the record of the installed pack without the fingerprint of the built one.
        var listFile = new ProjectListStore(setup.Setup.Game.Paths.RoamingRoot, TestGame.Profile.Id).FilePath;
        var json = JsonNode.Parse(File.ReadAllText(listFile))!.AsObject();
        json["schemaVersion"] = 1;
        foreach (var project in json["projects"]!.AsArray())
        {
            project!.AsObject().Remove("installedFrom");
        }

        File.WriteAllText(listFile, json.ToJsonString());
        var projects = setup.Setup.Game.NewProjects(setup.Setup.Workspace);
        Assert.NotNull(projects.Active!.Installed);
        Assert.Null(projects.Active.InstalledFrom);
        var chain = NewChain(setup.Setup, projects, new ProjectsViewModel(projects, new FakeProjectDialogs(), texts));

        await chain.RefreshAsync();

        Assert.Equal([ChainStatus.Done, ChainStatus.Done, ChainStatus.Done, ChainStatus.Unknown], Statuses(chain));
        Assert.Equal(ChainReason.InstalledFromUnknown, chain.State![ChainStep.Install].Reason);
        Assert.Equal(texts.ChainStepText(ChainStep.Install, ChainStatus.Unknown), chain.Steps[3].Text);
        Assert.Equal(texts.ChainInstalledFromUnknown, chain.Steps[3].ToolTip);
        Assert.True(chain.Steps[3].IsNext);
    }, TimeoutSeconds);

    [Fact] public void While_an_operation_runs_build_and_install_are_disabled_with_the_reason() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        await chain.RefreshAsync();
        Assert.True(chain.Steps[2].IsEnabled);

        // A refresh of the packs ends while another run is still active: the workspace (and with it OperationStateChanged) reports it, and the
        // steps follow at once, before the chain has read the disk again.
        var runner = setup.Setup.Runner;
        runner.BeforeRun = _ => runner.IsRunning = true;
        bool? enabledWhenReported = null;
        setup.Setup.Workspace.Changed += (_, _) => enabledWhenReported ??= chain.Steps[2].IsEnabled;
        await setup.Setup.Workspace.RefreshAsync();
        runner.BeforeRun = null;
        Assert.False(enabledWhenReported);

        await chain.RefreshAsync();

        Assert.Equal([true, true, false, false], chain.Steps.Select(step => step.IsEnabled));
        Assert.False(chain.Steps[2].Command.CanExecute(null));
        Assert.False(chain.Steps[3].Command.CanExecute(null));
        Assert.Equal(texts.ChainNoBuiltPack("flo.pack") + Environment.NewLine + texts.ProjectBusy, chain.Steps[2].ToolTip);
        Assert.Equal(texts.ChainNotInstalled + Environment.NewLine + texts.ProjectBusy, chain.Steps[3].ToolTip);

        // The end of the run enables them again with the next refresh.
        setup.Setup.Runner.IsRunning = false;
        await chain.RefreshAsync();
        Assert.True(chain.Steps[2].Command.CanExecute(null));
        Assert.Equal(texts.ChainNoBuiltPack("flo.pack"), chain.Steps[2].ToolTip);
    }, TimeoutSeconds);

    [Fact] public void A_read_that_exceeds_the_limit_shows_unknown_and_logs() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var (chain, texts) = (setup.Chain, setup.Texts);
        await setup.Commands.BuildAsync(setup.Id, install: true);
        var log = setup.Setup.Game.Log;
        var warnings = log.Warnings.Count;
        chain.TimeoutOverride = TimeSpan.Zero;

        await chain.RefreshAsync();

        foreach (var step in new[] { ChainStep.Build, ChainStep.Install })
        {
            Assert.Equal((ChainStatus.Unknown, ChainReason.TimedOut), (chain.State![step].Status, chain.State[step].Reason));
            Assert.Equal(texts.ChainTimedOut(BuildChainViewModel.TimeoutSeconds), chain.Steps[(int)step].ToolTip);
        }

        Assert.Equal(warnings + 1, log.Warnings.Count);
        Assert.Contains("\"Flo\"", log.Warnings[^1]);
    }, TimeoutSeconds);
}
