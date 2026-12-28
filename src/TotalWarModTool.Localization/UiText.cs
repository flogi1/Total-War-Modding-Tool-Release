using System.Globalization;

namespace TotalWarModTool.Localization;

/// <summary>
/// UI texts of the running session, read from the community-editable files <c>locales/&lt;language&gt;.json</c> (flat keys): those of the program
/// and, if a folder of the user is given, his own ones, which add to them text by text and are only read.
/// Lookup chain per text: user file of the chosen language, program file of it, user file of English (the reference language), program file of
/// English, then the inline fallback given in code. Empty texts count as missing. A new instance loads nothing: until the first <see cref="Load"/> the inline fallbacks apply.
/// </summary>
public sealed class UiText
{
    public const string ReferenceLanguage = "en";

    private readonly string _localesDirectory;
    private readonly string? _userLocalesDirectory;

    // One immutable snapshot, replaced in a single assignment, so readers never see a language with the chain of another.
    private volatile Snapshot _snapshot = new(ReferenceLanguage, [], []);

    /// <param name="localesDirectory">The language files that come with the program.</param>
    /// <param name="userLocalesDirectory">The language files of the user; the folder may be missing. Null: there is no such folder.</param>
    public UiText(string localesDirectory, string? userLocalesDirectory = null)
    {
        _localesDirectory = localesDirectory;
        _userLocalesDirectory = userLocalesDirectory;
    }

    /// <summary>Raised at the end of every <see cref="Load"/>.</summary>
    public event EventHandler? Changed;

    /// <summary>The loaded language code; <c>en</c> before the first <see cref="Load"/>.</summary>
    public string Language => _snapshot.Language;

    /// <summary>
    /// The files of the chosen language that could not be used (not valid, or not readable), the file of the user first. Empty if they are
    /// missing or fine. A broken English file of another language is not listed.
    /// </summary>
    public IReadOnlyList<LocaleLoadError> LoadErrors => _snapshot.Errors;

    /// <summary>Loads the language files. Null or blank means <c>en</c>; any other value is trimmed and lower-cased.</summary>
    public void Load(string? language)
    {
        var chosen = string.IsNullOrWhiteSpace(language) ? ReferenceLanguage : language.Trim().ToLowerInvariant();
        var chain = new List<IReadOnlyDictionary<string, string>>();
        var errors = new List<LocaleLoadError>();
        AddFiles(chosen, chain, errors);
        if (chosen != ReferenceLanguage)
        {
            AddFiles(ReferenceLanguage, chain, null);
        }

        _snapshot = new Snapshot(chosen, errors, chain);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Get(string key, string fallback)
    {
        foreach (var texts in _snapshot.Chain)
        {
            if (texts.TryGetValue(key, out var text) && text.Length > 0)
            {
                return text;
            }
        }

        return fallback;
    }

    /// <summary>
    /// Like <see cref="Get"/> with the placeholders {0}, {1} filled in using the current culture. If a pattern is broken
    /// (<see cref="FormatException"/>), the next link of the chain applies, finally the inline fallback pattern.
    /// </summary>
    public string Format(string key, string fallback, params object?[] args)
    {
        foreach (var texts in _snapshot.Chain)
        {
            if (texts.TryGetValue(key, out var pattern) && pattern.Length > 0)
            {
                try
                {
                    return string.Format(CultureInfo.CurrentCulture, pattern, args);
                }
                catch (FormatException)
                {
                    // Broken pattern in this language file: try the next link of the chain.
                }
            }
        }

        return string.Format(CultureInfo.CurrentCulture, fallback, args);
    }

    // The links of one language: the file of the user, then the one of the program. errors is null for a language nobody has chosen.
    private void AddFiles(string language, List<IReadOnlyDictionary<string, string>> chain, List<LocaleLoadError>? errors)
    {
        if (_userLocalesDirectory is not null)
        {
            Add(_userLocalesDirectory, isUserFile: true);
        }

        Add(_localesDirectory, isUserFile: false);

        void Add(string directory, bool isUserFile)
        {
            var path = Path.Combine(directory, language + ".json");
            var file = LocaleFileReader.Read(path);
            chain.Add(file.Texts);
            if (file.Error is { } error)
            {
                errors?.Add(new LocaleLoadError(path, isUserFile, error));
            }
        }
    }

    private sealed record Snapshot(string Language, IReadOnlyList<LocaleLoadError> Errors, IReadOnlyList<IReadOnlyDictionary<string, string>> Chain);
}
