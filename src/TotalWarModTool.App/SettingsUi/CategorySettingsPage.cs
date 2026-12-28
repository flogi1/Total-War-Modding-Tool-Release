using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TotalWarModTool.Categories;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>
/// The page "Categories" of the settings window, built in code like <see cref="BarSettingsPage"/>: the hint, the categories in matching order
/// (a <see cref="ReorderListBox"/>) and below them the editor of the chosen category. Every change builds the new list and hands it to
/// <see cref="TabCategoryStore.Save"/> at once; the page then shows what the store holds (it follows <see cref="TabCategoryStore.Changed"/>).
/// What the input means is decided by the library (<see cref="TabCategoryMatcher"/>) and the store. The page listens to the store, the texts
/// and the settings, which outlive the window, so the window calls <see cref="Detach"/> when it closes. Without a store it shows only its hint.
/// While the store must not be overwritten (<see cref="TabCategoryStore.ProtectedReason"/>), the list and the editor are off and the page says why.
/// </summary>
public sealed class CategorySettingsPage : DockPanel
{
    private const double IconSize = 12;
    private const double SwatchSize = 14;

    private readonly SettingsViewModel _viewModel;
    private readonly TabCategoryStore? _store;
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _errorText = new() { Name = "ErrorText", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _nameLabel = new() { Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBlock _colorLabel = new() { Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBlock _rulesLabel = new() { Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBlock _colorErrorText = new() { Name = "ColorErrorText", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox _nameBox = new() { Name = "NameBox" };
    private readonly TextBox _colorBox = new() { Name = "ColorBox", Width = 90, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _rulesBox = new()
    {
        Name = "RulesBox",
        AcceptsReturn = true,
        Height = 72,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private readonly WrapPanel _swatchPanel = new() { Name = "SwatchPanel", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _addButton = new() { Name = "AddButton", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _deleteButton = new() { Name = "DeleteButton", Padding = new Thickness(10, 3, 10, 3) };
    private readonly ScrollViewer _listHost = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    // The edit buffer: the list of the store as it was read last. Every change builds a new list from it and saves that.
    private List<TabCategory> _categories = [];
    private ReorderListBox? _list;
    private string? _selectedId;
    private bool _colorInvalid;
    private bool _showsProtected;

    public CategorySettingsPage(SettingsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        _store = viewModel.Categories;

        _hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        SetDock(_hint, Dock.Top);
        Children.Add(_hint);
        viewModel.Texts.PropertyChanged += OnTextsChanged;
        if (_store is null)
        {
            ApplyTexts();
            return;
        }

        BuildLayout();
        _categories = _store.Categories.ToList();
        _selectedId = _categories.FirstOrDefault()?.Id;
        _list = CreateList();
        _listHost.Content = _list;
        WireRows();
        ApplyTexts();
        ShowEditor();

        _store.Changed += OnStoreChanged;
        viewModel.Settings.Changed += OnSettingsChanged;
    }

    /// <summary>The id of the chosen category, whose values the editor shows; null without categories.</summary>
    internal string? SelectedId => _selectedId;

    private AppTexts Texts => _viewModel.Texts;

    /// <summary>
    /// Saves what was typed and not committed yet (closing the window raises no LostFocus), then stops listening to the store, the texts and the
    /// settings.
    /// </summary>
    public void Detach()
    {
        if (_store is not null && _store.ProtectedReason is null)
        {
            CommitPending();
        }

        _viewModel.Texts.PropertyChanged -= OnTextsChanged;
        if (_store is not null)
        {
            _store.Changed -= OnStoreChanged;
            _viewModel.Settings.Changed -= OnSettingsChanged;
        }
    }

    /// <summary>Chooses the category <paramref name="id"/>: what was typed for the one before is committed first, then the editor shows the new one.</summary>
    internal void Select(string id)
    {
        if (_store is null || id == _selectedId || _categories.All(c => c.Id != id))
        {
            return;
        }

        CommitPending();

        // The colour typed for the row before was refused and is gone with the switch: the page keeps saying so until the next save.
        if (_colorInvalid)
        {
            SetError(Texts.SettingsCategoriesInvalidColor);
        }

        _selectedId = id;
        Highlight();
        ShowEditor();
    }

    private TabCategory? Selected => _categories.Find(c => c.Id == _selectedId);

    private void BuildLayout()
    {
        _errorText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Warning");
        _errorText.Visibility = Visibility.Collapsed;
        SetDock(_errorText, Dock.Top);
        Children.Add(_errorText);

        _colorErrorText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Warning");
        _colorErrorText.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLabeledBy(_nameBox, _nameLabel);
        AutomationProperties.SetLabeledBy(_colorBox, _colorLabel);
        AutomationProperties.SetLabeledBy(_rulesBox, _rulesLabel);

        _nameBox.KeyDown += (_, e) => OnEnter(e, CommitName);
        _nameBox.LostFocus += (_, _) => CommitName();
        _colorBox.KeyDown += (_, e) => OnEnter(e, CommitColor);
        _colorBox.LostFocus += (_, _) => CommitColor();
        _rulesBox.LostFocus += (_, _) => CommitRules();
        _addButton.Click += (_, _) => Add();
        _deleteButton.Click += (_, _) =>
        {
            if (_selectedId is { } id)
            {
                Delete(id);
            }
        };
        ToolTipService.SetShowOnDisabled(_addButton, true);
        ToolTipService.SetShowOnDisabled(_deleteButton, true);
        ToolTipService.SetShowOnDisabled(_colorBox, true);
        ToolTipService.SetShowOnDisabled(_rulesBox, true);

        foreach (var hex in CategoryColors.Swatches)
        {
            var swatch = new Button
            {
                Content = new Border { Width = SwatchSize, Height = SwatchSize, Background = HexToBrushConverter.ToBrush(hex) },
                Padding = new Thickness(2),
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = hex,
                Tag = hex,
            };
            ToolTipService.SetShowOnDisabled(swatch, true);
            AutomationProperties.SetName(swatch, hex);
            swatch.Click += (_, _) => SetColor(hex);
            _swatchPanel.Children.Add(swatch);
        }

        var colorRow = new DockPanel();
        SetDock(_colorBox, Dock.Left);
        colorRow.Children.Add(_colorBox);
        colorRow.Children.Add(_swatchPanel);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_addButton);
        buttons.Children.Add(_deleteButton);

        var editor = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var element in new UIElement[] { _nameLabel, _nameBox, _colorLabel, colorRow, _colorErrorText, _rulesLabel, _rulesBox, buttons })
        {
            editor.Children.Add(element);
        }

        SetDock(editor, Dock.Bottom);
        Children.Add(editor);

        // The scroll viewer is also what the list scrolls while a row is dragged near its edge.
        Children.Add(_listHost);
    }

    private void ApplyTexts()
    {
        _hint.Text = Texts.SettingsCategoriesHint;
        _nameLabel.Text = Texts.SettingsCategoriesName;
        _colorLabel.Text = Texts.SettingsCategoriesColor;
        _rulesLabel.Text = Texts.SettingsCategoriesRules;
        _addButton.Content = Texts.SettingsCategoriesAdd;
        _deleteButton.Content = Texts.SettingsCategoriesDelete;
        SetColorError(_colorInvalid);
    }

    private ReorderListBox CreateList() => new(
        () => _categories.Select(c => c.Id).ToList(),
        order => Save(order.Select(id => _categories.First(c => c.Id == id)).ToList(), _selectedId),
        id => RowOf(_categories.First(c => c.Id == id)),
        new ReorderTexts(Texts.ReorderMoveUp, Texts.ReorderMoveDown, Texts.ReorderRemove));

    // "other" catches every tab no rule matches, so it stays and says why; every other category can be removed.
    private ReorderRow RowOf(TabCategory category)
    {
        var isOther = category.Id == TabCategoryIds.Other;
        var icon = new Border { Width = IconSize, Height = IconSize, Background = HexToBrushConverter.ToBrush(ColorOf(category)) };
        return new ReorderRow(category.Id, Texts.CategoryName(category), Muted: isOther,
            MutedHint: isOther ? Texts.SettingsCategoriesDeleteOther : null, Icon: icon, Remove: isOther ? null : () => Delete(category.Id));
    }

    private string ColorOf(TabCategory category) => _viewModel.CategoryColorHex?.Invoke(category) ?? category.ColorHex;

    // The rows are new after every rebuild: a click on a row, or the focus in it, chooses it.
    private void WireRows()
    {
        foreach (var id in _list!.CurrentIds)
        {
            var row = _list.Row(id);
            row.PreviewMouseLeftButtonDown += (_, _) => Select(id);
            row.GotKeyboardFocus += (_, _) => Select(id);
        }

        Highlight();
    }

    private void Highlight()
    {
        foreach (var id in _list!.CurrentIds)
        {
            if (_list.Row(id) is not Border row)
            {
                continue;
            }

            if (id == _selectedId)
            {
                row.SetResourceReference(Border.BackgroundProperty, "Theme.Selection");
            }
            else
            {
                // Transparent, not null: the row takes mouse clicks over its whole width.
                row.Background = Brushes.Transparent;
            }
        }
    }

    private void ShowEditor()
    {
        var category = Selected;
        var builtIn = category is not null && TabCategoryDefaults.IsBuiltIn(category.Id);
        var isOther = category?.Id == TabCategoryIds.Other;
        SetColorError(false);

        _nameBox.Text = category is null ? string.Empty : Texts.CategoryName(category);
        _nameBox.IsEnabled = category is not null;

        // A built-in category takes its colour from the theme, so its box shows that colour and cannot be changed.
        _colorBox.Text = category is null ? string.Empty : builtIn ? ColorOf(category) : category.ColorHex;
        _colorBox.IsEnabled = category is not null && !builtIn;
        _colorBox.ToolTip = builtIn ? Texts.SettingsCategoriesThemeColor : null;
        foreach (Button swatch in _swatchPanel.Children)
        {
            swatch.IsEnabled = _colorBox.IsEnabled;
            swatch.ToolTip = builtIn ? Texts.SettingsCategoriesThemeColor : swatch.Tag;
        }

        _rulesBox.Text = category is null ? string.Empty : RulesText(category);
        _rulesBox.IsEnabled = category is not null && !isOther;
        _rulesBox.ToolTip = isOther ? Texts.SettingsCategoriesOtherNoRules : null;
        _deleteButton.IsEnabled = category is not null && !isOther;
        _deleteButton.ToolTip = isOther ? Texts.SettingsCategoriesDeleteOther : null;
        ApplyProtection();
    }

    // A list the store must not overwrite (newer or unreadable file) cannot be edited here: list, editor and buttons are off, and the page says
    // why until the store can save again.
    private void ApplyProtection()
    {
        var isProtected = _store?.ProtectedReason is not null;
        _list!.IsEnabled = !isProtected;
        _addButton.IsEnabled = !isProtected;
        _addButton.ToolTip = isProtected ? Texts.SettingsCategoriesProtected : null;
        if (isProtected)
        {
            _nameBox.IsEnabled = false;
            _colorBox.IsEnabled = false;
            _rulesBox.IsEnabled = false;
            foreach (Button swatch in _swatchPanel.Children)
            {
                swatch.IsEnabled = false;
            }

            _deleteButton.IsEnabled = false;
            _deleteButton.ToolTip = Texts.SettingsCategoriesProtected;
            SetError(Texts.SettingsCategoriesProtected);
        }
        else if (_showsProtected)
        {
            SetError(string.Empty);
        }

        _showsProtected = isProtected;
    }

    private static string RulesText(TabCategory category) => string.Join(Environment.NewLine, category.Rules);

    private static void OnEnter(KeyEventArgs e, Action commit)
    {
        if (e.Key == Key.Enter)
        {
            commit();
            e.Handled = true;
        }
    }

    // Name, colour and rules in one save: a save shows what the store holds, which would replace what was typed into the other boxes. A refused
    // colour stays in its box with its message, like CommitColor does it.
    private void CommitPending()
    {
        if (Selected is not { } category)
        {
            return;
        }

        var changed = category;
        var name = _nameBox.Text.Trim();
        if (name.Length > 0 && name != Texts.CategoryName(category))
        {
            changed = changed with { Name = name };
        }

        var hex = _colorBox.Text.Trim();
        var colorRefused = false;
        if (!TabCategoryDefaults.IsBuiltIn(category.Id))
        {
            if (!TabCategoryMatcher.IsValidHex(hex))
            {
                colorRefused = true;
            }
            else
            {
                // A colour refused before and corrected since is no error any more, also when it equals the stored one.
                SetColorError(false);
                if (!string.Equals(hex, category.ColorHex, StringComparison.OrdinalIgnoreCase))
                {
                    changed = changed with { ColorHex = hex };
                }
            }
        }

        if (category.Id != TabCategoryIds.Other)
        {
            var rules = TabCategoryMatcher.ParseRules(_rulesBox.Text);
            if (!rules.SequenceEqual(category.Rules, StringComparer.Ordinal))
            {
                changed = changed with { Rules = rules };
            }
        }

        if (!ReferenceEquals(changed, category))
        {
            Replace(changed);
        }

        if (colorRefused)
        {
            _colorBox.Text = hex;
            SetColorError(true);
        }
    }

    // A name stays as it is shown (a built-in one translated) until the user types another one; an empty name is not taken.
    private void CommitName()
    {
        if (Selected is not { } category)
        {
            return;
        }

        var name = _nameBox.Text.Trim();
        var shown = Texts.CategoryName(category);
        if (name.Length == 0 || name == shown)
        {
            _nameBox.Text = shown;
            return;
        }

        Replace(category with { Name = name });
    }

    private void CommitColor()
    {
        if (Selected is not { } category || TabCategoryDefaults.IsBuiltIn(category.Id))
        {
            return;
        }

        var hex = _colorBox.Text.Trim();
        if (!TabCategoryMatcher.IsValidHex(hex))
        {
            // The box keeps what was typed, so the user can correct it; nothing is saved.
            SetColorError(true);
            return;
        }

        SetColorError(false);
        SetColor(hex);
    }

    private void SetColor(string hex)
    {
        if (Selected is not { } category || TabCategoryDefaults.IsBuiltIn(category.Id))
        {
            return;
        }

        if (string.Equals(hex, category.ColorHex, StringComparison.OrdinalIgnoreCase))
        {
            _colorBox.Text = category.ColorHex;
            SetColorError(false);
            return;
        }

        Replace(category with { ColorHex = hex });
    }

    private void CommitRules()
    {
        if (Selected is not { } category || category.Id == TabCategoryIds.Other)
        {
            return;
        }

        var rules = TabCategoryMatcher.ParseRules(_rulesBox.Text);
        if (rules.SequenceEqual(category.Rules, StringComparer.Ordinal))
        {
            _rulesBox.Text = RulesText(category);
            return;
        }

        Replace(category with { Rules = rules });
    }

    private void Replace(TabCategory changed) =>
        Save(_categories.Select(c => c.Id == changed.Id ? changed : c).ToList(), _selectedId);

    // The new category goes before "other" (which always stays last) and is chosen, with its name ready to be typed over.
    private void Add()
    {
        var id = TabCategoryDefaults.NewCustomId();
        var added = new TabCategory(id, Texts.SettingsCategoriesNewName, CategoryColors.Swatches[_categories.Count % CategoryColors.Swatches.Count], []);
        var list = _categories.ToList();
        var other = list.FindIndex(c => c.Id == TabCategoryIds.Other);
        list.Insert(other < 0 ? list.Count : other, added);
        Save(list, id);
        if (_selectedId == id)
        {
            _nameBox.Focus();
            _nameBox.SelectAll();
        }
    }

    // The category after the deleted one is chosen (the one before when it was the last).
    private void Delete(string id)
    {
        var index = _categories.FindIndex(c => c.Id == id);
        if (id == TabCategoryIds.Other || index < 0)
        {
            return;
        }

        // Deleting also drops every manual assignment of the category in the projects, which no undo brings back: ask first.
        if (_viewModel.ConfirmDelete is { } confirm && !confirm(Texts.CategoryName(_categories[index])))
        {
            return;
        }

        var list = _categories.Where(c => c.Id != id).ToList();
        var select = _selectedId == id && list.Count > 0 ? list[Math.Min(index, list.Count - 1)].Id : _selectedId;
        Save(list, select);
    }

    /// <summary>
    /// Saves <paramref name="categories"/> and chooses <paramref name="select"/>. A list the store refuses (it must not overwrite the file) changes
    /// nothing and the choice stays; a list that could not be written is still the list of this run (the store took it). Both are reported on the page.
    /// </summary>
    private void Save(IReadOnlyList<TabCategory> categories, string? select)
    {
        var before = _selectedId;
        _selectedId = select;
        SetError(string.Empty);
        try
        {
            _store!.Save(categories);
        }
        catch (InvalidOperationException ex)
        {
            // The store must not overwrite the file (the page is off then; this is a change that got through anyway). Its message names the file.
            _viewModel.Log?.Warn(ex.Message);
            _selectedId = before;
            SetError(Texts.SettingsCategoriesProtected);
            Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _viewModel.Log?.Warn($"The category list '{_store!.FilePath}' could not be saved: {ex.Message}");
            SetError(Texts.SettingsCategoriesNotSaved(ex.Message));
            Reload();
        }
    }

    /// <summary>
    /// Shows what the store holds: the list (the choice stays while its id exists, else the first row) and the editor. When the ids and their
    /// order are the same (a name, colour or rules changed), the rows are updated in place: an edit is committed when the focus leaves the
    /// box, that is while a click on an arrow or remove button of a row is under way, and a rebuilt row would take that button away.
    /// </summary>
    private void Reload()
    {
        _categories = _store!.Categories.ToList();
        if (_categories.All(c => c.Id != _selectedId))
        {
            _selectedId = _categories.FirstOrDefault()?.Id;
        }

        if (_list!.CurrentIds.SequenceEqual(_categories.Select(c => c.Id), StringComparer.Ordinal))
        {
            foreach (var id in _list.CurrentIds)
            {
                _list.UpdateRow(id);
            }

            Highlight();
        }
        else
        {
            _list.Rebuild();
            WireRows();
        }

        ShowEditor();
    }

    private void SetError(string text)
    {
        _errorText.Text = text;
        _errorText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetColorError(bool invalid)
    {
        _colorInvalid = invalid;
        _colorErrorText.Text = invalid ? Texts.SettingsCategoriesInvalidColor : string.Empty;
        _colorErrorText.Visibility = invalid ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Reload();

    // The colours of the built-in categories follow the theme.
    private void OnSettingsChanged(object? sender, string property)
    {
        if (property == nameof(GlobalSettings.Theme))
        {
            Reload();
        }
    }

    // The names of the built-in categories and the tool tips of the list are texts: a new list, the labels again.
    private void OnTextsChanged(object? sender, PropertyChangedEventArgs e)
    {
        ApplyTexts();
        if (_store is null)
        {
            return;
        }

        _list = CreateList();
        _listHost.Content = _list;
        WireRows();
        ShowEditor();
    }
}
