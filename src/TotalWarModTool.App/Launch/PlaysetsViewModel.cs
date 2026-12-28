using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using TotalWarModTool.Launch;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>
/// The playsets window: on the left the playsets of the game with new, copy, rename, delete and the choice for the start; on the right the
/// mods of the edited playset. The mod list holds every candidate (the packs of the catalog without vanilla, the usable projects) and the
/// entries of the playset whose pack or project is missing. Active rows come first in load order, the inactive ones below by name; search
/// and origin filters narrow every row except the missing ones, which always show. A filtered active row keeps its place in the load order,
/// so the arrows move it within the whole playset. Every edit goes straight to <see cref="PlaysetsController"/>, which saves it later.
/// The view model listens to long-lived controllers: the window calls <see cref="Detach"/> when it closes.
/// </summary>
public sealed class PlaysetsViewModel : ObservableObject
{
    private static readonly PackCatalogResult EmptyCatalog = new([], false, []);

    private readonly PlaysetsController _playsets;
    private readonly WorkspaceController _workspace;
    private readonly ProjectsController? _projects;
    private readonly Func<string, bool> _confirmDelete;
    private readonly AppTexts _texts;
    private readonly RelayCommand _copy;
    private readonly RelayCommand _rename;
    private readonly RelayCommand _delete;
    private readonly RelayCommand _sort;
    private PlaysetRowViewModel? _editedPlayset;
    private string? _renameError;
    private string _searchText = string.Empty;
    private bool _showWorkshop = true;
    private bool _showData = true;
    private bool _showProjects = true;
    private IReadOnlyList<ModRowViewModel> _rows = [];

    /// <param name="projects">The projects of the game; null when there is no game profile.</param>
    /// <param name="confirmDelete">Asks whether the playset with the given name may be deleted. Passed in so the view model knows no dialogs.</param>
    public PlaysetsViewModel(PlaysetsController playsets, WorkspaceController workspace, ProjectsController? projects, Func<string, bool> confirmDelete,
        AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(playsets);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(confirmDelete);
        ArgumentNullException.ThrowIfNull(texts);

        _playsets = playsets;
        _workspace = workspace;
        _projects = projects;
        _confirmDelete = confirmDelete;
        _texts = texts;

        // Without a game profile nothing is saved: a playset made then would vanish on the next start, so the list cannot be edited.
        NewCommand = new RelayCommand(New, () => IsAvailable);
        _copy = new RelayCommand(Copy, () => IsAvailable && EditedPlayset is not null);
        _rename = new RelayCommand(StartRename, () => IsAvailable && EditedPlayset is not null);
        _delete = new RelayCommand(Delete, () => IsAvailable && EditedPlayset is not null);
        _sort = new RelayCommand(SortAlphabetically, () => EditedPlayset is not null);

        SyncPlaysets();
        Recompute();

        playsets.Changed += OnPlaysetsChanged;
        workspace.Changed += OnSourcesChanged;
        if (projects is not null)
        {
            projects.Changed += OnSourcesChanged;
        }

        // The origin tags, the project rows and the hint are texts: a language switch changes them.
        texts.PropertyChanged += OnTextsChanged;
    }

    /// <summary>The texts of the window.</summary>
    public AppTexts Texts => _texts;

    /// <summary>True when a game profile exists, so the playsets are saved.</summary>
    public bool IsAvailable => _playsets.IsAvailable;

    /// <summary>The line below the list: no game profile, no playset yet, or how to choose one.</summary>
    public string? Hint => !_playsets.IsAvailable ? _texts.PlaysetsNoGame
        : _playsets.Playsets.Count == 0 ? _texts.PlaysetsEmpty
        : _texts.PlaysetsSelectedHint;

    /// <summary>The playsets in file order, kept in step with the controller.</summary>
    public ObservableCollection<PlaysetRowViewModel> Playsets { get; } = [];

    /// <summary>The playset marked in the list, whose mods <see cref="Rows"/> shows. Defaults to the chosen playset, else the first.</summary>
    public PlaysetRowViewModel? EditedPlayset
    {
        get => _editedPlayset;
        set
        {
            if (SetProperty(ref _editedPlayset, value))
            {
                RaiseEditedCommands();
                RecomputeRows();
            }
        }
    }

    /// <summary>Adds a new playset and marks it.</summary>
    public ICommand NewCommand { get; }

    /// <summary>Copies the edited playset behind it and marks the copy.</summary>
    public ICommand CopyCommand => _copy;

    /// <summary>Puts the edited playset into inline rename.</summary>
    public ICommand RenameCommand => _rename;

    /// <summary>Deletes the edited playset after asking.</summary>
    public ICommand DeleteCommand => _delete;

    /// <summary>Why the last rename was refused; null when there is nothing to say.</summary>
    public string? RenameError
    {
        get => _renameError;
        private set => SetProperty(ref _renameError, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                RecomputeRows();
            }
        }
    }

    public bool ShowWorkshop
    {
        get => _showWorkshop;
        set
        {
            if (SetProperty(ref _showWorkshop, value))
            {
                RecomputeRows();
            }
        }
    }

    public bool ShowData
    {
        get => _showData;
        set
        {
            if (SetProperty(ref _showData, value))
            {
                RecomputeRows();
            }
        }
    }

    public bool ShowProjects
    {
        get => _showProjects;
        set
        {
            if (SetProperty(ref _showProjects, value))
            {
                RecomputeRows();
            }
        }
    }

    /// <summary>The mod list of the edited playset; empty without one. Replaced as a whole on every change.</summary>
    public IReadOnlyList<ModRowViewModel> Rows
    {
        get => _rows;
        private set => SetProperty(ref _rows, value);
    }

    /// <summary>Orders the entries of the edited playset by pack name, ordinal and ignoring case.</summary>
    public ICommand SortAlphabeticallyCommand => _sort;

    /// <summary>Takes the typed name. A name that cannot be used keeps the row in rename mode with <see cref="RenameError"/>.</summary>
    public void CommitRename(PlaysetRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);

        // Enter commits, and the focus that leaves the box afterwards commits again: the second call finds the row done.
        if (!row.IsRenaming)
        {
            return;
        }

        if (!_playsets.Rename(row.Id, row.RenameText))
        {
            RenameError = _texts.PlaysetsNameInvalid;
            return;
        }

        RenameError = null;
        row.IsRenaming = false;
    }

    /// <summary>Leaves rename mode without changing the name.</summary>
    public void CancelRename(PlaysetRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);

        RenameError = null;
        row.IsRenaming = false;
    }

    /// <summary>Makes the playset the one the game start uses (double click).</summary>
    public void Choose(Guid id) => _playsets.Select(id);

    /// <summary>Stops listening to the playsets, the workspace, the projects and the texts.</summary>
    public void Detach()
    {
        _playsets.Changed -= OnPlaysetsChanged;
        _workspace.Changed -= OnSourcesChanged;
        if (_projects is not null)
        {
            _projects.Changed -= OnSourcesChanged;
        }

        _texts.PropertyChanged -= OnTextsChanged;
    }

    private void OnPlaysetsChanged(object? sender, EventArgs e)
    {
        SyncPlaysets();
        Recompute();
    }

    private void OnSourcesChanged(object? sender, EventArgs e) => RecomputeRows();

    private void OnTextsChanged(object? sender, PropertyChangedEventArgs e) => Recompute();

    private void New()
    {
        var created = _playsets.Create();
        EditedPlayset = Playsets.FirstOrDefault(row => row.Id == created.Id);
    }

    private void Copy()
    {
        if (EditedPlayset is { } edited && _playsets.Copy(edited.Id, _texts.PlaysetsCopySuffix) is { } copy)
        {
            EditedPlayset = Playsets.FirstOrDefault(row => row.Id == copy.Id);
        }
    }

    private void StartRename()
    {
        if (EditedPlayset is { } edited)
        {
            edited.RenameText = edited.Name;
            edited.IsRenaming = true;
        }
    }

    private void Delete()
    {
        if (EditedPlayset is { } edited && _confirmDelete(edited.Name))
        {
            _playsets.Delete(edited.Id);
        }
    }

    private void SortAlphabetically()
    {
        if (EditedPlayset is not { } edited || _playsets.Find(edited.Id) is not { } playset)
        {
            return;
        }

        var resolved = LaunchPlanner.Resolve(playset, _workspace.Catalog ?? EmptyCatalog, _playsets.ProjectInfos());
        var keys = new Dictionary<PlaysetEntry, string>();
        foreach (var entry in resolved)
        {
            keys.TryAdd(entry.Entry, entry.Problem == LaunchEntryProblem.None ? entry.PackName : entry.Entry.PackName ?? string.Empty);
        }

        _playsets.SortAlphabetically(edited.Id, entry => keys[entry]);
    }

    // Updates the rows in place by id (name, mark), adds new ones and drops gone ones, in the order of the controller.
    private void SyncPlaysets()
    {
        var list = _playsets.Playsets;
        var ids = list.Select(set => set.Id).ToHashSet();
        for (var index = Playsets.Count - 1; index >= 0; index--)
        {
            if (!ids.Contains(Playsets[index].Id))
            {
                Playsets.RemoveAt(index);
            }
        }

        for (var index = 0; index < list.Count; index++)
        {
            var set = list[index];
            var current = IndexOfRow(set.Id);
            if (current < 0)
            {
                Playsets.Insert(index, new PlaysetRowViewModel(set.Id, set.Name));
            }
            else if (current != index)
            {
                Playsets.Move(current, index);
            }

            var row = Playsets[index];
            row.Name = set.Name;
            row.IsChosen = set.Id == _playsets.SelectedId;
        }

        // A list box sets its selection to null when the selected row is removed.
        if (EditedPlayset is null || !Playsets.Contains(EditedPlayset))
        {
            EditedPlayset = Playsets.FirstOrDefault(row => row.IsChosen) ?? Playsets.FirstOrDefault();
        }
    }

    private int IndexOfRow(Guid id)
    {
        for (var index = 0; index < Playsets.Count; index++)
        {
            if (Playsets[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }

    private void Recompute()
    {
        OnPropertyChanged(nameof(Hint));
        RecomputeRows();
    }

    private void RecomputeRows()
    {
        Rows = EditedPlayset is { } edited && _playsets.Find(edited.Id) is { } playset ? ComputeRows(playset) : [];
    }

    private IReadOnlyList<ModRowViewModel> ComputeRows(Playset playset)
    {
        var catalog = _workspace.Catalog ?? EmptyCatalog;
        var projects = _playsets.ProjectInfos();
        var candidates = Candidates(catalog, projects);
        var resolved = LaunchPlanner.Resolve(playset, catalog, projects);

        var active = new List<(Candidate Data, PlaysetEntry Entry, bool Missing)>();
        var used = new HashSet<Candidate>();
        foreach (var entry in resolved)
        {
            var match = candidates.FirstOrDefault(c => Matches(c, entry));
            if (entry.Problem != LaunchEntryProblem.None)
            {
                // A pack or project whose name cannot be used is a candidate too: it shows once, as the missing row.
                if (match is not null)
                {
                    used.Add(match);
                }

                active.Add((Missing(entry), entry.Entry, true));
                continue;
            }

            // A resolved entry without a candidate (a data pack that shows as its project) keeps its own row, so the positions have no gap.
            var candidate = match ?? Resolved(entry);
            used.Add(candidate);
            active.Add((candidate, entry.Entry, false));
        }

        // Positions come from the whole active list; the filters only hide rows.
        var rows = new List<ModRowViewModel>();
        for (var position = 0; position < active.Count; position++)
        {
            var (data, entry, missing) = active[position];
            if (missing || IsShown(data))
            {
                rows.Add(Row(playset.Id, data, entry, missing, position, active.Count));
            }
        }

        rows.AddRange(candidates
            .Where(c => !used.Contains(c) && IsShown(c))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => Row(playset.Id, c, c.Entry, false, -1, active.Count)));
        return rows;
    }

    private List<Candidate> Candidates(PackCatalogResult catalog, IReadOnlyList<LaunchProjectInfo> projects)
    {
        var candidates = new List<Candidate>();
        foreach (var pack in catalog.Packs)
        {
            if (pack.Origin == PackOrigin.Vanilla)
            {
                continue;
            }

            if (pack.Origin == PackOrigin.Workshop)
            {
                candidates.Add(new Candidate(PlaysetEntry.Pack(pack.Name, pack.WorkshopId), pack.Name, pack.Name, ModRowOrigin.Workshop, pack.WorkshopId));
                continue;
            }

            // The installed pack of a project shows only as the project.
            if (projects.Any(p => string.Equals(p.Installed?.FileName, pack.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            candidates.Add(new Candidate(PlaysetEntry.Pack(pack.Name, null), pack.Name, pack.Name, ModRowOrigin.Data, null));
        }

        foreach (var project in projects)
        {
            candidates.Add(new Candidate(PlaysetEntry.Project(project.Id), _texts.PlaysetsProjectRow(project.Name, project.PackName), project.PackName,
                ModRowOrigin.Project, null));
        }

        return candidates;
    }

    // The playset entry keeps its own spelling; it is matched against the pack the planner resolved it to, never against an entry built from the catalog.
    private static bool Matches(Candidate candidate, ResolvedEntry entry)
    {
        if (entry.Entry.Kind == PlaysetEntryKind.Project)
        {
            return candidate.Origin == ModRowOrigin.Project && candidate.Entry.ProjectId == entry.Entry.ProjectId;
        }

        var origin = entry.Entry.WorkshopId is null ? ModRowOrigin.Data : ModRowOrigin.Workshop;
        return candidate.Origin == origin
            && string.Equals(candidate.WorkshopId, entry.Entry.WorkshopId, StringComparison.Ordinal)
            && string.Equals(candidate.PackName, entry.PackName, StringComparison.OrdinalIgnoreCase);
    }

    private static Candidate Resolved(ResolvedEntry entry) =>
        new(entry.Entry, entry.PackName, entry.PackName, OriginOf(entry.Entry), entry.Entry.WorkshopId);

    // A missing project entry has no pack name: it shows the name from the project list, or its id once the project left the list.
    private Candidate Missing(ResolvedEntry entry)
    {
        var name = entry.PackName.Length > 0 ? entry.PackName
            : entry.Entry.ProjectId is { } id ? LaunchProjectInfos.NameOf(_projects, id)
            : string.Empty;
        return new Candidate(entry.Entry, name, entry.PackName, OriginOf(entry.Entry), entry.Entry.WorkshopId);
    }

    private static ModRowOrigin OriginOf(PlaysetEntry entry) =>
        entry.Kind == PlaysetEntryKind.Project ? ModRowOrigin.Project
        : entry.WorkshopId is null ? ModRowOrigin.Data
        : ModRowOrigin.Workshop;

    private bool IsShown(Candidate candidate)
    {
        var originShown = candidate.Origin switch
        {
            ModRowOrigin.Workshop => ShowWorkshop,
            ModRowOrigin.Data => ShowData,
            _ => ShowProjects,
        };
        if (!originShown)
        {
            return false;
        }

        var search = SearchText;
        return search.Length == 0
            || candidate.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            || candidate.PackName.Contains(search, StringComparison.OrdinalIgnoreCase)
            || (candidate.WorkshopId?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private ModRowViewModel Row(Guid playsetId, Candidate data, PlaysetEntry entry, bool missing, int position, int activeCount)
    {
        var active = position >= 0;
        return new ModRowViewModel(
            () => _playsets.SetEntryActive(playsetId, entry, !active),
            () => _playsets.MoveEntry(playsetId, entry, -1),
            () => _playsets.MoveEntry(playsetId, entry, 1))
        {
            Entry = entry,
            Name = data.Name,
            PackName = data.PackName,
            Origin = data.Origin,
            OriginText = missing ? _texts.PlaysetsMissing : OriginText(data),
            WorkshopId = data.WorkshopId,
            IsActive = active,
            Position = position,
            IsMissing = missing,
            CanMoveUp = active && position > 0,
            CanMoveDown = active && position < activeCount - 1,
        };
    }

    private string OriginText(Candidate data) => data.Origin switch
    {
        ModRowOrigin.Workshop => _texts.PlaysetsOriginWorkshop(data.WorkshopId ?? string.Empty),
        ModRowOrigin.Data => _texts.PlaysetsOriginData,
        _ => _texts.PlaysetsOriginProject,
    };

    private void RaiseEditedCommands()
    {
        _copy.RaiseCanExecuteChanged();
        _rename.RaiseCanExecuteChanged();
        _delete.RaiseCanExecuteChanged();
        _sort.RaiseCanExecuteChanged();
    }

    // What a row shows, before it is placed; compared by reference, so two equal candidates stay two rows.
    private sealed class Candidate(PlaysetEntry entry, string name, string packName, ModRowOrigin origin, string? workshopId)
    {
        public PlaysetEntry Entry { get; } = entry;

        public string Name { get; } = name;

        public string PackName { get; } = packName;

        public ModRowOrigin Origin { get; } = origin;

        public string? WorkshopId { get; } = workshopId;
    }
}
