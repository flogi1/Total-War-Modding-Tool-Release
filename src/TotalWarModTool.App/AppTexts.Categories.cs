using TotalWarModTool.Categories;

namespace TotalWarModTool.App;

// Texts of the tab categories: the filter bar, the category menu of a tab, the path bar and the categories page of the settings.
public sealed partial class AppTexts
{
    // One property per built-in category so the locale check (which only calls members with default arguments) sees every key.
    public string CategoryBuiltInTables => T("category.builtin.tables", "Tables");

    public string CategoryBuiltInLoc => T("category.builtin.loc", "Loc texts");

    public string CategoryBuiltInObjects => T("category.builtin.objects", "Objects");

    public string CategoryBuiltInVanilla => T("category.builtin.vanilla", "Vanilla");

    public string CategoryBuiltInOther => T("category.builtin.other", "Other");

    /// <summary>
    /// The name of a category in the current language: a built-in category that still has its default name is translated, every other
    /// category (renamed, custom) shows the name the user gave it. Tolerates null (the locale check calls every member with default arguments).
    /// </summary>
    public string CategoryName(TabCategory category)
    {
        if (category is null)
        {
            return string.Empty;
        }

        if (!TabCategoryDefaults.IsBuiltIn(category.Id) || !TabCategoryDefaults.HasDefaultName(category))
        {
            return category.Name;
        }

        return category.Id switch
        {
            TabCategoryIds.Tables => CategoryBuiltInTables,
            TabCategoryIds.Loc => CategoryBuiltInLoc,
            TabCategoryIds.Objects => CategoryBuiltInObjects,
            TabCategoryIds.Vanilla => CategoryBuiltInVanilla,
            _ => CategoryBuiltInOther,
        };
    }

    public string FilterOriginLabel => T("filter.origin.label", "Origin:");

    public string FilterCategoryLabel => T("filter.category.label", "Category:");

    public string FilterShowAllTip => T("filter.showAll.tip", "Show all tabs");

    // One property per origin so the locale check (which only calls members with default arguments) sees every key.
    public string FilterOriginProject => T("filter.origin.project", "Project");

    public string FilterOriginVanilla => T("filter.origin.vanilla", "Vanilla");

    public string FilterOriginOtherMod => T("filter.origin.otherMod", "Other mods");

    /// <summary>The label of an origin in the filter bar.</summary>
    public string FilterOriginName(FileOrigin origin) => origin switch
    {
        FileOrigin.Vanilla => FilterOriginVanilla,
        FileOrigin.OtherMod => FilterOriginOtherMod,
        _ => FilterOriginProject,
    };

    /// <summary>How many tabs the filter hides, e.g. "3 hidden".</summary>
    public string FilterHidden(int count) => F("filter.hidden", "{0} hidden", count);

    /// <param name="name">The name of the category that applies automatically.</param>
    public string TabCategoryAutomatic(string name) => F("tab.category.automatic", "Automatic ({0})", name);

    public string TabCategoryMenu => T("tab.category.menu", "Category");

    public string TabCategoryListProtected =>
        T("tab.category.listProtected", "The category list could not be read, so no category can be assigned right now.");

    public string TabCategoryAssignmentsProtected =>
        T("tab.category.assignmentsProtected", "The assignments of this project could not be read, so no category can be assigned right now.");

    public string TabCategoryNoProject => T("tab.category.noProject", "Open or choose a project to assign a category.");

    public string PathBarCopy => T("pathBar.copy", "Copy path");

    public string PathBarOpenFolder => T("pathBar.openFolder", "Open folder");

    public string PathBarNoFolder => T("pathBar.noFolder", "This tab has no folder to open.");

    /// <param name="objectKey">Table and key of the object, e.g. "units_tables:unit_a". Data, not a UI text.</param>
    /// <param name="sourcePack">The name of the pack the row of the object comes from. Data, not a UI text.</param>
    public string PathBarObject(string objectKey, string sourcePack) => F("pathBar.object", "{0} from {1}", objectKey, sourcePack);

    /// <param name="objectKey">Table and key of the object; shown alone while the pack of its row is not known.</param>
    public string PathBarObjectNoSource(string objectKey) => F("pathBar.objectNoSource", "{0}", objectKey);

    public string SettingsCategoryCategories => T("settings.category.categories", "Categories");

    public string SettingsCategoriesHint => T("settings.categories.hint",
        "Rules apply in list order: the first matching category wins. Patterns are relative to the pack folder; * stays within a folder, ** crosses folders.");

    public string SettingsCategoriesName => T("settings.categories.name", "Name");

    public string SettingsCategoriesColor => T("settings.categories.color", "Colour (#RRGGBB)");

    public string SettingsCategoriesRules => T("settings.categories.rules", "Rules, one per line");

    public string SettingsCategoriesAdd => T("settings.categories.add", "New category");

    public string SettingsCategoriesDelete => T("settings.categories.delete", "Delete");

    public string SettingsCategoriesDeleteOther => T("settings.categories.deleteOther", "The fallback category cannot be deleted.");

    public string SettingsCategoriesThemeColor => T("settings.categories.themeColor", "Built-in categories take their colour from the theme.");

    public string SettingsCategoriesOtherNoRules =>
        T("settings.categories.otherNoRules", "The fallback category has no rules; it takes every tab nothing else matches.");

    /// <summary>The name a category gets when the user adds one. Data of the new category, not a label.</summary>
    public string SettingsCategoriesNewName => T("settings.categories.newName", "New category");

    public string SettingsCategoriesInvalidColor => T("settings.categories.invalidColor", "Enter a colour like #1E90FF.");

    /// <param name="detail">Why the file could not be written.</param>
    public string SettingsCategoriesNotSaved(string detail) => F("settings.categories.notSaved", "The categories could not be saved: {0}", detail);

    public string SettingsCategoriesProtected => T("settings.categories.protected",
        "The category list could not be read, so it cannot be changed until the file is repaired or removed.");

    /// <param name="name">The name of the category as the page shows it. Data, not a UI text.</param>
    public string SettingsCategoriesDeleteConfirm(string name) =>
        F("settings.categories.deleteConfirm", "Delete the category {0}? Tabs assigned to it fall back to automatic.", name);

    public string SettingsPathBarVisible => T("settings.pathBarVisible", "Show the path bar");

    public string SettingsFilterBarVisible => T("settings.filterBarVisible", "Show the filter bar");

    public string SettingsColorizeWholeTab => T("settings.colorizeWholeTab", "Colour the whole tab, not only the bar");

    public string ToolbarFilterBar => T("toolbar.filterBar", "Filter bar");
}
