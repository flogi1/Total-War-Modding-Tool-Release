using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// The model of the new trait dialog (spec 5.8): the traits as templates with a category, a switch for the hidden ones and a filter over key and
/// name, and the new key. The key follows the
/// template ("&lt;template&gt;_copy") until the user types one. The caller's ValidateKey checks the key on every change; with no template listed
/// OK is blocked with a text. Like <see cref="NewBuildingViewModel"/> without race and chain; with <see cref="NewTraitInput.Previous"/> it starts
/// with the template and key of that answer.
/// </summary>
public sealed class NewTraitViewModel : ObservableObject
{
    private const string KeySuffix = "_copy";

    private readonly NewTraitInput _input;
    private readonly IReadOnlyList<(TraitTemplate Trait, WizardChoice Choice)> _templates;
    private WizardCategoryChoice _category;
    private bool _showHidden = true;
    private string _filter = string.Empty;
    private IReadOnlyList<WizardChoice> _filtered;
    private WizardChoice? _template;
    private string _key = string.Empty;
    private bool _keyTyped;
    private string? _error;

    // True while the list is replaced: the list box clears its selection then and reports that, which is not a choice of the user.
    private bool _replacingList;

    public NewTraitViewModel(AppTexts texts, NewTraitInput input)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(input);
        Texts = texts;
        _input = input;
        _templates = input.Templates.Select(t => (t, new WizardChoice(t.Key, t.Name))).ToList();
        Categories =
        [
            new WizardCategoryChoice(WizardCategoryKind.All, null, texts.ObjectsWizardCategoryAll),
            .. input.Templates.Select(t => t.Category)
                .OfType<string>()
                .Where(c => c.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c, StringComparer.Ordinal)
                .Select(c => new WizardCategoryChoice(WizardCategoryKind.Name, c, DisplayText.Safe(c))),
        ];
        _category = Categories[0];
        CanToggleHidden = input.Templates.Any(t => t.Hidden);
        _filtered = _templates.Select(t => t.Choice).ToList();
        var previous = input.Previous;
        _template = _filtered.FirstOrDefault(t => previous is not null && string.Equals(t.Key, previous.Template, StringComparison.Ordinal))
            ?? (_filtered.Count > 0 ? _filtered[0] : null);

        // The key of the last answer counts as typed: it does not follow the template any more.
        if (previous is not null)
        {
            _key = previous.Key;
            _keyTyped = true;
        }

        FollowTemplate();
        _error = Check();
    }

    public AppTexts Texts { get; }

    /// <summary>"all" and the categories of the templates. A trait without category is listed under "all" only.</summary>
    public IReadOnlyList<WizardCategoryChoice> Categories { get; }

    /// <summary>A template has a category, so the dialog offers the category box.</summary>
    public bool ShowCategories => Categories.Count > 1;

    /// <summary>"all" at first. Setting null is ignored.</summary>
    public WizardCategoryChoice SelectedCategory
    {
        get => _category;
        set
        {
            if (value is not null && SetProperty(ref _category, value))
            {
                Refilter();
            }
        }
    }

    /// <summary>The hidden traits are listed (the default).</summary>
    public bool ShowHidden
    {
        get => _showHidden;
        set
        {
            if (SetProperty(ref _showHidden, value))
            {
                Refilter();
            }
        }
    }

    /// <summary>A template is hidden, so the dialog offers the check box.</summary>
    public bool CanToggleHidden { get; }

    /// <summary>The text of the filter box: keeps the templates whose key or name contains it, ignoring case.</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value ?? string.Empty))
            {
                Refilter();
            }
        }
    }

    /// <summary>The templates that the category, the check box and the filter let through, in the order of the input.</summary>
    public IReadOnlyList<WizardChoice> FilteredTemplates => _filtered;

    /// <summary>The chosen template; it stays while it is listed, else the first listed one. Setting null while templates are listed is ignored.</summary>
    public WizardChoice? SelectedTemplate
    {
        get => _template;
        set
        {
            if (_replacingList || (value is null && _filtered.Count > 0))
            {
                return;
            }

            if (SetProperty(ref _template, value))
            {
                FollowTemplate();
                Revalidate();
            }
        }
    }

    /// <summary>The new key: "&lt;template&gt;_copy" until the user types one, then the typed one.</summary>
    public string Key
    {
        get => _key;
        set
        {
            // The box giving back the value it shows is no typing.
            if (SetProperty(ref _key, value ?? string.Empty))
            {
                _keyTyped = true;
                Revalidate();
            }
        }
    }

    /// <summary>Why the input cannot be accepted; null when it can.</summary>
    public string? Error => _error;

    public bool CanAccept => _error is null;

    /// <summary>The answer as it stands; null while <see cref="Error"/> is set.</summary>
    public NewTraitAnswer? Result => _error is null && _template is { } template ? new NewTraitAnswer(template.Key, _key) : null;

    private void Refilter()
    {
        var filtered = _templates.Where(t => IsListed(t.Trait)).Select(t => t.Choice).ToList();
        var selected = _template is { } current && filtered.Contains(current) ? current : filtered.Count > 0 ? filtered[0] : null;
        var templateChanged = !Equals(selected, _template);

        // The fields are set first, so that the list box, which clears its selection while it takes the new list, is not heard.
        _template = selected;
        _filtered = filtered;
        _replacingList = true;
        try
        {
            OnPropertyChanged(nameof(FilteredTemplates));
        }
        finally
        {
            _replacingList = false;
        }

        OnPropertyChanged(nameof(SelectedTemplate));
        if (templateChanged)
        {
            FollowTemplate();
        }

        Revalidate();
    }

    private bool IsListed(TraitTemplate trait) =>
        (_category.Kind == WizardCategoryKind.All || string.Equals(trait.Category, _category.Name, StringComparison.Ordinal))
        && (_showHidden || !trait.Hidden)
        && (_filter.Length == 0
            || trait.Key.Contains(_filter, StringComparison.OrdinalIgnoreCase)
            || (trait.Name?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false));

    // The key follows the template until the user typed one.
    private void FollowTemplate()
    {
        if (!_keyTyped && _template is { } template)
        {
            SetProperty(ref _key, template.Key + KeySuffix, nameof(Key));
        }
    }

    private void Revalidate()
    {
        if (SetProperty(ref _error, Check(), nameof(Error)))
        {
            OnPropertyChanged(nameof(CanAccept));
        }

        OnPropertyChanged(nameof(Result));
    }

    private string? Check() => _template is null ? Texts.ObjectsWizardNoTemplate : _input.ValidateKey(_key);
}
