using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

public class SuggestionSourceTests
{
    private const int KeyField = 0;
    private const int UnitField = 1;
    private const int ScopeField = 2;
    private const int NoteField = 3;
    private const int FlagField = 4;
    private const int CountField = 5;
    private const int GhostField = 3; // item_picks.ghost references the table "ghosts", which the schema lacks.

    private static readonly CancellationToken None = CancellationToken.None;

    private static SuggestionSource NewSource()
    {
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        return new SuggestionSource(MiniSchema, graph, new TableStore(MiniSchema, graph), new LocStore());
    }

    private static object?[] NoteRow(string key, string scope, string note) => [key, "", scope, note, false, 0];

    [Fact]
    public void A_reference_field_lists_the_target_keys_with_display_names_and_sources()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [Loc("main_units_onscreen_name_unit_a", "Swordsmen")],
            (Units, 1, [["unit_a", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"], ["", "lu_empty", "infantry"]])));
        var mod = Mod(WritePack(tmp.File("mod.pack"), (Units, 1, [["unit_c", "lu_c", "cavalry"]])));

        var suggestions = NewSource().For(UnitNotes, UnitField, OrderWithLoc(vanilla, vanilla, mod), None);

        Assert.Equal(SuggestionKind.Reference, suggestions.Kind);
        Assert.Equal(
            [
                new Suggestion("unit_a", "Swordsmen", SourceKind.Vanilla, "vanilla.pack"),
                new Suggestion("unit_b", null, SourceKind.Vanilla, "vanilla.pack"),
                new Suggestion("unit_c", null, SourceKind.Mod, "mod.pack"),
            ],
            suggestions.Items);
    }

    [Fact]
    public void A_reference_to_a_table_without_rows_is_reference_with_an_empty_list()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, [NoteRow("n1", "region", "a")])));

        var suggestions = NewSource().For(UnitNotes, UnitField, Order(vanilla), None);

        Assert.Equal(SuggestionKind.Reference, suggestions.Kind);
        Assert.Empty(suggestions.Items);
    }

    [Fact]
    public void A_reference_to_an_unknown_table_is_none()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (ItemPicks, 1, [["pick_a", "item_1", "x", "ghost_1", "note_1"]])));

        var suggestions = NewSource().For(ItemPicks, GhostField, Order(vanilla), None);

        Assert.Same(Suggestions.None, suggestions);
    }

    [Fact]
    public void A_text_field_with_few_values_lists_them_by_frequency_then_ordinal()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (UnitNotes, 1,
            [
                NoteRow("n1", "region", "a"), NoteRow("n2", "faction", "b"), NoteRow("n3", "province", "c"), NoteRow("n4", "region", "d"),
                NoteRow("n5", "", "e"), NoteRow("n6", "province", "f"),
            ])));

        var suggestions = NewSource().For(UnitNotes, ScopeField, Order(vanilla), None);

        Assert.Equal(SuggestionKind.Values, suggestions.Kind);
        Assert.Equal(
            [new Suggestion("province", "2", null), new Suggestion("region", "2", null), new Suggestion("faction", "1", null)],
            suggestions.Items);
    }

    [Theory]
    [InlineData(SuggestionSource.MaxDistinctValues, SuggestionKind.Values)]
    [InlineData(SuggestionSource.MaxDistinctValues + 1, SuggestionKind.None)]
    public void A_text_field_with_more_than_fifty_values_is_none(int distinct, SuggestionKind expected)
    {
        using var tmp = new TempDir();
        var rows = Enumerable.Range(0, distinct).Select(i => NoteRow($"n{i}", "region", $"note_{i:000}")).ToArray();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, rows)));

        var suggestions = NewSource().For(UnitNotes, NoteField, Order(vanilla), None);

        Assert.Equal(expected, suggestions.Kind);
        Assert.Equal(expected == SuggestionKind.Values ? distinct : 0, suggestions.Items.Count);
    }

    [Fact]
    public void A_bool_field_offers_true_and_false()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, [NoteRow("n1", "region", "a")])));

        var suggestions = NewSource().For(UnitNotes, FlagField, Order(vanilla), None);

        Assert.Equal(SuggestionKind.Bool, suggestions.Kind);
        Assert.Equal([new Suggestion("true", null, null), new Suggestion("false", null, null)], suggestions.Items);
    }

    [Fact]
    public void A_key_field_and_a_number_field_give_none()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, [NoteRow("n1", "region", "a"), NoteRow("n2", "region", "b")])));
        var order = Order(vanilla);
        var source = NewSource();

        Assert.Same(Suggestions.None, source.For(UnitNotes, KeyField, order, None));
        Assert.Same(Suggestions.None, source.For(UnitNotes, CountField, order, None));
        Assert.Same(Suggestions.None, source.For(UnitNotes, CountField + 1, order, None));
        Assert.Same(Suggestions.None, source.For(UnitNotes, -1, order, None));
        Assert.Same(Suggestions.None, source.For("unknown_tables", 0, order, None));
    }

    /// <summary>Ruling R8: building_effects_junction.effect is a key and a reference; typing there picks a row of the target table.</summary>
    [Fact]
    public void A_key_field_with_a_reference_lists_the_target_keys()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Effects, 1, [["eff_a"], ["eff_b"]])));

        var suggestions = NewSource().For(EffectsJunction, 1, Order(vanilla), None);

        Assert.Equal(SuggestionKind.Reference, suggestions.Kind);
        Assert.Equal([new Suggestion("eff_a", null, SourceKind.Vanilla, "vanilla.pack"), new Suggestion("eff_b", null, SourceKind.Vanilla, "vanilla.pack")], suggestions.Items);
    }

    // The game names effects only under effects_description_<key>, which the display name of an object does not read.
    private static readonly CandidateRule EffectNames = new("effect", new TextRef(Effects, "description"), null, null, null, []);

    private static LoadOrder EffectsWithNames(TempDir tmp)
    {
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [Loc("effects_description_eff_a", "More gold"), Loc("effects_onscreen_name_eff_b", "Shown name")],
            (Effects, 1, [["eff_a"], ["eff_b"]])));
        return OrderWithLoc(vanilla, vanilla);
    }

    [Fact]
    public void The_candidate_rule_names_the_suggestions_of_its_field_by_its_name_text()
    {
        using var tmp = new TempDir();

        var suggestions = NewSource().For(EffectsJunction, 1, EffectsWithNames(tmp), None, EffectNames);

        // Named exactly as the catalog names the candidates: from the name text only.
        Assert.Equal([new Suggestion("eff_a", "More gold", SourceKind.Vanilla, "vanilla.pack"), new Suggestion("eff_b", null, SourceKind.Vanilla, "vanilla.pack")], suggestions.Items);
    }

    [Fact]
    public void The_candidate_rule_names_through_its_via_field()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [Loc("land_units_onscreen_name_lu_a", "Swordsmen")],
            (Units, 1, [["unit_a", "lu_a", "infantry"], ["unit_b", "lu_b", "cavalry"]])));
        var names = new CandidateRule("unit", new TextRef(LandUnits, "onscreen_name"), "land_unit", null, null, []);

        var suggestions = NewSource().For(UnitsAllowed, 2, OrderWithLoc(vanilla, vanilla), None, names);

        Assert.Equal([new Suggestion("unit_a", "Swordsmen", SourceKind.Vanilla, "vanilla.pack"), new Suggestion("unit_b", null, SourceKind.Vanilla, "vanilla.pack")], suggestions.Items);
    }

    [Fact]
    public void Without_a_candidate_rule_or_for_another_field_the_display_name_stays()
    {
        using var tmp = new TempDir();
        var order = EffectsWithNames(tmp);
        var expected = new[] { new Suggestion("eff_a", null, SourceKind.Vanilla, "vanilla.pack"), new Suggestion("eff_b", "Shown name", SourceKind.Vanilla, "vanilla.pack") };

        Assert.Equal(expected, NewSource().For(EffectsJunction, 1, order, None).Items);
        Assert.Equal(expected, NewSource().For(EffectsJunction, 1, order, None, EffectNames with { FieldName = "building" }).Items);
        Assert.Equal(expected, NewSource().For(EffectsJunction, 1, order, None, EffectNames with { NameText = null }).Items);
    }

    [Fact]
    public void A_short_table_name_resolves()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, [NoteRow("n1", "region", "a")])));

        var suggestions = NewSource().For("unit_notes", ScopeField, Order(vanilla), None);

        Assert.Equal(SuggestionKind.Values, suggestions.Kind);
        Assert.Equal([new Suggestion("region", "1", null)], suggestions.Items);
    }

    [Fact]
    public void Filter_matches_text_or_detail_keeps_order_and_caps()
    {
        var items = Enumerable.Range(0, 250)
            .Select(i => new Suggestion($"item_{i:000}", i % 2 == 0 ? $"Sword {i}" : null, SourceKind.Vanilla))
            .ToList();
        var suggestions = new Suggestions(SuggestionKind.Reference, items);

        Assert.Equal(items.Take(SuggestionSource.MaxShown), SuggestionSource.Filter(suggestions, ""));
        Assert.Equal(items.Take(SuggestionSource.MaxShown), SuggestionSource.Filter(suggestions, "   "));
        Assert.Equal([items[0], items[2], items[4]], SuggestionSource.Filter(suggestions, "SWORD", 3));
        Assert.Equal(items.Skip(10).Take(10), SuggestionSource.Filter(suggestions, "item_01"));
        Assert.Equal([items[249]], SuggestionSource.Filter(suggestions, " ITEM_249 "));
        Assert.Empty(SuggestionSource.Filter(suggestions, "spear"));
        Assert.Empty(SuggestionSource.Filter(Suggestions.None, ""));
    }
}
