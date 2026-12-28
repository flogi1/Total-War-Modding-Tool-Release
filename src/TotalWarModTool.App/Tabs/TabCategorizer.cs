using System.Collections.Specialized;
using System.IO;
using TotalWarModTool.Categories;
using TotalWarModTool.Logging;

namespace TotalWarModTool.App;

/// <summary>One entry of the category menu of a tab. <paramref name="Id"/> null is "Automatic"; <paramref name="IsChecked"/> marks the one that applies.</summary>
public sealed record CategoryChoice(string? Id, string Label, string ColorHex, bool IsChecked);

/// <summary>
/// Sets <see cref="TabViewModel.Category"/> of every open tab: the manual assignment of the tab in its project if there is one, else the
/// category the matcher finds for its origin and path. A project tab belongs to its own project, every other tab to the active one; without
/// a project there is no manual assignment. Follows the tab list, the category list, the assignments and the active project; <see cref="Refresh"/>
/// takes new names and colours (a change of the language or the theme). Never throws out of an event handler.
/// </summary>
public sealed class TabCategorizer
{
    private readonly TabsViewModel _tabs;
    private readonly TabCategoryStore _categories;
    private readonly TabAssignmentStore _assignments;
    private readonly ProjectsController? _projects;
    private readonly Func<TabCategory, string> _colorHexOf;
    private readonly Func<TabCategory, string> _displayNameOf;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;

    /// <param name="colorHexOf">The colour of a category in the current theme (<c>#RRGGBB</c>).</param>
    /// <param name="displayNameOf">The name of a category in the current language.</param>
    public TabCategorizer(TabsViewModel tabs, TabCategoryStore categories, TabAssignmentStore assignments, ProjectsController? projects,
        Func<TabCategory, string> colorHexOf, Func<TabCategory, string> displayNameOf, IAppLog log, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(colorHexOf);
        ArgumentNullException.ThrowIfNull(displayNameOf);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);
        _tabs = tabs;
        _categories = categories;
        _assignments = assignments;
        _projects = projects;
        _colorHexOf = colorHexOf;
        _displayNameOf = displayNameOf;
        _log = log;
        _texts = texts;

        // A broken or newer file of a project is found when it is first read, which the first refresh below already does.
        assignments.Problem += (_, problem) => _log.Warn(problem);

        // Before the first read of an assignment: the store drops entries of categories it does not know, and it knows only the built-in ones so far.
        SanitizeAssignments();
        tabs.Tabs.CollectionChanged += OnTabsChanged;
        categories.Changed += (_, _) =>
        {
            SanitizeAssignments();
            RefreshAll();
        };
        assignments.Changed += (_, _) => RefreshAll();
        if (projects is not null)
        {
            projects.Changed += (_, _) => RefreshAll();
        }

        RefreshAll();
    }

    /// <summary>Computes the category of every tab again, with the names and colours of now.</summary>
    public void Refresh() => RefreshAll();

    /// <summary>The entries of the category menu of a tab: "Automatic (&lt;its automatic category&gt;)", then every category in list order.</summary>
    public IReadOnlyList<CategoryChoice> ChoicesFor(TabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var automatic = AutomaticOf(tab);
        var assigned = AssignedOf(tab);
        var choices = new List<CategoryChoice>
        {
            new(null, _texts.TabCategoryAutomatic(_displayNameOf(automatic)), _colorHexOf(automatic), assigned is null),
        };
        choices.AddRange(_categories.Categories.Select(c => new CategoryChoice(c.Id, _displayNameOf(c), _colorHexOf(c), c.Id == assigned?.Id)));
        return choices;
    }

    /// <summary>
    /// Null when the tab can get a manual category; otherwise why not (the category list is protected, there is no project to store it in,
    /// or the file of that project could not be read).
    /// </summary>
    public string? AssignDisabledReason(TabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_categories.ProtectedReason is not null)
        {
            return _texts.TabCategoryListProtected;
        }

        if (ProjectOf(tab) is not { } projectId)
        {
            return _texts.TabCategoryNoProject;
        }

        return _assignments.IsProtected(projectId) ? _texts.TabCategoryAssignmentsProtected : null;
    }

    /// <summary>
    /// Assigns a category to the tab in its project (null: back to automatic) and stores it. Does nothing without a project or for an id that
    /// is not in the list, and nothing (but a log line) while the category list is protected. A file that cannot be written is logged; the
    /// assignment applies anyway until the app closes.
    /// </summary>
    public void Assign(TabViewModel tab, string? categoryId)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (ProjectOf(tab) is not { } projectId || (categoryId is not null && _categories.Find(categoryId) is null))
        {
            return;
        }

        // The list holds the defaults then, so the store has dropped the entries of the user's categories from what it read: saving the
        // project file would remove them for good.
        if (_categories.ProtectedReason is { } reason)
        {
            _log.Warn($"The category of the tab '{tab.TabKey}' was not saved: {reason}.");
            return;
        }

        try
        {
            _assignments.Set(projectId, tab.TabKey, categoryId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Warn($"The category of the tab '{tab.TabKey}' was not saved: {ex.Message}");
        }
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            RefreshAll();
            return;
        }

        // A removed tab keeps what it had; nothing listens to it here.
        foreach (var tab in e.NewItems?.OfType<TabViewModel>() ?? [])
        {
            tab.Category = InfoOf(tab);
        }
    }

    private void RefreshAll()
    {
        foreach (var tab in _tabs.Tabs)
        {
            tab.Category = InfoOf(tab);
        }
    }

    private TabCategoryInfo InfoOf(TabViewModel tab)
    {
        var assigned = AssignedOf(tab);
        var category = assigned ?? AutomaticOf(tab);
        return new TabCategoryInfo(category.Id, _displayNameOf(category), _colorHexOf(category), assigned is not null);
    }

    private TabCategory AutomaticOf(TabViewModel tab)
    {
        var list = _categories.Categories;

        // An object tab is matched by its key (object:<table>), every other tab by the path of its entry.
        var path = tab.PackPath.StartsWith(TabSource.ObjectPrefix, StringComparison.Ordinal) ? tab.PackPath : tab.EntryPath;
        var id = TabCategoryMatcher.Match(list, tab.Origin, path);
        return _categories.Find(id) ?? list[^1];
    }

    private TabCategory? AssignedOf(TabViewModel tab) =>
        ProjectOf(tab) is { } projectId && _assignments.Get(projectId, tab.TabKey) is { } id ? _categories.Find(id) : null;

    // The project a manual category is stored in: the project of a project tab, else the active one. A project that is no longer in the list
    // (removed while its tab stays open) is none: its folder under the roaming root would be created again by the next assignment.
    private Guid? ProjectOf(TabViewModel tab)
    {
        var id = TabSource.TryGetProjectId(tab.PackPath, out var own) ? own : _projects?.ActiveId;
        return id is { } projectId && _projects is not null && _projects.Projects.Any(p => p.Id == projectId) ? projectId : null;
    }

    // Drops the assignments of categories that no longer exist. Not while the list is protected: it holds the defaults then, and cleaning
    // against them would remove every assignment of a category of the user.
    private void SanitizeAssignments()
    {
        if (_categories.ProtectedReason is { } reason)
        {
            _log.Warn($"The tab categories of the projects were not cleaned: {reason}.");
            return;
        }

        try
        {
            var removed = _assignments.Sanitize(_categories.Categories.Select(c => c.Id).ToHashSet());
            if (removed.Count > 0)
            {
                _log.Info($"Removed the manual category of {removed.Count} tab(s) because it no longer exists: {string.Join(", ", removed)}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"The tab categories of a project could not be cleaned on disk: {ex.Message}");
        }
    }
}
