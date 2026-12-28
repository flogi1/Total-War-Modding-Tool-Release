using System.ComponentModel;
using System.Windows.Input;
using TotalWarModTool.Categories;

namespace TotalWarModTool.App;

/// <summary>One check box of the filter bar: an origin (<see cref="ColorHex"/> null) or a category. Unchecked hides the tabs of that group.</summary>
public sealed class FilterEntryViewModel : ObservableObject
{
    private readonly Action _checkedChanged;
    private string _label;
    private string? _colorHex;
    private bool _isChecked;

    internal FilterEntryViewModel(string key, string label, string? colorHex, bool isChecked, Action checkedChanged)
    {
        Key = key;
        _label = label;
        _colorHex = colorHex;
        _isChecked = isChecked;
        _checkedChanged = checkedChanged;
    }

    /// <summary>The stored name: <see cref="TabFilterRules.OriginName"/> of an origin, or the id of a category.</summary>
    public string Key { get; }

    public string Label { get => _label; internal set => SetProperty(ref _label, value); }

    /// <summary>The colour dot of a category (<c>#RRGGBB</c>); null for an origin.</summary>
    public string? ColorHex { get => _colorHex; internal set => SetProperty(ref _colorHex, value); }

    /// <summary>Checked shows the tabs of the group. Setting it applies the filter at once and marks the session as changed.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                _checkedChanged();
            }
        }
    }

    /// <summary>Sets the check without applying the filter (restore, show all).</summary>
    internal bool SetCheckedSilently(bool value) => SetProperty(ref _isChecked, value, nameof(IsChecked));
}

/// <summary>
/// The filter bar: a check box per origin and per category. A tab is visible when its origin and its category are checked. The selected tab is
/// never hidden: when a check box hides it, it stays visible until another tab is selected, and only then it is counted. A tab without a
/// category yet is filtered by its origin only. <see cref="Refresh"/> takes new labels and colours (a change of the language or the theme).
/// </summary>
public sealed class TabFilterViewModel : ObservableObject
{
    private static readonly FileOrigin[] OriginOrder = [FileOrigin.Project, FileOrigin.Vanilla, FileOrigin.OtherMod];

    private readonly TabsViewModel _tabs;
    private readonly TabCategoryStore _categories;
    private readonly Func<TabCategory, string> _colorHexOf;
    private readonly Func<TabCategory, string> _displayNameOf;
    private readonly AppTexts _texts;
    private readonly HashSet<TabViewModel> _followed = [];
    private IReadOnlyList<FilterEntryViewModel> _categoryEntries = [];
    private int _hiddenCount;
    private string _hiddenText = string.Empty;

    /// <param name="colorHexOf">The colour of a category in the current theme (<c>#RRGGBB</c>).</param>
    /// <param name="displayNameOf">The name of a category in the current language.</param>
    public TabFilterViewModel(TabsViewModel tabs, TabCategoryStore categories, Func<TabCategory, string> colorHexOf,
        Func<TabCategory, string> displayNameOf, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(colorHexOf);
        ArgumentNullException.ThrowIfNull(displayNameOf);
        ArgumentNullException.ThrowIfNull(texts);
        _tabs = tabs;
        _categories = categories;
        _colorHexOf = colorHexOf;
        _displayNameOf = displayNameOf;
        _texts = texts;
        Origins = OriginOrder.Select(o => new FilterEntryViewModel(TabFilterRules.OriginName(o), texts.FilterOriginName(o), null, true, OnCheckedChanged))
            .ToList();
        ShowAllCommand = new RelayCommand(ShowAll);
        _categoryEntries = BuildCategories(new HashSet<string>());

        // The tab list raises Changed for added and removed tabs too, so following the tabs and applying go together.
        tabs.Changed += (_, _) => Apply();
        categories.Changed += (_, _) => RebuildCategories();
        Apply();
    }

    /// <summary>The three origins in a fixed order: project, vanilla, other mods.</summary>
    public IReadOnlyList<FilterEntryViewModel> Origins { get; }

    /// <summary>One entry per category in list order; built again when the list changes and by <see cref="Refresh"/>.</summary>
    public IReadOnlyList<FilterEntryViewModel> Categories => _categoryEntries;

    /// <summary>How many tabs are hidden now.</summary>
    public int HiddenCount => _hiddenCount;

    /// <summary>"3 hidden"; empty while nothing is hidden.</summary>
    public string HiddenText => _hiddenText;

    /// <summary>Checks every entry: all tabs are shown again.</summary>
    public ICommand ShowAllCommand { get; }

    /// <summary>The ids of the unchecked categories, for the session.</summary>
    public IReadOnlySet<string> HiddenCategories => _categoryEntries.Where(e => !e.IsChecked).Select(e => e.Key).ToHashSet();

    /// <summary>The names (<see cref="TabFilterRules.OriginName"/>) of the unchecked origins, for the session.</summary>
    public IReadOnlySet<string> HiddenOrigins => Origins.Where(e => !e.IsChecked).Select(e => e.Key).ToHashSet();

    /// <summary>Raised when the user changed a check box (also through <see cref="ShowAllCommand"/>): the session has changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Sets the check boxes from the session; unknown names are ignored. Does not raise <see cref="Changed"/>.</summary>
    public void Restore(IEnumerable<string> hiddenCategories, IEnumerable<string> hiddenOrigins)
    {
        var categories = TabFilterRules.PruneCategories(hiddenCategories, _categories.Categories.Select(c => c.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var origins = TabFilterRules.PruneOrigins(hiddenOrigins).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in _categoryEntries)
        {
            entry.SetCheckedSilently(!categories.Contains(entry.Key));
        }

        foreach (var entry in Origins)
        {
            entry.SetCheckedSilently(!origins.Contains(entry.Key));
        }

        Apply();
    }

    /// <summary>Takes the labels and colours of now (language, theme) and applies the filter again.</summary>
    public void Refresh()
    {
        foreach (var (entry, origin) in Origins.Zip(OriginOrder))
        {
            entry.Label = _texts.FilterOriginName(origin);
        }

        RebuildCategories();
    }

    private void ShowAll()
    {
        var changed = false;
        foreach (var entry in Origins.Concat(_categoryEntries))
        {
            changed |= entry.SetCheckedSilently(true);
        }

        Apply();
        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnCheckedChanged()
    {
        Apply();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // A deleted category leaves the list together with its check box; the others keep their check.
    private void RebuildCategories()
    {
        var hiddenBefore = HiddenCategories;
        _categoryEntries = BuildCategories(hiddenBefore);
        OnPropertyChanged(nameof(Categories));
        Apply();
        if (!HiddenCategories.SetEquals(hiddenBefore))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private List<FilterEntryViewModel> BuildCategories(IReadOnlySet<string> hidden) =>
        _categories.Categories
            .Select(c => new FilterEntryViewModel(c.Id, _displayNameOf(c), _colorHexOf(c), !hidden.Contains(c.Id), OnCheckedChanged))
            .ToList();

    private void Apply()
    {
        Follow();
        var hiddenOrigins = HiddenOrigins;
        var hiddenCategories = HiddenCategories;
        var selected = _tabs.SelectedTab;
        var count = 0;
        foreach (var tab in _tabs.Tabs)
        {
            // A tab without a category yet ("") is never hidden by a category.
            var visible = TabFilterRules.IsVisible(tab.Origin, tab.Category?.Id ?? string.Empty, hiddenOrigins, hiddenCategories);
            tab.IsHiddenByFilter = !visible && !ReferenceEquals(tab, selected);
            if (tab.IsHiddenByFilter)
            {
                count++;
            }
        }

        if (_hiddenCount != count)
        {
            _hiddenCount = count;
            OnPropertyChanged(nameof(HiddenCount));
        }

        var text = count == 0 ? string.Empty : _texts.FilterHidden(count);
        if (_hiddenText != text)
        {
            _hiddenText = text;
            OnPropertyChanged(nameof(HiddenText));
        }
    }

    // Listens to the category of every open tab and stops listening to the tabs that were closed.
    private void Follow()
    {
        foreach (var gone in _followed.Where(t => !_tabs.Tabs.Contains(t)).ToList())
        {
            gone.PropertyChanged -= OnTabPropertyChanged;
            _followed.Remove(gone);
        }

        foreach (var tab in _tabs.Tabs)
        {
            if (_followed.Add(tab))
            {
                tab.PropertyChanged += OnTabPropertyChanged;
            }
        }
    }

    private void OnTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabViewModel.Category))
        {
            Apply();
        }
    }
}
