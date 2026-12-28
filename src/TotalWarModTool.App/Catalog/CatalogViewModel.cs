using System.Windows.Input;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// The catalog (spec 5.3, 5.8): what the controller found for the object tab and its caret, and the filters over the candidates. Pure: no
/// stores, no async; the controller calls the Show methods and listens to <see cref="InsertRequested"/>, <see cref="ValueInsertRequested"/> and
/// <see cref="OverviewRowClicked"/>.
/// The rows of a set are made once per set; the filters choose which of them <see cref="Rows"/> shows, in the order of the set.
/// </summary>
public sealed class CatalogViewModel : ObservableObject
{
    private readonly RelayCommand _insertCommand;
    private readonly ParameterCommand<CandidateRow> _rowDoubleClickCommand;
    private readonly ParameterCommand<OverviewRow> _overviewClickCommand;
    private readonly RelayCommand _insertValueCommand;
    private readonly ParameterCommand<ValueRow> _valueDoubleClickCommand;
    private readonly HashSet<string> _inserted = new(StringComparer.Ordinal);
    private CatalogState _state = CatalogState.NoObjectTab;
    private string _objectTitle = string.Empty;
    private string _sectionTitle = string.Empty;
    private string _notBuiltReason = string.Empty;
    private string _problems = string.Empty;
    private string _searchText = string.Empty;
    private IReadOnlyList<OverviewRow> _overview = [];
    private string? _overviewTitle;
    private IReadOnlyList<CandidateRow> _allRows = [];
    private IReadOnlyList<CandidateRow> _rows = [];
    private IReadOnlyList<(CandidateRow Row, FactionAssignment Faction)> _factions = [];
    private IReadOnlyList<string> _categories = [];
    private IReadOnlyList<CatalogCategoryChoice> _categoryChoices;
    private CatalogCategoryChoice _selectedCategoryChoice;
    private IReadOnlyList<CultureChoice> _cultures;
    private CultureChoice _selectedCulture;
    private string? _insertDisabledReason;
    private string _targetNotice = string.Empty;
    private string _selectionText = string.Empty;
    private bool _batchingSelection;
    private string? _valueFieldId;
    private string _valueFieldTitle = string.Empty;
    private Suggestions _suggestions = Suggestions.None;
    private string _valueSearchText = string.Empty;
    private IReadOnlyList<ValueRow> _valueRows = [];
    private ValueRow? _selectedValue;

    public CatalogViewModel(AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        Texts = texts;
        _insertCommand = new RelayCommand(Insert, () => _insertDisabledReason is null && SelectedRows().Count > 0);
        _rowDoubleClickCommand = new ParameterCommand<CandidateRow>(row =>
        {
            if (_insertDisabledReason is null)
            {
                InsertRequested?.Invoke(this, [row]);
            }
        });
        _overviewClickCommand = new ParameterCommand<OverviewRow>(row => OverviewRowClicked?.Invoke(this, row));
        _insertValueCommand = new RelayCommand(() => RequestValue(_selectedValue), () => _insertDisabledReason is null && _selectedValue is not null);
        _valueDoubleClickCommand = new ParameterCommand<ValueRow>(RequestValue);
        _selectedCategoryChoice = AllCategories();
        _categoryChoices = [_selectedCategoryChoice];
        _selectedCulture = AllCultures();
        _cultures = [_selectedCulture];
    }

    public AppTexts Texts { get; }

    public CatalogState State => _state;

    public bool IsOverviewVisible => _state == CatalogState.Overview;

    public bool IsLoadingVisible => _state == CatalogState.Loading;

    public bool IsCandidatesVisible => _state == CatalogState.Candidates;

    public bool IsValuesVisible => _state == CatalogState.Values;

    /// <summary>
    /// The state in words: no object tab, not built, overview, loading, candidates of a section (also when they could not be built), values of a
    /// field, no catalog.
    /// </summary>
    public string StatusText => _state switch
    {
        CatalogState.NoObjectTab => Texts.CatalogNoObjectTab,
        CatalogState.NotBuilt => Texts.CatalogNotBuilt,
        CatalogState.Overview => Texts.CatalogOverview,
        CatalogState.Loading => LoadingText,
        CatalogState.Candidates or CatalogState.BuildFailed => Texts.CatalogSectionCandidates(_sectionTitle),
        CatalogState.Values => Texts.CatalogValuesOf(_valueFieldTitle),
        _ => Texts.CatalogNoCatalog,
    };

    /// <summary>"building_levels b1": short table name and display key of the object; empty without object tab. Set by the controller.</summary>
    public string ObjectTitle
    {
        get => _objectTitle;
        set => SetProperty(ref _objectTitle, value ?? string.Empty);
    }

    /// <summary>Why the object cannot be shown (NotBuilt); empty otherwise.</summary>
    public string NotBuiltReason => _notBuiltReason;

    public IReadOnlyList<OverviewRow> Overview => _overview;

    /// <summary>The title of the caret section (Loading, Candidates, NoCatalogForSection, BuildFailed).</summary>
    public string SectionTitle => _sectionTitle;

    public string LoadingText => Texts.CatalogLoading(_sectionTitle);

    /// <summary>The problems of the set or why there is no catalog, one per line; empty when there are none.</summary>
    public string Problems => _problems;

    /// <summary>Filters the rows by key or name, ignoring case, as a part of the text.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                Filter();
            }
        }
    }

    /// <summary>The categories that occur in the set, sorted.</summary>
    public IReadOnlyList<string> Categories => _categories;

    public bool HasCategories => _categories.Count > 0;

    /// <summary>"Category: all" and one entry per category, for the list.</summary>
    public IReadOnlyList<CatalogCategoryChoice> CategoryChoices => _categoryChoices;

    /// <summary>The category filter; null keeps every category.</summary>
    public string? SelectedCategory
    {
        get => _selectedCategoryChoice.Value;
        set => SelectedCategoryChoice = _categoryChoices.FirstOrDefault(choice => choice.Value == value) ?? _categoryChoices[0];
    }

    public CatalogCategoryChoice SelectedCategoryChoice
    {
        get => _selectedCategoryChoice;
        set
        {
            if (SetProperty(ref _selectedCategoryChoice, value ?? _categoryChoices[0]))
            {
                OnPropertyChanged(nameof(SelectedCategory));
                Filter();
            }
        }
    }

    /// <summary>"Culture: all", "Culture: none" and the cultures of the set with their names.</summary>
    public IReadOnlyList<CultureChoice> Cultures => _cultures;

    public bool HasCultures => _cultures.Count > 1;

    public CultureChoice SelectedCulture
    {
        get => _selectedCulture;
        set
        {
            if (SetProperty(ref _selectedCulture, value ?? _cultures[0]))
            {
                Filter();
            }
        }
    }

    /// <summary>The rows the filters keep, in the order of the set.</summary>
    public IReadOnlyList<CandidateRow> Rows => _rows;

    /// <summary>"1 selected", "3 selected"; empty without selection. Counts the selected rows the filters show.</summary>
    public string SelectionText => _selectionText;

    /// <summary>Raises <see cref="InsertRequested"/> with the selected rows the filters show; needs one and no <see cref="InsertDisabledReason"/>.</summary>
    public ICommand InsertCommand => _insertCommand;

    /// <summary>Why inserting is not possible now; null when it is. Set by the controller.</summary>
    public string? InsertDisabledReason => _insertDisabledReason;

    /// <summary>The tool tip of the insert button: the reason it is disabled, else its name.</summary>
    public string InsertToolTip => _insertDisabledReason ?? Texts.CatalogInsert;

    /// <summary>Filters the values by text or detail, ignoring case, as a part of the text.</summary>
    public string ValueSearchText
    {
        get => _valueSearchText;
        set
        {
            if (SetProperty(ref _valueSearchText, value ?? string.Empty))
            {
                FilterValues(_selectedValue?.Text);
            }
        }
    }

    /// <summary>The values the search keeps, in the order of the suggestions.</summary>
    public IReadOnlyList<ValueRow> ValueRows => _valueRows;

    public ValueRow? SelectedValue
    {
        get => _selectedValue;
        set
        {
            if (SetProperty(ref _selectedValue, value))
            {
                _insertValueCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Raises <see cref="ValueInsertRequested"/> with the selected value; needs one and no <see cref="InsertDisabledReason"/>.</summary>
    public ICommand InsertValueCommand => _insertValueCommand;

    /// <summary>Parameter: the <see cref="ValueRow"/>. Raises <see cref="ValueInsertRequested"/> with it, unless inserting is disabled.</summary>
    public ICommand ValueDoubleClickCommand => _valueDoubleClickCommand;

    /// <summary>The tool tip of the button that sets a value: the reason it is disabled, else its name.</summary>
    public string InsertValueToolTip => _insertDisabledReason ?? Texts.CatalogValuesInsert;

    /// <summary>The value to set into the field at the caret.</summary>
    public event EventHandler<ValueRow>? ValueInsertRequested;

    /// <summary>Parameter: the <see cref="OverviewRow"/>. Raises <see cref="OverviewRowClicked"/>.</summary>
    public ICommand OverviewClickCommand => _overviewClickCommand;

    /// <summary>Parameter: the <see cref="CandidateRow"/>. Raises <see cref="InsertRequested"/> with this row alone, unless inserting is disabled.</summary>
    public ICommand RowDoubleClickCommand => _rowDoubleClickCommand;

    /// <summary>The rows to insert below the caret.</summary>
    public event EventHandler<IReadOnlyList<CandidateRow>>? InsertRequested;

    /// <summary>A row of the overview was opened (double click, Enter).</summary>
    public event EventHandler<OverviewRow>? OverviewRowClicked;

    /// <summary>
    /// The view model deselected these rows itself (they are present now). A list that keeps its own selection drops them: rows without a container
    /// do not hear it through their binding.
    /// </summary>
    public event EventHandler<IReadOnlyList<CandidateRow>>? RowsDeselected;

    /// <summary>
    /// The overview rows of the view: the rules of the category that are not hidden, in file order (the rows of every view section the rule
    /// decides for are counted), then the view sections no rule decides for, by short table name.
    /// </summary>
    /// <param name="translate">A title key of a rule to its text.</param>
    public static IReadOnlyList<OverviewRow> OverviewRows(CategoryDefinition? category, ObjectView view, Func<string, string> translate)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(translate);
        var rows = new List<OverviewRow>();
        foreach (var rule in category?.Sections ?? [])
        {
            if (rule.Hidden)
            {
                continue;
            }

            var count = view.Sections.Where(section => ReferenceEquals(ObjectText.RuleFor(category, section.SourceTable, section.FieldName), rule))
                .Sum(section => section.Rows.Count);
            var shortName = ObjectText.ShortTableName(rule.Table);
            rows.Add(new OverviewRow(new SectionKey(rule.Table, rule.FieldName), rule.TitleKey is { } key ? translate(key) : shortName,
                rule.FieldName is null ? shortName : shortName + "." + rule.FieldName, count, rule.Candidates is not null));
        }

        var withoutRule = view.Sections
            .Where(section => ObjectText.RuleFor(category, section.SourceTable, section.FieldName) is null)
            .OrderBy(section => ObjectText.ShortTableName(section.SourceTable), StringComparer.OrdinalIgnoreCase)
            .ThenBy(section => section.FieldName, StringComparer.OrdinalIgnoreCase);
        foreach (var section in withoutRule)
        {
            var shortName = ObjectText.ShortTableName(section.SourceTable);
            rows.Add(new OverviewRow(new SectionKey(section.SourceTable, section.FieldName), shortName, shortName, section.Rows.Count, false));
        }

        return rows;
    }

    public void ShowNoObjectTab()
    {
        ObjectTitle = string.Empty;
        SetState(CatalogState.NoObjectTab);
    }

    public void ShowNotBuilt(string reason)
    {
        SetProperty(ref _notBuiltReason, reason ?? string.Empty, nameof(NotBuiltReason));
        SetState(CatalogState.NotBuilt);
    }

    /// <summary>
    /// The sections of the object. The same rows of the same object keep the list (the controller calls this on every move of the caret), so the
    /// view keeps its scroll position; another object starts at the top.
    /// </summary>
    /// <param name="title">The object title (<see cref="ObjectTitle"/>).</param>
    public void ShowOverview(string title, IReadOnlyList<OverviewRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ObjectTitle = title;
        List<OverviewRow> overview = [.. rows.Select(row => row with { CountText = row.Count == 1 ? Texts.CatalogRowsOne : Texts.CatalogRowsMany(row.Count) })];
        if (title != _overviewTitle || !overview.SequenceEqual(_overview))
        {
            // Not compared with ObjectTitle: the controller sets that one before the overview comes.
            _overviewTitle = title;
            _overview = overview;
            OnPropertyChanged(nameof(Overview));
        }

        SetState(CatalogState.Overview);
    }

    public void ShowLoading(string sectionTitle)
    {
        SetSectionTitle(sectionTitle);
        SetState(CatalogState.Loading);
    }

    /// <summary>
    /// The candidates of the section. A row is present when its key is in <see cref="CandidateSet.Present"/> or in <paramref name="typedPresent"/>
    /// (keys the typed text holds). Keys marked as inserted are forgotten. The search text stays; the category and the culture filter stay when
    /// the new set has them, else they go back to all.
    /// </summary>
    public void ShowCandidates(string sectionTitle, CandidateSet set, IReadOnlySet<string> typedPresent)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(typedPresent);
        _inserted.Clear();
        SetSectionTitle(sectionTitle);
        SetProblems(string.Join(Environment.NewLine, set.Problems));

        var cultureNames = set.Cultures.ToDictionary(culture => culture.Key, culture => culture.Name, StringComparer.Ordinal);
        foreach (var row in _allRows)
        {
            row.PropertyChanged -= OnRowChanged;
        }

        _allRows = [.. set.Candidates.Select(candidate => NewRow(candidate, cultureNames, set.Present, typedPresent))];
        foreach (var row in _allRows)
        {
            row.PropertyChanged += OnRowChanged;
        }

        _factions = [.. _allRows.Zip(set.Candidates, (row, candidate) => (row, candidate.Faction))];

        var category = SelectedCategory;
        _categories = set.Categories;
        _categoryChoices = [AllCategories(), .. set.Categories.Select(value => new CatalogCategoryChoice(value, value))];
        _selectedCategoryChoice = _categoryChoices.FirstOrDefault(choice => choice.Value == category) ?? _categoryChoices[0];

        var culture = _selectedCulture;
        _cultures = set.Cultures.Count == 0
            ? [AllCultures()]
            : [AllCultures(), new CultureChoice(CultureFilter.None, null, Texts.CatalogCultureNone),
                .. set.Cultures.Select(entry => new CultureChoice(CultureFilter.Culture, entry.Key, entry.Name))];
        _selectedCulture = _cultures.FirstOrDefault(choice => choice.Kind == culture.Kind && choice.Key == culture.Key) ?? _cultures[0];

        OnPropertyChanged(nameof(Categories));
        OnPropertyChanged(nameof(HasCategories));
        OnPropertyChanged(nameof(CategoryChoices));
        OnPropertyChanged(nameof(SelectedCategoryChoice));
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(Cultures));
        OnPropertyChanged(nameof(HasCultures));
        OnPropertyChanged(nameof(SelectedCulture));
        Filter();
        SetState(CatalogState.Candidates);
    }

    /// <param name="problems">Why there is no catalog (problems of the rule); may be empty.</param>
    public void ShowNoCatalog(string sectionTitle, string problems)
    {
        SetSectionTitle(sectionTitle);
        SetProblems(problems ?? string.Empty);
        ClearRows();
        SetState(CatalogState.NoCatalogForSection);
    }

    /// <summary>The section has a catalog, but its candidates could not be built: its title, and what the user can do.</summary>
    public void ShowBuildFailed(string sectionTitle)
    {
        SetSectionTitle(sectionTitle);
        SetProblems(Texts.CatalogBuildFailed);
        ClearRows();
        SetState(CatalogState.BuildFailed);
    }

    /// <summary>
    /// The values of the field at the caret. The same field again keeps the search text and the selected value (when it is still listed), another
    /// field starts without both. The same rows keep the list, so the view keeps its scroll position.
    /// </summary>
    /// <param name="fieldId">Tells one field from another.</param>
    /// <param name="fieldTitle">The field as the status names it.</param>
    public void ShowValues(string fieldId, string fieldTitle, Suggestions suggestions)
    {
        ArgumentNullException.ThrowIfNull(fieldId);
        ArgumentNullException.ThrowIfNull(fieldTitle);
        ArgumentNullException.ThrowIfNull(suggestions);
        var keep = _selectedValue?.Text;
        if (fieldId != _valueFieldId)
        {
            _valueFieldId = fieldId;
            keep = null;
            SetProperty(ref _valueSearchText, string.Empty, nameof(ValueSearchText));
        }

        _valueFieldTitle = MessageText.EscapeControlCharacters(fieldTitle);
        _suggestions = suggestions;
        FilterValues(keep);
        SetState(CatalogState.Values);
    }

    /// <summary>
    /// What the user should know before inserting although nothing stops it (a parent row the text does not have); empty for nothing.
    /// </summary>
    public string TargetNotice => _targetNotice;

    public void SetTargetNotice(string? notice) => SetProperty(ref _targetNotice, notice ?? string.Empty, nameof(TargetNotice));

    public void SetInsertDisabledReason(string? reason)
    {
        if (SetProperty(ref _insertDisabledReason, reason, nameof(InsertDisabledReason)))
        {
            OnPropertyChanged(nameof(InsertToolTip));
            OnPropertyChanged(nameof(InsertValueToolTip));
            _insertCommand.RaiseCanExecuteChanged();
            _insertValueCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>
    /// The list changed its selection (a click, a range, select all): the rows take it over in one step, and the selection text and the insert
    /// command are updated once, not per row.
    /// </summary>
    public void SetSelection(IEnumerable<CandidateRow> selected, IEnumerable<CandidateRow> deselected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(deselected);
        _batchingSelection = true;
        try
        {
            foreach (var row in deselected)
            {
                row.IsSelected = false;
            }

            foreach (var row in selected)
            {
                row.IsSelected = true;
            }
        }
        finally
        {
            _batchingSelection = false;
        }

        UpdateSelection();
    }

    /// <summary>The keys were inserted into the text: their rows are present (and no longer selected) until the next set comes.</summary>
    public void MarkInserted(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _inserted.UnionWith(keys);
        var inserted = _allRows.Where(row => _inserted.Contains(row.Key)).ToList();
        foreach (var row in inserted)
        {
            row.IsPresent = true;
        }

        Deselect(inserted);
    }

    /// <summary>
    /// Other keys are present now (the caret went to another parent row of a passed-through section): every row is present when its key is in
    /// <paramref name="present"/>, keys marked as inserted are forgotten, and a selected row that is present now loses its selection. The list, the
    /// filters and the rest of the selection stay. Does nothing while no candidates are shown.
    /// </summary>
    public void SetPresent(IReadOnlySet<string> present)
    {
        ArgumentNullException.ThrowIfNull(present);
        if (_state != CatalogState.Candidates)
        {
            return;
        }

        _inserted.Clear();
        foreach (var row in _allRows)
        {
            row.IsPresent = present.Contains(row.Key);
        }

        Deselect(_allRows.Where(row => row.IsPresent));
    }

    // Takes the selection from those of the rows that have it, and tells the list.
    private void Deselect(IEnumerable<CandidateRow> rows)
    {
        var deselected = rows.Where(row => row.IsSelected).ToList();
        SetSelection([], deselected);
        if (deselected.Count > 0)
        {
            RowsDeselected?.Invoke(this, deselected);
        }
    }

    private CandidateRow NewRow(Candidate candidate, IReadOnlyDictionary<string, string> cultureNames, IReadOnlySet<string> present,
        IReadOnlySet<string> typedPresent)
    {
        var faction = candidate.Faction;
        string NameOf(string? key) => key is null ? string.Empty : cultureNames.GetValueOrDefault(key, key);
        var factionText = faction.Origin switch
        {
            FactionOrigin.Chain => NameOf(faction.CultureKey),
            FactionOrigin.Prefix => Texts.CatalogFactionUncertain(NameOf(faction.CultureKey ?? faction.CultureKeys.FirstOrDefault())),
            FactionOrigin.Ambiguous => Texts.CatalogFactionAmbiguous,
            _ => Texts.CatalogFactionNone,
        };
        var toolTip = new List<string>();
        if (candidate.Name is { } name)
        {
            toolTip.Add(name);
        }

        toolTip.Add(candidate.Key);
        toolTip.Add(Texts.AssistValueSource(AssistText.SourceText(candidate.Source, Texts), candidate.PackName));
        toolTip.Add(factionText);
        return new CandidateRow(candidate.Key, candidate.Name, candidate.Source, candidate.PackName, candidate.Category, factionText,
            faction.Origin is FactionOrigin.Prefix or FactionOrigin.Ambiguous, string.Join("\n", toolTip),
            present.Contains(candidate.Key) || typedPresent.Contains(candidate.Key));
    }

    // Search text on key or name, the exact category, the culture (with the candidates without culture); all three must hold.
    private void Filter()
    {
        var text = _searchText;
        var category = _selectedCategoryChoice.Value;
        var culture = _selectedCulture;
        _rows = [.. _factions
            .Where(entry => text.Length == 0
                || entry.Row.Key.Contains(text, StringComparison.OrdinalIgnoreCase)
                || (entry.Row.Name?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false))
            .Where(entry => category is null || string.Equals(entry.Row.Category, category, StringComparison.Ordinal))
            .Where(entry => culture.Kind switch
            {
                CultureFilter.All => true,
                CultureFilter.None => entry.Faction.Origin == FactionOrigin.None,
                _ => entry.Faction.Origin == FactionOrigin.None || entry.Faction.CultureKeys.Contains(culture.Key!, StringComparer.Ordinal),
            })
            .Select(entry => entry.Row)];
        OnPropertyChanged(nameof(Rows));
        UpdateSelection();
    }

    private void ClearRows()
    {
        foreach (var row in _allRows)
        {
            row.PropertyChanged -= OnRowChanged;
        }

        _allRows = [];
        _factions = [];
        _rows = [];
        OnPropertyChanged(nameof(Rows));
        UpdateSelection();
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CandidateRow.IsSelected) && !_batchingSelection)
        {
            UpdateSelection();
        }
    }

    private List<CandidateRow> SelectedRows() => [.. _rows.Where(row => row.IsSelected)];

    private void UpdateSelection()
    {
        var count = SelectedRows().Count;
        var text = count switch
        {
            0 => string.Empty,
            1 => Texts.CatalogSelectedOne,
            _ => Texts.CatalogSelectedMany(count),
        };
        SetProperty(ref _selectionText, text, nameof(SelectionText));
        _insertCommand.RaiseCanExecuteChanged();
    }

    private void Insert()
    {
        var selected = SelectedRows();
        if (_insertDisabledReason is null && selected.Count > 0)
        {
            InsertRequested?.Invoke(this, selected);
        }
    }

    // The rows of the suggestions the search keeps; the row with the text <keep> is selected, if there is one.
    private void FilterValues(string? keep)
    {
        List<ValueRow> rows = [.. SuggestionSource.Filter(_suggestions, _valueSearchText, int.MaxValue).Select(NewValueRow)];
        var selected = rows.FirstOrDefault(row => row.Text == keep);
        if (!rows.SequenceEqual(_valueRows))
        {
            _valueRows = rows;
            OnPropertyChanged(nameof(ValueRows));
        }

        // Set after the rows: a list that drops its selection with the old items writes null back first.
        _selectedValue = selected;
        OnPropertyChanged(nameof(SelectedValue));
        _insertValueCommand.RaiseCanExecuteChanged();
    }

    private ValueRow NewValueRow(Suggestion suggestion) => new(suggestion.Text,
        suggestion.Detail is { } detail ? MessageText.EscapeControlCharacters(detail) : null, suggestion.Source,
        AssistText.SuggestionSourceText(suggestion, Texts));

    private void ClearValues()
    {
        _suggestions = Suggestions.None;
        FilterValues(null);
    }

    private void RequestValue(ValueRow? row)
    {
        if (_insertDisabledReason is null && row is not null)
        {
            ValueInsertRequested?.Invoke(this, row);
        }
    }

    private void SetState(CatalogState state)
    {
        if (state is not (CatalogState.Candidates or CatalogState.NoCatalogForSection or CatalogState.BuildFailed))
        {
            SetProblems(string.Empty);
            if (_allRows.Count > 0)
            {
                ClearRows();
            }
        }

        if (state != CatalogState.Values && !ReferenceEquals(_suggestions, Suggestions.None))
        {
            ClearValues();
        }

        _state = state;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsOverviewVisible));
        OnPropertyChanged(nameof(IsLoadingVisible));
        OnPropertyChanged(nameof(IsCandidatesVisible));
        OnPropertyChanged(nameof(IsValuesVisible));
    }

    private void SetSectionTitle(string title)
    {
        if (SetProperty(ref _sectionTitle, title ?? string.Empty, nameof(SectionTitle)))
        {
            OnPropertyChanged(nameof(LoadingText));
        }
    }

    private void SetProblems(string problems) => SetProperty(ref _problems, problems, nameof(Problems));

    private CatalogCategoryChoice AllCategories() => new(null, Texts.CatalogCategoryAll);

    private CultureChoice AllCultures() => new(CultureFilter.All, null, Texts.CatalogCultureAll);

    /// <summary>A command with a parameter of type T; anything else (or null) does nothing. Always enabled.</summary>
    private sealed class ParameterCommand<T>(Action<T> execute) : ICommand where T : class
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter)
        {
            if (parameter is T value)
            {
                execute(value);
            }
        }
    }
}
