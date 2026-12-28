namespace TotalWarModTool.Localization.Tests;

public class UiTextTests
{
    private const string En = "{\"a\":\"A-en\",\"b\":\"B-en\",\"n\":\"{0} of {1}\",\"_note\":\"comment\"}";
    private const string De = "{\"a\":\"A-de\",\"b\":\"\",\"n\":\"{0} von {5}\"}";

    private static string Locales(TempDir dir, params (string Code, string Json)[] files)
    {
        foreach (var (code, json) in files)
        {
            File.WriteAllText(dir.File(code + ".json"), json);
        }

        return dir.Path;
    }

    [Fact] public void Before_Load_returns_inline_fallback_and_language_en()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", En)));
        Assert.Equal(("en", "Fallback"), (ui.Language, ui.Get("a", "Fallback")));
    }

    [Fact] public void Chain_is_language_then_english_then_inline()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", En), ("de", De)));
        ui.Load(" DE ");
        Assert.Equal("de", ui.Language);
        Assert.Equal("A-de", ui.Get("a", "x"));          // from de
        Assert.Equal("B-en", ui.Get("b", "x"));          // empty in de -> en
        Assert.Equal("x", ui.Get("missing", "x"));       // nowhere -> inline
        Assert.Equal("x", ui.Get("_note", "x"));         // comment keys are not texts
    }

    [Fact] public void Format_falls_back_when_pattern_is_broken()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", En), ("de", De)));
        ui.Load("de");
        Assert.Equal("3 of 9", ui.Format("n", "{0}/{1}", 3, 9));     // de pattern needs {5} -> en
    }

    [Fact] public void Load_of_missing_language_uses_english()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", En)));
        ui.Load("fr");
        Assert.Equal("A-en", ui.Get("a", "x"));
        Assert.Empty(ui.LoadErrors);
    }

    [Fact] public void Load_of_invalid_json_reports_error_and_uses_english()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", En), ("de", "{\n \"a\": \"A-de\",\n oops")));
        ui.Load("de");
        Assert.Equal("A-en", ui.Get("a", "x"));
        Assert.Equal(3, Assert.Single(ui.LoadErrors).Error.Line);
    }

    [Fact] public void A_broken_English_file_reports_the_error_and_uses_the_inline_fallback()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", "{ oops")));
        ui.Load("en");
        Assert.Single(ui.LoadErrors);
        Assert.Equal("x", ui.Get("a", "x"));
    }

    [Fact] public void Load_of_non_utf8_file_reports_error_and_uses_english()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", En)));
        File.WriteAllBytes(dir.File("de.json"), System.Text.Encoding.Latin1.GetBytes("{\"a\":\"Für\"}"));   // ANSI: the ue is the single byte 0xFC
        ui.Load("de");
        Assert.Equal("de", ui.Language);
        Assert.Equal("A-en", ui.Get("a", "x"));
        Assert.Single(ui.LoadErrors);
    }

    [Fact] public void Load_of_file_with_unreadable_json_string_reports_error_and_uses_english()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", En), ("de", "{\"a\":\"x\\ud800y\"}")));   // lone surrogate escape
        ui.Load("de");
        Assert.Equal("A-en", ui.Get("a", "x"));
        Assert.Single(ui.LoadErrors);
    }

    [Fact] public void Load_raises_Changed_and_null_means_english()
    {
        using var dir = new TempDir();
        var ui = new UiText(Locales(dir, ("en", En), ("de", De)));
        var raised = 0; ui.Changed += (_, _) => raised++;
        ui.Load("de"); ui.Load(null);
        Assert.Equal((2, "en"), (raised, ui.Language));
    }

    // Two folders: the one of the program and the one of the user.
    private static (string Program, string User) Folders(TempDir dir)
    {
        var program = dir.File("program");
        var user = dir.File("user");
        Directory.CreateDirectory(program);
        Directory.CreateDirectory(user);
        return (program, user);
    }

    private static void Put(string folder, string code, string json) => File.WriteAllText(Path.Combine(folder, code + ".json"), json);

    [Fact] public void Every_link_of_the_chain_serves_its_own_key()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        Put(user, "de", "{\"one\":\"user-de\"}");
        Put(program, "de", "{\"two\":\"program-de\"}");
        Put(user, "en", "{\"three\":\"user-en\"}");
        Put(program, "en", "{\"four\":\"program-en\"}");
        var ui = new UiText(program, user);
        ui.Load("de");
        Assert.Equal(["user-de", "program-de", "user-en", "program-en", "inline"],
            new[] { "one", "two", "three", "four", "five" }.Select(key => ui.Get(key, "inline")));
    }

    [Fact] public void The_earlier_link_wins()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        (string Folder, string Code, string Text)[] links = [(user, "de", "1"), (program, "de", "2"), (user, "en", "3"), (program, "en", "4")];
        foreach (var (folder, code, text) in links)
        {
            Put(folder, code, $"{{\"k\":\"{text}\"}}");
        }

        var ui = new UiText(program, user);
        foreach (var (folder, code, text) in links)
        {
            ui.Load("de");
            Assert.Equal(text, ui.Get("k", "inline"));
            Put(folder, code, "{\"k\":\"\"}");     // empty counts as missing: the next link applies
        }

        ui.Load("de");
        Assert.Equal("inline", ui.Get("k", "inline"));
    }

    [Fact] public void With_English_chosen_the_user_file_comes_first()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        Put(user, "en", "{\"a\":\"mine\"}");
        Put(program, "en", En);
        var ui = new UiText(program, user);
        ui.Load("en");
        Assert.Equal(("mine", "B-en"), (ui.Get("a", "x"), ui.Get("b", "x")));
    }

    [Fact] public void A_broken_pattern_in_the_user_file_falls_back_to_the_program_file()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        Put(user, "de", "{\"n\":\"{0} aus {5}\"}");       // a placeholder of an older version
        Put(program, "de", "{\"n\":\"{0} von {1}\"}");
        var ui = new UiText(program, user);
        ui.Load("de");
        Assert.Equal("3 von 9", ui.Format("n", "{0}/{1}", 3, 9));
    }

    [Fact] public void A_broken_user_file_leaves_the_texts_of_the_program()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        Put(program, "de", De);
        Put(user, "de", "{\n \"a\": \"mine\",\n oops");
        var ui = new UiText(program, user);
        ui.Load("de");
        Assert.Equal("A-de", ui.Get("a", "x"));
        var error = Assert.Single(ui.LoadErrors);
        Assert.Equal((Path.Combine(user, "de.json"), true, 3L), (error.FilePath, error.IsUserFile, error.Error.Line));
    }

    [Fact] public void Both_files_broken_reports_the_user_file_first()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        Put(program, "de", "{ oops");
        Put(user, "de", "{ oops");
        var ui = new UiText(program, user);
        ui.Load("de");
        Assert.Equal([(Path.Combine(user, "de.json"), true), (Path.Combine(program, "de.json"), false)],
            ui.LoadErrors.Select(error => (error.FilePath, error.IsUserFile)));
    }

    [Fact] public void A_language_of_the_user_folder_only_is_loaded()
    {
        using var dir = new TempDir();
        var (program, user) = Folders(dir);
        Put(program, "en", En);
        Put(user, "fr", "{\"a\":\"A-fr\"}");
        var ui = new UiText(program, user);
        ui.Load("fr");
        Assert.Equal(("A-fr", "B-en"), (ui.Get("a", "x"), ui.Get("b", "x")));
        Assert.Empty(ui.LoadErrors);
    }

    [Fact] public void A_missing_user_folder_is_no_error()
    {
        using var dir = new TempDir();
        var missing = dir.File("nobody");
        var ui = new UiText(Locales(dir, ("en", En)), missing);
        ui.Load("de");
        Assert.Equal("A-en", ui.Get("a", "x"));
        Assert.Empty(ui.LoadErrors);
        Assert.False(Directory.Exists(missing));      // only read: never created
    }
}
