using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using TotalWarModTool.App.Shell;
using TotalWarModTool.Categories;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Localization;
using TotalWarModTool.Logging;
using TotalWarModTool.ProjectCheck;
using TotalWarModTool.Projects;
using TotalWarModTool.Session;
using TotalWarModTool.Settings;
using TotalWarModTool.Storage;
using TotalWarModTool.UndoRedo;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>The composition root: the only place that creates the services and passes them on.</summary>
public partial class App : Application
{
    // How long the window must stay activated before the open project files are checked for outside changes.
    private static readonly TimeSpan ActivationCheckDelay = TimeSpan.FromMilliseconds(300);

    // How often the restore of unsaved work looks again while the app is not ready for it.
    private static readonly TimeSpan RecoveryWait = TimeSpan.FromMilliseconds(500);

    private SettingsAutoSaver? _autoSaver;
    private DebouncedSaver? _gameSettingsSaver;
    private DebouncedSaver? _sessionSaver;
    private DebouncedSaver? _playsetsSaver;
    private CatalogController? _catalog;
    private SearchController? _search;
    private IAppLog? _log;
    private PathRedactor? _redactor;

    // Set by Compose as soon as it exists; no operation can run before that.
    private ProgressRunner? _progressRunner;
    private RecoveryController? _recovery;                  // for the crash dialog, whose buttons exist before it

    protected override void OnStartup(StartupEventArgs e)
    {
        // During the start-up only an explicit Shutdown ends the app. With the default mode (OnLastWindowClose), closing the crash dialog of a
        // failed start-up would be the last window closing, WPF would start its own shutdown with exit code 0, and the Shutdown(1) of the
        // guard would be ignored. Compose sets the default back once the main window is shown.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        base.OnStartup(e);

        var paths = AppPaths.Default();

        // One redactor for everything that may leave the machine: the logs and the crash report.
        _redactor = new PathRedactor(UserFolders.Find());
        var appVersion = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        var log = new FileLog(paths.LogDirectory, TimeProvider.System, _redactor);
        _log = log;
        log.Info($"{AppTexts.AppName} {appVersion} started");

        // The texts exist from here on. They return the English inline fallbacks until the language is loaded in Compose.
        var ui = new UiText(paths.LocalesDirectory, paths.UserLocalesDirectory);
        var texts = new AppTexts(ui);

        // As early as it can work: the dialog needs the texts. A crash from here on is logged and shown, also while the rest of the start-up runs.
        var crashHandler = new CrashHandler(log, TimeProvider.System, appVersion, _redactor, UpdateProduct.PublicRepository,
            new CrashUi(this, texts, CrashButtons(paths, log), log));
        crashHandler.Install(this);

        // A step that throws before the main window exists would leave a process without a window: the guard shows the failure as fatal and shuts down.
        // A failure before this point (paths, log, texts, crash handler) has nothing to show it with and propagates.
        StartupGuard.Run(() => Compose(paths, log, ui, texts, crashHandler, UpdateStartArguments.Parse(e.Args)), crashHandler, Shutdown);
    }

    /// <summary>Everything after the log and the crash handler exist, up to the visible main window. Restores the normal shutdown mode at the end.</summary>
    private void Compose(AppPaths paths, IAppLog log, UiText ui, AppTexts texts, CrashHandler crashHandler, UpdateStartInfo updateStart)
    {
        var store = new GlobalSettingsStore(paths.RoamingRoot);
        var loaded = store.Load();
        if (SettingsLoadMessage.Build(store.FilePath, loaded.Status, loaded.BadCopyPath) is { } settingsProblem)
        {
            log.Warn(settingsProblem);
        }

        // Created before the sanitizer, so that its language repair arrives as a normal change and is saved.
        var settings = loaded.Settings;
        _autoSaver = new SettingsAutoSaver(settings, store, log, loaded.Status);

        // Read once: the sanitizer and the settings window offer the same languages. A language file added later shows up after a restart.
        var languages = LanguageLoader.FindLanguages(paths.LocalesDirectory, paths.UserLocalesDirectory, settings.Language, log);
        LanguageLoader.LoadAtStartup(settings, languages, ui, log);

        // Before the first window exists, so nothing is shown in the wrong colours. Kept: the settings applier switches the theme through it.
        var theme = new ThemeManager(Resources, new RegistrySystemThemeSource());
        theme.Apply(settings.Theme);

        // After the start values are applied: from here on a change of language or theme in the settings takes effect at once.
        _ = new SettingsApplier(settings, ui, theme, log);

        // Every user-started operation runs through this one runner.
        var progressRunner = new ProgressRunner(
            () => Windows.Cast<Window>().ToList(),
            texts,
            log,
            TimeProvider.System,
            (operation, error) => MessageBox.Show(
                texts.OperationFailedMessage(operation, error.Message),
                texts.OperationFailedTitle,
                MessageBoxButton.OK,
                MessageBoxImage.Error));
        _progressRunner = progressRunner;

        // The game: the profile the settings name, else the first one. Everything stored per game is named after the id of that profile.
        var profiles = GameProfileLoader.LoadAll(paths.ProfilesDirectory);
        foreach (var problem in profiles.Problems)
        {
            log.Warn($"Game profile {problem.FileName} was skipped: {problem.Detail}");
        }

        var profile = ChooseProfile(profiles.Profiles, settings.SelectedGame);
        if (profile is not null && profile.Id != settings.SelectedGame)
        {
            settings.SelectedGame = profile.Id;
        }

        var gameSettings = new GameSettings();
        var gameSettingsStatus = LoadStatus.Missing;
        SessionStore? sessionStore = null;
        var sessionLoaded = new SessionLoadResult(SessionState.Empty, LoadStatus.Missing, null);
        ProjectListStore? projectListStore = null;
        var projectListLoaded = new ProjectListLoadResult(ProjectList.Empty, LoadStatus.Missing, null);
        PlaysetStore? playsetStore = null;
        var playsetsLoaded = new PlaysetLoadResult([], LoadStatus.Missing, null, []);
        if (profile is not null)
        {
            var gameSettingsStore = new GameSettingsStore(paths.RoamingRoot, profile.Id);
            var gameSettingsLoaded = gameSettingsStore.Load();
            gameSettings = gameSettingsLoaded.Settings;
            gameSettingsStatus = gameSettingsLoaded.Status;
            if (SettingsLoadMessage.Build(gameSettingsStore.FilePath, gameSettingsLoaded.Status, gameSettingsLoaded.BadCopyPath, "Game settings file") is { } gameProblem)
            {
                log.Warn(gameProblem);
            }

            if (gameSettingsLoaded.Status is LoadStatus.NewerVersion or LoadStatus.Unreadable)
            {
                // Never subscribed, so nothing is ever written: a newer file would lose fields, an unreadable one is only defaults here.
                log.Warn($"Game settings will not be saved in this session: {gameSettingsStore.FilePath} was not loaded as it is.");
            }
            else
            {
                var saver = new DebouncedSaver(() => gameSettingsStore.Save(gameSettingsLoaded.Settings), log, "The game settings");
                gameSettingsLoaded.Settings.Changed += (_, _) => saver.MarkDirty();
                _gameSettingsSaver = saver;
            }

            sessionStore = new SessionStore(paths.RoamingRoot, profile.Id);
            sessionLoaded = sessionStore.Load();
            if (SettingsLoadMessage.Build(sessionStore.FilePath, sessionLoaded.Status, sessionLoaded.BadCopyPath, "Session file") is { } sessionProblem)
            {
                log.Warn(sessionProblem);
            }

            // The controller decides what a list that was not loaded as it is means for saving (see ProjectsController).
            projectListStore = new ProjectListStore(paths.RoamingRoot, profile.Id);
            projectListLoaded = projectListStore.Load();
            if (SettingsLoadMessage.Build(projectListStore.FilePath, projectListLoaded.Status, projectListLoaded.BadCopyPath, "Project list") is { } projectListProblem)
            {
                log.Warn(projectListProblem);
            }

            if (projectListLoaded.DroppedEntries > 0)
            {
                // The status stays Loaded, so the message above says nothing about this.
                log.Warn($"Project list {projectListStore.FilePath}: {projectListLoaded.DroppedEntries} entries of the wrong type were dropped. "
                    + (projectListLoaded.BadCopyPath is null
                        ? "No backup copy of the file could be created."
                        : $"The file was copied to {projectListLoaded.BadCopyPath}."));
            }

            // The playsets controller logs what the load met and decides whether the list may be written back (see PlaysetsController).
            playsetStore = new PlaysetStore(paths.RoamingRoot, profile.Id);
            playsetsLoaded = playsetStore.Load();
        }

        var workspace = new WorkspaceController(profile, gameSettings, settings, paths, new RegistrySteamLocationSource(), progressRunner, log, texts);

        // One view model for the whole run: apart from what is typed into its boxes and how the settings were loaded it keeps no state, so every settings window can use it.
        var settingsViewModel = new SettingsViewModel(settings, texts, languages, gameSettings, workspace, PickFolder);

        // The main view model needs the way to open the settings window, and the settings window needs the main window as its owner.
        // The owner is only read when the window is opened, which is after mainWindow is set below.
        Window? mainWindow = null;
        var settingsWindows = new ToolWindowService(() =>
        {
            // A window that is opened again shows the stored values, not what was typed into the one before.
            settingsViewModel.ResetInputs();
            return new SettingsWindow(settingsViewModel) { Owner = mainWindow };
        });

        // The mod projects of the game. Without a game profile the store is null and the controller is unavailable: the menu shows, but says why it is disabled.
        // The dialogs are owned by the main window, which is read only when a dialog opens.
        var projects = new ProjectsController(projectListStore, projectListLoaded, workspace, progressRunner, log, texts, TimeProvider.System);
        var projectCommands = new ProjectsViewModel(projects, new ProjectDialogs(texts, () => mainWindow), texts);

        // The playsets of the game. Without a game profile the store is null: the edits work, but nothing is saved.
        var playsets = new PlaysetsController(playsetStore, playsetsLoaded, gameSettings, projects, log);
        var playsetsSaver = new DebouncedSaver(playsets.Save, log, "The playset list");
        playsets.Dirty += (_, _) => playsetsSaver.MarkDirty();
        _playsetsSaver = playsetsSaver;

        // The editable tabs of the project files and the global undo history. The controller owns the list of tabs the main view model shows.
        // The file operations record their steps in this very history, so that Undo takes them back.
        var history = new ActionHistory();
        var documents = new DocumentsController(new TabsViewModel(texts) { Clipboard = new WpfClipboard() }, projects, history, progressRunner,
            new EditDialogs(texts, () => mainWindow), log, texts);

        // A project with unsaved changes cannot leave the list, and a build asks to save them first.
        projectCommands.UnsavedReason = documents.UnsavedReason;
        projectCommands.BeforeBuild = documents.ConfirmSaveBeforeBuildAsync;

        // The game start builds the projects of the playset, so it asks the same question first, once for all of them.
        var launch = new LaunchController(workspace, projects, playsets, settings, progressRunner, new ProcessRunner(), paths.LaunchDirectory, log, texts,
            TimeProvider.System)
        {
            ConfirmSaveBefore = documents.ConfirmSaveBeforeBuildAsync,
        };

        // The playsets window: a new view model for every window, which the window detaches when it closes.
        var playsetsWindows = new ToolWindowService(() => new PlaysetsWindow(
            new PlaysetsViewModel(playsets, workspace, projects, name => ConfirmPlaysetDelete(texts, name), texts), settings) { Owner = mainWindow });

        // The tab categories: the global list is loaded before anything reads it (the categorizer, the filter and the session restore, which
        // runs later). The tab list gets the categorizer, the filter bar and the path bar; the settings page edits the same store.
        var categoryStore = new TabCategoryStore(paths.RoamingRoot);
        LogCategoryLoad(categoryStore, categoryStore.Load(), log);
        var assignments = new TabAssignmentStore(paths.RoamingRoot);
        Func<TabCategory, string> colorHexOf = category => CategoryColors.HexOf(category, theme.IsDark);
        documents.Tabs.Categories = new TabCategorizer(documents.Tabs, categoryStore, assignments, projects, colorHexOf, texts.CategoryName, log, texts);
        documents.Tabs.Filter = new TabFilterViewModel(documents.Tabs, categoryStore, colorHexOf, texts.CategoryName, texts);
        documents.Tabs.PathBar = new PathBarViewModel(documents.Tabs, new WpfClipboard(), folder => OpenExistingFolder(folder, log),
            id => projects.Projects.FirstOrDefault(project => project.Id == id)?.Folder, texts);
        settingsViewModel.Categories = categoryStore;
        settingsViewModel.CategoryColorHex = colorHexOf;
        settingsViewModel.ConfirmDelete = name => ConfirmCategoryDelete(texts, name);
        settingsViewModel.Log = log;
        settingsViewModel.LanguageErrors = () => ui.LoadErrors;
        settingsViewModel.SetLoadStatus(loaded.Status, gameSettingsStatus);

        // The file operations of the projects: new table, new loc file, add a pack entry, rename, delete (to the trash of the app). The explorer and
        // the menu use the view model, which also tells the explorer when the files changed.
        var projectFilesController = new ProjectFilesController(projects, workspace, documents, history, progressRunner, paths.TrashDirectory, log, texts,
            TimeProvider.System);
        var projectFiles = new ProjectFilesViewModel(projectFilesController, projects, new FileDialogs(texts, () => mainWindow), texts);

        // The button of the explorer ("game not found") leads to the page "Game"; the menu entry keeps the page that was shown last.
        var viewModel = new MainViewModel(texts, paths, OpenFolder, settingsWindows.ShowOrActivate, workspace, () =>
        {
            settingsViewModel.SelectedCategory = SettingsViewModel.GameCategory;
            settingsWindows.ShowOrActivate();
        }, projects, projectCommands, documents, projectFiles);

        // The start button, its menu, the tile and the menu "Tools". A failed build shows the same problem report as "Build".
        viewModel.Launch = new LaunchViewModel(launch, playsets, settings, new ProjectDialogs(texts, () => mainWindow), playsetsWindows.ShowOrActivate,
            projectCommands.BuildProblemReport, texts);

        // The object view: builds the object of a table row through the runner and keeps the object tabs. The grids ask it through the opener of
        // the shared tab list; a tab made before this line has no opener, but none exists yet (the session is restored after the window shows).
        // The mods of the selected playset are its sources; without a selection the mod list of the game.
        var objects = new ObjectsController(workspace, projects, documents, documents.Tabs, progressRunner, paths, log, texts, key => ui.Get(key, key),
            viewModel.OpenEntryAsync, viewModel.OpenProjectFileAsync, playsets);
        documents.Tabs.ObjectOpener = objects;
        objects.SetSuggestionDisplay(settings.SuggestionDisplay);
        settings.Changed += (_, name) =>
        {
            if (name == nameof(GlobalSettings.SuggestionDisplay))
            {
                objects.SetSuggestionDisplay(settings.SuggestionDisplay);
            }
        };

        // Writing the text of an object (or a copy of it) into the project: the handlers are set before any object tab exists (the session is restored later).
        var objectDialogs = new ObjectDialogs(texts, () => mainWindow);
        var objectApply = new ObjectApplyController(objects, projects, documents, history, progressRunner, objectDialogs, paths.TrashDirectory, log, texts,
            TimeProvider.System);
        objects.ApplyHandler = objectApply.ApplyAsync;
        objects.LeaveHandler = objectApply.LeaveAsync;
        objects.CopyHandler = objectApply.CopyAsync;
        objects.DiscardRestoredHandler = objectApply.DiscardRestored;
        objectApply.FilesChanged += (_, projectId) => projectFilesController.NotifyFilesChanged(projectId);

        // The build chain of the status bar. Its Apply step runs the apply of the active object tab through the guarded handler of that tab (the
        // same path as the Apply button of the tab). The watcher is created here, on the UI thread, because it owns a DispatcherTimer.
        var chainWatcher = new ChainFolderWatcher(log);
        viewModel.Chain = new BuildChainViewModel(projects, projectCommands, workspace, documents.Tabs, documents,
            tab => tab.ApplyHandler is { } handler ? handler(tab) : Task.CompletedTask, chainWatcher, log, texts);
        viewModel.Chain.RequestRefresh();

        // The wizards of the tile bar write through the copy path of the apply controller.
        viewModel.Wizards = new ObjectWizardController(objects, objectApply, projects, progressRunner, objectDialogs, log, texts);

        // The crash report of the game, only for a game whose profile names one: the controller reads it silently, the entry is its tile and
        // menu entry, and every opening of the window resolves it anew. Built before the game is loaded, so the first catalog starts a check.
        GameCrashController? gameCrash = null;
        if (workspace.Profile?.CrashReport is not null)
        {
            var controller = new GameCrashController(workspace, projects, objects, gameSettings, progressRunner,
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                async () =>
                {
                    if (viewModel.Chain is not { } chain)
                    {
                        return null;
                    }

                    await chain.RefreshAsync();
                    return chain.State;
                },
                log, texts);

            // A new view model for every window, which the window detaches when it closes.
            var gameCrashWindows = new ToolWindowService(() =>
                new GameCrashWindow(new GameCrashViewModel(controller, texts), settings) { Owner = mainWindow });
            var entry = new ToolEntryViewModel(
                () =>
                {
                    gameCrashWindows.ShowOrActivate();
                    _ = ResolveGameCrashAsync(controller, log);
                },
                () => controller.DisabledReason,
                () => controller.Badge);
            controller.Changed += (_, _) => entry.Refresh();

            // The reason it is disabled is a text of the language.
            texts.PropertyChanged += (_, _) => entry.Refresh();
            viewModel.GameCrash = entry;
            gameCrash = controller;
        }

        // The check of the projects: its tile and menu entry open the window and check; the start of the game checks too and asks when there
        // are findings. Its "Show" opens the window with that result, without another check.
        var projectCheck = new ProjectCheckController(workspace, projects, playsets, objects, new IgnoredFindingsStore(paths.RoamingRoot), progressRunner,
            log, texts, TimeProvider.System);

        // A new view model for every window, which the window detaches when it closes.
        var projectCheckWindows = new ToolWindowService(() =>
            new ProjectCheckWindow(new ProjectCheckViewModel(projectCheck, projects, texts), settings) { Owner = mainWindow });
        var projectCheckEntry = new ToolEntryViewModel(
            () =>
            {
                projectCheckWindows.ShowOrActivate();
                _ = CheckProjectsAsync(projectCheck, log);
            },
            () => projectCheck.DisabledReason);
        projectCheck.Changed += (_, _) => projectCheckEntry.Refresh();
        texts.PropertyChanged += (_, _) => projectCheckEntry.Refresh();
        viewModel.ProjectCheck = projectCheckEntry;
        launch.CheckBefore = new StartCheck(projectCheck, new ProjectDialogs(texts, () => mainWindow), projectCheckWindows.ShowOrActivate, texts).RunAsync;

        // The catalog and the search: one view model and one view each for the whole run, which move between their own window and the dock
        // pane. The controllers follow the tabs and the workspace from here on; the stores come with the first object tab, until then they
        // show "not built" or the reason of the environment. Kept in fields, like the savers.
        var catalogViewModel = new CatalogViewModel(texts);
        _catalog = new CatalogController(objects, documents.Tabs, catalogViewModel, () => workspace.Profile?.Factions, log, texts);
        var catalogView = new CatalogView(catalogViewModel);
        var searchViewModel = new SearchViewModel(texts, settings);
        var search = new SearchController(objects, workspace, projects, playsets, documents, progressRunner, searchViewModel, settings, log, texts);
        _search = search;

        // Apply, copy, the wizards and the file operations write project files; they all arrive here (the apply is forwarded above).
        projectFilesController.FilesChanged += (_, _) => search.NotifyFilesChanged();
        var searchView = new SearchView(searchViewModel);

        SessionCoordinator? session = null;
        if (sessionStore is not null)
        {
            session = new SessionCoordinator(sessionStore, sessionLoaded, workspace, viewModel.Explorer, viewModel.Tabs, log, projects, objects);
            var saver = new DebouncedSaver(session.Save, log, "The session");
            session.Dirty += (_, _) => saver.MarkDirty();
            _sessionSaver = saver;
        }

        viewModel.OpenChangelogCommand = new RelayCommand(() => OpenChangelog(paths, texts, log));
        ComposeUpdates(paths, updateStart, settings, progressRunner, viewModel, () => mainWindow, log, texts);

        // The backup of unsaved tables, loc files and object texts, only with a game profile: everything in it is stored per game. It pauses while an error
        // is reported, so that the last good backup is not overwritten behind the dialog.
        RecoveryController? recovery = null;
        RecoveryRestorer? restorer = null;
        if (workspace.Profile is { } game)
        {
            var recoveryWriter = new RecoveryWriter(paths.RecoveryDirectory);
            recovery = new RecoveryController(documents, objects, projects, recoveryWriter, game.Id, () => crashHandler.IsReporting, TimeProvider.System, log);
            recovery.Failed += (_, _) => viewModel.SetRecoveryFailed();
            _recovery = recovery;
            restorer = new RecoveryRestorer(paths.RecoveryDirectory, game.Id, workspace, projects, documents, objects,
                () => objectApply.IsDeciding, recovery, progressRunner, new RecoveryDialogs(texts, () => mainWindow),
                () => session is null || session.HasSettled, () => crashHandler.IsReporting, () => Task.Delay(RecoveryWait), log, texts);

            // The texts of object tabs have to be read before the session makes the tabs, and in them before it builds the selected one.
            if (session is not null)
            {
                session.BeforeRestore = restorer.ReadAsync;
                session.TabsRestored = restorer.AttachToSession;
            }
        }

        var window = new MainWindow(viewModel, settings);
        mainWindow = window;
#if DEBUG
        Debugging.DebugMenu.AttachTo(window.MainMenu, progressRunner);
#endif

        // The catalog and search windows, or their tabs in the pane at the right of the main window. A tool that was docked goes into the pane
        // at once; the pane takes its width when the window has its size. The tiles, the toolbar, the menu "Tools" and the shortcuts open them.
        var dock = new DockController(window.DockPane, tool => new DockableToolWindow(tool, texts) { Owner = mainWindow }, window.SetDockPaneVisible);
        dock.Register(new DockableTool(ToolId.Catalog, catalogView, () => texts.CatalogTitle, () => settings.CatalogWindow,
            placement => settings.CatalogWindow = placement, () => settings.CatalogDocked, docked => settings.CatalogDocked = docked));
        dock.Register(new DockableTool(ToolId.Search, searchView, () => texts.SearchTitle, () => settings.SearchWindow,
            placement => settings.SearchWindow = placement, () => settings.SearchDocked, docked => settings.SearchDocked = docked));
        viewModel.Tools = new ToolsViewModel(() => dock.Show(ToolId.Catalog), () => dock.Show(ToolId.Search));

        // Unsaved changes: a close that the controller does not allow now is cancelled; the controller asks and, when the answer is "go on", has the
        // window closed again. That close is posted, because a window cannot be closed from inside its own Closing event.
        // The wish to update after the close holds for this close only: a refusal takes it back, and so does an error on the way.
        Action post = () => window.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                window.Close();
            }
            catch
            {
                _updateOnClose.Withdraw();
                throw;
            }
        });

        // Set when the close of the main window was accepted: only then are the backups of this run deleted. A failed start and "Exit" in the
        // crash dialog keep them for the next start.
        var closeAccepted = false;

        // First the object tabs with unapplied text, then the documents; a second call after "apply" or "discard" finds no unapplied text any
        // more and goes on to the documents. The Windows logoff comes here too, through a posted close (see below).
        window.Closing += (_, closing) =>
        {
            try
            {
                if (!(objectApply.RequestAppClose(post, _updateOnClose.Withdraw) && documents.RequestAppClose(post, _updateOnClose.Withdraw)))
                {
                    closing.Cancel = true;
                    return;
                }

                // The close goes on: the tool windows close first, so they store their placement (a cancelled close leaves them open). The dock
                // states stay as they are for the next start.
                dock.CloseWindows();
                closeAccepted = true;
            }
            catch
            {
                _updateOnClose.Withdraw();
                throw;
            }
        };

        // Windows logoff or shutdown: held when there is something to lose, so the app does not end silently with unsaved changes. The
        // handler only asks (no dialog may open inside it, and no cell value is committed); the question comes afterwards through the usual
        // close of the window, so it is the same as the one of the window close. "Save" or "Don't save" then end the app; "Cancel" leaves it
        // open. While an operation runs that close only refuses, without a question. Nothing to lose: the session ends. The subscription
        // lives only as long as the main window. No update starts when Windows ends the session, also not after the question of a held one.
        SessionEndingCancelEventHandler sessionEnding = (_, ending) =>
        {
            _updateOnClose.Withdraw();
            if (progressRunner.IsRunning || documents.HasUnsavedChanges || objectApply.HasUnappliedText)
            {
                ending.Cancel = true;
                log.Info("Windows session ending was held: there are unsaved changes or an operation runs.");
                post();
            }
        };
        SessionEnding += sessionEnding;

        // Another program may have changed the project files that are open: looked at when the window is activated again. The timer waits a
        // moment and restarts on every activation, so a burst of them (a dialog closing, a click into the window) checks once. The decision
        // what to check stays in the controller, which also skips the round while an operation runs. An async handler on purpose: the
        // check never throws, a surprise reaches the global handler.
        var activationTimer = new DispatcherTimer { Interval = ActivationCheckDelay };
        activationTimer.Tick += async (_, _) =>
        {
            activationTimer.Stop();
            await documents.CheckExternalChangesAsync();

            // The game may have crashed while the window was in the background. Never throws.
            gameCrash?.RequestCheck();
        };
        window.Activated += (_, _) =>
        {
            activationTimer.Stop();
            activationTimer.Start();
        };

        // No check after the window is gone.
        var recoveryTimer = new DispatcherTimer { Interval = RecoveryController.Interval };
        recoveryTimer.Tick += async (_, _) =>
        {
            if (recovery is not null)
            {
                await recovery.RunRoundAsync();         // never throws
            }
        };

        window.Closed += (_, _) =>
        {
            recoveryTimer.Stop();
            if (closeAccepted)
            {
                recovery?.End();
            }

            restorer?.Dispose();                        // after the end of the backup: it releases the folders that one deletes from

            _updateOnClose.WindowClosed();
            SessionEnding -= sessionEnding;
            activationTimer.Stop();
            chainWatcher.Dispose();
        };

        _ = new WindowPlacementTracker(window, settings);
        window.Show();
        recoveryTimer.Start();

        // Before anything else: after an update, the updater waits for this signal and goes back to the old version without it.
        _updateStartup?.WindowShown();

        // The start-up worked: from here on the app ends when its last window is closed, as usual.
        ShutdownMode = ShutdownMode.OnLastWindowClose;

        // Not awaited: the window is there and shows "loading" while the packs are scanned. A surprise from the chain goes to the crash handler.
        _ = LoadGameAsync(workspace, session, viewModel, crashHandler, restorer);

        // Silent housekeeping after the window is shown: old entries of the trash go. It runs on a pool thread and does not block the start.
        _ = CleanupTrashAsync(projectFilesController, log);

        // Posted, because its report may be a dialog, which must not hold up the start; below Loaded, so that the window can own the dialog.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _ = FinishUpdateStartAsync(); });
    }

    // What the load of the category list repaired or could not use; the list is the defaults then, and a protected one is not saved in this session.
    private static void LogCategoryLoad(TabCategoryStore store, TabCategoryLoadResult loaded, IAppLog log)
    {
        foreach (var note in loaded.Notes)
        {
            log.Warn($"Category list {store.FilePath}: {note}");
        }

        if (SettingsLoadMessage.Build(store.FilePath, loaded.Status, loaded.BadCopyPath, "Category list") is { } problem)
        {
            log.Warn(problem);
        }

        if (store.ProtectedReason is { } reason)
        {
            log.Warn($"The category list will not be saved in this session: {reason}.");
        }
    }

    // The profile of the stored id (ignoring case), else the first one; null without profiles.
    private static GameProfile? ChooseProfile(IReadOnlyList<GameProfile> profiles, string? selectedId) =>
        profiles.FirstOrDefault(profile => string.Equals(profile.Id, selectedId, StringComparison.OrdinalIgnoreCase)) ?? profiles.FirstOrDefault();

    /// <summary>
    /// The folder dialog of the settings: starts at <paramref name="startFolder"/> when that exists, is owned by the open settings window
    /// (the main window when none is open) and returns the chosen folder, or null when the user cancelled.
    /// </summary>
    private string? PickFolder(string? startFolder)
    {
        var dialog = new OpenFolderDialog { Multiselect = false };
        if (!string.IsNullOrWhiteSpace(startFolder) && Directory.Exists(startFolder))
        {
            dialog.InitialDirectory = startFolder;
        }

        var owner = Windows.OfType<SettingsWindow>().FirstOrDefault() ?? MainWindow;
        var chosen = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        return chosen == true ? dialog.FolderName : null;
    }

    /// <summary>
    /// Asks before a category is deleted (its manual assignments go with it), owned by the open settings window (the main window when none is
    /// open). True when the user answered Yes.
    /// </summary>
    private bool ConfirmCategoryDelete(AppTexts texts, string name)
    {
        var owner = Windows.OfType<SettingsWindow>().FirstOrDefault() ?? MainWindow;
        var text = texts.SettingsCategoriesDeleteConfirm(name);
        var title = texts.SettingsCategoryCategories;
        var answer = owner is null
            ? MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
            : MessageBox.Show(owner, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question);
        return answer == MessageBoxResult.Yes;
    }

    /// <summary>
    /// Asks before a playset is deleted, owned by the open playsets window (the main window when none is open). True when the user answered Yes.
    /// </summary>
    private bool ConfirmPlaysetDelete(AppTexts texts, string name)
    {
        var owner = Windows.OfType<PlaysetsWindow>().FirstOrDefault() ?? MainWindow;
        var text = texts.PlaysetsDeleteConfirm(name);
        var title = texts.PlaysetsTitle;
        var answer = owner is null
            ? MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
            : MessageBox.Show(owner, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question);
        return answer == MessageBoxResult.Yes;
    }

    private static async Task LoadGameAsync(WorkspaceController workspace, SessionCoordinator? session, MainViewModel viewModel, CrashHandler crashHandler,
        RecoveryRestorer? restorer)
    {
        // The backups of earlier instances are claimed at once, beside the load. The session waits for the read itself (its BeforeRestore):
        // the end of the load starts it before the line after the load is reached. Never throws.
        _ = restorer?.ReadAsync();
        try
        {
            await workspace.LoadAsync();
            if (session is not null)
            {
                await session.RestoreAsync();

                // The tabs of packs that were locked now stay in the session; the status line says that for this session.
                viewModel.SetHeldTabs(session.HeldTabCount);
            }
        }
        catch (Exception ex)
        {
            // Not fatal: the app runs on without what could not be loaded.
            crashHandler.Handle(ex, CrashHandler.SourceTask);
        }

        // Also after a failed session restore, and not awaited by anyone: it may wait for a long time, for the app or for an answer.
        if (restorer is not null)
        {
            viewModel.SetRestoredTabs(await restorer.RestoreAsync());

            // Object texts whose objects could not be built then; both numbers are the sum of all tabs.
            viewModel.SetRestoredTabs(await restorer.RestorePostponedAsync());
        }
    }

    // Nobody awaits the resolve that an opening of the crash report starts: what it cannot handle is a log line, not an unobserved task.
    private static async Task ResolveGameCrashAsync(GameCrashController controller, IAppLog log)
    {
        try
        {
            await controller.ResolveAsync();
        }
        catch (Exception ex)
        {
            log.Error("The crash report of the game could not be resolved.", ex);
        }
    }

    // Nobody awaits the check that an opening of its window starts either.
    private static async Task CheckProjectsAsync(ProjectCheckController controller, IAppLog log)
    {
        try
        {
            await controller.CheckAsync();
        }
        catch (Exception ex)
        {
            log.Error("The projects could not be checked.", ex);
        }
    }

    // The controller logs what it can meet. The trash is housekeeping: whatever else goes wrong here is only a log line too, never the crash
    // dialog (as FlushSafely does at exit); the app runs on.
    private static async Task CleanupTrashAsync(ProjectFilesController files, IAppLog log)
    {
        try
        {
            await files.CleanupTrashAsync();
        }
        catch (Exception ex)
        {
            log.Error("The cleanup of the trash failed.", ex);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // A failed save stays pending without a timer, so every saver is flushed once more here. One that fails must not skip the others.
        FlushSafely("settings", _autoSaver is { } autoSaver ? autoSaver.Flush : null);
        FlushSafely("game settings", _gameSettingsSaver is { } gameSettingsSaver ? gameSettingsSaver.Flush : null);
        FlushSafely("session", _sessionSaver is { } sessionSaver ? sessionSaver.Flush : null);
        FlushSafely("playsets", _playsetsSaver is { } playsetsSaver ? playsetsSaver.Flush : null);
        base.OnExit(e);

        // Nothing after this: the updater waits for the end of the process.
        StartWantedUpdate();
    }

    private void FlushSafely(string what, Action? flush)
    {
        try
        {
            flush?.Invoke();
        }
        catch (Exception ex)
        {
            _log?.Error($"Saving the {what} at exit failed.", ex);
        }
    }

    // What the buttons of the crash dialog do.
    private CrashActions CrashButtons(AppPaths paths, IAppLog log) => new(
        () => OpenFolder(paths.LogDirectory),
        Clipboard.SetText,
        address => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(),
        () =>
        {
            // Kill and not Exit: no more code of this process may run, its state can be the cause of the error.
            log.Info("The user ended the app from the crash dialog.");
            using var process = Process.GetCurrentProcess();
            process.Kill();
        },
        () => _progressRunner?.IsWorkRunning == true,
        () => _recovery?.IsWorking == true);

    // The app's own folders (the log folder): created when missing.
    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    // A folder of the user (game, mod, project) from the path bar: never created. A folder that is gone meanwhile, or an explorer that does
    // not start, is logged; the user can simply click again.
    private static void OpenExistingFolder(string path, IAppLog log)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            log.Warn($"The folder '{path}' could not be opened: {ex.Message}");
        }
    }
}
