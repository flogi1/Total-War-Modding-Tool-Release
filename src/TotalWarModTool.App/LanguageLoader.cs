using System.IO;
using TotalWarModTool.Localization;
using TotalWarModTool.Logging;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>
/// The one place that loads a language and leaves a trace of what went wrong in the log. A broken language file or folder stops
/// nothing (the next link of the chain serves the texts, see <see cref="UiText"/>); the settings window names a broken file, and the log has the details.
/// </summary>
public static class LanguageLoader
{
    /// <summary>
    /// The languages of both folders. If the folder of the user cannot be read, or is a file, that is logged, and the list holds the languages
    /// of the program and <paramref name="chosen"/>, so that the start-up does not replace a choice whose file is only out of reach.
    /// </summary>
    public static IReadOnlyList<UiLanguageOption> FindLanguages(string localesDirectory, string userLocalesDirectory, string? chosen, IAppLog log) =>
        FindLanguages(localesDirectory, userLocalesDirectory, chosen, log, LanguageCatalog.Find);

    internal static IReadOnlyList<UiLanguageOption> FindLanguages(string localesDirectory, string userLocalesDirectory, string? chosen,
        IAppLog log, Func<string, string?, IReadOnlyList<UiLanguageOption>> find)
    {
        var problem = "It is a file, not a folder.";
        if (!File.Exists(userLocalesDirectory))
        {
            try
            {
                return find(localesDirectory, userLocalesDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problem = ex.Message;
            }
        }

        log.Warn($"The folder of the user language files {userLocalesDirectory} cannot be read, only the languages of the app are listed: {problem}");
        var languages = find(localesDirectory, null).ToList();
        if (IsLanguageCode(chosen) && languages.All(option => option.Code != chosen))
        {
            languages.Add(new UiLanguageOption(chosen!, LanguageCatalog.DisplayName(chosen!)));
        }

        return languages;
    }

    // What the name of a language file gives as a code. The setting comes from a file that can be edited by hand and becomes a file name.
    private static bool IsLanguageCode(string? code) => !string.IsNullOrEmpty(code)
        && code == code.Trim().ToLowerInvariant()
        && !code.StartsWith('_')
        && code.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    /// <summary>
    /// Loads <paramref name="language"/>. For each of its files that is not valid (invalid JSON, not UTF-8), one warning with the language
    /// code, line, position and message goes to the log, for a file that cannot be read (locked, no access) one without line and position.
    /// A warning about a file of the user also names its path.
    /// </summary>
    public static void Load(UiText ui, string? language, IAppLog log)
    {
        ui.Load(language);
        foreach (var (path, isUserFile, error) in ui.LoadErrors)
        {
            // ui.Language, not the argument: Load trims and lower-cases the code, and the file that was read is named after that.
            var file = isUserFile ? $"The user language file {path} of \"{ui.Language}\"" : $"The language file of \"{ui.Language}\"";
            var instead = isUserFile ? "the texts that come with the app are used instead" : "English texts are used instead";
            log.Warn(error.IsUnreadable
                ? $"{file} could not be read, {instead}: {error.Message}"
                : $"{file} is not valid, {instead} (line {error.Line}, position {error.Position}): {error.Message}");
        }
    }

    /// <summary>
    /// Start-up: repairs a language of the settings that has no language file, then loads the language. The repair is logged with the old and
    /// the new code.
    /// </summary>
    public static void LoadAtStartup(GlobalSettings settings, IReadOnlyList<UiLanguageOption> available, UiText ui, IAppLog log)
    {
        var requested = settings.Language;
        if (StartupSanitizer.FixLanguage(settings, available))
        {
            log.Info($"The language \"{requested}\" of the settings is not available, it was changed to \"{settings.Language}\".");
        }

        Load(ui, settings.Language, log);
    }
}
