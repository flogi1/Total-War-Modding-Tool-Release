namespace TotalWarModTool.Settings;

/// <summary>Ids of the tiles in the tile bar. Stored in settings.json, so never rename them.</summary>
public static class TileIds
{
    public const string NewBuilding = "newBuilding";
    public const string NewTrait = "newTrait";
    public const string StartGame = "startGame";
    public const string Playsets = "playsets";
    public const string Catalog = "catalog";
    public const string Search = "search";
    public const string CrashReport = "crashReport";
    public const string ProjectCheck = "projectCheck";
}

/// <summary>
/// One tile. <paramref name="HasMenu"/> makes a click open a submenu instead of running a command. Every tile is visible until the user
/// hides it (<see cref="GlobalSettings.SetTileVisible"/>); a tile that should start hidden would need a flag here and a reader in the settings.
/// </summary>
public sealed record TileItem(string Id, bool HasMenu);

/// <summary>All tiles in their default order.</summary>
public static class TileCatalog
{
    public static IReadOnlyList<TileItem> All { get; } = new[]
    {
        new TileItem(TileIds.NewBuilding, false),
        new TileItem(TileIds.NewTrait, false),
        new TileItem(TileIds.StartGame, false),
        new TileItem(TileIds.Playsets, false),
        new TileItem(TileIds.Catalog, false),
        new TileItem(TileIds.Search, false),
        new TileItem(TileIds.CrashReport, false),
        new TileItem(TileIds.ProjectCheck, false),
    };

    public static IReadOnlyList<string> DefaultOrder { get; } = All.Select(t => t.Id).ToList();

    private static readonly Dictionary<string, TileItem> ById = All.ToDictionary(t => t.Id, StringComparer.Ordinal);

    public static bool IsKnown(string id) => ById.ContainsKey(id);

    public static TileItem? Find(string id) => ById.GetValueOrDefault(id);
}
