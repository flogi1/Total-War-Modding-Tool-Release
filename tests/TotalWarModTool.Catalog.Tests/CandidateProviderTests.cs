using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Operations;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

public class CandidateProviderTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // The rules of spec 5.2, with the table names as the real category file spells them (with "_tables").
    private static readonly CandidateRule UnitCandidates =
        new("unit", new TextRef(LandUnits, "onscreen_name"), "land_unit", "caste", null, [new FactionHop(Permissions, "unit", "faction")]);

    private static readonly CandidateRule EffectCandidates = new("effect", new TextRef(Effects, "description"), null, null, "_effect_", []);

    private static readonly CategoryDefinition Building = new(Levels, "objects.category.building",
    [
        new SectionRule(UnitsAllowed, null, "objects.section.units", SectionMode.Sentence, "allows {unit}", false, true, UnitCandidates),
        new SectionRule(EffectsJunction, null, "objects.section.effects", SectionMode.List, null, false, false, EffectCandidates),
    ], []);

    private static readonly SectionKey UnitsSection = new(UnitsAllowed, null);
    private static readonly SectionKey EffectsSection = new(EffectsJunction, null);

    private static CandidateProvider NewProvider() => NewProvider(ProfileWithNames);

    private static CandidateProvider NewProvider(FactionProfile? factions)
    {
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        return new CandidateProvider(MiniSchema, graph, new TableStore(MiniSchema, graph), new LocStore(), factions);
    }

    private static (string Table, int Version, object?[][] Rows)[] WithFactions(params (string Table, int Version, object?[][] Rows)[] tables) =>
        [.. EmpireAndSkavenTables(), .. tables];

    [Fact]
    public void Candidates_come_from_the_target_table_with_name_source_category_and_faction()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [
                Loc("land_units_onscreen_name_wh_main_emp_swordsmen", "Swordsmen"),
                Loc("land_units_onscreen_name_wh2_main_skv_clanrats", "Clanrats"),
                // Keyed by the unit instead of the land unit: never asked, because nameText goes through land_unit.
                Loc("land_units_onscreen_name_mod_cav_knights", "Wrong"),
            ],
            WithFactions(
                (Units, 1,
                [
                    ["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"],
                    ["wh2_main_skv_inf_clanrats", "wh2_main_skv_clanrats", "infantry"],
                ]),
                (Permissions, 2, [["mod_cav_knights", "wh_main_emp_empire"]]))));
        var mod = Mod(WritePack(tmp.File("mod.pack"),
            [Loc("land_units_onscreen_name_mod_lu_knights", "Knights")],
            (Units, 1, [["mod_cav_knights", "mod_lu_knights", "cavalry"]])));
        var progress = new FakeProgress();

        var set = NewProvider().Get(Building, UnitsSection, null, OrderWithLoc(vanilla, vanilla, mod), progress, None);

        Assert.Equal(Units, set.TargetTable);
        Assert.Empty(set.Problems);
        Assert.NotEmpty(set.Signature);
        Assert.Equal(
            [
                new Candidate("wh_main_emp_inf_swordsmen", "Swordsmen", SourceKind.Vanilla, "vanilla.pack", "infantry",
                    new FactionAssignment("wh_main_emp", FactionOrigin.Prefix, ["wh_main_emp"])),
                new Candidate("wh2_main_skv_inf_clanrats", "Clanrats", SourceKind.Vanilla, "vanilla.pack", "infantry",
                    new FactionAssignment("wh2_main_skv", FactionOrigin.Prefix, ["wh2_main_skv"])),
                new Candidate("mod_cav_knights", "Knights", SourceKind.Mod, "mod.pack", "cavalry",
                    new FactionAssignment("wh_main_emp", FactionOrigin.Chain, ["wh_main_emp"])),
            ],
            set.Candidates);
        Assert.Equal(new OperationProgress(3, 3, Units), progress.Reports[^1]);
    }

    [Fact]
    public void A_mod_override_of_a_vanilla_row_is_one_candidate_with_the_mod_source()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]])));
        var mod = Mod(WritePack(tmp.File("mod.pack"),
            (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "elite"]])));

        var set = NewProvider().Get(Building, UnitsSection, null, OrderWithLoc(vanilla, vanilla, mod), null, None);

        var candidate = Assert.Single(set.Candidates);
        Assert.Equal("wh_main_emp_inf_swordsmen", candidate.Key);
        Assert.Equal(SourceKind.Mod, candidate.Source);
        Assert.Equal("mod.pack", candidate.PackName);
        Assert.Equal("elite", candidate.Category);
        Assert.Null(candidate.Name);
    }

    [Fact]
    public void A_marker_category_is_the_word_after_the_marker_or_empty()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [Loc("effects_description_wh_main_effect_economy_x", "More money")],
            (Effects, 1, [["wh_main_effect_economy_x"], ["wh_main_effect_"], ["building_upkeep"]])));

        var set = NewProvider().Get(Building, EffectsSection, null, OrderWithLoc(vanilla, vanilla), null, None);

        Assert.Equal(Effects, set.TargetTable);
        Assert.Equal(
            [("wh_main_effect_economy_x", "More money", "economy"), ("wh_main_effect_", null, ""), ("building_upkeep", null, "")],
            set.Candidates.Select(c => (c.Key, c.Name, c.Category)));
        Assert.Equal(["economy"], set.Categories);
        Assert.Empty(set.Problems);
    }

    [Fact]
    public void Present_holds_the_keys_the_view_already_has()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Levels, 1, [["wh_main_emp_barracks_1"], ["wh_main_emp_barracks_2"]]),
            (Units, 1,
            [
                ["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"],
                ["wh2_main_skv_inf_clanrats", "wh2_main_skv_clanrats", "infantry"],
            ]),
            (UnitsAllowed, 1,
            [
                ["1", "wh_main_emp_barracks_1", "wh_main_emp_inf_swordsmen"],
                ["2", "wh_main_emp_barracks_2", "wh2_main_skv_inf_clanrats"],
            ]),
            (Effects, 1, [["wh_main_effect_economy_x"], ["building_upkeep"]]),
            (EffectsJunction, 1, [["wh_main_emp_barracks_1", "wh_main_effect_economy_x", "5"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        var view = new ObjectBuilder(graph, new TableStore(MiniSchema, graph), new LocStore())
            .Build(new ObjectId(Levels, ["wh_main_emp_barracks_1"]), order, null, None);
        var provider = NewProvider();

        Assert.Equal(["wh_main_emp_inf_swordsmen"], provider.Get(Building, UnitsSection, view, order, null, None).Present);
        // The field that points at the root, as the view names the section.
        Assert.Equal(["wh_main_emp_inf_swordsmen"], provider.Get(Building, new SectionKey(UnitsAllowed, "building"), view, order, null, None).Present);
        Assert.Empty(provider.Get(Building, new SectionKey(UnitsAllowed, "other"), view, order, null, None).Present);
        Assert.Equal(["wh_main_effect_economy_x"], provider.Get(Building, EffectsSection, view, order, null, None).Present);
        Assert.Empty(provider.Get(Building, UnitsSection, null, order, null, None).Present);
    }

    [Fact]
    public void A_section_without_candidates_rule_gives_a_problem_and_no_rows()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        var plain = new CategoryDefinition(Levels, "objects.category.building",
            [new SectionRule(UnitsAllowed, null, "objects.section.units", SectionMode.List, null, false)], []);
        var provider = NewProvider();

        var set = provider.Get(plain, UnitsSection, null, order, null, None);

        Assert.Empty(set.Candidates);
        Assert.Empty(set.Categories);
        Assert.Empty(set.Cultures);
        Assert.Empty(set.Present);
        Assert.Equal(["section has no candidates"], set.Problems);

        var unknown = provider.Get(Building, new SectionKey("missing_tables", "x"), null, order, null, None);
        Assert.Empty(unknown.Candidates);
        Assert.Equal(["no rule for section missing_tables.x"], unknown.Problems);
        Assert.Equal(["no rule for section missing_tables"], provider.Get(Building, new SectionKey("missing_tables", null), null, order, null, None).Problems);
    }

    [Fact]
    public void A_field_without_reference_is_a_problem()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Effects, 1, [["wh_main_effect_economy_x"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        var provider = NewProvider();

        foreach (var field in new[] { "value", "missing" })
        {
            var category = new CategoryDefinition(Levels, "objects.category.building",
                [new SectionRule(EffectsJunction, null, null, SectionMode.List, null, false, false, new CandidateRule(field, null, null, null, null, []))], []);

            var set = provider.Get(category, EffectsSection, null, order, null, None);

            Assert.Empty(set.Candidates);
            Assert.Equal([$"field '{field}' of building_effects_junction_tables has no reference"], set.Problems);
        }
    }

    [Fact]
    public void Categories_and_cultures_are_distinct_and_sorted()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [Loc("cultures_name_wh_main_emp", "Empire")],
            WithFactions((Units, 1,
            [
                ["wh_main_emp_inf_a", "a", "melee"],
                ["wh2_main_skv_inf_b", "b", "cavalry"],
                ["wh_main_emp_cav_c", "c", "melee"],
                ["generic_unit_d", "d", ""],
            ]))));

        var set = NewProvider().Get(Building, UnitsSection, null, OrderWithLoc(vanilla, vanilla), null, None);

        Assert.Equal(["cavalry", "melee"], set.Categories);
        // Skaven has no loc text: its name is the key. '2' sorts before '_'.
        Assert.Equal([("wh2_main_skv", "wh2_main_skv"), ("wh_main_emp", "Empire")], set.Cultures);
        Assert.Equal(FactionAssignment.Unknown, set.Candidates.Single(c => c.Key == "generic_unit_d").Faction);
    }

    [Fact]
    public void Cultures_hold_every_culture_of_an_ambiguous_candidate()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            WithFactions(
                (Units, 1, [["mod_unit_x", "x", "infantry"]]),
                (Permissions, 2, [["mod_unit_x", "wh_main_emp_empire"], ["mod_unit_x", "wh_main_emp_middenland"], ["mod_unit_x", "wh2_main_skv_clan_mors"]]))));

        var set = NewProvider().Get(Building, UnitsSection, null, OrderWithLoc(vanilla, vanilla), null, None);

        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Ambiguous, ["wh2_main_skv", "wh_main_emp"]), Assert.Single(set.Candidates).Faction);
        // Skaven is no primary culture of any candidate, yet the culture filter must offer it.
        Assert.Equal(["wh2_main_skv", "wh_main_emp"], set.Cultures.Select(c => c.Key));
    }

    [Fact]
    public void The_second_call_with_the_same_signature_is_served_from_the_cache()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Levels, 1, [["wh_main_emp_barracks_1"]]),
            (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]]),
            (UnitsAllowed, 1, [["1", "wh_main_emp_barracks_1", "wh_main_emp_inf_swordsmen"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        var view = new ObjectBuilder(graph, new TableStore(MiniSchema, graph), new LocStore())
            .Build(new ObjectId(Levels, ["wh_main_emp_barracks_1"]), order, null, None);
        var provider = NewProvider();

        var first = provider.Get(Building, UnitsSection, view, order, null, None);
        // Same section in other casing, and no view: served from the cache, Present set anew.
        var second = provider.Get(Building, new SectionKey(UnitsAllowed.ToUpperInvariant(), null), null, order, null, None);

        Assert.Same(first.Candidates, second.Candidates);
        Assert.Equal(first.Signature, second.Signature);
        Assert.Equal(["wh_main_emp_inf_swordsmen"], first.Present);
        Assert.Empty(second.Present);

        provider.Clear();
        var third = provider.Get(Building, UnitsSection, view, order, null, None);

        Assert.NotSame(first.Candidates, third.Candidates);
        Assert.Equal(first.Candidates, third.Candidates);
        Assert.Equal(["wh_main_emp_inf_swordsmen"], third.Present);
    }

    [Fact]
    public void A_changed_target_table_rebuilds()
    {
        using var tmp = new TempDir();
        var path = tmp.File("vanilla.pack");
        var vanilla = Vanilla(WritePack(path, (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        var provider = NewProvider();
        var first = provider.Get(Building, UnitsSection, null, order, null, None);

        WritePack(path, (Units, 1,
        [
            ["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"],
            ["wh_main_emp_inf_spearmen", "wh_main_emp_spearmen", "infantry"],
        ]));
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));
        var second = provider.Get(Building, UnitsSection, null, order, null, None);

        Assert.NotEqual(first.Signature, second.Signature);
        Assert.Equal(["wh_main_emp_inf_swordsmen", "wh_main_emp_inf_spearmen"], second.Candidates.Select(c => c.Key));
    }

    [Fact]
    public void A_changed_faction_table_of_the_profile_rebuilds()
    {
        using var tmp = new TempDir();
        var units = Vanilla(WritePack(tmp.File("units.pack"), (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]])));
        var factionsPath = tmp.File("factions.pack");
        var factions = Vanilla(WritePack(factionsPath, (Subcultures, 1, [["wh_main_sc_emp_empire", "wh_main_emp"]])));
        var order = OrderWithLoc(units, units, factions);
        var provider = NewProvider();
        var first = provider.Get(Building, UnitsSection, null, order, null, None);

        // Only the subculture table changes: the prefix token now maps to another culture.
        WritePack(factionsPath, (Subcultures, 1, [["wh_main_sc_emp_empire", "wh_main_emp_reikland"]]));
        File.SetLastWriteTimeUtc(factionsPath, File.GetLastWriteTimeUtc(factionsPath).AddMinutes(1));
        var second = provider.Get(Building, UnitsSection, null, order, null, None);

        Assert.Equal(new FactionAssignment("wh_main_emp", FactionOrigin.Prefix, ["wh_main_emp"]), Assert.Single(first.Candidates).Faction);
        Assert.NotEqual(first.Signature, second.Signature);
        Assert.Equal(new FactionAssignment("wh_main_emp_reikland", FactionOrigin.Prefix, ["wh_main_emp_reikland"]), Assert.Single(second.Candidates).Faction);
    }

    [Fact]
    public void Cancellation_throws_operation_canceled()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]])));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => NewProvider().Get(Building, UnitsSection, null, OrderWithLoc(vanilla, vanilla), null, cts.Token));
    }

    [Fact]
    public void Without_a_factions_profile_every_candidate_is_unknown_and_cultures_are_empty()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            WithFactions(
                (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"], ["mod_cav_knights", "mod_lu_knights", "cavalry"]]),
                (Permissions, 2, [["mod_cav_knights", "wh_main_emp_empire"]]))));

        var set = NewProvider(null).Get(Building, UnitsSection, null, OrderWithLoc(vanilla, vanilla), null, None);

        Assert.Equal(2, set.Candidates.Count);
        Assert.All(set.Candidates, c => Assert.Equal(FactionAssignment.Unknown, c.Faction));
        Assert.Empty(set.Cultures);
        Assert.Empty(set.Problems);
    }

    [Fact]
    public void Short_table_names_in_the_rule_or_the_section_resolve_like_the_block_does()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        // A rule may name its table without "_tables" (the block text matches it, BlockTextTests pins that).
        var shortRule = new CategoryDefinition(Levels, "objects.category.building",
            [new SectionRule("building_units_allowed", null, null, SectionMode.Sentence, "allows {unit}", false, true, UnitCandidates)], []);

        var byShortRule = NewProvider().Get(shortRule, UnitsSection, null, order, null, None);
        var byShortSection = NewProvider().Get(Building, new SectionKey("building_units_allowed", null), null, order, null, None);

        foreach (var set in new[] { byShortRule, byShortSection })
        {
            Assert.Empty(set.Problems);
            Assert.Equal(Units, set.TargetTable);
            Assert.Equal(["wh_main_emp_inf_swordsmen"], set.Candidates.Select(c => c.Key));
        }
    }

    [Fact]
    public void The_shipped_upgrade_sections_offer_levels_for_from_and_nothing_for_to()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (Levels, 1, [["b0"], ["b1"], ["b2"]]),
            (Upgrades, 1, [["b1", "b2"], ["b0", "b1"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        var categories = CategoryDefinitions.LoadAll(Path.Combine(RepoRoot.Find(), "profiles", "warhammer_3", "objects"));
        Assert.Empty(categories.Problems);
        var shipped = categories.ByRootTable[Levels];
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        var view = new ObjectBuilder(graph, new TableStore(MiniSchema, graph), new LocStore()).Build(new ObjectId(Levels, ["b1"]), order, null, None);
        var provider = NewProvider(null);

        var upgradesTo = provider.Get(shipped, new SectionKey(Upgrades, "from"), view, order, null, None);
        var upgradesFrom = provider.Get(shipped, new SectionKey(Upgrades, "to"), view, order, null, None);

        Assert.Empty(upgradesTo.Problems);
        Assert.Equal(Levels, upgradesTo.TargetTable);
        Assert.Equal(["b0", "b1", "b2"], upgradesTo.Candidates.Select(c => c.Key));
        // b1 upgrades to b2; b0 upgrades to b1 is the other direction and does not count.
        Assert.Equal(["b2"], upgradesTo.Present);
        Assert.Equal(["section has no candidates"], upgradesFrom.Problems);
        Assert.Empty(upgradesFrom.Candidates);
    }

    [Fact]
    public void Sections_that_the_same_rule_matches_share_one_cache_entry()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        var provider = NewProvider();

        var withoutField = provider.Get(Building, UnitsSection, null, order, null, None);
        var withField = provider.Get(Building, new SectionKey(UnitsAllowed, "building"), null, order, null, None);

        Assert.Same(withoutField.Candidates, withField.Candidates);
    }

    [Fact]
    public void The_candidate_key_is_the_column_the_field_references()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (SetItems, 1, [["s1", "i1"], ["s1", "i2"]])));
        var order = OrderWithLoc(vanilla, vanilla);

        CandidateSet Pick(string field) => NewProvider(null).Get(
            new CategoryDefinition(Levels, "objects.category.building",
                [new SectionRule(ItemPicks, null, null, SectionMode.List, null, false, false, new CandidateRule(field, null, null, null, null, []))], []),
            new SectionKey(ItemPicks, null), null, order, null, None);

        Assert.Equal(["i1", "i2"], Pick("item").Candidates.Select(c => c.Key));
        // A column the target table does not have: the first key field, as before.
        Assert.Equal(["s1", "s1"], Pick("odd").Candidates.Select(c => c.Key));
    }

    [Fact]
    public void A_name_via_or_category_field_the_target_lacks_is_a_problem_and_keeps_the_candidates()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Units, 1, [["wh_main_emp_inf_swordsmen", "wh_main_emp_swordsmen", "infantry"]])));
        var rule = new CandidateRule("unit", new TextRef(LandUnits, "onscreen_name"), "missing_via", "missing_caste", null, []);
        var category = new CategoryDefinition(Levels, "objects.category.building",
            [new SectionRule(UnitsAllowed, null, null, SectionMode.List, null, false, false, rule)], []);

        var set = NewProvider(null).Get(category, UnitsSection, null, OrderWithLoc(vanilla, vanilla), null, None);

        Assert.Equal(
            ["nameText via 'missing_via' is not a field of main_units_tables", "categoryField 'missing_caste' is not a field of main_units_tables"],
            set.Problems);
        var candidate = Assert.Single(set.Candidates);
        Assert.Null(candidate.Name);
        Assert.Equal("", candidate.Category);
    }

    [Theory]
    [InlineData("ghost", "ghosts")]
    [InlineData("note", Notes)]
    public void A_target_without_definition_or_key_field_is_a_problem(string field, string target)
    {
        var category = new CategoryDefinition(Levels, "objects.category.building",
            [new SectionRule(ItemPicks, null, null, SectionMode.List, null, false, false, new CandidateRule(field, null, null, null, null, []))], []);

        var set = NewProvider(null).Get(category, new SectionKey(ItemPicks, null), null, Order(), null, None);

        Assert.Empty(set.Candidates);
        Assert.Equal([$"target table {target} has no definition or no key field"], set.Problems);
    }

    private sealed class FakeProgress : IProgress<OperationProgress>
    {
        public List<OperationProgress> Reports { get; } = [];

        public void Report(OperationProgress value) => Reports.Add(value);
    }
}
