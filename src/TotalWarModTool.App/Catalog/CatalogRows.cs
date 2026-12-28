using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// One section of the overview: a rule of the category file or a section of the view without rule. Title is the translated title of the rule
/// (else the short table name), TableName the short table name (with ".field" when the rule names a field), Count the rows of the object in
/// it (0 when it is empty), HasCatalog whether the rule declares candidates. CountText ("3 rows") is set by the view model.
/// </summary>
public sealed record OverviewRow(SectionKey Section, string Title, string TableName, int Count, bool HasCatalog)
{
    public string CountText { get; init; } = string.Empty;
}

/// <summary>What the culture filter keeps: everything, only the candidates without culture, or one culture (plus those without culture).</summary>
public enum CultureFilter
{
    All,
    None,
    Culture,
}

/// <summary>An entry of the culture filter. Key is the culture key for <see cref="CultureFilter.Culture"/>, else null. Text is what the list shows.</summary>
public sealed record CultureChoice(CultureFilter Kind, string? Key, string Text);

/// <summary>An entry of the category filter. Value null keeps every category.</summary>
public sealed record CatalogCategoryChoice(string? Value, string Text);

/// <summary>
/// One value of the field at the caret, as the value list shows it. Text is what gets set into the field, so it stays as it is; the list shows
/// <see cref="ShownText"/>. Detail and SourceText are only shown. SourceText is <see cref="AssistText.SuggestionSourceText"/>.
/// </summary>
public sealed record ValueRow(string Text, string? Detail, SourceKind? Source, string? SourceText)
{
    public string ShownText => MessageText.EscapeControlCharacters(Text);
}

/// <summary>
/// One candidate as the catalog lists it. The row objects of a set live until the next set, so the selection (bound two-way to the list) stays
/// with them while the filter changes. IsPresent: the key is in the block already (or was just inserted); the row is shown grey.
/// </summary>
public sealed class CandidateRow : ObservableObject
{
    private bool _isPresent;
    private bool _isSelected;

    public CandidateRow(string key, string? name, SourceKind source, string packName, string category, string factionText, bool isUncertain,
        string toolTip, bool isPresent, bool isSelected = false)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(toolTip);
        Key = key;
        ToolTip = toolTip;
        Name = name;
        Source = source;
        PackName = packName;
        Category = category;
        FactionText = factionText;
        IsUncertain = isUncertain;
        _isPresent = isPresent;
        _isSelected = isSelected;
    }

    public string Key { get; }

    /// <summary>The loc name; null when the candidate has none.</summary>
    public string? Name { get; }

    /// <summary>The name, or the key when there is no name.</summary>
    public string DisplayName => Name ?? Key;

    /// <summary>The key is shown beside the name; without name the key is the name already.</summary>
    public bool ShowsKey => Name is not null;

    public SourceKind Source { get; }

    public string PackName { get; }

    public string Category { get; }

    public string FactionText { get; }

    /// <summary>
    /// The tool tip of the row, "\n"-joined: the name (when there is one), the key, the source with its pack and the culture. All of it is data of
    /// the row, so the tool tip needs no lookup.
    /// </summary>
    public string ToolTip { get; }

    /// <summary>The culture is a guess (prefix) or one of several (ambiguous).</summary>
    public bool IsUncertain { get; }

    public bool IsPresent
    {
        get => _isPresent;
        internal set => SetProperty(ref _isPresent, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
