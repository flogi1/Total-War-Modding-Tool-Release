namespace TotalWarModTool.App;

// Texts of the search window: its entries in the tile bar, the toolbar and the menu "Tools", and the search view itself.
public sealed partial class AppTexts
{
    public string TileSearchLabel => T("tile.search", "Search");

    public string TileSearchTip => T("tile.search.tip", "Search keys and game texts of the workspace");

    public string ToolbarSearchLabel => T("toolbar.search", "Search");

    public string ToolbarSearchGesture => T("toolbar.search.gesture", "Ctrl+Shift+F");

    public string MenuSearch => T("menu.search", "Search");

    public string SearchTitle => T("search.title", "Search");

    public string SearchPlaceholder => T("search.placeholder", "Key or game text");

    public string SearchScopeProject => T("search.scope.project", "Project");

    public string SearchScopeMods => T("search.scope.mods", "Mods");

    public string SearchScopeVanilla => T("search.scope.vanilla", "Vanilla");

    public string SearchScopeTexts => T("search.scope.texts", "Game texts");

    /// <summary>Game texts are on, but no source is: the text group stays empty.</summary>
    public string SearchScopeTextsHint => T("search.scope.textsHint", "Without a source there are no game texts");

    public string SearchGroupObjects => T("search.group.objects", "Objects");

    public string SearchGroupRows => T("search.group.rows", "Rows");

    public string SearchGroupTexts => T("search.group.texts", "Game texts");

    /// <param name="group">The title of the group.</param>
    /// <param name="count">All hits of the group, also those not shown.</param>
    public string SearchHeader(string group, int count) => F("search.header", "{0} ({1})", group, count);

    /// <param name="count">The hits of the group that are not shown.</param>
    public string SearchMore(int count) => F("search.more", "… and {0} more", count);

    public string SearchTooShort => T("search.tooShort", "At least 2 characters");

    public string SearchNone => T("search.none", "No hits");

    public string SearchStale => T("search.stale", "Index outdated, the next search rebuilds it");

    public string SearchNoIndex => T("search.noIndex", "No index, start the search again");

    public string SearchIndexTitle => T("search.indexTitle", "Building the search index");

    public string SearchRebuild => T("search.rebuild", "Rebuild index");

    public string SearchSourceGone => T("search.sourceGone", "The source is gone");

    public string SearchOpenFailed => T("search.openFailed", "The hit could not be opened. Rebuild the index and try again. The log has the details.");

    public string SearchRowNotFound => T("search.rowNotFound", "Row not found");
}
