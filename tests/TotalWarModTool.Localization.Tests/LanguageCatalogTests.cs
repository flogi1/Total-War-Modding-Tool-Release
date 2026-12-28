namespace TotalWarModTool.Localization.Tests;

public class LanguageCatalogTests
{
    [Fact] public void Find_lists_english_first_then_sorted_and_skips_underscore_files()
    {
        using var dir = new TempDir();
        foreach (var f in new[] { "pl.json", "DE.json", "_glossary.json", "notes.txt" }) File.WriteAllText(dir.File(f), "{}");
        Assert.Equal(["en", "de", "pl"], LanguageCatalog.Find(dir.Path).Select(o => o.Code));
    }

    [Fact] public void Find_joins_both_folders_without_doubles()
    {
        using var program = new TempDir();
        using var user = new TempDir();
        foreach (var f in new[] { "en.json", "de.json" }) File.WriteAllText(program.File(f), "{}");
        foreach (var f in new[] { "DE.json", "fr.json", "_notes.json" }) File.WriteAllText(user.File(f), "{}");
        Assert.Equal(["en", "de", "fr"], LanguageCatalog.Find(program.Path, user.Path).Select(o => o.Code));
    }

    [Fact] public void Find_without_a_user_folder_is_unchanged()
    {
        using var program = new TempDir();
        foreach (var f in new[] { "pl.json", "de.json" }) File.WriteAllText(program.File(f), "{}");
        Assert.Equal(["en", "de", "pl"], LanguageCatalog.Find(program.Path, program.File("nobody")).Select(o => o.Code));
        Assert.Equal(["en", "de", "pl"], LanguageCatalog.Find(program.Path, null).Select(o => o.Code));
    }

    [Theory]
    [InlineData("en", "English")]
    [InlineData("de", "Deutsch")]
    [InlineData("xx-nope", "xx-nope")]
    public void DisplayName_is_native_name(string code, string expected) => Assert.Equal(expected, LanguageCatalog.DisplayName(code));
}