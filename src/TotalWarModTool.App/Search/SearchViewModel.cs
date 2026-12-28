using System.Windows.Input;
using System.Windows.Threading;
using TotalWarModTool.Catalog;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>
/// The search window (spec 5.4, 5.8): the query, the four scope checkboxes (they are the <c>SearchScope*</c> settings), the hit list in groups and
/// the status line. Pure apart from the debounce timer of the query: the controller listens to <see cref="SearchRequested"/>,
/// <see cref="OpenRequested"/> and <see cref="RebuildRequested"/> and calls the Show methods.
/// </summary>
public sealed class SearchViewModel : ObservableObject
{
    private readonly GlobalSettings _settings;
    private readonly RelayCommand _rebuildCommand;
    private readonly OpenRowCommand _openCommand;
    private DispatcherTimer? _timer;
    private string _query = string.Empty;
    private IReadOnlyList<SearchRow> _rows = [];
    private string _message = string.Empty;
    private bool _indexStale;

    public SearchViewModel(AppTexts texts, GlobalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(settings);
        Texts = texts;
        _settings = settings;
        _rebuildCommand = new RelayCommand(() => RebuildRequested?.Invoke(this, EventArgs.Empty));
        _openCommand = new OpenRowCommand(row => OpenRequested?.Invoke(this, row));
        settings.Changed += (_, name) => OnSettingChanged(name);
    }

    public AppTexts Texts { get; }

    /// <summary>The wait after the last change of the query before <see cref="SearchRequested"/>. Tests shorten it.</summary>
    internal TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>The search text. A change raises <see cref="SearchRequested"/> once the query has rested for <see cref="Debounce"/>.</summary>
    public string Query
    {
        get => _query;
        set
        {
            if (SetProperty(ref _query, value ?? string.Empty))
            {
                RestartTimer();
            }
        }
    }

    public bool ScopeProject
    {
        get => _settings.SearchScopeProject;
        set => _settings.SearchScopeProject = value;
    }

    public bool ScopeMods
    {
        get => _settings.SearchScopeMods;
        set => _settings.SearchScopeMods = value;
    }

    public bool ScopeVanilla
    {
        get => _settings.SearchScopeVanilla;
        set => _settings.SearchScopeVanilla = value;
    }

    public bool ScopeTexts
    {
        get => _settings.SearchScopeTexts;
        set => _settings.SearchScopeTexts = value;
    }

    /// <summary>The checkboxes as the scope of a search.</summary>
    public SearchScope Scope => new(ScopeProject, ScopeMods, ScopeVanilla, ScopeTexts);

    /// <summary>Game texts are on, but no source is: the text group stays empty, the view says why.</summary>
    public bool TextsScopeHint => ScopeTexts && !(ScopeProject || ScopeMods || ScopeVanilla);

    /// <summary>Per group with hits: its header, the hits shown, and the "more" line when the group was capped.</summary>
    public IReadOnlyList<SearchRow> Rows => _rows;

    /// <summary>"Index outdated" (while <see cref="IndexStale"/>) above what the last search, open or build said; empty when nothing is to say.</summary>
    public string StatusText => string.Join(Environment.NewLine, new[] { _indexStale ? Texts.SearchStale : string.Empty, _message }
        .Where(part => part.Length > 0));

    /// <summary>The index no longer matches the files: the next search rebuilds it. The hits shown stay until then.</summary>
    public bool IndexStale => _indexStale;

    /// <summary>Parameter: the <see cref="SearchRow"/>. Raises <see cref="OpenRequested"/> for hits; headers and "more" lines do nothing.</summary>
    public ICommand OpenCommand => _openCommand;

    public ICommand RebuildIndexCommand => _rebuildCommand;

    /// <summary>Search now with <see cref="Query"/> and <see cref="Scope"/>.</summary>
    public event EventHandler? SearchRequested;

    /// <summary>A hit was opened (double click, Enter).</summary>
    public event EventHandler<SearchRow>? OpenRequested;

    /// <summary>Drop the index and search again.</summary>
    public event EventHandler? RebuildRequested;

    /// <summary>The hits of a search, in three groups; the status says when the query was too short or nothing was found.</summary>
    public void ShowResult(SearchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var rows = new List<SearchRow>();
        AddGroup(rows, Texts.SearchGroupObjects, result.Objects.Select(entry => (SearchRow)new SearchRow.ObjectHit(entry)).ToList(), result.ObjectsTotal);
        AddGroup(rows, Texts.SearchGroupRows, result.Rows.Select(entry => (SearchRow)new SearchRow.RowHit(entry)).ToList(), result.RowsTotal);
        AddGroup(rows, Texts.SearchGroupTexts, result.Texts.Select(entry => (SearchRow)new SearchRow.TextHit(entry)).ToList(), result.TextsTotal);
        SetRows(rows);
        SetMessage(result.TooShort ? Texts.SearchTooShort
            : result.ObjectsTotal + result.RowsTotal + result.TextsTotal == 0 ? Texts.SearchNone
            : string.Empty);
    }

    /// <summary>There is no index (the build was cancelled or failed): no hits, the status asks to search again.</summary>
    public void ShowNoIndex()
    {
        SetRows([]);
        SetMessage(Texts.SearchNoIndex);
    }

    public void ShowStale(bool stale)
    {
        if (SetProperty(ref _indexStale, stale, nameof(IndexStale)))
        {
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>A line for the status (why a hit did not open, why no index can be built now); the hits stay.</summary>
    public void ShowMessage(string message) => SetMessage(message ?? string.Empty);

    private static void AddGroup(List<SearchRow> rows, string title, IReadOnlyList<SearchRow> hits, int total)
    {
        if (hits.Count == 0)
        {
            return;
        }

        rows.Add(new SearchRow.Header(title, total, hits.Count));
        rows.AddRange(hits);
        if (total > hits.Count)
        {
            rows.Add(new SearchRow.More(title, total - hits.Count));
        }
    }

    private void SetRows(List<SearchRow> rows)
    {
        _rows = [.. rows.Select(row => row switch
        {
            SearchRow.Header header => header with { Text = Texts.SearchHeader(header.Title, header.Count) },
            SearchRow.More more => more with { Text = Texts.SearchMore(more.Count) },
            _ => row,
        })];
        OnPropertyChanged(nameof(Rows));
    }

    private void SetMessage(string message)
    {
        if (message != _message)
        {
            _message = message;
            OnPropertyChanged(nameof(StatusText));
        }
    }

    // Every change of a scope setting (here or elsewhere) searches at once; a pending debounce of the query is part of it.
    private void OnSettingChanged(string name)
    {
        var property = name switch
        {
            nameof(GlobalSettings.SearchScopeProject) => nameof(ScopeProject),
            nameof(GlobalSettings.SearchScopeMods) => nameof(ScopeMods),
            nameof(GlobalSettings.SearchScopeVanilla) => nameof(ScopeVanilla),
            nameof(GlobalSettings.SearchScopeTexts) => nameof(ScopeTexts),
            _ => null,
        };
        if (property is null)
        {
            return;
        }

        OnPropertyChanged(property);
        OnPropertyChanged(nameof(Scope));
        OnPropertyChanged(nameof(TextsScopeHint));
        _timer?.Stop();
        SearchRequested?.Invoke(this, EventArgs.Empty);
    }

    // Made on first use, on the thread of the view model (the UI thread).
    private void RestartTimer()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer();
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                SearchRequested?.Invoke(this, EventArgs.Empty);
            };
        }

        _timer.Stop();
        _timer.Interval = Debounce;
        _timer.Start();
    }

    /// <summary>Opens hits; anything else (a header, a "more" line, null) does nothing. Always enabled.</summary>
    private sealed class OpenRowCommand(Action<SearchRow> open) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter)
        {
            if (parameter is SearchRow { IsHit: true } row)
            {
                open(row);
            }
        }
    }
}
