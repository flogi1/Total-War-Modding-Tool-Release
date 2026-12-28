using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using TotalWarModTool.Logging;
using TotalWarModTool.Projects;

namespace TotalWarModTool.App;

/// <summary>
/// The build chain of the active project in the status bar: apply, save, build, install. Gathers the open tabs and the record of the project on
/// the UI thread, reads the project folders and the data folder on a pool thread (at most <see cref="TimeoutSeconds"/>), computes the state with
/// <see cref="BuildChain.Compute"/> and shows it in four <see cref="Steps"/>. Refreshes on every change that can move a step: tabs, unsaved and
/// unapplied text, the project list, the running operation, the data folder and the files of the project (<see cref="ChainFolderWatcher"/>).
/// Lives on the UI thread.
/// </summary>
public sealed class BuildChainViewModel : ObservableObject
{
    /// <summary>The longest the disk is read for one refresh; after it the chain says it does not know.</summary>
    public const int TimeoutSeconds = 2;

    // A tool tip names at most this many tabs; the rest are counted.
    private const int MaxNamedTabs = 3;

    // The project name in the log line is cut like in the other log lines of the projects.
    private const int MaxNameChars = 100;

    private readonly ProjectsController _projects;
    private readonly ProjectsViewModel _commands;
    private readonly WorkspaceController _workspace;
    private readonly TabsViewModel _tabs;
    private readonly DocumentsController _documents;
    private readonly Func<ObjectTabViewModel, Task> _apply;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;

    // The object tabs whose PropertyChanged is subscribed; compared with the tab list on every change of it, so a closed tab is let go.
    private readonly HashSet<ObjectTabViewModel> _objectTabs = [];

    private BuildChainState? _state;
    private BuildChainInput? _input;
    private bool _isVisible;
    private Task _run = Task.CompletedTask;
    private bool _running;
    private bool _again;

    /// <param name="apply">Applies the text of an object tab, the way its Apply button does.</param>
    /// <param name="watcher">Watches the folder of the active project; null: only the other events and window activation refresh the files.</param>
    public BuildChainViewModel(ProjectsController projects, ProjectsViewModel commands, WorkspaceController workspace, TabsViewModel tabs,
        DocumentsController documents, Func<ObjectTabViewModel, Task> apply, ChainFolderWatcher? watcher, IAppLog log, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);

        _projects = projects;
        _commands = commands;
        _workspace = workspace;
        _tabs = tabs;
        _documents = documents;
        _apply = apply;
        _log = log;
        _texts = texts;
        Steps = [.. new[] { ChainStep.Apply, ChainStep.Save, ChainStep.Build, ChainStep.Install }
            .Select(step => new ChainStepViewModel(this, step, texts.ChainStepText(step, ChainStatus.Open)))];
        UpdateSteps();

        tabs.Changed += (_, _) => RequestRefresh();
        tabs.Tabs.CollectionChanged += OnTabsChanged;
        SyncObjectTabs();

        // These change what may be clicked: the steps follow at once, the state follows with the refresh.
        documents.ModifiedChanged += (_, _) => UpdateAndRefresh();
        documents.PendingEditChanged += (_, _) => UpdateAndRefresh();
        projects.Changed += (_, _) =>
        {
            watcher?.Watch(projects.Active?.Folder);
            RequestRefresh();
        };
        projects.OperationStateChanged += (_, _) => UpdateAndRefresh();

        // The data folder is part of the workspace: another game folder is another installed pack.
        workspace.Changed += (_, _) => RequestRefresh();

        // A language switch changes the texts only; the state stays.
        texts.PropertyChanged += (_, _) => UpdateSteps();

        if (watcher is not null)
        {
            watcher.Changed += (_, _) => NotifyFilesChanged();
            watcher.Watch(projects.Active?.Folder);
        }
    }

    /// <summary>Apply, save, build and install, in this order.</summary>
    public IReadOnlyList<ChainStepViewModel> Steps { get; }

    /// <summary>The chain is shown: there is an active project and it can be used.</summary>
    public bool IsVisible { get => _isVisible; private set => SetProperty(ref _isVisible, value); }

    /// <summary>Every step is done: the game has the current state of the project.</summary>
    public bool AllDone => _state?.AllDone == true;

    /// <summary>The state of the last refresh; null while the chain is hidden.</summary>
    public BuildChainState? State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                OnPropertyChanged(nameof(AllDone));
            }
        }
    }

    /// <summary>Raised at the end of every refresh, after <see cref="State"/> and the steps were set.</summary>
    public event EventHandler? Refreshed;

    /// <summary>Replaces the read limit of <see cref="TimeoutSeconds"/> in tests; null uses it.</summary>
    internal TimeSpan? TimeoutOverride { get; set; }

    /// <summary>
    /// Computes the chain again. One refresh runs at a time: a call during a run makes that run go once more at its end, and returns the run, so
    /// awaiting it gives the state after the call.
    /// </summary>
    public Task RefreshAsync()
    {
        if (_running)
        {
            _again = true;
            return _run;
        }

        _run = RunRefreshesAsync();
        return _run;
    }

    /// <summary>Starts a refresh without waiting for it.</summary>
    public async void RequestRefresh()
    {
        // async void on purpose, as for the commands: a surprise reaches the global handler.
        await RefreshAsync();
    }

    /// <summary>The files of the project may have changed (the window was activated, the watcher saw something).</summary>
    public void NotifyFilesChanged() => RequestRefresh();

    /// <summary>
    /// Does the step: applies every object tab with unapplied text (each is selected first; a tab that keeps its text stops the rest), saves
    /// like "Save all" (<see cref="DocumentsController.SaveAllAsync"/>), builds, or installs the built pack (asking first when the build is older than the project). Refreshes afterwards.
    /// </summary>
    public async Task RunAsync(ChainStep step)
    {
        var id = _projects.ActiveId;
        switch (step)
        {
            case ChainStep.Apply:
                foreach (var tab in _tabs.Tabs.OfType<ObjectTabViewModel>().Where(tab => tab.HasUnappliedText).ToList())
                {
                    // A tab that cannot be shown (the selected one refuses to be left, an earlier apply closed it) is not applied unseen.
                    _tabs.SelectedTab = tab;
                    if (!_tabs.Tabs.Contains(tab) || !ReferenceEquals(_tabs.SelectedTab, tab))
                    {
                        break;
                    }

                    await _apply(tab);
                    if (tab.HasUnappliedText)
                    {
                        break;
                    }
                }

                break;
            case ChainStep.Save:
                await _documents.SaveAllAsync();
                break;
            case ChainStep.Build when id is { } buildId:
                await _commands.BuildAsync(buildId, install: false);
                break;
            case ChainStep.Install when id is { } installId:
                // Only a state of this project says whether its build is older.
                var buildIsOlder = _input?.ProjectId == installId && _state?[ChainStep.Build].Status == ChainStatus.Stale;
                await _commands.InstallAsync(installId, buildIsOlder);
                break;
        }

        RequestRefresh();
    }

    private async Task RunRefreshesAsync()
    {
        _running = true;
        try
        {
            do
            {
                _again = false;
                await RefreshOnceAsync();
            }
            while (_again);
        }
        finally
        {
            _running = false;
        }
    }

    // The inputs are taken on the UI thread before the read; the result is shown even when the active project changed meanwhile, because that
    // change asked for another refresh, which follows at once.
    private async Task RefreshOnceAsync()
    {
        if (_projects.Active is not { Project: { } project } active)
        {
            _input = null;
            State = null;
            IsVisible = false;
            UpdateSteps();
            Refreshed?.Invoke(this, EventArgs.Empty);
            return;
        }

        var tabs = CollectTabs(active.Id);
        var dataFolder = _workspace.Location?.DataPath;

        // The installed pack is looked for under its recorded name: after a rename it is not the project's pack name.
        var installedFileName = active.Installed?.FileName;
        var limit = TimeoutOverride ?? TimeSpan.FromSeconds(TimeoutSeconds);
        ChainFiles files;
        using (var cancel = new CancellationTokenSource())
        {
            cancel.CancelAfter(limit);
            try
            {
                // The token stops the read at its next check; the wait ends at the limit also when the read hangs in a single call. A read
                // that is left behind ends on its own: it is cancelled (the token is passed to Task.Run, so it ends Canceled, not Faulted) and
                // its result is not used.
                files = await Task.Run(
                        () => ChainFiles.Read(active.Folder, project.PackName, installedFileName: installedFileName, dataFolder: dataFolder, cancel.Token),
                        cancel.Token)
                    .WaitAsync(limit);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
            {
                cancel.Cancel();
                _log.Warn($"The build chain check of \"{DisplayText.Safe(active.DisplayName, MaxNameChars)}\" took longer than {TimeoutSeconds} s and was stopped.");
                files = ChainFiles.TimedOut($"the check was stopped after {TimeoutSeconds} s");
            }
        }

        _input = new BuildChainInput(active.Id, tabs, project.PackName, active.Installed, active.InstalledFrom, files);
        State = BuildChain.Compute(_input);
        IsVisible = true;
        UpdateSteps();
        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateAndRefresh()
    {
        UpdateSteps();
        RequestRefresh();
    }

    // Editable tabs count for the project they belong to, object tabs for the active project (an apply writes into it). Other tabs do not count.
    private List<ChainTab> CollectTabs(Guid activeId)
    {
        var result = new List<ChainTab>();
        foreach (var tab in _tabs.Tabs)
        {
            switch (tab)
            {
                case EditableRowsTabViewModel editable:
                    result.Add(new ChainTab(editable.ProjectId, editable.EntryPath, false, editable.IsModified || editable.HasPendingEdit));
                    break;
                case ObjectTabViewModel objectTab:
                    result.Add(new ChainTab(activeId, objectTab.Title, objectTab.HasUnappliedText, false));
                    break;
            }
        }

        return result;
    }

    private void UpdateSteps()
    {
        foreach (var step in Steps)
        {
            if (_state is not { } state || _input is not { } input)
            {
                step.Update(ChainStatus.Open, _texts.ChainStepText(step.Step, ChainStatus.Open), null, false, false);
                continue;
            }

            var current = state[step.Step];
            var enabled = IsEnabled(current);
            string toolTip;
            if (state.AllDone)
            {
                toolTip = _texts.ChainAllDone;
            }
            else
            {
                toolTip = ReasonText(current, input);
                if (!enabled)
                {
                    toolTip += Environment.NewLine + DisabledReason(current.Step);
                }
            }

            step.Update(current.Status, _texts.ChainStepText(step.Step, current.Status), toolTip, state.NextOpen == step.Step, enabled);
        }
    }

    // Apply and Save stay enabled when done (the button then does nothing harmful); Build and Install follow the project commands.
    private bool IsEnabled(ChainStepState step) => step.Step switch
    {
        ChainStep.Apply => step.Status == ChainStatus.Done || _projects.CanStartOperation,
        ChainStep.Save => step.Status == ChainStatus.Done || _documents.SaveAllCommand.CanExecute(null),
        ChainStep.Build => _commands.BuildDisabledReason(_projects.ActiveId) is null && _projects.CanStartOperation,
        _ => _commands.InstallDisabledReason(_projects.ActiveId) is null && _projects.CanStartOperation,
    };

    private string DisabledReason(ChainStep step) => step switch
    {
        ChainStep.Build => _commands.BuildDisabledReason(_projects.ActiveId) ?? _texts.ProjectBusy,
        ChainStep.Install => _commands.InstallDisabledReason(_projects.ActiveId) ?? _texts.ProjectBusy,
        _ => _texts.ProjectBusy,
    };

    private string ReasonText(ChainStepState step, BuildChainInput input) => step.Reason switch
    {
        ChainReason.UnappliedTabs => _texts.ChainUnappliedTabs(JoinTabs(step.Tabs)),
        ChainReason.UnsavedTabs => _texts.ChainUnsavedTabs(JoinTabs(step.Tabs)),
        ChainReason.NoBuiltPack => _texts.ChainNoBuiltPack(DisplayText.Safe(input.PackName)),
        ChainReason.SourceNewer => _texts.ChainSourceNewer(DisplayText.Safe(step.File ?? string.Empty)),
        ChainReason.PackFolderUnreadable => _texts.ChainPackFolderUnreadable(DisplayText.Safe(step.Detail ?? string.Empty)),
        ChainReason.BuildFolderUnreadable => _texts.ChainBuildFolderUnreadable(DisplayText.Safe(step.Detail ?? string.Empty)),
        ChainReason.TimedOut => _texts.ChainTimedOut(TimeoutSeconds),
        ChainReason.NotInstalled => _texts.ChainNotInstalled,
        ChainReason.DataFileMissing => _texts.ChainDataFileMissing,
        ChainReason.DataFileChanged => _texts.ChainDataFileChanged,
        ChainReason.InstalledFromUnknown => _texts.ChainInstalledFromUnknown,
        ChainReason.NoBuiltPackToCompare => _texts.ChainNoBuiltPackToCompare,
        ChainReason.BuildChanged when input.Files.BuiltPack is { } built && input.InstalledFrom is { } installedFrom =>
            _texts.ChainBuildChanged(Fingerprint(built), Fingerprint(installedFrom)),
        _ => _texts.ChainStepText(step.Step, step.Status),
    };

    private string JoinTabs(IReadOnlyList<string> tabs)
    {
        var named = string.Join(", ", tabs.Take(MaxNamedTabs).Select(tab => DisplayText.Safe(tab)));
        return tabs.Count > MaxNamedTabs ? named + ", " + _texts.ChainMoreTabs(tabs.Count - MaxNamedTabs) : named;
    }

    private string Fingerprint(InstalledPack pack) =>
        _texts.ChainFingerprint(pack.Length, pack.LastWriteTimeUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncObjectTabs();
        RequestRefresh();
    }

    // Subscribes the object tabs that came and lets go of the ones that left; a reset of the list has no old items, so the set is compared.
    private void SyncObjectTabs()
    {
        var current = _tabs.Tabs.OfType<ObjectTabViewModel>().ToHashSet();
        foreach (var gone in _objectTabs.Where(tab => !current.Contains(tab)).ToList())
        {
            gone.PropertyChanged -= OnObjectTabChanged;
            _objectTabs.Remove(gone);
        }

        foreach (var tab in current)
        {
            if (_objectTabs.Add(tab))
            {
                tab.PropertyChanged += OnObjectTabChanged;
            }
        }
    }

    private void OnObjectTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ObjectTabViewModel.HasUnappliedText) or null)
        {
            RequestRefresh();
        }
    }
}
