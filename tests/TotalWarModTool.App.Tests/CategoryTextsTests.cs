using System.Text.Json;
using TotalWarModTool.Categories;
using TotalWarModTool.Localization;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class CategoryTextsTests
{
    private static string Locales => Path.Combine(RepoRoot.Find(), "locales");

    private static AppTexts NewTexts(string? language = null)
    {
        var ui = new UiText(Locales);
        if (language is not null)
        {
            ui.Load(language);
        }

        return new AppTexts(ui);
    }

    [Fact] public void Built_in_categories_are_translated_while_they_keep_their_default_name()
    {
        var texts = NewTexts();
        var defaults = TabCategoryDefaults.Create();
        Assert.Equal(["Tables", "Loc texts", "Objects", "Vanilla", "Other"], defaults.Select(texts.CategoryName));

        var german = NewTexts("de");
        Assert.Equal(["Tabellen", "Loc-Texte", "Objekte", "Vanilla", "Sonstige"], defaults.Select(german.CategoryName));

        // A renamed built-in category and a custom one show the stored name, in every language.
        var renamed = defaults[1] with { Name = "My texts" };
        Assert.Equal("My texts", texts.CategoryName(renamed));
        Assert.Equal("My texts", german.CategoryName(renamed));
        Assert.Equal("Fortress", german.CategoryName(new TabCategory("c-1", "Fortress", "#112233", [])));
        Assert.Equal("Loc texts", german.CategoryName(new TabCategory("c-2", "Loc texts", "#112233", [])));   // a custom id keeps its name
    }

    [Fact] public void Every_filter_origin_has_a_label_and_the_locale_files_know_every_new_key()
    {
        var texts = NewTexts();
        var labels = Enum.GetValues<FileOrigin>().Select(texts.FilterOriginName).ToList();
        Assert.All(labels, label => Assert.False(string.IsNullOrWhiteSpace(label)));
        Assert.Equal(labels.Count, labels.Distinct().Count());
        Assert.Equal("Origin:", texts.FilterOriginLabel);
        Assert.Equal("Category:", texts.FilterCategoryLabel);
        Assert.Equal("3 hidden", texts.FilterHidden(3));
        Assert.Equal("Filter bar", texts.ToolbarLabel(ToolbarItemIds.FilterBar));
        Assert.Null(texts.ToolbarGesture(ToolbarItemIds.FilterBar));
        Assert.Equal("The category list could not be read, so no category can be assigned right now.", texts.TabCategoryListProtected);
        Assert.Equal("The categories could not be saved: boom", texts.SettingsCategoriesNotSaved("boom"));
        Assert.Equal("Table from Pack", texts.PathBarObject("Table", "Pack"));

        var keys = new[]
        {
            "category.builtin.tables", "category.builtin.loc", "category.builtin.objects", "category.builtin.vanilla", "category.builtin.other",
            "filter.origin.label", "filter.category.label", "filter.showAll.tip",
            "tab.category.menu", "tab.category.listProtected", "pathBar.copy", "pathBar.openFolder",
            "settings.category.categories", "settings.categories.hint", "settings.categories.name", "settings.categories.color",
            "settings.categories.rules", "settings.categories.add", "settings.categories.delete", "settings.categories.deleteOther",
            "settings.categories.newName", "settings.categories.invalidColor", "settings.categories.notSaved",
            "settings.pathBarVisible", "settings.filterBarVisible", "settings.colorizeWholeTab", "toolbar.filterBar",
        };
        foreach (var language in new[] { "en", "de" })
        {
            using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(Locales, language + ".json")));
            Assert.All(keys, key => Assert.True(file.RootElement.TryGetProperty(key, out var value) && !string.IsNullOrWhiteSpace(value.GetString()), $"{language}: {key}"));
        }
    }
}
