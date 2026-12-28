using System.Globalization;

namespace TotalWarModTool.Localization;

/// <summary>A selectable UI language: its code (file name in a <c>locales</c> folder) and its name in the language itself.</summary>
public sealed record UiLanguageOption(string Code, string Name);

/// <summary>The UI languages that have a file in a <c>locales</c> folder, of the program or of the user. English (reference language) is always included and comes first.</summary>
public static class LanguageCatalog
{
    /// <summary>
    /// The languages of both folders, each once. A missing folder has none. Throws if a folder cannot be read
    /// (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>): the caller decides what applies then.
    /// </summary>
    public static IReadOnlyList<UiLanguageOption> Find(string localesDirectory, string? userLocalesDirectory = null)
    {
        var codes = CodesIn(localesDirectory);
        if (userLocalesDirectory is not null)
        {
            codes = codes.Concat(CodesIn(userLocalesDirectory));
        }

        return codes
            .Append(UiText.ReferenceLanguage)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(code => code == UiText.ReferenceLanguage ? 0 : 1)
            .ThenBy(code => code, StringComparer.Ordinal)
            .Select(code => new UiLanguageOption(code, DisplayName(code)))
            .ToList();
    }

    private static IEnumerable<string> CodesIn(string directory) => Directory.Exists(directory)
        ? Directory.EnumerateFiles(directory, "*.json")
            .Select(path => Path.GetFileNameWithoutExtension(path).ToLowerInvariant())
            .Where(code => code.Length > 0 && !code.StartsWith('_'))
        : [];

    /// <summary>Name of the language in itself with a capital first letter (English, Deutsch, Français); an unknown code stays as it is.</summary>
    public static string DisplayName(string code)
    {
        switch (code)
        {
            case "de":
                return "Deutsch";
            case "en":
                return "English";
        }

        // Predefined cultures only: for an invented code like "xx-nope" .NET would otherwise build a name from the code itself.
        var culture = CultureInfo.GetCultures(CultureTypes.AllCultures)
            .FirstOrDefault(c => string.Equals(c.Name, code, StringComparison.OrdinalIgnoreCase));
        if (culture is null || culture.NativeName.Length == 0)
        {
            return code;
        }

        return char.ToUpper(culture.NativeName[0], culture) + culture.NativeName[1..];
    }
}
