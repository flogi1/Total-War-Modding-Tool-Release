using TotalWarModTool.Localization;
using TotalWarModTool.Logging;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class LanguageLoaderTests
{
    private static readonly UiLanguageOption[] Available = [new("en", "English"), new("de", "Deutsch")];

    private const string ValidFile = "{\"app.title\":\"Titel\"}";

    // The error is in line 3: the colon after "menu.tools" is missing.
    private const string BrokenFile = "{\n  \"app.title\": \"Titel\",\n  \"menu.tools\" \"Werkzeuge\"\n}";

    [Fact] public void Startup_with_a_broken_language_file_logs_one_warning_with_code_line_and_position()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("en.json"), ValidFile);
        File.WriteAllText(dir.File("de.json"), BrokenFile);
        var settings = new GlobalSettings { Language = "de" }; var ui = new UiText(dir.Path); var log = new FakeAppLog();

        LanguageLoader.LoadAtStartup(settings, Available, ui, log);

        var warning = Assert.Single(log.Warnings);
        Assert.Contains("\"de\"", warning); Assert.Contains("line 3", warning); Assert.Contains("position", warning);
        Assert.Empty(log.Infos); Assert.Empty(log.Errors);
        Assert.Equal(("de", "Titel"), (ui.Language, ui.Get("app.title", "fallback")));      // the English file still serves the texts
    }

    [Fact] public void Startup_with_an_unknown_language_logs_old_and_new_code_and_loads_English()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("en.json"), ValidFile);
        var settings = new GlobalSettings { Language = "fr" }; var ui = new UiText(dir.Path); var log = new FakeAppLog();

        LanguageLoader.LoadAtStartup(settings, Available, ui, log);

        var info = Assert.Single(log.Infos);
        Assert.Contains("\"fr\"", info); Assert.Contains("\"en\"", info);
        Assert.Equal(("en", "en"), (settings.Language, ui.Language));
        Assert.Empty(log.Warnings); Assert.Empty(log.Errors);
    }

    [Fact] public void Startup_with_a_known_valid_language_logs_nothing()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("en.json"), ValidFile);
        File.WriteAllText(dir.File("de.json"), ValidFile);
        var settings = new GlobalSettings { Language = "de" }; var ui = new UiText(dir.Path); var log = new FakeAppLog();

        LanguageLoader.LoadAtStartup(settings, Available, ui, log);

        Assert.Equal("de", ui.Language);
        Assert.Empty(log.Infos); Assert.Empty(log.Warnings); Assert.Empty(log.Errors);
    }

    [Fact] public void An_unreadable_language_file_logs_one_warning_without_a_line()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("de.json"), ValidFile);
        using var locked = new FileStream(dir.File("de.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        var ui = new UiText(dir.Path); var log = new FakeAppLog();

        LanguageLoader.Load(ui, "de", log);

        var warning = Assert.Single(log.Warnings);
        Assert.Contains("\"de\" could not be read", warning); Assert.DoesNotContain("(line", warning);
    }

    // The code in the log is the one that was loaded: UiText trims and lower-cases what it is given.
    [Fact] public void Load_names_the_normalized_language_code()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("de.json"), BrokenFile);
        var ui = new UiText(dir.Path); var log = new FakeAppLog();

        LanguageLoader.Load(ui, " DE ", log);

        Assert.Contains("\"de\"", Assert.Single(log.Warnings));
    }

    // Two folders: the one of the program and the one of the user.
    private static (string Program, string User) Folders(TempDir dir)
    {
        var program = dir.File("program");
        var user = dir.File("user");
        Directory.CreateDirectory(program);
        Directory.CreateDirectory(user);
        File.WriteAllText(Path.Combine(program, "en.json"), ValidFile);
        File.WriteAllText(Path.Combine(program, "de.json"), ValidFile);
        return (program, user);
    }

    // The list of the languages when the folder of the user cannot be read.
    private static IReadOnlyList<UiLanguageOption> FindDenied(string program, string user, string? chosen, IAppLog log) =>
        LanguageLoader.FindLanguages(program, user, chosen, log,
            (folder, userFolder) => userFolder is null ? LanguageCatalog.Find(folder) : throw new UnauthorizedAccessException("denied"));

    [Fact] public void A_broken_user_file_is_logged_with_its_path_and_the_texts_of_the_program_stay()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        File.WriteAllText(Path.Combine(user, "de.json"), BrokenFile);
        var ui = new UiText(program, user); var log = new FakeAppLog();

        LanguageLoader.Load(ui, "de", log);

        var warning = Assert.Single(log.Warnings);
        Assert.Contains(Path.Combine(user, "de.json"), warning); Assert.Contains("line 3", warning); Assert.Contains("position", warning);
        Assert.Equal("Titel", ui.Get("app.title", "fallback"));
    }

    [Fact] public void Both_broken_files_are_logged()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        File.WriteAllText(Path.Combine(program, "de.json"), BrokenFile);
        File.WriteAllText(Path.Combine(user, "de.json"), BrokenFile);
        var ui = new UiText(program, user); var log = new FakeAppLog();

        LanguageLoader.Load(ui, "de", log);

        Assert.Equal(2, log.Warnings.Count);
    }

    [Fact] public void A_language_of_the_user_folder_survives_the_start()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        File.WriteAllText(Path.Combine(user, "fr.json"), "{\"app.title\":\"Titre\"}");
        var settings = new GlobalSettings { Language = "fr" }; var ui = new UiText(program, user); var log = new FakeAppLog();

        LanguageLoader.LoadAtStartup(settings, LanguageLoader.FindLanguages(program, user, settings.Language, log), ui, log);

        Assert.Equal(("fr", "Titre"), (settings.Language, ui.Get("app.title", "fallback")));
        Assert.Empty(log.Infos); Assert.Empty(log.Warnings); Assert.Empty(log.Errors);
    }

    [Fact] public void An_unreadable_user_folder_is_logged_and_keeps_the_chosen_language()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        var settings = new GlobalSettings { Language = "fr" }; var ui = new UiText(program, user); var log = new FakeAppLog();

        var languages = FindDenied(program, user, settings.Language, log);
        LanguageLoader.LoadAtStartup(settings, languages, ui, log);

        Assert.Equal(["en", "de", "fr"], languages.Select(option => option.Code));
        Assert.Equal(("fr", "Titel"), (settings.Language, ui.Get("app.title", "fallback")));      // the English file serves the text
        Assert.Contains(user, Assert.Single(log.Warnings));
        Assert.Empty(log.Infos); Assert.Empty(log.Errors);
    }

    // The setting comes from a file that can be edited by hand and becomes a file name: only what a file could be named passes.
    [Theory]
    [InlineData("de")]
    [InlineData("DE")]
    [InlineData(" fr")]
    [InlineData("_notes")]
    [InlineData("..\\x")]
    [InlineData("a/b")]
    [InlineData("")]
    [InlineData(null)]
    public void A_choice_that_is_listed_or_no_code_is_not_added(string? chosen)
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);

        var languages = FindDenied(program, user, chosen, new FakeAppLog());

        Assert.Equal(["en", "de"], languages.Select(option => option.Code));
    }

    [Fact] public void A_file_with_the_name_of_the_folder_is_no_error()
    {
        using var dir = new TempDir();
        var (program, _) = Folders(dir);
        var file = dir.File("locales");
        File.WriteAllText(file, "not a folder");

        var languages = LanguageLoader.FindLanguages(program, file, "de", new FakeAppLog());

        Assert.Equal(["en", "de"], languages.Select(option => option.Code));
    }

    // Like a folder that cannot be read: the choice stays, its file may be back after the next start.
    [Fact] public void A_file_with_the_name_of_the_folder_is_logged_and_keeps_the_chosen_language()
    {
        using var dir = new TempDir();
        var (program, _) = Folders(dir);
        var file = dir.File("locales");
        File.WriteAllText(file, "not a folder");
        var log = new FakeAppLog();

        var languages = LanguageLoader.FindLanguages(program, file, "fr", log);

        Assert.Equal(["en", "de", "fr"], languages.Select(option => option.Code));
        Assert.Contains(file, Assert.Single(log.Warnings));
    }
}
