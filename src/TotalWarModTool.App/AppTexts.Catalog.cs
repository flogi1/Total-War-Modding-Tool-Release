namespace TotalWarModTool.App;

// Texts of the catalog: its entries in the tile bar, the toolbar and the menu "Tools", and the catalog view itself.
public sealed partial class AppTexts
{
    public string TileCatalogLabel => T("tile.catalog", "Catalog");

    public string TileCatalogTip => T("tile.catalog.tip", "Rows you can attach to the open object");

    public string ToolbarCatalogLabel => T("toolbar.catalog", "Catalog");

    public string ToolbarCatalogGesture => T("toolbar.catalog.gesture", "Ctrl+Shift+K");

    public string MenuCatalog => T("menu.catalog", "Catalog");

    public string CatalogTitle => T("catalog.title", "Catalog");

    public string CatalogNoObjectTab => T("catalog.noObjectTab", "No object tab active");

    public string CatalogNotBuilt => T("catalog.notBuilt", "Object not built yet");

    public string CatalogOverview => T("catalog.overview", "Overview: what is attached to this object");

    /// <param name="section">The title of the section under the caret.</param>
    public string CatalogSectionCandidates(string section) => F("catalog.sectionCandidates", "Candidates for {0}", section);

    /// <param name="section">The title of the section under the caret.</param>
    public string CatalogLoading(string section) => F("catalog.loading", "Loading candidates for {0}", section);

    public string CatalogBuildFailed => T("catalog.buildFailed",
        "The candidates could not be read. Move the caret out of the section and back to try again. The log has the details.");

    public string CatalogNoCatalog => T("catalog.noCatalog", "There is no catalog for this section");

    public string CatalogSearch => T("catalog.search", "Search (name, key)");

    public string CatalogCategoryAll => T("catalog.category.all", "Category: all");

    public string CatalogCultureAll => T("catalog.culture.all", "Culture: all");

    public string CatalogCultureNone => T("catalog.culture.none", "Culture: none");

    /// <param name="culture">The name of the culture a prefix of the key suggests. Data, not a UI text.</param>
    public string CatalogFactionUncertain(string culture) => F("catalog.faction.uncertain", "{0} (uncertain)", culture);

    public string CatalogFactionAmbiguous => T("catalog.faction.ambiguous", "uncertain, several");

    public string CatalogFactionNone => T("catalog.faction.none", "no culture");

    public string CatalogPresent => T("catalog.present", "already in the block");

    public string CatalogInsert => T("catalog.insert", "Insert");

    public string CatalogSelectedOne => T("catalog.selected.one", "1 selected");

    public string CatalogSelectedMany(int count) => F("catalog.selected.many", "{0} selected", count);

    /// <summary>The catalog cannot read the tables: no game or no schema.</summary>
    public string CatalogReasonEnvironment => T("catalog.reason.environment", "The catalog needs a game and its schema");

    public string CatalogReasonNotBuilt => T("catalog.reason.notBuilt", "The object is not built yet");

    public string CatalogReasonStale => T("catalog.reason.stale", "The object is outdated, refresh it first");

    public string CatalogReasonBuilding => T("catalog.reason.building", "Candidates are being rebuilt");

    public string CatalogReasonNoSection => T("catalog.reason.noSection", "Put the cursor into a section");

    public string CatalogReasonNoCatalog => T("catalog.reason.noCatalog", "This section has no catalog");

    /// <param name="section">The title of the section whose rows the new row would hang on.</param>
    public string CatalogReasonNoParent(string section) => F("catalog.reason.noParent", "Add a row to {0} first", section);

    /// <param name="section">The title of the section whose rows a new row hangs on.</param>
    /// <param name="value">The row the text names there, which that section does not have.</param>
    public string CatalogNoticeUnknownParent(string section, string value) =>
        F("catalog.notice.unknownParent", "There is no row \"{1}\" in {0}. New rows keep this value. Apply is disabled while it is in the text.", section, value);

    public string CatalogRowsOne => T("catalog.rows.one", "1 row");

    public string CatalogRowsMany(int count) => F("catalog.rows.many", "{0} rows", count);

    /// <param name="field">The field at the caret. Data, not a UI text.</param>
    public string CatalogValuesOf(string field) => F("catalog.values", "Values for {0}", field);

    public string CatalogValuesSearch => T("catalog.values.search", "Search (value, name)");

    public string CatalogValuesInsert => T("catalog.values.insert", "Set value");
}
