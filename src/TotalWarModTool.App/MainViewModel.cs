using System.Windows.Input;
using TotalWarModTool.App.Shell;
using TotalWarModTool.Schema;
using TotalWarModTool.Settings;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>View model of the main window.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly WorkspaceController _workspace;
    private readonly ProjectsController? _projects;
    private readonly ProjectFilesViewModel? _projectFiles;
    private readonly RelayCommand _refreshCommand;
    private readonly RelayCommand _newTableCommand;
    private readonly RelayCommand _newLocCommand;
    private ResolvedSchema? _seenSchema;
    private PackCatalogResult? _seenCatalog;
    private GameStatus _seenStatus;
    private ObjectWizardController? _wizards;
    private BuildChainViewModel? _chain;
    private ToolsViewModel? _tools;
    private LaunchViewModel? _launch;
    private ToolEntryViewModel? _gameCrash;
    private ToolEntryViewModel? _projectCheck;
    private UpdateBarViewModel? _updateBar;
    private ICommand? _checkForUpdatesCommand;
    private ICommand? _openChangelogCommand;

    // Which of the view models that report to the project status item said something last: the project commands, the file commands or the game start.
    private StatusSource _statusSource = StatusSource.Projects;

    private enum StatusSource { Projects, Files, Launch }

    /// <param name="openFolder">Opens a folder in the file explorer. Passed in so the view model stays free of processes and tests need no explorer.</param>
    /// <param name="openSettings">Opens the settings window (or activates it if it is open). Passed in so the view model knows no windows.</param>
    /// <param name="workspace">The state of the game. The explorer, the tabs and the status line are built on it.</param>
    /// <param name="openGameSettings">Opens the settings window on the page "Game". The explorer uses it for its button; null: the explorer uses <paramref name="openSettings"/>.</param>
    /// <param name="projects">The mod projects of the game; null: the app has no projects (no menu, no group in the explorer).</param>
    /// <param name="projectCommands">The project commands the menu, the hotkeys and the context menus use; null without projects.</param>
    /// <param name="documents">The editable documents, undo and redo; null: no menu "Edit". The window shows its tab list (<see cref="DocumentsController.Tabs"/>).</param>
    /// <param name="projectFiles">The file commands of the projects; null: no menu entries for new files, no context menu entries for files. Their results go to the project status item.</param>
    public MainViewModel(AppTexts texts, AppPaths paths, Action<string> openFolder, Action openSettings,
        WorkspaceController workspace, Action? openGameSettings = null, ProjectsController? projects = null, ProjectsViewModel? projectCommands = null,
        DocumentsController? documents = null, ProjectFilesViewModel? projectFiles = null)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        Texts = texts;
        _workspace = workspace;
        _projects = projects;
        _projectFiles = projectFiles;
        Projects = projectCommands;
        Documents = documents;
        OpenSettingsCommand = new RelayCommand(openSettings);
        OpenLogFolderCommand = new RelayCommand(() => openFolder(paths.LogDirectory));

        // async void on purpose, as for every command that starts an operation: the view model of the files handles its failures.
        _newTableCommand = new RelayCommand(async () =>
        {
            if (_projects?.ActiveId is { } id)
            {
                await _projectFiles!.NewTableAsync(id);
            }
        }, () => _projectFiles is not null && ProjectNewTableToolTip is null);
        _newLocCommand = new RelayCommand(async () =>
        {
            if (_projects?.ActiveId is { } id)
            {
                await _projectFiles!.NewLocAsync(id);
            }
        }, () => _projectFiles is not null && ProjectNewFileToolTip is null);

        // The controller works on the tab list, so the window must show that very list.
        Tabs = documents?.Tabs ?? new TabsViewModel(texts);
        Explorer = new ExplorerViewModel(workspace, texts, OpenEntryAsync, openGameSettings ?? openSettings, projects, projectCommands, OpenProjectFileAsync,
            projectFiles);
        RowCommands = new RowCommandsViewModel(Tabs, texts);
        Tabs.RowCommands = RowCommands;

        // async void on purpose, as for every command that starts an operation: the controller handles its failures, a surprise reaches the global handler.
        // After the packs, the projects are read again (their files may have changed outside), and the open ones are listed again silently.
        _refreshCommand = new RelayCommand(async () =>
        {
            await workspace.RefreshAsync();
            if (projects is not null)
            {
                projects.Reload();
                await Explorer.RefreshProjectFilesAsync();
            }

            // Also the open project files: a file that another program changed does not change the state of its project, so
            // ProjectsController.Changed is not raised for it. Silent, like the check when the window is activated.
            if (documents is not null)
            {
                await documents.CheckExternalChangesAsync();
            }
        }, () => workspace.CanStartOperation && workspace.Profile is not null);
        workspace.PackChanged += (_, pack) => Tabs.MarkStale(pack.Path);
        _seenSchema = workspace.Schema;
        _seenCatalog = workspace.Catalog;
        _seenStatus = workspace.Status;
        workspace.Changed += (_, _) =>
        {
            // Another schema than the one seen at the last change: what the open tables show was decoded with the old one.
            var schema = workspace.Schema;
            if (_seenSchema is not null && SchemaDiffers(_seenSchema, schema))
            {
                Tabs.MarkSchemaStale();
            }

            _seenSchema = schema;
            MarkMissingSources();
            _refreshCommand.RaiseCanExecuteChanged();
            RaiseStatusChanged();
        };

        // The status line is built from texts: a language switch changes all of it.
        texts.PropertyChanged += (_, _) =>
        {
            RaiseStatusChanged();
            RaiseProjectReasonsChanged();
        };

        if (projects is not null)
        {
            projects.Changed += (_, _) => CloseTabsOfRemovedProjects();
        }

        // The menu of a project says why it cannot be removed while a tab of it has unsaved changes: that reason changes with them, and with a
        // value that is typed into a cell and not committed yet.
        if (documents is not null)
        {
            documents.ModifiedChanged += (_, _) => Explorer.RefreshProjectActions();
            documents.PendingEditChanged += (_, _) => Explorer.RefreshProjectActions();
        }

        if (projects is not null && projectCommands is not null)
        {
            // The status bar shows the result of the last project command; the menu says why Build is disabled.
            projectCommands.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(ProjectsViewModel.StatusMessage) or null)
                {
                    _statusSource = StatusSource.Projects;
                    RaiseProjectStatusChanged();
                }
            };
            projects.Changed += (_, _) => RaiseProjectReasonsChanged();
            projects.OperationStateChanged += (_, _) => RaiseProjectReasonsChanged();

            // The result of a file command is shown in the same place. The one that changed last wins, also when it changed to nothing: a command that
            // starts clears its message, and an older message of the other kind must not come back in its place.
            if (projectFiles is not null)
            {
                projectFiles.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(ProjectFilesViewModel.StatusMessage) or null)
                    {
                        _statusSource = StatusSource.Files;
                        RaiseProjectStatusChanged();
                    }
                };
            }
        }
    }

    public AppTexts Texts { get; }

    public ExplorerViewModel Explorer { get; }

    public TabsViewModel Tabs { get; }

    /// <summary>The row commands of the toolbar; they act on the selected tab and say why they are disabled.</summary>
    public RowCommandsViewModel RowCommands { get; }

    /// <summary>The project commands; null when the app has no projects.</summary>
    public ProjectsViewModel? Projects { get; }

    /// <summary>The menu "Project" is shown.</summary>
    public bool HasProjects => Projects is not null;

    /// <summary>The editable documents with undo and redo; null when the app has no projects.</summary>
    public DocumentsController? Documents { get; }

    /// <summary>The menu "Edit" is shown.</summary>
    public bool HasDocuments => Documents is not null;

    /// <summary>
    /// The wizards of the tile bar; set by the composition root after the object controllers exist, null before and in tests without them. The
    /// main window follows a change (it takes the commands of the new value and rebuilds the tile bar).
    /// </summary>
    public ObjectWizardController? Wizards
    {
        get => _wizards;
        set
        {
            if (SetProperty(ref _wizards, value))
            {
                OnPropertyChanged(nameof(HasWizards));
            }
        }
    }

    /// <summary>The wizard tiles are offered.</summary>
    public bool HasWizards => _wizards is not null;

    /// <summary>
    /// The game start of the toolbar, the tile bar and the menu "Tools"; set by the composition root, null before and in tests without it. Its
    /// result goes to the project status item. The main window follows a change (it builds the split button and the tile anew).
    /// </summary>
    public LaunchViewModel? Launch
    {
        get => _launch;
        set
        {
            var old = _launch;
            if (SetProperty(ref _launch, value))
            {
                if (old is not null)
                {
                    old.PropertyChanged -= OnLaunchPropertyChanged;
                }

                if (value is not null)
                {
                    value.PropertyChanged += OnLaunchPropertyChanged;
                }

                OnPropertyChanged(nameof(HasLaunch));
                OnPropertyChanged(nameof(HasToolsMenu));
            }
        }
    }

    /// <summary>The game start is offered (split button, tile, menu "Tools").</summary>
    public bool HasLaunch => _launch is not null;

    /// <summary>
    /// The commands of the catalog and search windows for the tiles, the toolbar, the menu "Tools" and the shortcuts; set by the composition
    /// root, null before and in tests without it. The main window follows a change (it builds the toolbar entries and the tiles anew).
    /// </summary>
    public ToolsViewModel? Tools
    {
        get => _tools;
        set
        {
            if (SetProperty(ref _tools, value))
            {
                OnPropertyChanged(nameof(HasTools));
                OnPropertyChanged(nameof(HasToolsMenu));
                OnPropertyChanged(nameof(HasGameCrash));
                OnPropertyChanged(nameof(HasProjectCheck));
            }
        }
    }

    /// <summary>The catalog and search entries are offered (tiles, toolbar, menu "Tools").</summary>
    public bool HasTools => _tools is not null;

    /// <summary>
    /// The entry of the crash report of the game for the tile and the menu "Tools"; set by the composition root, null before and when the game
    /// has no crash report. The main window follows a change (it builds the tiles anew and follows the badge).
    /// </summary>
    public ToolEntryViewModel? GameCrash
    {
        get => _gameCrash;
        set
        {
            if (SetProperty(ref _gameCrash, value))
            {
                OnPropertyChanged(nameof(HasGameCrash));
            }
        }
    }

    /// <summary>The crash report entry is offered (tile, menu "Tools"): there is an entry and there are the tools.</summary>
    public bool HasGameCrash => _gameCrash is not null && HasTools;

    /// <summary>
    /// The entry of the check of the projects for the tile and the menu "Tools"; set by the composition root, null before. The main window
    /// follows a change (it builds the tiles anew).
    /// </summary>
    public ToolEntryViewModel? ProjectCheck
    {
        get => _projectCheck;
        set
        {
            if (SetProperty(ref _projectCheck, value))
            {
                OnPropertyChanged(nameof(HasProjectCheck));
            }
        }
    }

    /// <summary>The check entry is offered (tile, menu "Tools"): there is an entry and there are the tools.</summary>
    public bool HasProjectCheck => _projectCheck is not null && HasTools;

    /// <summary>The menu "Tools" is shown: it holds the game start and the playsets, and the catalog and search.</summary>
    public bool HasToolsMenu => HasLaunch || HasTools;

    /// <summary>
    /// The build chain of the active project for the status bar; set by the composition root, null before and in tests without it (the status
    /// bar then shows nothing of it).
    /// </summary>
    public BuildChainViewModel? Chain
    {
        get => _chain;
        set => SetProperty(ref _chain, value);
    }

    /// <summary>The bar about updates below the menu; set by the composition root, null before and in tests without it (no bar then).</summary>
    public UpdateBarViewModel? UpdateBar
    {
        get => _updateBar;
        set => SetProperty(ref _updateBar, value);
    }

    /// <summary>The search for updates of the menu "Help"; set by the composition root, null before and when the self-update is not available.</summary>
    public ICommand? CheckForUpdatesCommand
    {
        get => _checkForUpdatesCommand;
        set
        {
            if (SetProperty(ref _checkForUpdatesCommand, value))
            {
                OnPropertyChanged(nameof(HasCheckForUpdates));
                OnPropertyChanged(nameof(HasHelpSeparator));
            }
        }
    }

    /// <summary>The menu entry for the search for updates is shown.</summary>
    public bool HasCheckForUpdates => _checkForUpdatesCommand is not null;

    /// <summary>Opens the changelog from the menu "Help"; set by the composition root, null before and in tests without it.</summary>
    public ICommand? OpenChangelogCommand
    {
        get => _openChangelogCommand;
        set
        {
            if (SetProperty(ref _openChangelogCommand, value))
            {
                OnPropertyChanged(nameof(HasChangelog));
                OnPropertyChanged(nameof(HasHelpSeparator));
            }
        }
    }

    /// <summary>The menu entry for the changelog is shown.</summary>
    public bool HasChangelog => _openChangelogCommand is not null;

    /// <summary>The separator above the log folder is shown: there is an entry before it.</summary>
    public bool HasHelpSeparator => HasCheckForUpdates || HasChangelog;

    /// <summary>The first line of the result of the last project command, for the status bar; null when there is none.</summary>
    public string? ProjectStatusLine
    {
        get
        {
            var message = ProjectStatusMessage;
            if (string.IsNullOrEmpty(message))
            {
                return null;
            }

            var end = message.IndexOfAny(['\r', '\n']);
            return end < 0 ? message : message[..end];
        }
    }

    /// <summary>The whole result of the last project command: it can have several lines. Null when there is none.</summary>
    public string? ProjectStatusToolTip => string.IsNullOrEmpty(ProjectStatusMessage) ? null : ProjectStatusMessage;

    // The message of the project commands, the file commands or the game start, whichever spoke last.
    private string? ProjectStatusMessage => _statusSource switch
    {
        StatusSource.Files => _projectFiles?.StatusMessage,
        StatusSource.Launch => _launch?.StatusMessage,
        _ => Projects?.StatusMessage,
    };

    public bool HasProjectStatus => ProjectStatusLine is not null;

    /// <summary>Why "Build" of the menu is disabled (no game profile, no active project, an unusable project, no schema, or another operation runs); null when it can run.</summary>
    public string? ProjectBuildToolTip => ProjectReason(Projects?.BuildDisabledReason(_projects?.ActiveId));

    /// <summary>Why "Build and install" of the menu is disabled (as for Build, and no game folder or a project list that cannot be saved); null when it can run.</summary>
    public string? ProjectBuildAndInstallToolTip => ProjectReason(Projects?.InstallDisabledReason(_projects?.ActiveId));

    /// <summary>Why "Import pack" of the menu is disabled (no game profile, the game's table versions are not usable, or another operation runs); null when it can run.</summary>
    public string? ProjectImportToolTip => ProjectReason(Projects?.ImportDisabledReason);

    /// <summary>
    /// The tool tip of "Save" and "Save all" of the menu: "busy" while another operation runs, else null. Having nothing to save needs no
    /// explanation, and the busy test is the one the commands use, so the tool tip and the state of the entry agree.
    /// </summary>
    public string? ProjectSaveToolTip => Documents is null || _projects is null || _projects.CanStartOperation ? null : Texts.ProjectBusy;

    /// <summary>The menu entries "New table" and "New loc file" are shown.</summary>
    public bool HasProjectFiles => _projectFiles is not null;

    /// <summary>Asks for a table and a name and creates the table in the active project. Disabled with <see cref="ProjectNewTableToolTip"/>.</summary>
    public ICommand NewTableCommand => _newTableCommand;

    /// <summary>Asks for a name and creates a loc file in the active project. Disabled with <see cref="ProjectNewFileToolTip"/>.</summary>
    public ICommand NewLocCommand => _newLocCommand;

    /// <summary>
    /// Why "New table" of the menu is disabled (no game profile, no active project, an unusable project, the game's table versions are not usable,
    /// or another operation runs); null when it can run.
    /// </summary>
    public string? ProjectNewTableToolTip => ProjectReason(_projects?.ActiveId is { } id ? _projectFiles?.NewTableDisabledReason(id) : Texts.ProjectNoneActive);

    /// <summary>Why "New loc file" of the menu is disabled: as for "New table", without the game's table versions, which a loc file does not need.</summary>
    public string? ProjectNewFileToolTip => ProjectReason(_projects?.ActiveId is { } id ? _projectFiles?.NewFileDisabledReason(id) : Texts.ProjectNoneActive);

    /// <summary>Scans the packs and loads the schema again. Enabled when a game profile exists and no operation runs.</summary>
    public ICommand RefreshCommand => _refreshCommand;

    /// <summary>The name of the game, and "not found" or "loading" where that applies.</summary>
    public string StatusGame
    {
        get
        {
            var profile = _workspace.Profile;
            if (profile is null)
            {
                return Texts.StatusGameNone;
            }

            var text = _workspace.Status == GameStatus.NotFound ? Texts.StatusGameNotFound(profile.DisplayName) : Texts.StatusGame(profile.DisplayName);
            return _workspace.IsBusy ? text + " – " + Texts.StatusLoading : text;
        }
    }

    /// <summary>The install folder, null when the game was not found.</summary>
    public string? StatusGameToolTip => _workspace.Location?.InstallPath;

    public string StatusSchema => Texts.StatusSchema(Texts.SchemaSourceText(_workspace.Schema));

    // The tabs of packs that are not in the new pack list any more. Without a list the packs are known only when the game is not found (then
    // there are none); after a load that failed nothing is known about them.
    private void MarkMissingSources()
    {
        if (ReferenceEquals(_seenCatalog, _workspace.Catalog) && _seenStatus == _workspace.Status)
        {
            return;
        }

        _seenCatalog = _workspace.Catalog;
        _seenStatus = _workspace.Status;
        Tabs.MarkMissingSources(_seenCatalog is { } catalog ? catalog.Packs.Select(static pack => pack.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : _seenStatus == GameStatus.NotFound ? new HashSet<string>()
            : null);
    }

    private int _heldTabs;
    private bool _recoveryFailed;
    private int _restoredTabs;

    /// <summary>The first thing the user should know about the data that is shown, null when there is nothing.</summary>
    public string? StatusHint
    {
        get
        {
            // Before everything else: unsaved work is at risk.
            if (_recoveryFailed)
            {
                return Texts.StatusHintRecoveryFailed;
            }

            // Then, also without a schema: everything below describes the state of the old game folder.
            if (_workspace.PackListOutdated)
            {
                return Texts.StatusHintPackListOutdated;
            }

            if (_workspace.Schema is not { } schema)
            {
                return null;
            }

            if (schema.Origin == SchemaOrigin.None)
            {
                return Texts.StatusHintNoSchema(Texts.SchemaProblemText(schema.ShippedAttempt?.Problem ?? SchemaProblem.None));
            }

            if (_restoredTabs > 0)
            {
                return _restoredTabs == 1 ? Texts.StatusHintRestoredTabsOne : Texts.StatusHintRestoredTabsMany(_restoredTabs);
            }

            if (schema.OverrideAttempt is { Problem: not SchemaProblem.None } failed && _workspace.Profile is { } profile)
            {
                return Texts.StatusHintSchemaOverrideFailed(profile.SchemaFile, Texts.SchemaProblemText(failed.Problem));
            }

            if (_workspace.Catalog?.FolderProblems.FirstOrDefault() is { } folder)
            {
                return Texts.StatusHintFolderProblem(folder.Path);
            }

            return _heldTabs switch { 0 => null, 1 => Texts.StatusHintHeldTabsOne, _ => Texts.StatusHintHeldTabsMany(_heldTabs) };
        }
    }

    public bool HasStatusHint => StatusHint is not null;

    /// <summary>
    /// Tells the status line how many tabs of the stored session stayed closed because their pack was locked at the start (they come back at the
    /// next start). The hint stays for this session.
    /// </summary>
    public void SetHeldTabs(int count)
    {
        var value = Math.Max(count, 0);
        if (value == _heldTabs)
        {
            return;
        }

        _heldTabs = value;
        OnPropertyChanged(nameof(StatusHint));
        OnPropertyChanged(nameof(HasStatusHint));
    }

    /// <summary>Tells the status line how many tabs came back from a backup of unsaved work. The hint stays for this session.</summary>
    public void SetRestoredTabs(int count)
    {
        var value = Math.Max(count, 0);
        if (value == _restoredTabs)
        {
            return;
        }

        _restoredTabs = value;
        OnPropertyChanged(nameof(StatusHint));
        OnPropertyChanged(nameof(HasStatusHint));
    }

    /// <summary>A backup of unsaved work could not be written. The hint stays for this session.</summary>
    public void SetRecoveryFailed()
    {
        if (_recoveryFailed)
        {
            return;
        }

        _recoveryFailed = true;
        OnPropertyChanged(nameof(StatusHint));
        OnPropertyChanged(nameof(HasStatusHint));
    }

    /// <summary>Opens the entry in a tab. An entry that is already open only gets its tab selected; nothing is read then.</summary>
    public async Task OpenEntryAsync(PackSource pack, string entryPath)
    {
        if (Tabs.TryActivate(pack.Path, entryPath))
        {
            return;
        }

        if (await _workspace.OpenEntryAsync(pack, entryPath) is { } opened)
        {
            // A tab for the entry may have come meanwhile (a session restore): then that one is shown and what was read is dropped.
            if (!Tabs.TryActivate(pack.Path, entryPath))
            {
                Tabs.Add(pack, opened, _workspace.Schema);
            }
        }
    }

    /// <summary>
    /// Opens a file of a project in a tab. <paramref name="relativeFile"/> is the path below the pack folder (the explorer gives it with '\'); the
    /// tab keeps it with '/'. A file that is already open only gets its tab selected; nothing is read then.
    /// </summary>
    public async Task OpenProjectFileAsync(Guid projectId, string relativeFile)
    {
        ArgumentNullException.ThrowIfNull(relativeFile);
        if (_projects is null || _projects.Projects.FirstOrDefault(state => state.Id == projectId) is not { } state)
        {
            return;
        }

        var source = TabSource.ForProject(projectId, MessageText.EscapeControlCharacters(state.DisplayName));
        if (Tabs.TryActivate(source.Key, relativeFile.Replace('\\', '/')))
        {
            return;
        }

        if (await _projects.OpenFileAsync(projectId, relativeFile) is { } opened)
        {
            // A tab for the file may have come meanwhile (a session restore): two editable tabs of one file would hold separate documents.
            if (!Tabs.TryActivate(source.Key, relativeFile.Replace('\\', '/')))
            {
                Tabs.Add(source, opened, _workspace.Schema);
            }
        }
    }

    /// <summary>
    /// The command, label and reason of the toolbar entry <paramref name="id"/> (an id of <see cref="ToolbarCatalog"/>); null when this view
    /// model has no command for it (no projects, no documents or no file operations), for the filter bar (a setting, not a command) and
    /// for an unknown id.
    /// </summary>
    public EntryBinding? ToolbarBindingFor(string id)
    {
        EntryBinding Bind(ICommand command, Func<string?>? reason) => new(command, Texts.ToolbarLabel(id), reason);

        return id switch
        {
            ToolbarItemIds.NewProject when Projects is { } projects => Bind(projects.NewProjectCommand, () => projects.ProjectsDisabledReason),
            ToolbarItemIds.OpenProject when Projects is { } projects => Bind(projects.OpenProjectCommand, () => projects.ProjectsDisabledReason),
            ToolbarItemIds.ImportPack when Projects is { } projects => Bind(projects.ImportPackCommand, () => ProjectImportToolTip),
            ToolbarItemIds.NewTable when HasProjectFiles => Bind(NewTableCommand, () => ProjectNewTableToolTip),
            ToolbarItemIds.NewLoc when HasProjectFiles => Bind(NewLocCommand, () => ProjectNewFileToolTip),
            ToolbarItemIds.Save when Documents is { } documents => Bind(documents.SaveCommand, () => ProjectSaveToolTip),
            ToolbarItemIds.SaveAll when Documents is { } documents => Bind(documents.SaveAllCommand, () => ProjectSaveToolTip),
            ToolbarItemIds.Undo when Documents is { } documents => Bind(documents.UndoCommand, null),
            ToolbarItemIds.Redo when Documents is { } documents => Bind(documents.RedoCommand, null),
            ToolbarItemIds.RefreshPacks => Bind(RefreshCommand, null),
            ToolbarItemIds.Build when Projects is { } projects => Bind(projects.BuildActiveCommand, () => ProjectBuildToolTip),
            ToolbarItemIds.BuildAndInstall when Projects is { } projects => Bind(projects.BuildAndInstallActiveCommand, () => ProjectBuildAndInstallToolTip),
            ToolbarItemIds.StartGame when Launch is { } launch => Bind(launch.StartCommand, () => launch.StartDisabledReason),
            ToolbarItemIds.Catalog when Tools is { } tools => Bind(tools.OpenCatalogCommand, null),
            ToolbarItemIds.Search when Tools is { } tools => Bind(tools.OpenSearchCommand, null),
            // The filter bar entry switches a setting, not a command: the window builds it as a toggle of GlobalSettings.FilterBarVisible.
            ToolbarItemIds.FilterBar => null,
            _ => null,
        };
    }

    /// <summary>
    /// The command, label and disabled reason of the tile <paramref name="id"/> (an id of <see cref="TileCatalog"/>); null without
    /// <see cref="Wizards"/> (the wizard tiles), without <see cref="Launch"/> (the start and playsets tiles), without <see cref="Tools"/> (the
    /// catalog and search tiles), without <see cref="GameCrash"/> (the crash report tile), without <see cref="ProjectCheck"/> (the check tile) or
    /// for an unknown id. The reason is read when the tile asks (it changes with the wizards' CanExecuteChanged, with the launch and with the
    /// Refresh of the crash report and check entries).
    /// </summary>
    public EntryBinding? TileBindingFor(string id) => id switch
    {
        TileIds.NewBuilding when Wizards is { } wizards => new(wizards.NewBuildingCommand, Texts.TileLabel(id), () => wizards.NewBuildingDisabledReason),
        TileIds.NewTrait when Wizards is { } wizards => new(wizards.NewTraitCommand, Texts.TileLabel(id), () => wizards.NewTraitDisabledReason),
        TileIds.StartGame when Launch is { } launch => new(launch.StartCommand, Texts.TileLabel(id), () => launch.StartDisabledReason),
        TileIds.Playsets when Launch is { } launch => new(launch.OpenPlaysetsCommand, Texts.TileLabel(id), null),
        TileIds.Catalog when Tools is { } tools => new(tools.OpenCatalogCommand, Texts.TileLabel(id), null),
        TileIds.Search when Tools is { } tools => new(tools.OpenSearchCommand, Texts.TileLabel(id), null),
        TileIds.CrashReport when GameCrash is { } crash => new(crash.OpenCommand, Texts.TileLabel(id), () => crash.DisabledReason),
        TileIds.ProjectCheck when ProjectCheck is { } check => new(check.OpenCommand, Texts.TileLabel(id), () => check.DisabledReason),
        _ => null,
    };

    /// <summary>
    /// The tool tip of the toolbar entry <paramref name="id"/>: name and gesture (<see cref="AppTexts.ToolbarTip"/>), and the reason why it is
    /// disabled as a second line while there is one. The name stays, because the vertical toolbar shows no labels. The game start has the tool
    /// tip of <see cref="LaunchViewModel.ToolTip"/>, with the selected playset, which the vertical toolbar does not show beside the button either.
    /// </summary>
    public string ToolbarToolTip(string id)
    {
        if (id == ToolbarItemIds.StartGame && Launch is { } launch)
        {
            return launch.ToolTip;
        }

        var tip = Texts.ToolbarTip(id);
        return ToolbarBindingFor(id)?.Reason?.Invoke() is { Length: > 0 } reason ? tip + "\n" + reason : tip;
    }

    // The reason order of every entry that needs a free runner: no game profile, then what is wrong with the project (no active project,
    // unusable, no game folder), then "another operation is running". Null when the entry can run; no entry is disabled without a reason.
    private string? ProjectReason(string? ofTheProject)
    {
        if (Projects is null || _projects is null)
        {
            return null;
        }

        return Projects.ProjectsDisabledReason ?? ofTheProject ?? (_projects.CanStartOperation ? null : Texts.ProjectBusy);
    }

    private void RaiseProjectReasonsChanged()
    {
        OnPropertyChanged(nameof(ProjectBuildToolTip));
        OnPropertyChanged(nameof(ProjectBuildAndInstallToolTip));
        OnPropertyChanged(nameof(ProjectImportToolTip));
        OnPropertyChanged(nameof(ProjectSaveToolTip));
        OnPropertyChanged(nameof(ProjectNewFileToolTip));
        OnPropertyChanged(nameof(ProjectNewTableToolTip));
        _newTableCommand.RaiseCanExecuteChanged();
        _newLocCommand.RaiseCanExecuteChanged();
    }

    // The game start reports to the project status item like the project and the file commands.
    private void OnLaunchPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LaunchViewModel.StatusMessage) or null)
        {
            _statusSource = StatusSource.Launch;
            RaiseProjectStatusChanged();
        }
    }

    private void RaiseProjectStatusChanged()
    {
        OnPropertyChanged(nameof(ProjectStatusLine));
        OnPropertyChanged(nameof(ProjectStatusToolTip));
        OnPropertyChanged(nameof(HasProjectStatus));
    }

    // A project that left the list takes its tabs with it: they would show files of a project the app no longer knows.
    private void CloseTabsOfRemovedProjects()
    {
        var listed = _projects!.Projects.Select(state => state.Id).ToHashSet();
        foreach (var tab in Tabs.Tabs.Where(tab => TabSource.TryGetProjectId(tab.PackPath, out var id) && !listed.Contains(id)).ToList())
        {
            Tabs.CloseWithoutAsking(tab);
        }
    }

    // A reload that resolves the same file with the same date is no change: a refresh alone must not mark any tab.
    private static bool SchemaDiffers(ResolvedSchema before, ResolvedSchema? after) =>
        after is null
        || before.Origin != after.Origin
        || !string.Equals(before.Path, after.Path, StringComparison.OrdinalIgnoreCase)
        || before.FileDateUtc != after.FileDateUtc
        || (before.Schema is null) != (after.Schema is null);

    private void RaiseStatusChanged()
    {
        OnPropertyChanged(nameof(StatusGame));
        OnPropertyChanged(nameof(StatusGameToolTip));
        OnPropertyChanged(nameof(StatusSchema));
        OnPropertyChanged(nameof(StatusHint));
        OnPropertyChanged(nameof(HasStatusHint));
    }

    public ICommand OpenSettingsCommand { get; }

    public ICommand OpenLogFolderCommand { get; }
}
