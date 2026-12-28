using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using TotalWarModTool.App.Shell;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

// The tile bar and the small toolbar: only the wiring of the shell controls to the view model and the settings. What each entry runs and
// says comes from the view model (ToolbarBindingFor, TileBindingFor, ToolbarToolTip); how the bars look comes from the shell controls.
public partial class MainWindow
{
    // A changed position goes through ApplyToolbarPosition (dock and border), which builds the toolbar as well.
    private static readonly string[] ToolbarRebuildTriggers =
    [
        nameof(GlobalSettings.ToolbarOrder), nameof(GlobalSettings.HiddenToolbarItems), nameof(GlobalSettings.ToolbarLabelsVisible),
    ];

    // The properties of the view model whose change can change a toolbar tool tip (the reasons of ToolbarBindingFor); the reasons of
    // "New project" and "Open project" change together with them (RaiseProjectReasonsChanged).
    private static readonly string[] ToolbarToolTipTriggers =
    [
        nameof(MainViewModel.ProjectBuildToolTip), nameof(MainViewModel.ProjectBuildAndInstallToolTip), nameof(MainViewModel.ProjectImportToolTip),
        nameof(MainViewModel.ProjectSaveToolTip), nameof(MainViewModel.ProjectNewFileToolTip), nameof(MainViewModel.ProjectNewTableToolTip),
    ];

    // The settings that lay out the tab view (bars and tint); the window hands them to the tab list.
    private static readonly string[] TabLayoutTriggers =
    [
        nameof(GlobalSettings.PathBarVisible), nameof(GlobalSettings.FilterBarVisible), nameof(GlobalSettings.ColorizeWholeTab),
    ];

    // One element per toolbar id, created once; every build places these same elements: a button per id the view model has a command for,
    // and the toggle of the filter bar.
    private readonly Dictionary<string, FrameworkElement> _toolbarPool = new(StringComparer.Ordinal);
    private MainViewModel _shell = null!;
    private GlobalSettings _settings = null!;
    private ToolbarPositionGrip _grip = null!;

    // The wizards whose commands the tile bar listens to; the composition root may set them after the window exists.
    private ObjectWizardController? _wiredWizards;

    // The game start whose changes the split button, the start tile and the tool tips follow; set like the wizards.
    private LaunchViewModel? _wiredLaunch;

    // The crash report entry whose reason and badge the tile follows; set like the wizards.
    private ToolEntryViewModel? _wiredGameCrash;

    // The check entry whose reason the tile follows; set like the wizards.
    private ToolEntryViewModel? _wiredProjectCheck;

    private void InitializeShell(MainViewModel viewModel, GlobalSettings settings)
    {
        _shell = viewModel;
        _settings = settings;
        var texts = viewModel.Texts;

        TileBarControl.Bind(settings, new TileSource(texts.TileLabel, texts.TileTip,
            IsTileOffered, IsTileEnabled, TileDisabledTip, _ => null));
        TileBarControl.TileClicked += (_, id) => TileCommand(id)?.Execute(null);
        WireWizards();
        WireGameCrash();
        WireProjectCheck();

        foreach (var id in ToolbarCatalog.All)
        {
            if (CreateToolbarElement(id) is { } element)
            {
                _toolbarPool[id] = element;
            }
        }

        WireLaunch();

        ApplyTabLayout();

        _grip = new ToolbarPositionGrip(() => settings.ToolbarPosition, texts.ToolbarPositionLabel, texts.ToolbarPositionTitle);
        _grip.PositionChosen += (_, position) => settings.ToolbarPosition = position;
        ApplyToolbarPosition();

        DockPane = new DockPane(texts);
        DockHost.Content = DockPane;

        // A pane shown before the window had its size (start-up with docked tools) takes its width again from the real size.
        Loaded += (_, _) =>
        {
            if (DockHost.Visibility == Visibility.Visible)
            {
                SetDockPaneVisible(true);
            }
        };

        settings.Changed += OnShellSettingsChanged;
        viewModel.PropertyChanged += OnShellViewModelChanged;
        texts.PropertyChanged += (_, _) => OnShellTextsChanged();
    }

    /// <summary>The dock pane at the right of the tabs; the composition root builds the <see cref="DockController"/> over it.</summary>
    internal DockPane DockPane { get; private set; } = null!;

    /// <summary>
    /// Shows or hides the dock pane with its splitter. Shown, the pane takes the stored width, but never so much that the tabs keep less than
    /// their 150 px; hidden, both columns give their room back.
    /// </summary>
    internal void SetDockPaneVisible(bool visible)
    {
        var columns = Layout.ColumnDefinitions;
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        DockSplitter.Visibility = visibility;
        DockHost.Visibility = visibility;
        if (!visible)
        {
            columns[3].Width = new GridLength(0);
            columns[4].MinWidth = 0;
            columns[4].Width = new GridLength(0);
            return;
        }

        // The splitter cannot squeeze the pane below the minimum of the settings either, unless the window has no room for it.
        var cap = DockWidthCap();
        columns[3].Width = new GridLength(DockSplitterWidth);
        columns[4].MinWidth = Math.Min(DockMinWidth, cap);
        columns[4].Width = new GridLength(Math.Min(_settings.DockWidth, cap));
    }

    private const double DockSplitterWidth = 5;

    // The smallest width GlobalSettings.DockWidth keeps.
    private const double DockMinWidth = 200;

    // The tabs keep their minimum width; the room of the layout is the grid's width once it is laid out, before that the window's.
    private double DockWidthCap()
    {
        var columns = Layout.ColumnDefinitions;
        var total = Layout.ActualWidth > 0 ? Layout.ActualWidth : ActualWidth > 0 ? ActualWidth : Width;
        if (!double.IsFinite(total))
        {
            return double.PositiveInfinity;
        }

        var explorer = columns[0].ActualWidth > 0 ? columns[0].ActualWidth : columns[0].Width.Value;
        var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : columns[1].Width.Value;
        return Math.Max(0, total - explorer - splitter - columns[2].MinWidth - DockSplitterWidth);
    }

    // The end of a drag of the dock splitter stores the width of the pane.
    private void OnDockSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!e.Canceled)
        {
            _settings.DockWidth = Layout.ColumnDefinitions[4].ActualWidth;
        }
    }

    /// <summary>Builds the toolbar from the pool in the order and with the visibility of the settings; vertical at the left and the right, without labels there.</summary>
    private void BuildToolbar()
    {
        var vertical = _settings.ToolbarPosition is ToolbarPosition.Left or ToolbarPosition.Right;
        var showLabel = !vertical && _settings.ToolbarLabelsVisible;
        foreach (var element in _toolbarPool.Values)
        {
            if (ContentOf(element) is { } content && ToolbarItemView.LabelOf(content) is { } label)
            {
                label.Visibility = showLabel ? Visibility.Visible : Visibility.Collapsed;
            }

            // The playset beside the start button shows also with labels off; only the vertical toolbar has no room for it, nor for the
            // arrow beside the button, so the arrow goes under it there.
            if (element is SplitButtonView split)
            {
                split.LabelVisible = !vertical;
                split.Vertical = vertical;
            }
        }

        var panel = ToolbarBuilder.Build(new ToolbarBuild(_settings.ToolbarOrder,
            id => ToolbarCatalog.IsSeparator(id) || _settings.IsToolbarItemVisible(id), id => _toolbarPool.GetValueOrDefault(id), vertical, _grip,
            MoveToolbarItem));
        ToolbarHost.Child = vertical
            ? new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = panel }
            : panel;
    }

    /// <summary>Docks the toolbar at the side of the settings, with its border towards the work area, and builds it.</summary>
    private void ApplyToolbarPosition()
    {
        var (dock, border) = _settings.ToolbarPosition switch
        {
            ToolbarPosition.Left => (Dock.Left, new Thickness(0, 0, 1, 0)),
            ToolbarPosition.Right => (Dock.Right, new Thickness(1, 0, 0, 0)),
            ToolbarPosition.Bottom => (Dock.Bottom, new Thickness(0, 1, 0, 0)),
            _ => (Dock.Top, new Thickness(0, 0, 0, 1)),
        };
        DockPanel.SetDock(ToolbarHost, dock);
        ToolbarHost.BorderThickness = border;
        ToolbarHost.Padding = new Thickness(2);
        BuildToolbar();
    }

    // The filter bar switches a setting: a toggle that writes it on a click and follows it (OnShellSettingsChanged). An entry with a menu (the
    // game start) is a split button. Every other entry is a button of the command of the view model; null when it has none.
    private FrameworkElement? CreateToolbarElement(string id)
    {
        if (ToolbarCatalog.KindOf(id) == ToolbarItemKind.ButtonWithMenu)
        {
            return _shell.ToolbarBindingFor(id) is { } withMenu ? CreateSplitButton(id, withMenu) : null;
        }

        if (id == ToolbarItemIds.FilterBar)
        {
            var toggle = new ToggleButton
            {
                Content = ToolbarItemView.Content(id, _shell.Texts.ToolbarLabel(id), showLabel: true),
                IsChecked = _settings.FilterBarVisible,
                Focusable = false,
                Tag = id,
                ToolTip = _shell.ToolbarToolTip(id),
            };
            toggle.Click += (_, _) => _settings.FilterBarVisible = toggle.IsChecked == true;
            ToolTipService.SetShowOnDisabled(toggle, true);
            return toggle;
        }

        return _shell.ToolbarBindingFor(id) is { } binding ? CreateToolbarButton(id, binding) : null;
    }

    private Button CreateToolbarButton(string id, EntryBinding binding)
    {
        // Not focusable: the grid keeps its selection and its keys after a click.
        var button = new Button
        {
            Content = ToolbarItemView.Content(id, binding.Label, showLabel: true),
            Command = binding.Command,
            Focusable = false,
            Tag = id,
            ToolTip = _shell.ToolbarToolTip(id),
        };
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }

    // The menu is built on every opening from the current launch view model; the label shows its playset (UpdateLaunchLabel).
    private SplitButtonView CreateSplitButton(string id, EntryBinding binding)
    {
        var split = new SplitButtonView(ToolbarItemView.Content(id, binding.Label, showLabel: true), binding.Command, () => LaunchMenuBuilder.Build(_shell.Launch!))
        {
            Tag = id,
        };
        split.Main.ToolTip = _shell.ToolbarToolTip(id);
        ToolTipService.SetShowOnDisabled(split.Main, true);
        split.Label.Text = _shell.Launch?.PlaysetLabelText ?? string.Empty;
        return split;
    }

    // The content built by ToolbarItemView of a toolbar element: of the button or toggle, or of the main button of a split button.
    private static FrameworkElement? ContentOf(FrameworkElement element) => element switch
    {
        ContentControl { Content: FrameworkElement content } => content,
        SplitButtonView { Main.Content: FrameworkElement content } => content,
        _ => null,
    };

    private void MoveToolbarItem(string dragged, string target)
    {
        var order = _settings.ToolbarOrder.ToList();
        if (ReorderList.MoveNextTo(order, dragged, target))
        {
            _settings.ToolbarOrder = order;
        }
    }

    private void UpdateToolbarToolTips()
    {
        foreach (var (id, element) in _toolbarPool)
        {
            // The tool tip of a split button sits on its main button only: arrow and label have none.
            var target = element is SplitButtonView split ? split.Main : element;
            target.ToolTip = _shell.ToolbarToolTip(id);
        }
    }

    private void UpdateLaunchLabel()
    {
        if (_toolbarPool.GetValueOrDefault(ToolbarItemIds.StartGame) is SplitButtonView split)
        {
            split.Label.Text = _shell.Launch?.PlaysetLabelText ?? string.Empty;
        }
    }

    private ICommand? TileCommand(string id) => _shell.TileBindingFor(id)?.Command;

    // The start and playsets tiles need the game start, the catalog and search tiles the tools, the crash report and check tiles their entry and
    // the tools, the others the wizards.
    private bool IsTileOffered(string id) => id switch
    {
        TileIds.StartGame or TileIds.Playsets => _shell.HasLaunch,
        TileIds.Catalog or TileIds.Search => _shell.HasTools,
        TileIds.CrashReport => _shell.HasGameCrash,
        TileIds.ProjectCheck => _shell.HasProjectCheck,
        _ => _shell.HasWizards,
    };

    private bool IsTileEnabled(string id) => TileCommand(id)?.CanExecute(null) ?? false;

    private string? TileDisabledTip(string id) => _shell.TileBindingFor(id)?.Reason?.Invoke();

    // Moves the listening from the commands of the old wizards to those of the new ones and rebuilds the tiles (offered only with wizards).
    private void WireWizards()
    {
        if (_wiredWizards is { } old)
        {
            old.NewBuildingCommand.CanExecuteChanged -= OnWizardStateChanged;
            old.NewTraitCommand.CanExecuteChanged -= OnWizardStateChanged;
        }

        _wiredWizards = _shell.Wizards;
        if (_wiredWizards is { } wizards)
        {
            wizards.NewBuildingCommand.CanExecuteChanged += OnWizardStateChanged;
            wizards.NewTraitCommand.CanExecuteChanged += OnWizardStateChanged;
        }

        RebuildTiles();
    }

    private void OnWizardStateChanged(object? sender, EventArgs e) => TileBarControl.RefreshState();

    // Moves the listening from the old launch view model to the new one and puts a split button of the new command into the pool; none
    // without a launch view model. The caller builds the toolbar and the tiles.
    private void WireLaunch()
    {
        if (_wiredLaunch is { } old)
        {
            old.PropertyChanged -= OnLaunchChanged;
        }

        _wiredLaunch = _shell.Launch;
        if (_wiredLaunch is { } launch)
        {
            launch.PropertyChanged += OnLaunchChanged;
        }

        _toolbarPool.Remove(ToolbarItemIds.StartGame);
        if (CreateToolbarElement(ToolbarItemIds.StartGame) is { } element)
        {
            _toolbarPool[ToolbarItemIds.StartGame] = element;
        }
    }

    // Puts buttons of the new commands for the catalog and the search into the pool; none without the tools. The caller builds the toolbar
    // and the tiles.
    private void WireTools()
    {
        foreach (var id in new[] { ToolbarItemIds.Catalog, ToolbarItemIds.Search })
        {
            _toolbarPool.Remove(id);
            if (CreateToolbarElement(id) is { } element)
            {
                _toolbarPool[id] = element;
            }
        }
    }

    // Moves the listening from the old crash report entry to the new one, takes over its badge (none without an entry) and rebuilds the tiles.
    private void WireGameCrash()
    {
        Rewire(ref _wiredGameCrash, _shell.GameCrash, OnGameCrashChanged);
        TileBarControl.SetBadge(TileIds.CrashReport, _wiredGameCrash?.Badge ?? 0);
        RebuildTiles();
    }

    private void OnGameCrashChanged(object? sender, PropertyChangedEventArgs e)
    {
        TileBarControl.SetBadge(TileIds.CrashReport, _wiredGameCrash?.Badge ?? 0);
        TileBarControl.RefreshState();
    }

    // Moves the listening from the old check entry to the new one and rebuilds the tiles.
    private void WireProjectCheck()
    {
        Rewire(ref _wiredProjectCheck, _shell.ProjectCheck, OnProjectCheckChanged);
        RebuildTiles();
    }

    private void OnProjectCheckChanged(object? sender, PropertyChangedEventArgs e) => TileBarControl.RefreshState();

    private static void Rewire(ref ToolEntryViewModel? wired, ToolEntryViewModel? entry, PropertyChangedEventHandler handler)
    {
        if (wired is not null)
        {
            wired.PropertyChanged -= handler;
        }

        wired = entry;
        if (wired is not null)
        {
            wired.PropertyChanged += handler;
        }
    }

    // The reason, the playset and the tool tip of the start changed: tile state, tool tips and the label follow without a rebuild.
    private void OnLaunchChanged(object? sender, PropertyChangedEventArgs e)
    {
        TileBarControl.RefreshState();
        UpdateToolbarToolTips();
        UpdateLaunchLabel();
    }

    private void RebuildTiles()
    {
        TileBarControl.Rebuild();
        AttachLaunchTileMenu();
        ApplyTileBarVisibility();
    }

    // The start tile opens the menu of the game start on a right click, like the split button. A rebuild of the tile bar makes new tiles, so
    // this runs after every rebuild: the window's own ones (RebuildTiles) and those of the bar on a tile setting (OnShellSettingsChanged).
    private void AttachLaunchTileMenu()
    {
        if (_shell.Launch is null || !TileBarControl.IsVisibleTile(TileIds.StartGame))
        {
            return;
        }

        var tile = TileBarControl.TileButton(TileIds.StartGame);
        if (tile.ContextMenu is null)
        {
            SplitButtonView.AttachFreshContextMenu(tile, () => LaunchMenuBuilder.Build(_shell.Launch!));
        }
    }

    private void ApplyTileBarVisibility() =>
        TileBarControl.Visibility = _settings.TileBarVisible && (_shell.HasWizards || _shell.HasLaunch || _shell.HasTools) ? Visibility.Visible : Visibility.Collapsed;

    private void OnShellSettingsChanged(object? sender, string name)
    {
        if (name == nameof(GlobalSettings.TileBarVisible))
        {
            ApplyTileBarVisibility();
        }
        else if (name == nameof(GlobalSettings.ToolbarPosition))
        {
            ApplyToolbarPosition();
        }
        else if (ToolbarRebuildTriggers.Contains(name, StringComparer.Ordinal))
        {
            BuildToolbar();
        }
        else if (TabLayoutTriggers.Contains(name, StringComparer.Ordinal))
        {
            ApplyTabLayout();
        }
        else if (name == nameof(GlobalSettings.Theme))
        {
            // The colours of the built-in categories follow the theme; the applier has switched it already (it listens since before this window).
            _shell.Tabs.Categories?.Refresh();
            _shell.Tabs.Filter?.Refresh();
        }

        // The tile bar rebuilds itself on its settings, in a handler that was added before this one (TileBarControl.Bind in InitializeShell).
        AttachLaunchTileMenu();
    }

    // The bars and the tint of the tab view follow the settings; so does the toggle of the filter bar, whoever changed the setting.
    private void ApplyTabLayout()
    {
        var tabs = _shell.Tabs;
        tabs.PathBarVisible = _settings.PathBarVisible;
        tabs.FilterBarVisible = _settings.FilterBarVisible;
        tabs.ColorizeWholeTab = _settings.ColorizeWholeTab;
        if (_toolbarPool.GetValueOrDefault(ToolbarItemIds.FilterBar) is ToggleButton toggle)
        {
            toggle.IsChecked = _settings.FilterBarVisible;
        }
    }

    // The reasons of the toolbar live in properties of the view model (ToolbarToolTipTriggers); other changes leave the tool tips alone.
    private void OnShellViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        var all = string.IsNullOrEmpty(e.PropertyName);
        if (all || e.PropertyName == nameof(MainViewModel.Wizards))
        {
            WireWizards();
        }

        if (all || e.PropertyName == nameof(MainViewModel.Launch))
        {
            WireLaunch();
            BuildToolbar();
            RebuildTiles();
        }

        if (all || e.PropertyName == nameof(MainViewModel.Tools))
        {
            WireTools();
            BuildToolbar();
            RebuildTiles();
        }

        if (all || e.PropertyName == nameof(MainViewModel.GameCrash))
        {
            WireGameCrash();
        }

        if (all || e.PropertyName == nameof(MainViewModel.ProjectCheck))
        {
            WireProjectCheck();
        }

        if (all || ToolbarToolTipTriggers.Contains(e.PropertyName, StringComparer.Ordinal))
        {
            UpdateToolbarToolTips();
        }
    }

    private void OnShellTextsChanged()
    {
        foreach (var (id, element) in _toolbarPool)
        {
            if (ContentOf(element) is { } content)
            {
                ToolbarItemView.SetLabel(content, _shell.Texts.ToolbarLabel(id));
            }
        }

        UpdateToolbarToolTips();
        UpdateLaunchLabel();

        // Names and labels of the categories come from the texts.
        _shell.Tabs.Categories?.Refresh();
        _shell.Tabs.Filter?.Refresh();
        _grip.ToolTip = _shell.Texts.ToolbarPositionTitle;
        RebuildTiles();
    }
}
