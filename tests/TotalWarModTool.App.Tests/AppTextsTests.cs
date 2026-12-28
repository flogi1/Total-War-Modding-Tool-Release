using TotalWarModTool.Localization;

namespace TotalWarModTool.App.Tests;

public class AppTextsTests
{
    private static string Locales => Path.Combine(RepoRoot.Find(), "locales");

    [Fact] public void Locale_files_are_complete() =>
        Assert.Empty(LocaleCheck.FindProblems([new AppTexts(new UiText(Locales))], Locales, ["en", "de"], ["objects.explain."]));

    [Fact] public void German_texts_are_used_after_Load()
    {
        var ui = new UiText(Locales); var texts = new AppTexts(ui);
        ui.Load("de");
        Assert.Equal("Einstellungen", texts.MenuSettings);
    }

    [Fact] public void The_reason_without_a_parent_row_names_the_parent_section()
    {
        var ui = new UiText(Locales); var texts = new AppTexts(ui);
        ui.Load("en");
        Assert.Equal("Add a row to levels first", texts.CatalogReasonNoParent("levels"));
        ui.Load("de");
        Assert.Equal("Erst eine Zeile in levels anlegen", texts.CatalogReasonNoParent("levels"));
    }

    [Fact] public void The_notice_for_an_unknown_parent_names_the_section_and_the_value()
    {
        var ui = new UiText(Locales); var texts = new AppTexts(ui);
        ui.Load("en");
        Assert.Equal("There is no row \"l7\" in levels. New rows keep this value. Apply is disabled while it is in the text.", texts.CatalogNoticeUnknownParent("levels", "l7"));
        ui.Load("de");
        Assert.Equal("In levels gibt es keine Zeile „l7“. Neue Zeilen behalten diesen Wert. Solange er im Text steht, ist Übernehmen gesperrt.",
            texts.CatalogNoticeUnknownParent("levels", "l7"));
    }
}
