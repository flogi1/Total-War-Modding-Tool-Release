using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using TotalWarModTool.App.Shell;
using TotalWarModTool.Objects;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class MainWindowTests
{
    private sealed record Setup(TestGame Game, WorkspaceController Controller, MainViewModel ViewModel, MainWindow Window, List<string> LogFolders) : IDisposable
    {
        public void Dispose() => Game.Dispose();
    }

    // A MainWindow with a MainViewModel of a loaded TestGame, shown. The test host has no Application, so the styles of Controls.xaml go into
    // the window's resources (the real app has them in its application resources).
    private static async Task<Setup> Create(Action<TestGame>? arrange = null)
    {
        var game = new TestGame(); arrange?.Invoke(game);
        var controller = game.NewController();
        var logFolders = new List<string>();
        var viewModel = new MainViewModel(game.Texts, game.Paths, logFolders.Add, () => { }, controller);
        await controller.LoadAsync();
        var window = Show(new MainWindow(viewModel, game.Settings));
        return new Setup(game, controller, viewModel, window, logFolders);
    }

    // Adds the styles of Controls.xaml, shows the window and lets it lay out.
    private static MainWindow Show(MainWindow window)
    {
        window.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        window.Show();
        Pump(window);
        return window;
    }

    private sealed record ProjectSetup(Setup Setup, MainSetup Main) : IDisposable
    {
        public void Dispose() => Setup.Dispose();
    }

    // Like Create, over a main view model with projects (the fake dialogs are in Main) and, by default, with the editable documents.
    // withFiles adds the file operations (and with them the documents).
    private static async Task<ProjectSetup> CreateWithProjects(bool withDocuments = true, bool withFiles = false)
    {
        var game = new TestGame();
        game.EnsureTableVersions();
        var controller = game.NewController();
        var main = game.NewMain(controller, withDocuments: withDocuments, withFiles: withFiles);
        await controller.LoadAsync();
        var window = Show(new MainWindow(main.Main, game.Settings));
        return new ProjectSetup(new Setup(game, controller, main.Main, window, []), main);
    }

    // The game of the building wizard (as in ObjectWizardControllerTests) with documents and no project yet. The window is shown first and the
    // wizards are set afterwards, so the window has to pick them up through the setter, as it would if the composition root set them late.
    private static async Task<ProjectSetup> CreateWithWizards()
    {
        var game = new TestGame(withSchema: false);
        ObjectsTestSchema.WriteBuildingSchema(game);
        ObjectsTestSchema.WriteBuildingVanilla(game);
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        ObjectsTestSchema.WriteWizards(game, ObjectsTestSchema.WizardsJson);
        var controller = game.NewController(profile: ObjectsTestSchema.Profile);
        await controller.LoadAsync();
        var main = game.NewMain(controller, withDocuments: true);
        var window = Show(new MainWindow(main.Main, game.Settings));

        var objects = new ObjectsController(controller, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync);
        var dialogs = new FakeObjectDialogs();
        var apply = new ObjectApplyController(objects, main.Projects, main.Documents!, main.History!, game.Runner, dialogs, game.Root.File("trash"),
            game.Log, game.Texts, TimeProvider.System);
        main.Main.Wizards = new ObjectWizardController(objects, apply, main.Projects, game.Runner, dialogs, game.Log, game.Texts);
        Pump(window);
        return new ProjectSetup(new Setup(game, controller, main.Main, window, []), main);
    }

    // Sets the launch view model on the shown window's view model, as the composition root does after the window exists, and lets the window follow.
    private static LaunchViewModel SetLaunch(ProjectSetup setup)
    {
        var launch = LaunchViewModelTests.NewLaunchViewModel(setup.Setup.Game, setup.Setup.Controller, setup.Main.Projects, setup.Main.Dialogs).Launch;
        setup.Setup.ViewModel.Launch = launch;
        Pump(setup.Setup.Window);
        return launch;
    }

    // Sets the tools (catalog and search) like the composition root, and lets the window follow.
    private static ToolsViewModel SetTools(ProjectSetup setup)
    {
        var tools = new ToolsViewModel(() => { }, () => { });
        setup.Setup.ViewModel.Tools = tools;
        Pump(setup.Setup.Window);
        return tools;
    }

    // The top-level menu items in their order; collapsed ones too (the visual tree has them).
    private static List<MenuItem> TopMenus(Window window) => Descendants<Menu>(window).Single().Items.OfType<MenuItem>().ToList();

    private static List<FrameworkElement> VisibleItems(MenuItem menu) =>
        menu.Items.OfType<FrameworkElement>().Where(item => item.Visibility == Visibility.Visible).ToList();

    // The headers of all top-level menus. The window itself has no menu "Debug" in any build.
    private static object[] AllMenuHeaders(AppTexts texts) =>
        [texts.ProjectMessageTitle, texts.MenuEdit, texts.MenuTools, texts.MenuSettings, texts.MenuHelp];

    private static Border ToolbarHost(Window window) => (Border)window.FindName("ToolbarHost");

    private static Button ToolbarButton(Window window, string id) =>
        Descendants<Button>(ToolbarHost(window)).Single(b => b is not ToolbarPositionGrip && Equals(b.Tag, id));

    private static void Pump(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject => Tree.VisualDescendants<T>(root);

    [Fact] public void Window_shows_explorer_tabs_and_status_line() => Sta.RunAsync(async () =>
    {
        using var setup = await Create(g => g.AddPack("a.pack"));
        var window = setup.Window;
        Assert.Same(setup.ViewModel.Explorer, Assert.Single(Descendants<ExplorerView>(window)).DataContext);
        Assert.Same(setup.ViewModel.Tabs, Assert.Single(Descendants<TabsView>(window)).DataContext);

        var bar = Assert.Single(Descendants<StatusBar>(window));
        var first = Descendants<TextBlock>(bar).First();
        Assert.Equal(setup.ViewModel.StatusGame, first.Text);
        Assert.Equal("Game: Test Game", first.Text);
        Assert.Equal(setup.Game.InstallPath, first.ToolTip);
        Assert.Contains(Descendants<TextBlock>(bar), t => t.Text == setup.ViewModel.StatusSchema);

        // Explorer, splitter and tabs side by side in this order, the explorer 320 wide to start with.
        var grid = (Grid)window.FindName("Layout");
        Assert.Equal([320.0, 5.0], [grid.ColumnDefinitions[0].Width.Value, grid.ColumnDefinitions[1].Width.Value]);
        Assert.Equal(150.0, grid.ColumnDefinitions[0].MinWidth);
        Assert.Single(Descendants<GridSplitter>(window), splitter => splitter.Visibility == Visibility.Visible);

        // The dock pane and its splitter are hidden until a tool is docked.
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)window.FindName("DockHost")).Visibility);
        Assert.Equal([0.0, 0.0], [grid.ColumnDefinitions[3].Width.Value, grid.ColumnDefinitions[4].Width.Value]);
        Assert.Same(window.DockPane, ((ContentControl)window.FindName("DockHost")).Content);
    });

    [Fact] public void Dock_pane_width_is_capped_to_leave_150_px_for_the_tabs() => Sta.RunAsync(async () =>
    {
        using var setup = await Create();
        var window = setup.Window;
        var grid = (Grid)window.FindName("Layout");
        setup.Game.Settings.DockWidth = 500;
        window.Width = 600;
        Pump(window);

        window.SetDockPaneVisible(true);
        Pump(window);

        Assert.Equal(Visibility.Visible, ((FrameworkElement)window.FindName("DockHost")).Visibility);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)window.FindName("DockSplitter")).Visibility);
        Assert.Equal(5.0, grid.ColumnDefinitions[3].Width.Value);
        Assert.InRange(grid.ColumnDefinitions[4].Width.Value, 1, 600 - 320 - 5 - 150 - 5);
        Assert.True(grid.ColumnDefinitions[2].ActualWidth >= 150, $"tabs {grid.ColumnDefinitions[2].ActualWidth}");
        Assert.Equal(500.0, setup.Game.Settings.DockWidth);

        // A wide window takes the stored width; hiding gives the room back.
        window.Width = 1200;
        Pump(window);
        window.SetDockPaneVisible(true);
        Assert.Equal(500.0, grid.ColumnDefinitions[4].Width.Value);

        window.SetDockPaneVisible(false);
        Pump(window);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)window.FindName("DockHost")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)window.FindName("DockSplitter")).Visibility);
        Assert.Equal([0.0, 0.0], [grid.ColumnDefinitions[3].Width.Value, grid.ColumnDefinitions[4].Width.Value]);
    });

    [Fact] public void Splitter_drag_writes_dock_width() => Sta.RunAsync(async () =>
    {
        using var setup = await Create();
        var window = setup.Window;
        var grid = (Grid)window.FindName("Layout");
        window.SetDockPaneVisible(true);
        Pump(window);
        Assert.Equal(320.0, grid.ColumnDefinitions[4].Width.Value);

        // What the drag leaves behind: a new width of the column; the end of the drag stores it.
        grid.ColumnDefinitions[4].Width = new GridLength(260);
        Pump(window);
        var splitter = (GridSplitter)window.FindName("DockSplitter");
        splitter.RaiseEvent(new DragCompletedEventArgs(0, 0, canceled: false) { RoutedEvent = Thumb.DragCompletedEvent });

        Assert.Equal(260.0, setup.Game.Settings.DockWidth);
    });

    [Fact] public void The_menu_has_project_edit_settings_help_and_no_tools_menu() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects(withFiles: true);
        var texts = setup.Setup.Game.Texts; var vm = setup.Setup.ViewModel;
        var menus = TopMenus(setup.Setup.Window);
        object[] visible = [texts.ProjectMessageTitle, texts.MenuEdit, texts.MenuSettings, texts.MenuHelp];
        Assert.Equal(visible, menus.Where(m => m.Visibility == Visibility.Visible).Select(m => m.Header));
        Assert.Equal(AllMenuHeaders(texts), menus.Select(m => m.Header));
        Assert.DoesNotContain(texts.MenuToolsNewBuilding, Descendants<MenuItem>(setup.Setup.Window).Select(m => m.Header));

        // "Settings" opens the window directly (no submenu), "Help" shows only the log folder: without the self-update and the changelog
        // there are no entries for them and no separator. "Tools" is collapsed without the game start.
        Assert.Equal(Visibility.Collapsed, menus[2].Visibility);
        var settings = menus[3];
        Assert.Empty(settings.Items);
        Assert.Same(vm.OpenSettingsCommand, settings.Command);
        var help = Assert.IsType<MenuItem>(Assert.Single(VisibleItems(menus[4])));
        Assert.Equal(texts.MenuOpenLogFolder, help.Header);
        Assert.Same(vm.OpenLogFolderCommand, help.Command);
    });

    // The commands are set on the shown window, so the menu has to follow them.
    [Fact] public void The_help_menu_offers_updates_and_the_changelog() => Sta.RunAsync(async () =>
    {
        using var setup = await Create();
        var texts = setup.Game.Texts;
        var vm = setup.ViewModel;
        var help = TopMenus(setup.Window).Single(m => Equals(m.Header, texts.MenuHelp));

        vm.OpenChangelogCommand = new RelayCommand(() => { });
        Pump(setup.Window);
        Assert.Equal([texts.MenuHelpChangelog, null, texts.MenuOpenLogFolder], VisibleItems(help).Select(item => (item as MenuItem)?.Header));

        vm.CheckForUpdatesCommand = new RelayCommand(() => { });
        Pump(setup.Window);
        var items = VisibleItems(help);
        Assert.Equal([texts.MenuHelpCheckForUpdates, texts.MenuHelpChangelog, null, texts.MenuOpenLogFolder],
            items.Select(item => (item as MenuItem)?.Header));
        Assert.IsType<Separator>(items[2]);
        Assert.Same(vm.CheckForUpdatesCommand, ((MenuItem)items[0]).Command);
        Assert.Same(vm.OpenChangelogCommand, ((MenuItem)items[1]).Command);
    });

    [Fact] public void The_toolbar_shows_the_default_order_with_separators_and_binds_the_commands() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects(withFiles: true);
        var vm = setup.Setup.ViewModel; var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts;
        SetLaunch(setup);
        var tools = SetTools(setup);
        var host = ToolbarHost(window);
        Assert.Equal(Dock.Top, DockPanel.GetDock(host));
        var panel = Assert.IsType<WrapPanel>(host.Child);
        Assert.Equal(ToolbarCatalog.DefaultOrder, ToolbarBuilder.PlacedIds(panel));
        Assert.Same(tools.OpenCatalogCommand, ToolbarButton(window, ToolbarItemIds.Catalog).Command);
        Assert.Same(tools.OpenSearchCommand, ToolbarButton(window, ToolbarItemIds.Search).Command);
        Assert.Equal("Search (Ctrl+Shift+F)", ToolbarButton(window, ToolbarItemIds.Search).ToolTip);
        Assert.Single(Descendants<ToolbarPositionGrip>(panel));

        var build = ToolbarButton(window, "build");
        Assert.Same(vm.Projects!.BuildActiveCommand, build.Command);
        Assert.False(build.Focusable);
        Assert.True(ToolTipService.GetShowOnDisabled(build));
        Assert.Equal(Visibility.Visible, ToolbarItemView.LabelOf((FrameworkElement)build.Content)!.Visibility);
        Assert.Same(vm.Documents!.SaveCommand, ToolbarButton(window, "save").Command);
        Assert.Same(vm.NewTableCommand, ToolbarButton(window, "newTable").Command);
        Assert.Same(vm.RefreshCommand, ToolbarButton(window, "refreshPacks").Command);

        // No active project: name and gesture, then the reason. With a project the reason goes and the tool tip follows without a rebuild.
        Assert.False(build.IsEnabled);
        Assert.Equal("Build (Ctrl+B)\n" + texts.ProjectNoneActive, build.ToolTip);
        setup.Setup.Game.NewProject(setup.Main.Projects, "Alpha");
        Pump(window);
        Assert.Same(build, ToolbarButton(window, "build"));
        Assert.Equal("Build (Ctrl+B)", build.ToolTip);
        Assert.Equal("Save (Ctrl+S)", ToolbarButton(window, "save").ToolTip);
    });

    // Review focus 3: without projects, documents and files there is no NullReferenceException; the missing entries are left out.
    [Fact] public void Without_projects_only_the_available_entries_are_placed_and_separators_collapse() => Sta.RunAsync(async () =>
    {
        using var setup = await Create();
        var panel = (Panel)ToolbarHost(setup.Window).Child;
        Assert.Equal(["refreshPacks", ToolbarCatalog.Separator(4), ToolbarItemIds.FilterBar], ToolbarBuilder.PlacedIds(panel));   // the filter bar toggle needs no project
    });

    // The toolbar entry of the filter bar switches a setting, not a command: a toggle that writes the setting and follows it.
    [Fact] public void The_filter_bar_toolbar_entry_is_a_toggle_bound_to_the_setting() => Sta.RunAsync(async () =>
    {
        using var setup = await Create();
        var (window, settings, texts, tabs) = (setup.Window, setup.Game.Settings, setup.Game.Texts, setup.ViewModel.Tabs);
        ToggleButton Toggle() => Descendants<ToggleButton>(ToolbarHost(window)).Single(b => Equals(b.Tag, ToolbarItemIds.FilterBar));
        var toggle = Toggle();
        Assert.Equal((true, false, texts.ToolbarTip(ToolbarItemIds.FilterBar)), (toggle.IsChecked, toggle.Focusable, toggle.ToolTip));
        Assert.True(ToolTipService.GetShowOnDisabled(toggle));
        Assert.Equal(texts.ToolbarFilterBar, ToolbarItemView.LabelOf((FrameworkElement)toggle.Content)!.Text);
        Assert.True(tabs.FilterBarVisible);

        // What a click does: the toggle flips, then raises Click.
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(window);
        Assert.Equal((false, false), (settings.FilterBarVisible, tabs.FilterBarVisible));

        // A change from elsewhere (the settings window): the toggle and the tab view follow.
        settings.FilterBarVisible = true;
        Pump(window);
        Assert.Equal((true, true), (toggle.IsChecked, tabs.FilterBarVisible));
        settings.PathBarVisible = false;
        settings.ColorizeWholeTab = true;
        Pump(window);
        Assert.Equal((false, true), (tabs.PathBarVisible, tabs.ColorizeWholeTab));

        // A rebuild places the same toggle; labels off hide its label like those of the buttons.
        settings.ToolbarLabelsVisible = false;
        Pump(window);
        Assert.Same(toggle, Toggle());
        Assert.Equal(Visibility.Collapsed, ToolbarItemView.LabelOf((FrameworkElement)toggle.Content)!.Visibility);
    });

    // Review focus 4: at the left the toolbar is vertical and never has labels, the tool tip still names the entry and its gesture.
    [Fact] public void Hiding_an_entry_and_moving_the_toolbar_left_rebuild_it_vertically_without_labels() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects(withFiles: true);
        var settings = setup.Setup.Game.Settings; var window = setup.Setup.Window; var host = ToolbarHost(window);
        settings.SetToolbarItemVisible("undo", false); Pump(window);
        Assert.DoesNotContain("undo", ToolbarBuilder.PlacedIds((Panel)host.Child));

        settings.ToolbarPosition = ToolbarPosition.Left; Pump(window);
        Assert.Equal(Dock.Left, DockPanel.GetDock(host));
        var panel = Assert.IsType<StackPanel>(Assert.IsType<ScrollViewer>(host.Child).Content);
        Assert.DoesNotContain("undo", ToolbarBuilder.PlacedIds(panel));
        var buttons = Descendants<Button>(panel).Where(b => b is not ToolbarPositionGrip).ToList();
        Assert.NotEmpty(buttons);
        Assert.All(buttons, b => Assert.Equal(Visibility.Collapsed, ToolbarItemView.LabelOf((FrameworkElement)b.Content)!.Visibility));
        Assert.Equal("Save (Ctrl+S)", ToolbarButton(window, "save").ToolTip);

        // Labels switched off and on again do not show at the left; back at the top they come back.
        settings.ToolbarLabelsVisible = false; Pump(window);
        settings.ToolbarLabelsVisible = true; Pump(window);
        Assert.Equal(Visibility.Collapsed, ToolbarItemView.LabelOf((FrameworkElement)ToolbarButton(window, "save").Content)!.Visibility);
        settings.ToolbarPosition = ToolbarPosition.Top; Pump(window);
        Assert.IsType<WrapPanel>(host.Child);
        Assert.Equal(Visibility.Visible, ToolbarItemView.LabelOf((FrameworkElement)ToolbarButton(window, "save").Content)!.Visibility);
    });

    // Review focus 5: a tile is disabled with its reason and enabled again by CanExecuteChanged, without a rebuild.
    [Fact] public void The_tiles_show_the_wizards_and_follow_their_enabled_state() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithWizards();
        var window = setup.Setup.Window; var vm = setup.Setup.ViewModel;
        var bar = (TileBar)window.FindName("TileBarControl");
        Assert.Equal(Visibility.Visible, bar.Visibility);
        Assert.Equal(["newBuilding", "newTrait"], bar.VisibleIds);
        var tile = bar.TileButton("newBuilding");
        Assert.False(tile.IsEnabled);
        Assert.NotNull(vm.Wizards!.NewBuildingDisabledReason);
        Assert.Equal(vm.Wizards.NewBuildingDisabledReason, tile.ToolTip);

        // The window takes command and reason from the view model, not from a mapping of its own.
        var binding = vm.TileBindingFor("newBuilding")!;
        Assert.Same(vm.Wizards.NewBuildingCommand, binding.Command);
        Assert.Equal(vm.Texts.TileLabel("newBuilding"), binding.Label);
        Assert.Equal(vm.Wizards.NewBuildingDisabledReason, binding.Reason!());
        Assert.Same(vm.Wizards.NewTraitCommand, vm.TileBindingFor("newTrait")!.Command);

        setup.Setup.Game.NewProject(setup.Main.Projects, "Flo");               // the wizards raise CanExecuteChanged
        Pump(window);
        Assert.Same(tile, bar.TileButton("newBuilding"));
        Assert.True(tile.IsEnabled);
        Assert.Equal(setup.Setup.Game.Texts.TileNewBuildingTip, tile.ToolTip);
    });

    [Fact] public void The_tile_bar_is_collapsed_without_wizards_or_when_switched_off() => Sta.RunAsync(async () =>
    {
        using (var setup = await Create())
        {
            Assert.Equal(Visibility.Collapsed, ((TileBar)setup.Window.FindName("TileBarControl")).Visibility);
        }

        using var withWizards = await CreateWithWizards();
        var bar = (TileBar)withWizards.Setup.Window.FindName("TileBarControl");
        Assert.Equal(Visibility.Visible, bar.Visibility);
        withWizards.Setup.Game.Settings.TileBarVisible = false;
        Pump(withWizards.Setup.Window);
        Assert.Equal(Visibility.Collapsed, bar.Visibility);
        withWizards.Setup.Game.Settings.TileBarVisible = true;
        Assert.Equal(Visibility.Visible, bar.Visibility);
    });

    [Fact] public void The_toolbar_shows_the_start_split_button_with_the_playset_label_and_the_tile_bar_offers_the_tile() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts; var settings = setup.Setup.Game.Settings;
        var bar = (TileBar)window.FindName("TileBarControl");
        Assert.Empty(Descendants<SplitButtonView>(ToolbarHost(window)));
        Assert.False(bar.IsVisibleTile(TileIds.StartGame));
        Assert.Equal(Visibility.Collapsed, bar.Visibility);

        var launch = SetLaunch(setup);

        var split = Assert.Single(Descendants<SplitButtonView>(ToolbarHost(window)));
        Assert.Contains(ToolbarItemIds.StartGame, ToolbarBuilder.PlacedIds((Panel)ToolbarHost(window).Child));
        Assert.Same(launch.StartCommand, split.Main.Command);
        Assert.Equal(texts.ToolbarLabel(ToolbarItemIds.StartGame), ToolbarItemView.LabelOf((FrameworkElement)split.Main.Content)!.Text);
        Assert.Equal(texts.LaunchNoPlayset, split.Label.Text);
        Assert.True(split.LabelVisible);
        Assert.Equal(launch.ToolTip, split.Main.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(split.Main));
        Assert.Null(split.ToolTip);
        Assert.True(bar.IsVisibleTile(TileIds.StartGame));
        Assert.Equal(Visibility.Visible, bar.Visibility);
        Assert.Equal(["newBuilding", "newTrait", "catalog", "search", "crashReport", "projectCheck"], TileCatalog.DefaultOrder.Where(id => !bar.IsVisibleTile(id)));   // no wizards, no tools: the start and playsets tiles
        Assert.True(bar.IsVisibleTile(TileIds.Playsets));
        SetTools(setup);
        Assert.True(bar.IsVisibleTile(TileIds.Catalog));
        Assert.True(bar.IsVisibleTile(TileIds.Search));
        var tile = bar.TileButton(TileIds.StartGame);
        Assert.False(tile.IsEnabled);
        Assert.Equal(launch.StartDisabledReason, tile.ToolTip);
        Assert.NotNull(tile.ContextMenu);
        Assert.True(ContextMenuService.GetShowOnDisabled(tile));

        // At the left the toolbar has no labels; the tool tip still names the playset.
        settings.ToolbarPosition = ToolbarPosition.Left; Pump(window);
        Assert.Same(split, Assert.Single(Descendants<SplitButtonView>(ToolbarHost(window))));
        Assert.Equal(Visibility.Collapsed, split.Label.Visibility);
        Assert.Equal(Visibility.Collapsed, ToolbarItemView.LabelOf((FrameworkElement)split.Main.Content)!.Visibility);
        Assert.Contains(texts.LaunchNoPlayset, (string)split.Main.ToolTip);
        Assert.True(split.Vertical);                                            // the arrow under the button: side by side it is cut off
        Assert.True(split.Arrow.ActualWidth > 0 && split.Arrow.ActualWidth <= split.ActualWidth);
        Assert.True(split.ActualWidth + split.Margin.Left + split.Margin.Right <= ToolbarBuilder.VerticalWidth);
        settings.ToolbarPosition = ToolbarPosition.Top; Pump(window);
        Assert.False(split.Vertical);
        Assert.Equal(Visibility.Visible, split.Label.Visibility);

        // A rebuild of the tile bar by its own settings keeps the menu of the start tile.
        settings.TileSize = TileSize.Compact; Pump(window);
        Assert.NotSame(tile, bar.TileButton(TileIds.StartGame));
        Assert.NotNull(bar.TileButton(TileIds.StartGame).ContextMenu);
    });

    [Fact] public void The_split_button_label_follows_the_selected_playset() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts;
        var (playsets, _, launch) = LaunchViewModelTests.NewLaunchViewModel(setup.Setup.Game, setup.Setup.Controller, setup.Main.Projects, setup.Main.Dialogs);
        setup.Setup.ViewModel.Launch = launch;
        Pump(window);
        var split = Assert.Single(Descendants<SplitButtonView>(ToolbarHost(window)));

        launch.SelectedPlaysetId = playsets.Create().Id;
        Pump(window);

        Assert.Equal(texts.LaunchPlaysetLabel("Playset 1"), split.Label.Text);
        Assert.Equal(launch.ToolTip, split.Main.ToolTip);
        Assert.Contains(texts.LaunchPlaysetLabel("Playset 1"), (string)split.Main.ToolTip);
    });

    [Fact] public void The_tools_menu_is_shown_only_with_launch() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts;
        var tools = TopMenus(window).Single(m => Equals(m.Header, texts.MenuTools));
        Assert.Equal(2, TopMenus(window).IndexOf(tools));   // after "Edit"
        Assert.Equal(Visibility.Collapsed, tools.Visibility);

        var launch = SetLaunch(setup);

        Assert.Equal(Visibility.Visible, tools.Visibility);
        var items = tools.Items.OfType<MenuItem>().ToList();
        Assert.Equal([texts.LaunchStartGame, texts.LaunchManagePlaysets], items.Where(i => i.Visibility == Visibility.Visible).Select(i => i.Header));
        Assert.Equal([launch.StartCommand, launch.OpenPlaysetsCommand], items.Take(2).Select(i => i.Command));
        Assert.NotNull(launch.StartDisabledReason);
        Assert.Equal(launch.StartDisabledReason, items[0].ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(items[0]));
        Assert.False(items[0].Command.CanExecute(null));   // a closed submenu does not ask its commands yet, so IsEnabled says nothing here
    });

    [Fact] public void The_tools_menu_offers_catalog_and_search_with_the_tools_alone() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts;
        var menu = TopMenus(window).Single(m => Equals(m.Header, texts.MenuTools));
        Assert.Equal(Visibility.Collapsed, menu.Visibility);

        var tools = SetTools(setup);

        Assert.Equal(Visibility.Visible, menu.Visibility);
        var items = menu.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible).ToList();
        Assert.Equal([texts.MenuCatalog, texts.MenuSearch], items.Select(i => i.Header));
        Assert.Equal([tools.OpenCatalogCommand, tools.OpenSearchCommand], items.Select(i => i.Command));
        Assert.Equal([texts.ToolbarCatalogGesture, texts.ToolbarSearchGesture], items.Select(i => i.InputGestureText));

        // The shortcuts of the window run the same commands (a null command before the tools exist does nothing).
        var keys = window.InputBindings.OfType<KeyBinding>().ToList();
        Assert.Same(tools.OpenCatalogCommand, keys.Single(k => k.Key == Key.K && k.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)).Command);
        Assert.Same(tools.OpenSearchCommand, keys.Single(k => k.Key == Key.F && k.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)).Command);
    });

    // As the composition root has it: the tools alone (no wizards, no game start) show the tile bar with the catalog and search tiles, and a
    // click on a tile opens its tool.
    [Fact] public void A_main_window_with_tools_offers_the_catalog_and_search_tiles() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var vm = setup.Setup.ViewModel;
        var bar = (TileBar)window.FindName("TileBarControl");
        Assert.Equal(Visibility.Collapsed, bar.Visibility);

        var opened = new List<string>();
        var tools = new ToolsViewModel(() => opened.Add(TileIds.Catalog), () => opened.Add(TileIds.Search));
        vm.Tools = tools;
        Pump(window);

        Assert.Equal(Visibility.Visible, bar.Visibility);
        Assert.Equal([TileIds.Catalog, TileIds.Search], bar.VisibleIds);
        Assert.Same(tools.OpenCatalogCommand, vm.TileBindingFor(TileIds.Catalog)!.Command);
        Assert.Same(tools.OpenSearchCommand, vm.TileBindingFor(TileIds.Search)!.Command);
        var catalog = bar.TileButton(TileIds.Catalog);
        var search = bar.TileButton(TileIds.Search);
        Assert.True(catalog.IsEnabled);
        Assert.True(search.IsEnabled);

        catalog.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        search.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal([TileIds.Catalog, TileIds.Search], opened);
    });

    // Sets the crash report entry like the composition root, and lets the window follow.
    private static ToolEntryViewModel SetGameCrash(ProjectSetup setup, Func<string?>? reason = null, Func<int>? badge = null)
    {
        var entry = new ToolEntryViewModel(() => { }, reason ?? (() => null), badge ?? (() => 0));
        setup.Setup.ViewModel.GameCrash = entry;
        Pump(setup.Setup.Window);
        return entry;
    }

    [Fact] public void The_crash_report_tile_is_shown_with_its_entry() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts;
        var bar = (TileBar)window.FindName("TileBarControl");
        var menu = TopMenus(window).Single(m => Equals(m.Header, texts.MenuTools));
        var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, texts.MenuCrashReport));
        SetTools(setup);
        Assert.False(bar.IsVisibleTile(TileIds.CrashReport));
        Assert.Equal(Visibility.Collapsed, item.Visibility);

        var entry = SetGameCrash(setup);

        Assert.Equal(TileIds.CrashReport, bar.VisibleIds[^1]);
        Assert.True(bar.TileButton(TileIds.CrashReport).IsEnabled);
        Assert.Equal(Visibility.Visible, item.Visibility);
        Assert.Same(entry.OpenCommand, item.Command);
        Assert.True(ToolTipService.GetShowOnDisabled(item));
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(items.FindIndex(i => Equals(i.Header, texts.MenuSearch)) + 1, items.IndexOf(item));
    });

    [Fact] public void The_badge_follows_the_entry() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window;
        var bar = (TileBar)window.FindName("TileBarControl");
        SetTools(setup);
        var count = 1;
        var entry = SetGameCrash(setup, badge: () => count);
        Assert.Equal(1, bar.BadgeOf(TileIds.CrashReport));   // a count the entry already has shows without a Refresh

        count = 2;
        entry.Refresh();
        Assert.Equal(2, bar.BadgeOf(TileIds.CrashReport));

        // A window built after the entry was set shows it too.
        var later = Show(new MainWindow(setup.Setup.ViewModel, setup.Setup.Game.Settings));
        Assert.Equal(2, ((TileBar)later.FindName("TileBarControl")).BadgeOf(TileIds.CrashReport));
        later.Close();

        count = 0;
        entry.Refresh();
        Assert.Equal(0, bar.BadgeOf(TileIds.CrashReport));
    });

    [Fact] public void A_disabled_crash_report_tile_shows_its_reason() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window;
        var bar = (TileBar)window.FindName("TileBarControl");
        SetTools(setup);
        string? reason = "no game";
        var entry = SetGameCrash(setup, reason: () => reason);

        var tile = bar.TileButton(TileIds.CrashReport);
        Assert.False(tile.IsEnabled);
        Assert.Equal("no game", tile.ToolTip);

        reason = null;
        entry.Refresh();
        Assert.True(tile.IsEnabled);
    });

    [Fact] public void Removing_the_entry_clears_the_badge() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window;
        var bar = (TileBar)window.FindName("TileBarControl");
        SetTools(setup);
        var entry = SetGameCrash(setup, badge: () => 2);

        setup.Setup.ViewModel.GameCrash = null;
        Pump(window);
        Assert.False(bar.IsVisibleTile(TileIds.CrashReport));
        Assert.Equal(0, bar.BadgeOf(TileIds.CrashReport));

        entry.Refresh();   // the window listens to the old entry no more
        Assert.Equal(0, bar.BadgeOf(TileIds.CrashReport));
    });

    // Sets the check entry like the composition root, and lets the window follow.
    private static ToolEntryViewModel SetProjectCheck(ProjectSetup setup, Func<string?>? reason = null)
    {
        var entry = new ToolEntryViewModel(() => { }, reason ?? (() => null));
        setup.Setup.ViewModel.ProjectCheck = entry;
        Pump(setup.Setup.Window);
        return entry;
    }

    [Fact] public void The_check_tile_is_the_last_one_and_stands_behind_the_crash_report_in_the_menu() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts;
        var bar = (TileBar)window.FindName("TileBarControl");
        var menu = TopMenus(window).Single(m => Equals(m.Header, texts.MenuTools));
        var items = menu.Items.OfType<MenuItem>().ToList();
        var item = items.Single(i => Equals(i.Header, texts.MenuProjectCheck));
        SetTools(setup);
        Assert.False(bar.IsVisibleTile(TileIds.ProjectCheck));
        Assert.Equal(Visibility.Collapsed, item.Visibility);

        var entry = SetProjectCheck(setup);

        // Without a crash report entry.
        Assert.Equal(TileIds.ProjectCheck, bar.VisibleIds[^1]);
        Assert.True(bar.TileButton(TileIds.ProjectCheck).IsEnabled);
        Assert.Equal(0, bar.BadgeOf(TileIds.ProjectCheck));
        Assert.Equal(Visibility.Visible, item.Visibility);
        Assert.Same(entry.OpenCommand, item.Command);
        Assert.True(ToolTipService.GetShowOnDisabled(item));
        Assert.Equal(items.FindIndex(i => Equals(i.Header, texts.MenuCrashReport)) + 1, items.IndexOf(item));

        SetGameCrash(setup);
        Assert.Equal([TileIds.CrashReport, TileIds.ProjectCheck], bar.VisibleIds.TakeLast(2));

        // A window built after the entry was set offers it too.
        var later = Show(new MainWindow(setup.Setup.ViewModel, setup.Setup.Game.Settings));
        Assert.True(((TileBar)later.FindName("TileBarControl")).IsVisibleTile(TileIds.ProjectCheck));
        later.Close();
    });

    [Fact] public void A_disabled_check_tile_shows_its_reason_and_follows_Refresh() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window;
        var bar = (TileBar)window.FindName("TileBarControl");
        SetTools(setup);
        string? reason = "no game";
        var entry = SetProjectCheck(setup, () => reason);

        var tile = bar.TileButton(TileIds.ProjectCheck);
        Assert.False(tile.IsEnabled);
        Assert.Equal("no game", tile.ToolTip);

        reason = null;
        entry.Refresh();
        Assert.True(tile.IsEnabled);

        setup.Setup.ViewModel.ProjectCheck = null;
        Pump(window);
        Assert.False(bar.IsVisibleTile(TileIds.ProjectCheck));
    });

    [Fact] public void Status_hint_is_hidden_without_a_hint() => Sta.RunAsync(async () =>
    {
        using var setup = await Create();
        var hint = (FrameworkElement)setup.Window.FindName("StatusHintItem");
        Assert.Null(setup.ViewModel.StatusHint);
        Assert.Equal(Visibility.Collapsed, hint.Visibility);

        setup.Game.Settings.SchemaFolder = setup.Game.Root.File("no-schemas");         // the override fails: the shipped schema is used, with a hint
        Pump(setup.Window);
        Assert.NotNull(setup.ViewModel.StatusHint);
        Assert.Equal(Visibility.Visible, hint.Visibility);
        Assert.Contains(Descendants<TextBlock>(hint), t => t.Text == setup.ViewModel.StatusHint);
    });

    // Review item 3: Ctrl+W and F5 are bound on the window, so they work wherever the focus is.
    [Fact] public void Ctrl_W_and_F5_are_bound_on_the_window() => Sta.RunAsync(async () =>
    {
        using var setup = await Create();
        var bindings = setup.Window.InputBindings.OfType<KeyBinding>().ToList();
        Assert.Same(setup.ViewModel.Tabs.CloseSelectedCommand, Assert.Single(bindings, b => b.Key == Key.W && b.Modifiers == ModifierKeys.Control).Command);
        Assert.Same(setup.ViewModel.RefreshCommand, Assert.Single(bindings, b => b.Key == Key.F5 && b.Modifiers == ModifierKeys.None).Command);
    });

    [Fact] public void The_project_menu_is_first_and_binds_the_commands() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts; var projects = setup.Setup.ViewModel.Projects!;
        var menus = TopMenus(window);
        Assert.Equal(AllMenuHeaders(texts), menus.Select(m => m.Header));
        var project = menus[0];
        Assert.Equal(Visibility.Visible, project.Visibility);

        // Separators after "Import pack", after the two entries for new files and in front of Build (see
        // The_project_menu_has_new_table_and_new_loc_file and The_project_menu_has_save_and_save_all_with_their_gestures).
        var entries = project.Items.Cast<object>().ToList();
        Assert.Equal(12, entries.Count);
        Assert.Equal([3, 6, 9], entries.Select((entry, index) => (entry, index)).Where(x => x.entry is Separator).Select(x => x.index));
        var items = entries.OfType<MenuItem>().ToList();
        var main = setup.Setup.ViewModel;
        Assert.Equal([texts.ProjectNewTitle, texts.MenuProjectOpen, texts.MenuProjectImport, texts.FileNewTableTitle, texts.FileNewLocTitle, texts.MenuProjectSave,
            texts.MenuProjectSaveAll, texts.BuildMessageTitle, texts.ProjectActionBuildAndInstall], items.Select(i => i.Header));
        Assert.Equal([projects.NewProjectCommand, projects.OpenProjectCommand, projects.ImportPackCommand, main.NewTableCommand, main.NewLocCommand,
            main.Documents!.SaveCommand, main.Documents!.SaveAllCommand, projects.BuildActiveCommand, projects.BuildAndInstallActiveCommand], items.Select(i => i.Command));
        Assert.Equal(["", "", "", "", "", texts.MenuProjectSaveGesture, texts.MenuProjectSaveAllGesture, texts.MenuProjectBuildGesture, texts.MenuProjectBuildAndInstallGesture],
            items.Select(i => i.InputGestureText ?? ""));

        // A menu item asks its command when the menu opens.
        project.IsSubmenuOpen = true;
        Pump(window);
        Assert.False(items[7].Command.CanExecute(null));
        Assert.False(items[7].IsEnabled);
        project.IsSubmenuOpen = false;
        Assert.Equal(texts.ProjectNoneActive, items[7].ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(items[7]));

        var bindings = window.InputBindings.OfType<KeyBinding>().ToList();
        Assert.Same(projects.BuildActiveCommand, Assert.Single(bindings, b => b.Key == Key.B && b.Modifiers == ModifierKeys.Control).Command);
        Assert.Same(projects.BuildAndInstallActiveCommand, Assert.Single(bindings, b => b.Key == Key.B && b.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)).Command);
    });

    [Fact] public void The_project_menu_has_save_and_save_all_with_their_gestures() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts; var viewModel = setup.Setup.ViewModel;
        var documents = viewModel.Documents!;
        var project = TopMenus(window)[0];
        var items = project.Items.OfType<MenuItem>().ToList();
        var save = items.Single(item => Equals(item.Header, texts.MenuProjectSave));
        var saveAll = items.Single(item => Equals(item.Header, texts.MenuProjectSaveAll));

        // Above the separator that stands in front of Build, behind the entries that open or create a project or a file.
        var entries = project.Items.Cast<object>().ToList();
        Assert.Equal((7, 8, 9), (entries.IndexOf(save), entries.IndexOf(saveAll), entries.FindLastIndex(entry => entry is Separator)));
        Assert.Same(documents.SaveCommand, save.Command);
        Assert.Same(documents.SaveAllCommand, saveAll.Command);
        Assert.Equal(("Ctrl+S", "Ctrl+Shift+S"), (texts.MenuProjectSaveGesture, texts.MenuProjectSaveAllGesture));
        Assert.Equal((texts.MenuProjectSaveGesture, texts.MenuProjectSaveAllGesture), (save.InputGestureText, saveAll.InputGestureText));

        var bindings = window.InputBindings.OfType<KeyBinding>().ToList();
        Assert.Same(documents.SaveCommand, Assert.Single(bindings, b => b.Key == Key.S && b.Modifiers == ModifierKeys.Control).Command);
        Assert.Same(documents.SaveAllCommand, Assert.Single(bindings, b => b.Key == Key.S && b.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)).Command);

        // Nothing to save: disabled, and no tool tip, because "nothing to save" needs no explanation. While an operation runs: the busy text.
        project.IsSubmenuOpen = true;
        Pump(window);
        Assert.False(save.IsEnabled);
        Assert.False(saveAll.IsEnabled);
        Assert.Null(save.ToolTip);
        Assert.Null(saveAll.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(save));
        Assert.True(ToolTipService.GetShowOnDisabled(saveAll));
        project.IsSubmenuOpen = false;

        setup.Setup.Game.Runner.IsRunning = true;
        Assert.Equal(texts.ProjectBusy, viewModel.ProjectSaveToolTip);
        setup.Setup.Game.Runner.IsRunning = false;
        Assert.Null(viewModel.ProjectSaveToolTip);
    });

    [Fact] public void The_save_entries_are_collapsed_without_documents() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects(withDocuments: false);
        var project = TopMenus(setup.Setup.Window)[0];
        var texts = setup.Setup.Game.Texts;

        var save = project.Items.OfType<MenuItem>().Single(item => Equals(item.Header, texts.MenuProjectSave));
        var saveAll = project.Items.OfType<MenuItem>().Single(item => Equals(item.Header, texts.MenuProjectSaveAll));
        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (save.Visibility, saveAll.Visibility));

        // No two separators in a row: only the one after "Import pack" is left.
        Assert.Equal(1, project.Items.OfType<Separator>().Count(separator => separator.Visibility == Visibility.Visible));
    });

    [Fact] public void The_project_menu_is_hidden_without_projects() => Sta.RunAsync(async () =>
    {
        using var setup = await Create();
        var menus = TopMenus(setup.Window);
        Assert.Equal(AllMenuHeaders(setup.Game.Texts), menus.Select(m => m.Header));
        Assert.Equal(Visibility.Collapsed, menus[0].Visibility);
        Assert.Equal(Visibility.Collapsed, menus[1].Visibility);               // no documents: no edit menu either
        Assert.Equal(Visibility.Collapsed, menus[2].Visibility);                // no game start: no tools menu
        Assert.Equal((Visibility.Visible, Visibility.Visible), (menus[3].Visibility, menus[4].Visibility));
    });

    [Fact] public void The_edit_menu_has_undo_and_redo_with_their_gestures() => Sta.RunAsync(async () =>
    {
        using var game = new TestGame();
        var controller = game.NewController();
        var projects = game.NewProjects(controller);
        var commands = new ProjectsViewModel(projects, new FakeProjectDialogs(), game.Texts);
        var documents = new DocumentsController(new TabsViewModel(game.Texts), projects, new TotalWarModTool.UndoRedo.ActionHistory(),
            game.Runner, new FakeEditDialogs(), game.Log, game.Texts);
        var viewModel = new MainViewModel(game.Texts, game.Paths, _ => { }, () => { }, controller, null, projects, commands, documents);
        await controller.LoadAsync();
        var window = Show(new MainWindow(viewModel, game.Settings));
        var texts = game.Texts;

        Assert.Same(documents, viewModel.Documents);
        Assert.Same(documents.Tabs, viewModel.Tabs);
        var menus = TopMenus(window);
        Assert.Equal(AllMenuHeaders(texts), menus.Select(m => m.Header));
        var edit = menus[1];
        Assert.Equal(Visibility.Visible, edit.Visibility);
        var items = edit.Items.OfType<MenuItem>().ToList();
        Assert.Equal(2, edit.Items.Count);
        Assert.Equal([texts.MenuEditUndo, texts.MenuEditRedo], items.Select(i => i.Header));
        Assert.Equal([documents.UndoCommand, documents.RedoCommand], items.Select(i => i.Command));
        Assert.Equal([texts.MenuEditUndoGesture, texts.MenuEditRedoGesture], items.Select(i => i.InputGestureText));
        Assert.Equal("Ctrl+Z", texts.MenuEditUndoGesture);
        Assert.Equal("Ctrl+Y", texts.MenuEditRedoGesture);

        var bindings = window.InputBindings.OfType<KeyBinding>().ToList();
        Assert.Same(documents.UndoCommand, Assert.Single(bindings, b => b.Key == Key.Z && b.Modifiers == ModifierKeys.Control).Command);
        Assert.Same(documents.RedoCommand, Assert.Single(bindings, b => b.Key == Key.Y && b.Modifiers == ModifierKeys.Control).Command);
    });

    [Fact] public void The_status_bar_shows_the_last_project_message() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts;
        var item = (FrameworkElement)window.FindName("ProjectStatusItem");
        Assert.Equal(Visibility.Collapsed, item.Visibility);

        setup.Main.Dialogs.ProjectAnswer = new ProjectInput("Alpha", setup.Setup.Game.NewFolder("alpha"), "alpha.pack");
        setup.Setup.ViewModel.Projects!.NewProjectCommand.Execute(null);
        Pump(window);

        Assert.Equal(Visibility.Visible, item.Visibility);
        var text = Assert.Single(Descendants<TextBlock>(item));
        Assert.Equal(texts.ProjectCreated("Alpha"), text.Text);
        Assert.Equal(texts.ProjectCreated("Alpha"), text.ToolTip);
    });

    [Fact] public void The_project_menu_has_new_table_and_new_loc_file() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects(withFiles: true);
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts; var main = setup.Setup.ViewModel;
        var project = TopMenus(window)[0];
        var entries = project.Items.Cast<object>().ToList();
        var newTable = project.Items.OfType<MenuItem>().Single(item => Equals(item.Header, texts.FileNewTableTitle));
        var newLoc = project.Items.OfType<MenuItem>().Single(item => Equals(item.Header, texts.FileNewLocTitle));
        var import = project.Items.OfType<MenuItem>().Single(item => Equals(item.Header, texts.MenuProjectImport));

        // Under "Import pack" and a separator, in this order, on the commands of the main view model; a separator follows them.
        Assert.IsType<Separator>(entries[entries.IndexOf(import) + 1]);
        Assert.Equal((entries.IndexOf(import) + 2, entries.IndexOf(import) + 3), (entries.IndexOf(newTable), entries.IndexOf(newLoc)));
        Assert.IsType<Separator>(entries[entries.IndexOf(newLoc) + 1]);
        Assert.Equal(3, project.Items.OfType<Separator>().Count(separator => separator.Visibility == Visibility.Visible));
        Assert.Same(main.NewTableCommand, newTable.Command);
        Assert.Same(main.NewLocCommand, newLoc.Command);
        Assert.Equal((Visibility.Visible, Visibility.Visible), (newTable.Visibility, newLoc.Visibility));

        // No active project: both are off and say why; a disabled entry shows its tool tip.
        project.IsSubmenuOpen = true;
        Pump(window);
        Assert.Equal((false, false), (newTable.IsEnabled, newLoc.IsEnabled));
        project.IsSubmenuOpen = false;
        Assert.Equal((texts.ProjectNoneActive, texts.ProjectNoneActive), (newTable.ToolTip, newLoc.ToolTip));
        Assert.True(ToolTipService.GetShowOnDisabled(newTable));
        Assert.True(ToolTipService.GetShowOnDisabled(newLoc));

        // With an active project they can run, and the tool tip follows.
        setup.Setup.Game.NewProject(setup.Main.Projects, "Alpha");
        project.IsSubmenuOpen = true;
        Pump(window);
        Assert.Equal((true, true), (newTable.IsEnabled, newLoc.IsEnabled));
        project.IsSubmenuOpen = false;
        Assert.Null(newTable.ToolTip);
        Assert.Null(newLoc.ToolTip);
    });

    [Fact] public void The_new_file_entries_are_collapsed_without_the_file_operations() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects();
        var project = TopMenus(setup.Setup.Window)[0];
        var texts = setup.Setup.Game.Texts;

        var newTable = project.Items.OfType<MenuItem>().Single(item => Equals(item.Header, texts.FileNewTableTitle));
        var newLoc = project.Items.OfType<MenuItem>().Single(item => Equals(item.Header, texts.FileNewLocTitle));
        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (newTable.Visibility, newLoc.Visibility));

        // The separator after them goes with them, so no two separators stand in a row.
        Assert.Equal(2, project.Items.OfType<Separator>().Count(separator => separator.Visibility == Visibility.Visible));
    });

    [Fact] public void The_status_bar_shows_the_last_file_message() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects(withFiles: true);
        var window = setup.Setup.Window; var texts = setup.Setup.Game.Texts;
        var item = (FrameworkElement)window.FindName("ProjectStatusItem");
        setup.Setup.Game.NewProject(setup.Main.Projects, "Alpha");
        Assert.Equal(Visibility.Collapsed, item.Visibility);

        setup.Main.FileDialogs!.NameAnswers.Enqueue("mine");
        setup.Setup.ViewModel.NewLocCommand.Execute(null);
        Pump(window);

        var created = texts.FileCreatedStatus(@"text\db\mine.loc.tsv");
        Assert.Equal(Visibility.Visible, item.Visibility);
        var text = Assert.Single(Descendants<TextBlock>(item));
        Assert.Equal((created, created), (text.Text, text.ToolTip));
    });

    [Fact] public void The_status_bar_shows_the_chain_of_the_active_project_and_hides_it_without_one() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateWithProjects(withFiles: true);
        var item = (StatusBarItem)setup.Setup.Window.FindName("ChainItem");
        var separator = (StatusBarItem)setup.Setup.Window.FindName("ChainSeparator");
        Assert.Equal(Visibility.Collapsed, item.Visibility);                      // no Chain set, no project
        Assert.Equal(Visibility.Collapsed, separator.Visibility);                 // no lone divider at the start of the status bar
        var chain = new BuildChainViewModel(setup.Main.Projects, setup.Main.Main.Projects!, setup.Setup.Controller, setup.Main.Main.Tabs,
            setup.Main.Documents!, _ => Task.CompletedTask, null, setup.Setup.Game.Log, setup.Setup.Game.Texts);
        setup.Setup.ViewModel.Chain = chain;
        setup.Setup.Game.NewProject(setup.Main.Projects, "Flo");
        await chain.RefreshAsync(); Pump(setup.Setup.Window);
        Assert.Equal(Visibility.Visible, item.Visibility);
        Assert.Equal(Visibility.Visible, separator.Visibility);
        var buttons = Descendants<Button>(item).ToList();
        Assert.Equal(chain.Steps.Select(s => s.Text), buttons.Select(b => b.Content));
        Assert.Equal(FontWeights.Bold, buttons[2].FontWeight);                   // Build is next
        Assert.Same(chain.Steps[2].Command, buttons[2].Command);
    });
}
