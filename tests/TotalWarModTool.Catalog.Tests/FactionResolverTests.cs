using TotalWarModTool.Objects;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

public class FactionResolverTests
{
    private static readonly FactionHop[] NoPath = [];
    private static readonly FactionHop[] UnitToFaction = [new(Permissions, "unit", "faction")];
    private static readonly FactionHop[] UnitToSubculture = [new(Permissions, "unit", "faction"), new(Factions, "key", "subculture")];

    private static FactionResolver CreateResolver(GameTableVersions versions, params TableSource[] sources)
    {
        var graph = ReferenceGraph.Build(MiniSchema, versions);
        var store = new TableStore(MiniSchema, graph);
        return new FactionResolver(Profile, MiniSchema, graph, store, Order(sources), CancellationToken.None);
    }

    /// <summary>Empire (two factions) and Skaven (one faction), plus the given permission rows (current version).</summary>
    private static TableSource EmpireAndSkaven(TempDir tmp, params object?[][] permissions) =>
        Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Cultures, 1, [["wh_main_emp", "Empire"], ["wh2_main_skv", "Skaven"]]),
            (Subcultures, 1, [["wh_main_sc_emp_empire", "wh_main_emp"], ["wh2_main_sc_skv_skaven", "wh2_main_skv"]]),
            (Factions, 1,
            [
                ["wh_main_emp_empire", "wh_main_sc_emp_empire"],
                ["wh_main_emp_middenland", "wh_main_sc_emp_empire"],
                ["wh2_main_skv_clan_mors", "wh2_main_sc_skv_skaven"],
            ]),
            (Permissions, 2, permissions)));

    [Fact]
    public void Prefix_tokens_come_from_the_subculture_keys()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Subcultures, 1, [["wh_main_sc_emp_empire", "wh_main_emp"], ["wh2_main_sc_skv_skaven", "wh2_main_skv"], ["odd_key", "wh_main_odd"]])));

        var resolver = CreateResolver(GameTableVersions.Empty, vanilla);

        Assert.Equal(
            new Dictionary<string, string> { ["emp"] = "wh_main_emp", ["skv"] = "wh2_main_skv" },
            resolver.PrefixTokens.ToDictionary(p => p.Key, p => p.Value));
        Assert.Empty(resolver.Problems);
    }

    [Theory]
    [InlineData("wh_main_emp_inf_swordsmen", "wh_main_emp", FactionOrigin.Prefix, new[] { "wh_main_emp" })]
    [InlineData("wh_main_inf_emp", "wh_main_emp", FactionOrigin.Prefix, new[] { "wh_main_emp" })] // token at the end
    [InlineData("wh2_main_def_minor_bastion", "wh2_main_def", FactionOrigin.Prefix, new[] { "wh2_main_def" })] // "nor" inside "minor" does not count
    [InlineData("wh3_dlc29_chs_cav_nur_drones", null, FactionOrigin.Ambiguous, new[] { "wh3_main_nur", "wh_main_chs" })] // two tokens: both cultures listed
    [InlineData("building_upkeep", null, FactionOrigin.None, new string[0])]
    [InlineData("", null, FactionOrigin.None, new string[0])]
    [InlineData("   ", null, FactionOrigin.None, new string[0])]
    public void Prefix_resolves_without_a_path(string key, string? culture, FactionOrigin origin, string[] cultures)
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Subcultures, 1,
            [
                ["wh_main_sc_emp_empire", "wh_main_emp"],
                ["wh2_main_sc_def_dark_elves", "wh2_main_def"],
                ["wh_dlc08_sc_nor_norsca", "wh_dlc08_nor"],
                ["wh_main_sc_chs_chaos", "wh_main_chs"],
                ["wh3_main_sc_nur_nurgle", "wh3_main_nur"],
            ])));

        var resolver = CreateResolver(GameTableVersions.Empty, vanilla);

        var assignment = resolver.Resolve(key, NoPath);

        Assert.Equal(new FactionAssignment(culture, origin, cultures), assignment);
        Assert.Equal(cultures, assignment.CultureKeys);
    }

    [Fact]
    public void A_chain_wins_over_the_prefix()
    {
        using var tmp = new TempDir();
        var vanilla = EmpireAndSkaven(tmp,
            ["mod_unit_x", "wh_main_emp_empire"],
            ["wh2_main_skv_inf_x", "wh_main_emp_empire"]);

        var resolver = CreateResolver(GameTableVersions.Empty, vanilla);

        // No prefix token at all: the chain gives the culture.
        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Chain, ["wh_main_emp"]), resolver.Resolve("mod_unit_x", UnitToFaction));
        // The prefix says Skaven, the chain says Empire: the chain wins.
        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Chain, ["wh_main_emp"]), resolver.Resolve("wh2_main_skv_inf_x", UnitToFaction));
        // Two hops ending in the subculture table.
        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Chain, ["wh_main_emp"]), resolver.Resolve("mod_unit_x", UnitToSubculture));
        Assert.Empty(resolver.Problems);
    }

    [Fact]
    public void A_chain_with_two_cultures_is_ambiguous_with_the_most_frequent_culture()
    {
        using var tmp = new TempDir();
        var vanilla = EmpireAndSkaven(tmp,
            ["mod_unit_x", "wh_main_emp_empire"],
            ["mod_unit_x", "wh_main_emp_middenland"],
            ["mod_unit_x", "wh2_main_skv_clan_mors"],
            ["mod_unit_tie", "wh_main_emp_empire"],
            ["mod_unit_tie", "wh2_main_skv_clan_mors"]);

        var resolver = CreateResolver(GameTableVersions.Empty, vanilla);

        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Ambiguous, ["wh2_main_skv", "wh_main_emp"]), resolver.Resolve("mod_unit_x", UnitToFaction));
        // A tie goes to the ordinal-smallest culture key ('2' sorts before '_').
        Assert.Equal(new FactionAssignment("wh2_main_skv", FactionOrigin.Ambiguous, ["wh2_main_skv", "wh_main_emp"]), resolver.Resolve("mod_unit_tie", UnitToFaction));
        // Every culture the chain found, once each, ordinal ascending; the two Empire factions count as one culture.
        Assert.Equal(["wh2_main_skv", "wh_main_emp"], resolver.Resolve("mod_unit_x", UnitToFaction).CultureKeys);
    }

    [Fact]
    public void One_resolver_asks_the_store_once_per_table()
    {
        using var tmp = new TempDir();
        var vanilla = EmpireAndSkaven(tmp,
            ["mod_unit_x", "wh_main_emp_empire"],
            ["mod_unit_y", "wh2_main_skv_clan_mors"]);
        var resolver = CreateResolver(GameTableVersions.Empty, vanilla);
        var empire = new FactionAssignment("wh_main_emp", FactionOrigin.Chain, ["wh_main_emp"]);
        var skaven = new FactionAssignment("wh2_main_skv", FactionOrigin.Chain, ["wh2_main_skv"]);
        Assert.Equal(empire, resolver.Resolve("mod_unit_x", UnitToFaction));
        Assert.Equal(skaven, resolver.Resolve("mod_unit_y", UnitToSubculture));

        // The pack loses its permission rows on disk. A store asked again would rebuild the table without them; the resolver keeps
        // the merged tables it loaded first, so every later candidate resolves against the same snapshot.
        EmpireAndSkaven(tmp);
        for (var round = 0; round < 3; round++)
        {
            Assert.Equal(empire, resolver.Resolve("mod_unit_x", UnitToFaction));
            Assert.Equal(skaven, resolver.Resolve("mod_unit_y", UnitToFaction));
            Assert.Equal(empire, resolver.Resolve("mod_unit_x", UnitToSubculture));
            Assert.Equal(skaven, resolver.Resolve("mod_unit_y", UnitToSubculture));
        }

        Assert.Empty(resolver.Problems);
    }

    [Fact]
    public void A_chain_without_hit_falls_back_to_the_prefix()
    {
        using var tmp = new TempDir();
        var vanilla = EmpireAndSkaven(tmp,
            ["wh2_main_skv_inf_y", "missing_faction"]);

        var resolver = CreateResolver(GameTableVersions.Empty, vanilla);

        // No permission row.
        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Prefix, ["wh_main_emp"]), resolver.Resolve("wh_main_emp_inf_x", UnitToFaction));
        Assert.Equal(FactionAssignment.Unknown, resolver.Resolve("mod_unit_y", UnitToFaction));
        // A permission on a faction that does not exist maps to no culture.
        Assert.Equal(new FactionAssignment("wh2_main_skv", FactionOrigin.Prefix, ["wh2_main_skv"]), resolver.Resolve("wh2_main_skv_inf_y", UnitToFaction));
        Assert.Empty(resolver.Problems);
    }

    [Fact]
    public void A_hop_whose_column_the_file_lacks_gives_no_hit()
    {
        using var tmp = new TempDir();
        var vanilla = EmpireAndSkaven(tmp);
        var mod = Mod(WritePack(tmp.File("older_mod.pack"),
            (Permissions, 1, [["wh_main_emp_mod_unit"], ["mod_unit_z"]])));

        // The game uses v2: the store remaps the v1 rows and fills the missing faction column with an empty text, which is no hit.
        var current = CreateResolver(GameTableVersions.Empty, vanilla, mod);
        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Prefix, ["wh_main_emp"]), current.Resolve("wh_main_emp_mod_unit", UnitToFaction));
        Assert.Equal(FactionAssignment.Unknown, current.Resolve("mod_unit_z", UnitToFaction));
        Assert.Empty(current.Problems);

        // The game itself uses v1: the merged table has no faction column at all. The first hop of a two-hop path finds nothing
        // (the last hop is still valid, so this is no declaration problem).
        var older = CreateResolver(new GameTableVersions(new Dictionary<string, int> { [Permissions] = 1 }), vanilla, mod);
        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Prefix, ["wh_main_emp"]), older.Resolve("wh_main_emp_mod_unit", UnitToSubculture));
        Assert.Equal(FactionAssignment.Unknown, older.Resolve("mod_unit_z", UnitToSubculture));
        Assert.Empty(older.Problems);
    }

    [Fact]
    public void Normalize_maps_faction_subculture_and_culture()
    {
        using var tmp = new TempDir();
        var resolver = CreateResolver(GameTableVersions.Empty, EmpireAndSkaven(tmp));

        Assert.Equal("wh_main_emp", resolver.NormalizeToCulture(Factions, "wh_main_emp_middenland"));
        Assert.Equal("wh2_main_skv", resolver.NormalizeToCulture("FACTIONS_TABLES", "wh2_main_skv_clan_mors"));
        Assert.Equal("wh_main_emp", resolver.NormalizeToCulture(Subcultures, "wh_main_sc_emp_empire"));
        Assert.Equal("wh_main_emp", resolver.NormalizeToCulture(Cultures, "wh_main_emp"));
        Assert.Null(resolver.NormalizeToCulture(Units, "wh_main_emp_inf_swordsmen"));
        Assert.Null(resolver.NormalizeToCulture(Factions, "missing_faction"));
        Assert.Null(resolver.NormalizeToCulture(Subcultures, "missing_subculture"));
    }

    [Fact]
    public void A_path_whose_last_take_is_no_faction_table_is_a_problem()
    {
        using var tmp = new TempDir();
        var vanilla = EmpireAndSkaven(tmp, ["wh_main_emp_empire", "wh2_main_skv_clan_mors"]);
        FactionHop[] path = [new(Permissions, "faction", "unit")];

        var resolver = CreateResolver(GameTableVersions.Empty, vanilla);

        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Prefix, ["wh_main_emp"]), resolver.Resolve("wh_main_emp_empire", path));
        Assert.Equal(FactionAssignment.Unknown, resolver.Resolve("mod_unit_x", path));
        var problem = Assert.Single(resolver.Problems);
        Assert.Equal(
            "factionPath ends in 'units_custom_battle_permissions_tables.unit', which does not reference a faction, subculture or culture table.",
            problem);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_path_with_a_table_the_schema_does_not_know_is_one_problem(int unknownHop)
    {
        using var tmp = new TempDir();
        var vanilla = EmpireAndSkaven(tmp, ["mod_unit_x", "wh_main_emp_empire"]);
        FactionHop[] path = unknownHop == 0
            ? [new("missing_tables", "unit", "faction"), new(Factions, "key", "subculture")]
            : [new(Permissions, "unit", "faction"), new("missing_tables", "key", "subculture")];

        var resolver = CreateResolver(GameTableVersions.Empty, vanilla);

        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Prefix, ["wh_main_emp"]), resolver.Resolve("wh_main_emp_unit", path));
        Assert.Equal(FactionAssignment.Unknown, resolver.Resolve("mod_unit_x", path));
        Assert.Equal(["factionPath names table 'missing_tables', which has no definition in the schema."], resolver.Problems);
    }

    [Fact]
    public void Last_hop_target_table_resolves_the_schema_reference()
    {
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);

        Assert.Equal(Factions, FactionResolver.LastHopTargetTable(UnitToFaction, MiniSchema, graph));
        Assert.Equal(Subcultures, FactionResolver.LastHopTargetTable(UnitToSubculture, MiniSchema, graph));
        Assert.Equal(Units, FactionResolver.LastHopTargetTable([new(Permissions, "faction", "unit")], MiniSchema, graph));
        Assert.Null(FactionResolver.LastHopTargetTable(NoPath, MiniSchema, graph));
        Assert.Null(FactionResolver.LastHopTargetTable([new(Cultures, "key", "name")], MiniSchema, graph)); // no reference
        Assert.Null(FactionResolver.LastHopTargetTable([new(Permissions, "unit", "missing")], MiniSchema, graph)); // unknown field
        Assert.Null(FactionResolver.LastHopTargetTable([new("missing_tables", "a", "b")], MiniSchema, graph)); // unknown table
    }
}
