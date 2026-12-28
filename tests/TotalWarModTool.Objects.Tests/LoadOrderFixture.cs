using TotalWarModTool.GameProfiles;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.Objects.Tests;

/// <summary>Fake game folder and catalog for the load order tests.</summary>
internal static class LoadOrderFixture
{
    public static GameProfile Profile() => new(
        "wh3", "WH3", 1, "Total War WARHAMMER III", "data", "PFH5", "schema_wh3.ron", ["boot", "release", "patch"], null,
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["DE"] = "local_ge.pack" }, "local_en.pack");

    public static PackSource Vanilla(string path) =>
        new(path, Path.GetFileName(path), PackOrigin.Vanilla, null, null, null, PackProblem.None, null);

    public static PackCatalogResult Catalog(params PackSource[] packs) => new(packs, false, []);

    public static string Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return path;
    }

    /// <summary>Builds the fake game folder with the given vanilla packs and returns its path.</summary>
    public static string Game(TempDir tmp, params string[] vanillaPacks)
    {
        var game = Path.Combine(tmp.Path, "game");
        Directory.CreateDirectory(Path.Combine(game, "data"));
        foreach (var pack in vanillaPacks)
        {
            Touch(Path.Combine(game, "data", pack));
        }

        return game;
    }

    public static void WriteUsedMods(string game, string text) => File.WriteAllText(Path.Combine(game, "used_mods.txt"), text);

    public static PackCatalogResult VanillaCatalog(string game) =>
        Catalog(Vanilla(Path.Combine(game, "data", "data.pack")), Vanilla(Path.Combine(game, "data", "local_en.pack")));
}
