using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Operations;
using TotalWarModTool.Projects;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class LaunchControllerTests
{
    private static readonly GameProfile LaunchGame =
        TestGame.Profile with { Launch = new LaunchProfile("game.exe", ";", "script/enable_console_logging", ["movies/a.ca_vp8"]) };

    private sealed record Setup(TestGame Game, WorkspaceController Workspace, ProjectsController Projects, PlaysetsController Playsets,
        FakeProcessRunner Process, LaunchController Launch) : IDisposable
    {
        public void Dispose() => Game.Dispose();

        public AppTexts Texts => Game.Texts;

        public string UsedMods => Path.Combine(Game.InstallPath, GameLauncher.ModListFileName);

        public string LaunchFolder => Game.Paths.LaunchDirectory;

        // Creates a playset with the entries (in this order) and selects it.
        public Playset Select(params PlaysetEntry[] entries)
        {
            var set = Playsets.Create();
            foreach (var entry in entries)
            {
                Playsets.SetEntryActive(set.Id, entry, true);
            }

            Playsets.Select(set.Id);
            return Playsets.Selected!;
        }
    }

    // A loaded TestGame with the launch profile, an empty game.exe and complete table versions; before runs ahead of the load (packs for the catalog).
    private static async Task<Setup> CreateAsync(Action<TestGame>? before = null, GameProfile? profile = null)
    {
        var game = new TestGame();
        File.WriteAllBytes(Path.Combine(game.InstallPath, "game.exe"), []);
        game.EnsureTableVersions();
        before?.Invoke(game);
        var workspace = game.NewController(profile: profile ?? LaunchGame);
        await workspace.LoadAsync();
        var projects = game.NewProjects(workspace);
        var playsets = NewPlaysets(game, projects, profile ?? LaunchGame);
        var process = new FakeProcessRunner { Running = { "steam" }, NextStart = new(true, null, null) };
        var launch = NewLaunch(game, workspace, projects, playsets, process);
        return new Setup(game, workspace, projects, playsets, process, launch);
    }

    private static PlaysetsController NewPlaysets(TestGame game, ProjectsController? projects, GameProfile profile)
    {
        var store = new PlaysetStore(game.Paths.RoamingRoot, profile.Id);
        return new PlaysetsController(store, store.Load(), game.GameSettings, projects, game.Log);
    }

    private static LaunchController NewLaunch(TestGame game, WorkspaceController workspace, ProjectsController? projects, PlaysetsController playsets,
        FakeProcessRunner process) =>
        new(workspace, projects, playsets, game.Settings, game.Runner, process, game.Paths.LaunchDirectory, game.Log, game.Texts, TimeProvider.System);

    [Fact] public async Task Disabled_reasons_come_in_the_order_game_profile_playset_busy()
    {
        using (var lost = new TestGame())
        {
            lost.GameSettings.InstallPath = lost.Root.File("nowhere");
            var workspace = lost.NewController(profile: LaunchGame);
            var launch = NewLaunch(lost, workspace, null, NewPlaysets(lost, null, LaunchGame), new FakeProcessRunner());
            Assert.Equal(lost.Texts.LaunchNoGame, launch.DisabledReason);
        }

        using (var plain = await CreateAsync(profile: TestGame.Profile))
        {
            plain.Select();
            Assert.Equal(plain.Texts.LaunchNoLaunchProfile, plain.Launch.DisabledReason);
        }

        using var s = await CreateAsync();
        var changes = 0; s.Launch.Changed += (_, _) => changes++;
        Assert.Equal(s.Texts.LaunchNoPlaysetSelected, s.Launch.DisabledReason);

        s.Select();
        Assert.True(changes > 0);
        s.Game.Runner.IsRunning = true;
        Assert.Equal(s.Texts.ProjectBusy, s.Launch.DisabledReason);
        var refused = await s.Launch.StartAsync();
        Assert.Equal((false, s.Texts.ProjectBusy), (refused!.Started, refused.Message));

        s.Game.Runner.IsRunning = false;
        Assert.Null(s.Launch.DisabledReason);
        Assert.Empty(s.Game.Runner.Titles);
    }

    [Fact] public async Task Start_builds_installs_writes_the_list_and_starts_the_exe()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        s.Select(PlaysetEntry.Pack("m2.pack", null), PlaysetEntry.Project(flo.Id));
        var runner = s.Process;
        var game = s.Game;

        var report = await s.Launch.StartAsync();

        Assert.True(report!.Started);
        Assert.Equal(s.Texts.LaunchStarted("Playset 1"), report.Message);
        Assert.Null(report.Warning);
        Assert.Null(report.FailedBuild);
        var call = runner.Calls.Single();
        Assert.Equal(("used_mods.txt;", game.InstallPath), (call.Argument, call.WorkingDirectory));
        Assert.Equal(Path.Combine(game.InstallPath, "game.exe"), call.ExecutablePath);
        Assert.Equal("mod \"m2.pack\";\nmod \"flo.pack\";\n", File.ReadAllText(Path.Combine(game.InstallPath, "used_mods.txt")));
        Assert.True(File.Exists(Path.Combine(game.DataPath, "flo.pack")));
        Assert.NotNull(s.Projects.Projects[0].Installed);
        Assert.Equal([s.Texts.OperationStartGame("Playset 1")], game.Runner.Titles);
        Assert.Equal([new OperationProgress(1, 1, "Flo")], game.Runner.Reports);   // the build step's own reports do not replace "1 / 1: Flo"
    }

    [Fact] public async Task Options_write_the_start_pack_and_append_it_to_the_list()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        s.Select(PlaysetEntry.Pack("m2.pack", null));
        var startPack = Path.Combine(s.LaunchFolder, LaunchPlanner.StartPackFileName);

        s.Game.Settings.ScriptLogging = true;
        Assert.True((await s.Launch.StartAsync())!.Started);

        Assert.True(File.Exists(startPack));
        // UsedModsFile.Format writes all working directories first, then all mods: the launch folder is the last directory, the start pack the last mod.
        Assert.Equal($"add_working_directory \"{s.LaunchFolder}\";\nmod \"m2.pack\";\nmod \"{LaunchPlanner.StartPackFileName}\";\n", File.ReadAllText(s.UsedMods));

        s.Game.Settings.ScriptLogging = false;
        Assert.True((await s.Launch.StartAsync())!.Started);

        Assert.False(File.Exists(startPack));
        Assert.Equal("mod \"m2.pack\";\n", File.ReadAllText(s.UsedMods));
        Assert.Equal(2, s.Process.Calls.Count);
    }

    [Fact] public async Task Steam_not_running_and_game_running_stop_before_the_operation()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        s.Select(PlaysetEntry.Pack("m2.pack", null));

        s.Process.Running.Clear();
        var report = await s.Launch.StartAsync();
        Assert.Equal((false, s.Texts.LaunchSteamNotRunning), (report!.Started, report.Message));
        Assert.Empty(s.Game.Runner.Titles);
        Assert.False(File.Exists(s.UsedMods));

        s.Process.Running.Add("steam");
        s.Process.Running.Add("game");
        report = await s.Launch.StartAsync();
        Assert.Equal((false, s.Texts.LaunchGameRunning), (report!.Started, report.Message));
        Assert.Empty(s.Game.Runner.Titles);
        Assert.False(File.Exists(s.UsedMods));
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task Missing_entries_stop_in_the_plan_and_name_them()
    {
        using var s = await CreateAsync();
        var broken = s.Game.NewProject(s.Projects, "Broken");
        Directory.Delete(broken.Folder, recursive: true);
        s.Projects.Reload();
        var lost = Guid.NewGuid();   // a project that is no longer in the list
        s.Select(PlaysetEntry.Pack("gone.pack", "9"), PlaysetEntry.Project(broken.Id), PlaysetEntry.Project(lost));
        // The broken project stays in the list and is named there by its folder, since its project file cannot be loaded.
        var brokenName = s.Projects.Projects.Single(p => p.Id == broken.Id).DisplayName;
        Assert.Equal("broken", brokenName);

        var report = await s.Launch.StartAsync();

        Assert.False(report!.Started);
        Assert.StartsWith(s.Texts.LaunchMissingEntries(3), report.Message);
        Assert.Contains("gone.pack", report.Message);
        Assert.Contains(s.Texts.LaunchEntryProblemText(LaunchEntryProblem.PackMissing, "gone.pack"), report.Message);
        Assert.Contains(s.Texts.LaunchEntryProblemText(LaunchEntryProblem.ProjectMissing, brokenName), report.Message);
        Assert.DoesNotContain(broken.Id.ToString(), report.Message);
        Assert.Contains(s.Texts.LaunchEntryProblemText(LaunchEntryProblem.ProjectMissing, lost.ToString()), report.Message);
        Assert.Empty(s.Game.Runner.Titles);
        Assert.False(File.Exists(s.UsedMods));
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task A_failing_second_build_keeps_the_first_installed_and_starts_nothing()
    {
        using var s = await CreateAsync();
        var a = s.Game.NewProject(s.Projects, "A", (@"text\x.txt", "hello"));
        var b = s.Game.NewProject(s.Projects, "B");
        Directory.Delete(Path.Combine(b.Folder, ProjectFile.PackFolder), recursive: true);
        s.Select(PlaysetEntry.Project(a.Id), PlaysetEntry.Project(b.Id));
        var game = s.Game;
        var runner = s.Process;

        var report = await s.Launch.StartAsync();

        Assert.Equal((false, true), (report!.Started, report.Message!.StartsWith(s.Texts.LaunchBuildFailed("B"))));
        Assert.NotNull(report.FailedBuild);
        Assert.NotEmpty(report.FailedBuild!.Problems);
        Assert.True(File.Exists(Path.Combine(game.DataPath, "a.pack")));
        Assert.NotNull(s.Projects.Projects[0].Installed);
        Assert.False(File.Exists(Path.Combine(game.InstallPath, "used_mods.txt")));
        Assert.Empty(runner.Calls);
    }

    [Fact] public async Task Unsaved_tabs_ask_first_and_a_no_stops_everything()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        s.Select(PlaysetEntry.Pack("m2.pack", null), PlaysetEntry.Project(flo.Id));
        var asked = new List<IReadOnlyList<Guid>>();
        s.Launch.ConfirmSaveBefore = ids =>
        {
            asked.Add(ids);
            return Task.FromResult(false);
        };

        Assert.Null(await s.Launch.StartAsync());

        Assert.Equal([flo.Id], Assert.Single(asked));
        Assert.Empty(s.Game.Runner.Titles);
        Assert.False(File.Exists(Path.Combine(s.Game.DataPath, "flo.pack")));
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task An_early_exit_reports_the_code_and_leaves_the_list()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        s.Select(PlaysetEntry.Pack("m2.pack", null));
        s.Process.NextStart = new(false, 1, null);

        var report = await s.Launch.StartAsync();

        Assert.False(report!.Started);
        Assert.Equal(s.Texts.LaunchOutcomeText(LaunchOutcome.ExitedEarly, "1"), report.Message);
        Assert.True(File.Exists(s.UsedMods));
    }

    [Fact] public async Task Cancel_during_the_build_keeps_installed_projects_and_reports_cancelled()
    {
        using var s = await CreateAsync();
        var a = s.Game.NewProject(s.Projects, "A", (@"text\x.txt", "hello"));
        var b = s.Game.NewProject(s.Projects, "B", (@"text\y.txt", "world"));
        s.Select(PlaysetEntry.Project(a.Id), PlaysetEntry.Project(b.Id));
        s.Game.Runner.OnReport = (p, cancel) =>
        {
            if (p.Item == "B")
            {
                cancel();
            }
        };

        var report = await s.Launch.StartAsync();

        Assert.Equal((false, s.Texts.LaunchCancelled), (report!.Started, report.Message));
        Assert.True(File.Exists(Path.Combine(s.Game.DataPath, "a.pack")));
        Assert.NotNull(s.Projects.Projects[0].Installed);
        Assert.Null(s.Projects.Projects[1].Installed);
        Assert.False(File.Exists(s.UsedMods));
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task A_locked_used_mods_falls_back_to_my_mods_with_a_note()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        s.Select(PlaysetEntry.Pack("m2.pack", null));
        File.WriteAllText(s.UsedMods, "old");

        LaunchOutcomeReport? report;
        using (new FileStream(s.UsedMods, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            report = await s.Launch.StartAsync();
        }

        Assert.True(report!.Started);
        Assert.Equal("my_mods.txt;", s.Process.Calls.Single().Argument);
        Assert.Contains(s.Texts.LaunchFallbackModList, report.Message);
        Assert.StartsWith(s.Texts.LaunchStarted("Playset 1"), report.Message);
        Assert.Equal("mod \"m2.pack\";\n", File.ReadAllText(Path.Combine(s.Game.InstallPath, GameLauncher.FallbackModListFileName)));
    }

    [Fact] public async Task A_start_pack_that_cannot_be_written_stops_before_the_list_and_the_game()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        s.Select(PlaysetEntry.Pack("m2.pack", null));
        s.Game.Settings.ScriptLogging = true;
        // A folder in the place of the start pack: the replace of the written temp file fails.
        Directory.CreateDirectory(Path.Combine(s.LaunchFolder, LaunchPlanner.StartPackFileName));

        var report = await s.Launch.StartAsync();

        Assert.False(report!.Started);
        Assert.StartsWith(s.Texts.LaunchStartPackFailed, report.Message);
        Assert.Equal([s.Texts.OperationStartGame("Playset 1")], s.Game.Runner.Titles);
        Assert.False(File.Exists(s.UsedMods));
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task A_reason_against_building_refuses_a_playset_with_a_project_but_not_one_with_packs_only()
    {
        // A vanilla pack whose table cannot be read: the table versions are incomplete, so no project can be built.
        using var s = await CreateAsync(g =>
        {
            g.AddBrokenVanillaPack("data.pack");
            g.AddPack("m2.pack");
        });
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        Assert.Equal(s.Texts.TableVersionsIncomplete, s.Projects.BuildDisabledReason);
        s.Select(PlaysetEntry.Pack("m2.pack", null), PlaysetEntry.Project(flo.Id));

        var refused = await s.Launch.StartAsync();

        Assert.Equal((false, s.Texts.TableVersionsIncomplete), (refused!.Started, refused.Message));
        Assert.Empty(s.Game.Runner.Titles);
        Assert.False(File.Exists(s.UsedMods));
        Assert.Empty(s.Process.Calls);

        s.Select(PlaysetEntry.Pack("m2.pack", null));
        var started = await s.Launch.StartAsync();

        Assert.True(started!.Started);
        Assert.Equal("mod \"m2.pack\";\n", File.ReadAllText(s.UsedMods));
        Assert.Single(s.Process.Calls);
    }

    [Fact] public async Task A_missing_executable_names_its_path_and_writes_no_list()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        s.Select(PlaysetEntry.Pack("m2.pack", null));
        var executable = Path.Combine(s.Game.InstallPath, "game.exe");
        File.Delete(executable);

        var report = await s.Launch.StartAsync();

        Assert.False(report!.Started);
        Assert.Equal(s.Texts.LaunchOutcomeText(LaunchOutcome.ExecutableMissing, executable), report.Message);
        Assert.False(File.Exists(s.UsedMods));
        Assert.Empty(s.Process.Calls);
    }

    // Answers every check before the start with the result and records what it was asked about.
    private static List<(Playset Playset, PackCatalogResult Catalog)> AnswerCheck(Setup setup, StartCheckResult result)
    {
        var asked = new List<(Playset, PackCatalogResult)>();
        setup.Launch.CheckBefore = (playset, catalog) =>
        {
            asked.Add((playset, catalog));
            return Task.FromResult(result);
        };
        return asked;
    }

    [Fact] public async Task The_check_comes_after_every_reason_against_the_start()
    {
        using var s = await CreateAsync();
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        var asked = AnswerCheck(s, new StartCheckResult(StartCheckDecision.Start));

        s.Select(PlaysetEntry.Pack("gone.pack", null), PlaysetEntry.Project(flo.Id));
        Assert.StartsWith(s.Texts.LaunchMissingEntries(1), (await s.Launch.StartAsync())!.Message);

        var playset = s.Select(PlaysetEntry.Project(flo.Id));
        s.Process.Running.Add("game");
        Assert.Equal(s.Texts.LaunchGameRunning, (await s.Launch.StartAsync())!.Message);
        Assert.Empty(asked);

        s.Process.Running.Remove("game");
        Assert.True((await s.Launch.StartAsync())!.Started);
        Assert.Equal([(playset, s.Workspace.Catalog!)], asked);
    }

    [Fact] public async Task A_playset_without_projects_is_not_checked()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        s.Select(PlaysetEntry.Pack("m2.pack", null));
        var asked = AnswerCheck(s, new StartCheckResult(StartCheckDecision.Stop));

        Assert.True((await s.Launch.StartAsync())!.Started);

        Assert.Empty(asked);
    }

    [Fact] public async Task Stop_ends_without_a_report()
    {
        using var s = await CreateAsync();
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        s.Select(PlaysetEntry.Project(flo.Id));
        var asked = AnswerCheck(s, new StartCheckResult(StartCheckDecision.Stop));

        Assert.Null(await s.Launch.StartAsync());

        Assert.Single(asked);
        Assert.Empty(s.Game.Runner.Titles);
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task Cancelled_ends_like_a_cancelled_start()
    {
        using var s = await CreateAsync();
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        s.Select(PlaysetEntry.Project(flo.Id));
        AnswerCheck(s, new StartCheckResult(StartCheckDecision.Cancelled));

        Assert.Equal(new LaunchOutcomeReport(false, s.Texts.LaunchCancelled, null, null), await s.Launch.StartAsync());

        Assert.Empty(s.Game.Runner.Titles);
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task A_note_is_the_last_line_of_the_start_message()
    {
        using var s = await CreateAsync();
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        s.Select(PlaysetEntry.Project(flo.Id));
        AnswerCheck(s, new StartCheckResult(StartCheckDecision.Start, "a note"));

        Assert.Equal(s.Texts.LaunchStarted("Playset 1") + "\na note", (await s.Launch.StartAsync())!.Message);

        // Also after the line about the locked mod list.
        using (new FileStream(s.UsedMods, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(string.Join("\n", s.Texts.LaunchStarted("Playset 1"), s.Texts.LaunchFallbackModList, "a note"),
                (await s.Launch.StartAsync())!.Message);
        }
    }

    [Fact] public async Task A_start_that_became_busy_during_the_check_is_refused()
    {
        using var s = await CreateAsync();
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        s.Select(PlaysetEntry.Project(flo.Id));
        s.Launch.CheckBefore = (_, _) =>
        {
            s.Game.Runner.IsRunning = true;
            return Task.FromResult(new StartCheckResult(StartCheckDecision.Start));
        };

        Assert.Equal(new LaunchOutcomeReport(false, s.Texts.ProjectBusy, null, null), await s.Launch.StartAsync());

        Assert.Empty(s.Game.Runner.Titles);
        Assert.False(File.Exists(Path.Combine(flo.Folder, ProjectFile.BuildFolder, "flo.pack")));
        Assert.False(File.Exists(Path.Combine(s.Game.DataPath, "flo.pack")));
        Assert.False(File.Exists(s.UsedMods));
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task A_game_started_during_the_check_is_noticed_without_a_question()
    {
        using var s = await CreateAsync();
        var flo = s.Game.NewProject(s.Projects, "Flo", (@"text\x.txt", "hello"));
        s.Select(PlaysetEntry.Project(flo.Id));
        s.Launch.CheckBefore = (_, _) =>
        {
            s.Process.Running.Add("game");
            return Task.FromResult(new StartCheckResult(StartCheckDecision.Start));
        };

        Assert.Equal(new LaunchOutcomeReport(false, s.Texts.LaunchGameRunning, null, null), await s.Launch.StartAsync());

        Assert.Empty(s.Game.Runner.Titles);
        Assert.Empty(s.Process.Calls);
    }
}
