using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using TotalWarModTool.App.Shell;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Projects;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class LaunchViewModelTests
{
    internal static readonly GameProfile LaunchGame =
        TestGame.Profile with { Launch = new LaunchProfile("game.exe", ";", "script/enable_console_logging", ["movies/a.ca_vp8"]) };

    private sealed record Setup(TestGame Game, ProjectsController Projects, PlaysetsController Playsets, LaunchController Controller,
        FakeProcessRunner Process, FakeProjectDialogs Dialogs, LaunchViewModel Vm, List<string> Opened) : IDisposable
    {
        public void Dispose() => Game.Dispose();

        public AppTexts Texts => Game.Texts;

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

    /// <summary>
    /// The launch view model over <paramref name="workspace"/>, with the playsets of the game and a launch controller over the fake runner of
    /// the game; the build report is a fixed one. The window and main view model tests use it too.
    /// </summary>
    internal static (PlaysetsController Playsets, LaunchController Controller, LaunchViewModel Launch) NewLaunchViewModel(TestGame game,
        WorkspaceController workspace, ProjectsController? projects, FakeProjectDialogs dialogs, FakeProcessRunner? process = null, Action? openPlaysets = null)
    {
        var store = new PlaysetStore(game.Paths.RoamingRoot, TestGame.Profile.Id);
        var playsets = new PlaysetsController(store, store.Load(), game.GameSettings, projects, game.Log);
        var controller = new LaunchController(workspace, projects, playsets, game.Settings, game.Runner, process ?? new FakeProcessRunner(),
            game.Paths.LaunchDirectory, game.Log, game.Texts, TimeProvider.System);
        var launch = new LaunchViewModel(controller, playsets, game.Settings, dialogs, openPlaysets ?? (() => { }), _ => new Report("b", "s", []), game.Texts);
        return (playsets, controller, launch);
    }

    // The game with the launch profile, an empty game.exe and complete table versions, not loaded (enough for texts, options and the menu).
    private static Setup Create()
    {
        var game = NewGame(null);
        return Wire(game, game.NewController(profile: LaunchGame));
    }

    // As Create, loaded: the game is found, so the start can run.
    private static async Task<Setup> CreateAsync(Action<TestGame>? before = null)
    {
        var game = NewGame(before);
        var workspace = game.NewController(profile: LaunchGame);
        await workspace.LoadAsync();
        return Wire(game, workspace);
    }

    private static TestGame NewGame(Action<TestGame>? before)
    {
        var game = new TestGame();
        File.WriteAllBytes(Path.Combine(game.InstallPath, "game.exe"), []);
        game.EnsureTableVersions();
        before?.Invoke(game);
        return game;
    }

    private static Setup Wire(TestGame game, WorkspaceController workspace)
    {
        var projects = game.NewProjects(workspace);
        var dialogs = new FakeProjectDialogs();
        var process = new FakeProcessRunner { Running = { "steam" }, NextStart = new(true, null, null) };
        var opened = new List<string>();
        var (playsets, controller, vm) = NewLaunchViewModel(game, workspace, projects, dialogs, process, () => opened.Add("playsets"));
        return new Setup(game, projects, playsets, controller, process, dialogs, vm, opened);
    }

    private static List<string?> Changes(INotifyPropertyChanged source)
    {
        var changed = new List<string?>();
        source.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        return changed;
    }

    [Fact] public void Label_and_tooltip_follow_the_selection()
    {
        using var s = Create();
        var (vm, texts, playsets, game) = (s.Vm, s.Texts, s.Playsets, s.Game);
        Assert.Equal(texts.LaunchNoPlayset, vm.PlaysetLabelText);
        Assert.Contains(texts.LaunchNoPlayset, vm.ToolTip);
        var changed = Changes(vm);

        var set = playsets.Create(); vm.SelectedPlaysetId = set.Id;

        Assert.Equal((texts.LaunchPlaysetLabel("Playset 1"), set.Id), (vm.PlaysetLabelText, game.GameSettings.SelectedPlaysetId));
        Assert.Equal(set.Id, vm.SelectedPlaysetId);
        Assert.Same(playsets.Playsets, vm.Playsets);
        Assert.StartsWith(texts.TileStartGameTip + "\n" + texts.LaunchPlaysetLabel("Playset 1"), vm.ToolTip);
        Assert.Contains(texts.LaunchPlaysetLabel("Playset 1"), vm.ToolTip);
        foreach (var name in new[] { nameof(LaunchViewModel.StartDisabledReason), nameof(LaunchViewModel.ToolTip), nameof(LaunchViewModel.PlaysetLabelText),
            nameof(LaunchViewModel.Playsets), nameof(LaunchViewModel.SelectedPlaysetId) })
        {
            Assert.Contains(name, changed);
        }

        // An unknown id selects none.
        vm.SelectedPlaysetId = Guid.NewGuid();
        Assert.Equal((texts.LaunchNoPlayset, (Guid?)null), (vm.PlaysetLabelText, vm.SelectedPlaysetId));
    }

    [Fact] public async Task Start_is_disabled_without_a_playset_and_the_tooltip_says_why()
    {
        using var s = await CreateAsync();
        var (vm, texts) = (s.Vm, s.Texts);
        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.Equal(texts.LaunchNoPlaysetSelected, vm.StartDisabledReason);
        Assert.EndsWith("\n" + texts.LaunchNoPlaysetSelected, vm.ToolTip);
        var raised = 0; vm.StartCommand.CanExecuteChanged += (_, _) => raised++;

        s.Select();

        Assert.True(raised > 0);
        Assert.True(vm.StartCommand.CanExecute(null));
        Assert.Null(vm.StartDisabledReason);
        Assert.Equal(texts.TileStartGameTip + "\n" + texts.LaunchPlaysetLabel("Playset 1"), vm.ToolTip);
    }

    [Fact] public void Options_pass_through_to_the_settings_and_back()
    {
        using var s = Create();
        var (vm, settings) = (s.Vm, s.Game.Settings);
        Assert.Equal((false, false), (vm.ScriptLogging, vm.SkipIntroMovies));
        var changed = Changes(vm);

        vm.ScriptLogging = true;
        vm.SkipIntroMovies = true;
        Assert.Equal((true, true), (settings.ScriptLogging, settings.SkipIntroMovies));

        settings.ScriptLogging = false;
        settings.SkipIntroMovies = false;
        Assert.Equal((false, false), (vm.ScriptLogging, vm.SkipIntroMovies));
        Assert.Equal(2, changed.Count(name => name == nameof(LaunchViewModel.ScriptLogging)));
        Assert.Equal(2, changed.Count(name => name == nameof(LaunchViewModel.SkipIntroMovies)));
    }

    [Fact] public async Task A_started_game_sets_the_status_and_a_failure_shows_a_message()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        var (vm, texts) = (s.Vm, s.Texts);
        s.Select(PlaysetEntry.Pack("m2.pack", null));

        await vm.StartAsync();
        Assert.Equal(texts.LaunchStarted("Playset 1"), vm.StatusMessage);
        Assert.Empty(s.Dialogs.Messages);

        s.Process.NextStart = new(false, 1, null);
        await vm.StartAsync();
        Assert.Null(vm.StatusMessage);
        Assert.Equal([(texts.LaunchMessageTitle, texts.LaunchOutcomeText(LaunchOutcome.ExitedEarly, "1"))], s.Dialogs.Messages);
        Assert.Empty(s.Dialogs.Reports);
    }

    [Fact] public async Task A_second_start_while_one_runs_does_nothing()
    {
        using var s = await CreateAsync(g => g.AddPack("m2.pack"));
        s.Select(PlaysetEntry.Pack("m2.pack", null));
        var answer = new TaskCompletionSource<bool>();
        var asked = 0;
        s.Controller.ConfirmSaveBefore = _ =>
        {
            asked++;
            return answer.Task;
        };

        var first = s.Vm.StartAsync();
        var second = s.Vm.StartAsync();
        Assert.True(second.IsCompleted);
        Assert.Equal(1, asked);

        answer.SetResult(false);
        await first;
        Assert.Null(s.Vm.StatusMessage);
        Assert.Empty(s.Dialogs.Messages);
        Assert.Empty(s.Process.Calls);
    }

    [Fact] public async Task A_failed_build_with_problems_opens_the_report()
    {
        using var s = await CreateAsync();
        var broken = s.Game.NewProject(s.Projects, "B");
        Directory.Delete(Path.Combine(broken.Folder, ProjectFile.PackFolder), recursive: true);
        s.Select(PlaysetEntry.Project(broken.Id));

        await s.Vm.StartAsync();

        Assert.Equal("b", Assert.Single(s.Dialogs.Reports).Title);
        Assert.Empty(s.Dialogs.Messages);
        Assert.Null(s.Vm.StatusMessage);
    }

    [Fact] public void Menu_lists_playsets_options_and_manage() => Sta.Run(() =>
    {
        using var s = Create();
        var (vm, texts, settings) = (s.Vm, s.Texts, s.Game.Settings);
        s.Playsets.Create();
        vm.SelectedPlaysetId = s.Playsets.Create().Id;

        var menu = LaunchMenuBuilder.Build(vm);

        Assert.Equal("launchMenu", menu.Tag);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Playset 1", "Playset 2", texts.LaunchOptionScriptLogging, texts.LaunchOptionSkipIntroMovies, texts.LaunchManagePlaysets], items.Select(i => (string)i.Header));
        Assert.Equal([false, true], items.Take(2).Select(i => i.IsChecked));
        Assert.All(items.Take(4), i => Assert.True(i.IsCheckable));
        Assert.Equal(2, menu.Items.OfType<Separator>().Count());
        Assert.Equal([typeof(MenuItem), typeof(MenuItem), typeof(Separator), typeof(MenuItem), typeof(MenuItem), typeof(Separator), typeof(MenuItem)],
            menu.Items.Cast<object>().Select(item => item.GetType()));

        items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(vm.Playsets[0].Id, vm.SelectedPlaysetId);

        // The options are bound both ways to the settings.
        items[2].IsChecked = true;
        Assert.True(settings.ScriptLogging);
        settings.SkipIntroMovies = true;
        Assert.True(items[3].IsChecked);

        Assert.Same(vm.OpenPlaysetsCommand, items[4].Command);
        vm.OpenPlaysetsCommand.Execute(null);
        Assert.Equal(["playsets"], s.Opened);
    });

    [Fact] public void Menu_without_playsets_has_a_disabled_placeholder() => Sta.Run(() =>
    {
        using var s = Create();
        var menu = LaunchMenuBuilder.Build(s.Vm);

        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal([s.Texts.LaunchNoPlaysets, s.Texts.LaunchOptionScriptLogging, s.Texts.LaunchOptionSkipIntroMovies, s.Texts.LaunchManagePlaysets],
            items.Select(i => (string)i.Header));
        Assert.False(items[0].IsEnabled);
        Assert.Equal(2, menu.Items.OfType<Separator>().Count());
    });

    [Fact] public void Underscores_of_a_playset_name_stay_in_the_menu_header() => Sta.Run(() =>
    {
        using var s = Create();
        var set = s.Playsets.Create();
        Assert.True(s.Playsets.Rename(set.Id, "my_mods"));

        var header = (string)LaunchMenuBuilder.Build(s.Vm).Items.OfType<MenuItem>().First().Header;

        Assert.Equal("my__mods", header);   // a single underscore would be an access key
    });
}
