namespace TotalWarModTool.Settings;

public enum ThemeChoice { System, Light, Dark }

public enum TileSize { Large, Medium, Compact }

public enum ToolbarPosition { Top, Left, Right, Bottom }

/// <summary>Where the object editor offers its suggestions: in its own window, in the catalog, or both.</summary>
public enum SuggestionDisplay { Popup, Catalog, Both }

/// <summary>
/// Global (per user, not per project) settings. Every setting is changed through its property, which raises <see cref="Changed"/>
/// only when the value really changes, so the UI and other services can react immediately.
/// </summary>
public sealed class GlobalSettings
{
    private const string DefaultLanguage = "en";
    private const double DefaultDockWidth = 320;
    private const double MinDockWidth = 200;

    private string _language = DefaultLanguage;
    private ThemeChoice _theme = ThemeChoice.System;
    private WindowPlacement? _mainWindow;
    private string? _selectedGame;
    private string? _schemaFolder;
    private IReadOnlyList<string> _tileOrder = TileCatalog.DefaultOrder.ToList();
    private readonly HashSet<string> _hiddenTiles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _iconOnlyTiles = new(StringComparer.Ordinal);
    private TileSize _tileSize = TileSize.Large;
    private bool _tileLabelsVisible = true;
    private bool _tileBarVisible = true;
    private bool _pathBarVisible = true;
    private bool _filterBarVisible = true;
    private bool _colorizeWholeTab;
    private IReadOnlyList<string> _toolbarOrder = ToolbarCatalog.DefaultOrder.ToList();
    private readonly HashSet<string> _hiddenToolbarItems = new(StringComparer.Ordinal);
    private ToolbarPosition _toolbarPosition = ToolbarPosition.Top;
    private bool _toolbarLabelsVisible = true;
    private int _settingsCategory;
    private bool _scriptLogging;
    private bool _skipIntroMovies;
    private WindowPlacement? _playsetsWindow;
    private WindowPlacement? _gameCrashWindow;
    private WindowPlacement? _projectCheckWindow;
    private WindowPlacement? _catalogWindow;
    private WindowPlacement? _searchWindow;
    private bool _catalogDocked;
    private bool _searchDocked;
    private double _dockWidth = DefaultDockWidth;
    private bool _searchScopeProject = true;
    private bool _searchScopeMods = true;
    private bool _searchScopeVanilla = true;
    private bool _searchScopeTexts = true;
    private SuggestionDisplay _suggestionDisplay = SuggestionDisplay.Popup;
    private bool _checkForUpdatesAtStart = true;
    private DateTimeOffset? _lastUpdateCheck;
    private string? _skippedUpdateVersion;

    /// <summary>Argument: the name of the changed property.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>Language code. The setter trims and lower-cases it; a blank value becomes <see cref="DefaultLanguage"/>.</summary>
    public string Language
    {
        get => _language;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? DefaultLanguage : value.Trim().ToLowerInvariant();
            if (normalized == _language)
            {
                return;
            }

            _language = normalized;
            Changed?.Invoke(this, nameof(Language));
        }
    }

    public ThemeChoice Theme
    {
        get => _theme;
        set
        {
            if (value == _theme)
            {
                return;
            }

            _theme = value;
            Changed?.Invoke(this, nameof(Theme));
        }
    }

    public WindowPlacement? MainWindow
    {
        get => _mainWindow;
        set
        {
            if (Equals(value, _mainWindow))
            {
                return;
            }

            _mainWindow = value;
            Changed?.Invoke(this, nameof(MainWindow));
        }
    }

    /// <summary>Profile id of the selected game. The setter trims; a blank value becomes null (no game chosen yet).</summary>
    public string? SelectedGame
    {
        get => _selectedGame;
        set
        {
            var normalized = NormalizeText(value);
            if (normalized == _selectedGame)
            {
                return;
            }

            _selectedGame = normalized;
            Changed?.Invoke(this, nameof(SelectedGame));
        }
    }

    /// <summary>Override folder for schema files. The setter trims; a blank value becomes null (use the default schema source).</summary>
    public string? SchemaFolder
    {
        get => _schemaFolder;
        set
        {
            var normalized = NormalizeText(value);
            if (normalized == _schemaFolder)
            {
                return;
            }

            _schemaFolder = normalized;
            Changed?.Invoke(this, nameof(SchemaFolder));
        }
    }

    /// <summary>Order of the tiles. The setter normalizes it: unknown ids and duplicates drop out, missing ids are appended.</summary>
    public IReadOnlyList<string> TileOrder
    {
        get => _tileOrder;
        set
        {
            var normalized = ReorderList.Complete(value, TileCatalog.DefaultOrder);
            if (normalized.SequenceEqual(_tileOrder))
            {
                return;
            }

            _tileOrder = normalized;
            Changed?.Invoke(this, nameof(TileOrder));
        }
    }

    public IReadOnlyCollection<string> HiddenTiles => _hiddenTiles;

    public bool IsTileVisible(string id) => !_hiddenTiles.Contains(id);

    public void SetTileVisible(string id, bool visible) => SetMember(_hiddenTiles, id, !visible, nameof(HiddenTiles));

    public IReadOnlyCollection<string> IconOnlyTiles => _iconOnlyTiles;

    public bool IsTileIconOnly(string id) => _iconOnlyTiles.Contains(id);

    public void SetTileIconOnly(string id, bool iconOnly) => SetMember(_iconOnlyTiles, id, iconOnly, nameof(IconOnlyTiles));

    public TileSize TileSize
    {
        get => _tileSize;
        set
        {
            if (value == _tileSize)
            {
                return;
            }

            _tileSize = value;
            Changed?.Invoke(this, nameof(TileSize));
        }
    }

    public bool TileLabelsVisible
    {
        get => _tileLabelsVisible;
        set
        {
            if (value == _tileLabelsVisible)
            {
                return;
            }

            _tileLabelsVisible = value;
            Changed?.Invoke(this, nameof(TileLabelsVisible));
        }
    }

    public bool TileBarVisible
    {
        get => _tileBarVisible;
        set
        {
            if (value == _tileBarVisible)
            {
                return;
            }

            _tileBarVisible = value;
            Changed?.Invoke(this, nameof(TileBarVisible));
        }
    }

    /// <summary>Shows the path bar above the tab content.</summary>
    public bool PathBarVisible
    {
        get => _pathBarVisible;
        set
        {
            if (value == _pathBarVisible)
            {
                return;
            }

            _pathBarVisible = value;
            Changed?.Invoke(this, nameof(PathBarVisible));
        }
    }

    /// <summary>Shows the filter bar (category and origin filters) above the tab content.</summary>
    public bool FilterBarVisible
    {
        get => _filterBarVisible;
        set
        {
            if (value == _filterBarVisible)
            {
                return;
            }

            _filterBarVisible = value;
            Changed?.Invoke(this, nameof(FilterBarVisible));
        }
    }

    /// <summary>Colors the whole tab with its category color instead of only the stripe.</summary>
    public bool ColorizeWholeTab
    {
        get => _colorizeWholeTab;
        set
        {
            if (value == _colorizeWholeTab)
            {
                return;
            }

            _colorizeWholeTab = value;
            Changed?.Invoke(this, nameof(ColorizeWholeTab));
        }
    }

    /// <summary>Order of the toolbar including separators (<c>sep:n</c>). The setter normalizes it like <see cref="TileOrder"/>.</summary>
    public IReadOnlyList<string> ToolbarOrder
    {
        get => _toolbarOrder;
        set
        {
            var normalized = ReorderList.Complete(value, ToolbarCatalog.All, ToolbarCatalog.IsSeparator);
            if (normalized.SequenceEqual(_toolbarOrder))
            {
                return;
            }

            _toolbarOrder = normalized;
            Changed?.Invoke(this, nameof(ToolbarOrder));
        }
    }

    public IReadOnlyCollection<string> HiddenToolbarItems => _hiddenToolbarItems;

    public bool IsToolbarItemVisible(string id) => !_hiddenToolbarItems.Contains(id);

    public void SetToolbarItemVisible(string id, bool visible) => SetMember(_hiddenToolbarItems, id, !visible, nameof(HiddenToolbarItems));

    public ToolbarPosition ToolbarPosition
    {
        get => _toolbarPosition;
        set
        {
            if (value == _toolbarPosition)
            {
                return;
            }

            _toolbarPosition = value;
            Changed?.Invoke(this, nameof(ToolbarPosition));
        }
    }

    public bool ToolbarLabelsVisible
    {
        get => _toolbarLabelsVisible;
        set
        {
            if (value == _toolbarLabelsVisible)
            {
                return;
            }

            _toolbarLabelsVisible = value;
            Changed?.Invoke(this, nameof(ToolbarLabelsVisible));
        }
    }

    /// <summary>Index of the selected page in the settings window. The setter turns negative values into 0.</summary>
    public int SettingsCategory
    {
        get => _settingsCategory;
        set
        {
            var normalized = Math.Max(0, value);
            if (normalized == _settingsCategory)
            {
                return;
            }

            _settingsCategory = normalized;
            Changed?.Invoke(this, nameof(SettingsCategory));
        }
    }

    /// <summary>Starts the game with script logging enabled.</summary>
    public bool ScriptLogging
    {
        get => _scriptLogging;
        set
        {
            if (value == _scriptLogging)
            {
                return;
            }

            _scriptLogging = value;
            Changed?.Invoke(this, nameof(ScriptLogging));
        }
    }

    /// <summary>Starts the game without the intro movies.</summary>
    public bool SkipIntroMovies
    {
        get => _skipIntroMovies;
        set
        {
            if (value == _skipIntroMovies)
            {
                return;
            }

            _skipIntroMovies = value;
            Changed?.Invoke(this, nameof(SkipIntroMovies));
        }
    }

    /// <summary>Position and size of the playsets window; null until the user has moved or resized it.</summary>
    public WindowPlacement? PlaysetsWindow
    {
        get => _playsetsWindow;
        set
        {
            if (Equals(value, _playsetsWindow))
            {
                return;
            }

            _playsetsWindow = value;
            Changed?.Invoke(this, nameof(PlaysetsWindow));
        }
    }

    /// <summary>Position and size of the window for the crash report of the game; null until the user has moved or resized it.</summary>
    public WindowPlacement? GameCrashWindow
    {
        get => _gameCrashWindow;
        set
        {
            if (Equals(value, _gameCrashWindow))
            {
                return;
            }

            _gameCrashWindow = value;
            Changed?.Invoke(this, nameof(GameCrashWindow));
        }
    }

    /// <summary>Position and size of the window for the check of the projects; null until the user has moved or resized it.</summary>
    public WindowPlacement? ProjectCheckWindow
    {
        get => _projectCheckWindow;
        set
        {
            if (Equals(value, _projectCheckWindow))
            {
                return;
            }

            _projectCheckWindow = value;
            Changed?.Invoke(this, nameof(ProjectCheckWindow));
        }
    }

    /// <summary>Position and size of the catalog window while it is floating; null until the user has moved or resized it.</summary>
    public WindowPlacement? CatalogWindow
    {
        get => _catalogWindow;
        set
        {
            if (Equals(value, _catalogWindow))
            {
                return;
            }

            _catalogWindow = value;
            Changed?.Invoke(this, nameof(CatalogWindow));
        }
    }

    /// <summary>Position and size of the search window while it is floating; null until the user has moved or resized it.</summary>
    public WindowPlacement? SearchWindow
    {
        get => _searchWindow;
        set
        {
            if (Equals(value, _searchWindow))
            {
                return;
            }

            _searchWindow = value;
            Changed?.Invoke(this, nameof(SearchWindow));
        }
    }

    /// <summary>The catalog window is docked beside the main content instead of floating.</summary>
    public bool CatalogDocked
    {
        get => _catalogDocked;
        set
        {
            if (value == _catalogDocked)
            {
                return;
            }

            _catalogDocked = value;
            Changed?.Invoke(this, nameof(CatalogDocked));
        }
    }

    /// <summary>The search window is docked beside the main content instead of floating.</summary>
    public bool SearchDocked
    {
        get => _searchDocked;
        set
        {
            if (value == _searchDocked)
            {
                return;
            }

            _searchDocked = value;
            Changed?.Invoke(this, nameof(SearchDocked));
        }
    }

    /// <summary>Width of the docked side panel. The setter ignores non-finite values and raises anything below 200 to 200.</summary>
    public double DockWidth
    {
        get => _dockWidth;
        set
        {
            if (!double.IsFinite(value))
            {
                return;
            }

            var normalized = Math.Max(MinDockWidth, value);
            if (normalized == _dockWidth)
            {
                return;
            }

            _dockWidth = normalized;
            Changed?.Invoke(this, nameof(DockWidth));
        }
    }

    /// <summary>Search includes the files of the open project.</summary>
    public bool SearchScopeProject
    {
        get => _searchScopeProject;
        set
        {
            if (value == _searchScopeProject)
            {
                return;
            }

            _searchScopeProject = value;
            Changed?.Invoke(this, nameof(SearchScopeProject));
        }
    }

    /// <summary>Search includes the files of the installed mods.</summary>
    public bool SearchScopeMods
    {
        get => _searchScopeMods;
        set
        {
            if (value == _searchScopeMods)
            {
                return;
            }

            _searchScopeMods = value;
            Changed?.Invoke(this, nameof(SearchScopeMods));
        }
    }

    /// <summary>Search includes the vanilla game files.</summary>
    public bool SearchScopeVanilla
    {
        get => _searchScopeVanilla;
        set
        {
            if (value == _searchScopeVanilla)
            {
                return;
            }

            _searchScopeVanilla = value;
            Changed?.Invoke(this, nameof(SearchScopeVanilla));
        }
    }

    /// <summary>Search includes the localization texts.</summary>
    public bool SearchScopeTexts
    {
        get => _searchScopeTexts;
        set
        {
            if (value == _searchScopeTexts)
            {
                return;
            }

            _searchScopeTexts = value;
            Changed?.Invoke(this, nameof(SearchScopeTexts));
        }
    }

    /// <summary>Where the object editor shows its suggestions while typing.</summary>
    public SuggestionDisplay SuggestionDisplay
    {
        get => _suggestionDisplay;
        set
        {
            if (value == _suggestionDisplay)
            {
                return;
            }

            _suggestionDisplay = value;
            Changed?.Invoke(this, nameof(SuggestionDisplay));
        }
    }

    /// <summary>Searches for a new version of the tool when it starts.</summary>
    public bool CheckForUpdatesAtStart
    {
        get => _checkForUpdatesAtStart;
        set
        {
            if (value == _checkForUpdatesAtStart)
            {
                return;
            }

            _checkForUpdatesAtStart = value;
            Changed?.Invoke(this, nameof(CheckForUpdatesAtStart));
        }
    }

    /// <summary>Time of the last search for a new version; null if there was none.</summary>
    public DateTimeOffset? LastUpdateCheck
    {
        get => _lastUpdateCheck;
        set
        {
            if (value == _lastUpdateCheck)
            {
                return;
            }

            _lastUpdateCheck = value;
            Changed?.Invoke(this, nameof(LastUpdateCheck));
        }
    }

    /// <summary>Version of the tool the user chose to skip. The setter trims; a blank value becomes null (none skipped).</summary>
    public string? SkippedUpdateVersion
    {
        get => _skippedUpdateVersion;
        set
        {
            var normalized = NormalizeText(value);
            if (normalized == _skippedUpdateVersion)
            {
                return;
            }

            _skippedUpdateVersion = normalized;
            Changed?.Invoke(this, nameof(SkippedUpdateVersion));
        }
    }

    private void SetMember(HashSet<string> set, string id, bool present, string propertyName)
    {
        if (present ? set.Add(id) : set.Remove(id))
        {
            Changed?.Invoke(this, propertyName);
        }
    }

    private static string? NormalizeText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}