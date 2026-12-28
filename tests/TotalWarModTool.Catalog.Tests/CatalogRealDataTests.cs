using System.Diagnostics;
using System.Runtime.CompilerServices;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;
using Xunit.Abstractions;

namespace TotalWarModTool.Catalog.Tests;

/// <summary>
/// Checks the candidates of the building category against the installed game (spec 4.2b, assumptions 1, 2 and 6). All tests only read; they
/// print their measurements to the test output first and assert afterwards, so a failing run still shows every number.
/// </summary>
public class CatalogRealDataTests
{
    private const long CacheBytes = 600L * 1024 * 1024;
    private const int ExampleCount = 10;

    private static readonly SectionKey UnitsSection = new("building_units_allowed_tables", null);
    private static readonly SectionKey EffectsSection = new("building_effects_junction_tables", null);
    private static readonly SectionKey TechnologiesSection = new("building_level_required_technology_junctions_tables", null);
    private static readonly SectionKey SetsSection = new("building_set_to_building_junctions_tables", "building_level");

    private readonly ITestOutputHelper _output;

    public CatalogRealDataTests(ITestOutputHelper output) => _output = output;

    private sealed record Context(GameSchema Schema, ReferenceGraph Graph, LoadOrder Order, FactionProfile Factions, CategoryDefinition Building,
        CategoryDefinition Trait, IReadOnlyCollection<string> ObjectTables);

    private static readonly Lazy<Context> Shared = new(CreateContext);

    private static Context CreateContext()
    {
        var root = RepoRoot.Find();
        var schema = SchemaLoader.Load(Path.Combine(root, "schemas", "schema_wh3.ron")).Schema!;
        var profile = GameProfileLoader.LoadAll(Path.Combine(root, "profiles")).Profiles.Single(p => p.Id == "warhammer_3");
        Assert.NotNull(profile.Factions);
        var catalog = PackCatalog.Scan(profile, RealData.Wh3Dir!, RealData.Wh3Workshop, null, CancellationToken.None);
        var order = LoadOrderResolver.Resolve(new LoadOrderRequest(profile, RealData.Wh3Dir!, catalog, null, null, null, new UsedMods([], [])));
        var versions = GameTableVersionsReader.Read(catalog.Packs, CancellationToken.None);
        Assert.NotNull(versions.Versions);
        Assert.Empty(versions.Problems);
        var categories = CategoryDefinitions.LoadAll(Path.Combine(root, "profiles", "warhammer_3", "objects"));
        Assert.Empty(categories.Problems);
        return new Context(schema, ReferenceGraph.Build(schema, versions.Versions), order, profile.Factions,
            categories.ByRootTable["building_levels_tables"],
            // Single: a second shipped category with a through rule needs a choice here.
            categories.ByRootTable.Values.Single(c => c.Sections.Any(s => s.Through is not null)), categories.ByRootTable.Keys.ToList());
    }

    /// <summary>A provider with its own table and loc stores: nothing another test loaded is warm.</summary>
    private static CandidateProvider NewProvider(Context context) =>
        new(context.Schema, context.Graph, new TableStore(context.Schema, context.Graph, CacheBytes), new LocStore(), context.Factions);

    private static CandidateSet Get(CandidateProvider provider, Context context, SectionKey section) =>
        provider.Get(context.Building, section, null, context.Order, null, CancellationToken.None);

    private static int Count(CandidateSet set, FactionOrigin origin) => set.Candidates.Count(c => c.Faction.Origin == origin);

    private static string Share(int part, int total) => total == 0 ? "n/a" : $"{100.0 * part / total:0.00} %";

    private void PrintSet(string label, CandidateSet set)
    {
        var total = set.Candidates.Count;
        _output.WriteLine($"{label}: target {(set.TargetTable.Length == 0 ? "none" : set.TargetTable)}, {total} candidates, "
            + $"{set.Categories.Count} categories, {set.Cultures.Count} cultures, {set.Problems.Count} problems");
        foreach (var problem in set.Problems)
        {
            _output.WriteLine($"  problem: {problem}");
        }

        foreach (var origin in Enum.GetValues<FactionOrigin>())
        {
            var count = Count(set, origin);
            _output.WriteLine($"  origin {origin}: {count} ({Share(count, total)})");
        }

        foreach (var bySource in set.Candidates.GroupBy(c => c.Source).OrderBy(g => g.Key))
        {
            var parts = Enum.GetValues<FactionOrigin>().Select(o => $"{o} {bySource.Count(c => c.Faction.Origin == o)}");
            _output.WriteLine($"  source {bySource.Key}: {bySource.Count()} ({string.Join(", ", parts)})");
        }

        var named = set.Candidates.Count(c => c.Name is not null);
        _output.WriteLine($"  with name: {named} ({Share(named, total)})");
    }

    private void PrintExamples(CandidateSet set, FactionOrigin origin)
    {
        foreach (var candidate in set.Candidates.Where(c => c.Faction.Origin == origin).Take(ExampleCount))
        {
            var kind = origin != FactionOrigin.Ambiguous
                ? string.Empty
                : candidate.Faction.CultureKey is null ? " [prefix: several tokens]" : " [chain: several cultures, most frequent taken]";
            _output.WriteLine($"  {origin} example: {candidate.Key} -> {candidate.Faction.CultureKey ?? "-"} of [{string.Join(", ", candidate.Faction.CultureKeys)}]{kind} "
                + $"({candidate.Source} {candidate.PackName})");
        }
    }

    /// <summary>
    /// Why the chain is ambiguous: walks the faction path of the section again for every chain-ambiguous candidate and prints the most frequent
    /// culture combinations and the path values that lead to a culture other than the one taken.
    /// </summary>
    private void PrintAmbiguousChains(Context context, CandidateSet set, SectionKey section)
    {
        var path = context.Building.Sections.First(r => string.Equals(r.Table, section.Table, StringComparison.OrdinalIgnoreCase)).Candidates!.FactionPath;
        var target = FactionResolver.LastHopTargetTable(path, context.Schema, context.Graph)!;
        var tables = new TableStore(context.Schema, context.Graph, CacheBytes);
        var resolver = new FactionResolver(context.Factions, context.Schema, context.Graph, tables, context.Order, CancellationToken.None);
        var combinations = new Dictionary<string, int>(StringComparer.Ordinal);
        var minority = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var candidate in set.Candidates.Where(c => c.Faction is { Origin: FactionOrigin.Ambiguous, CultureKey: not null }))
        {
            IEnumerable<string> values = [candidate.Key];
            foreach (var hop in path)
            {
                var table = tables.Get(hop.Table, context.Order, CancellationToken.None);
                var take = table.FieldIndex(hop.Take);
                var type = table.Definition!.Fields[take].Type;
                values = values.SelectMany(v => table.FindByField(hop.Join, v)).Select(r => CellText.Format(type, r.Cells[take])).Distinct().ToList();
            }

            var cultures = values.Select(v => (Value: v, Culture: resolver.NormalizeToCulture(target, v))).Where(p => p.Culture is not null).ToList();
            var combination = string.Join(" + ", cultures.Select(p => p.Culture).Distinct().Order(StringComparer.Ordinal));
            combinations[combination] = combinations.GetValueOrDefault(combination) + 1;
            foreach (var (value, culture) in cultures.Where(p => p.Culture != candidate.Faction.CultureKey))
            {
                var label = value + " -> " + culture;
                minority[label] = minority.GetValueOrDefault(label) + 1;
            }
        }

        foreach (var (combination, count) in combinations.OrderByDescending(c => c.Value).Take(ExampleCount))
        {
            _output.WriteLine($"  ambiguous chain cultures: {count} x {combination}");
        }

        foreach (var (label, count) in minority.OrderByDescending(m => m.Value).Take(ExampleCount))
        {
            _output.WriteLine($"  value leading to another culture: {label} ({count} candidates)");
        }
    }

    // Spec Vorbelegen 2.3 and assumption 1: iron production gets a playable template, and every template is a combination that exists.
    [RealDataFact] public void Iron_production_gets_a_playable_template()
    {
        var context = Shared.Value;
        var tables = new TableStore(context.Schema, context.Graph, CacheBytes);
        var watch = Stopwatch.StartNew();

        var templates = new RowTemplateSource(context.Graph, tables).For("building_effects_junction_tables", "effect", "building", context.Order,
            CancellationToken.None);

        _output.WriteLine($"{templates.Count} templates in {watch.ElapsedMilliseconds} ms");
        var iron = templates["wh_main_effect_region_resource_iron_production"];
        Assert.Equal("building_to_building_own", iron.Values["effect_scope"]);
        Assert.True(float.Parse(iron.Values["value"], System.Globalization.CultureInfo.InvariantCulture) > 0);
        _output.WriteLine("iron: " + string.Join(" | ", iron.Values.Select(v => v.Key + "=" + v.Value)));

        var merged = tables.Get("building_effects_junction_tables", context.Order, CancellationToken.None);
        var definition = merged.Definition!;
        var effect = merged.FieldIndex("effect");
        var combinations = merged.Rows
            .Select(row => (Key: CellText.Format(definition.Fields[effect].Type, row.Cells[effect]), Row: row))
            .ToLookup(x => x.Key, x => x.Row);
        foreach (var (key, template) in templates)
        {
            Assert.Contains(combinations[key], row => template.Values.All(v =>
                CellText.Format(definition.Fields[merged.FieldIndex(v.Key)].Type, row.Cells[merged.FieldIndex(v.Key)]) == v.Value));
        }
    }

    [RealDataFact] public void Units_get_a_culture_by_chain_or_prefix_and_rarely_ambiguous()
    {
        var context = Shared.Value;
        _output.WriteLine($"Load order: {context.Order.Sources.Count} sources ({context.Order.Sources.Count(s => s.Kind == SourceKind.Mod)} mods), "
            + $"loc pack {context.Order.LocPack?.Name ?? "none"}");
        var set = Get(NewProvider(context), context, UnitsSection);
        PrintSet("Units", set);
        PrintExamples(set, FactionOrigin.Ambiguous);
        PrintAmbiguousChains(context, set, UnitsSection);
        PrintExamples(set, FactionOrigin.None);

        var total = set.Candidates.Count;
        var ambiguous = Count(set, FactionOrigin.Ambiguous);
        var none = Count(set, FactionOrigin.None);
        var named = set.Candidates.Count(c => c.Name is not null);
        Assert.Equal("main_units_tables", set.TargetTable);
        Assert.Empty(set.Problems);
        Assert.True(total >= 2802, $"{total} unit candidates");
        // Measured 2799 of 2802 (99.89 %) with name and 13 caste categories (2026-10-25). Limit: measurement - 5 pp.
        Assert.True(named * 100.0 / total > 94.8, $"{named} of {total} units with name ({Share(named, total)})");
        Assert.NotEmpty(set.Categories);
        // Measured 2 of 2802 (prologue and quest battle units without permission and token).
        Assert.True(none * 100.0 / total <= 0.5, $"{none} of {total} units without culture ({Share(none, total)})");
        // Assumption 1 was refuted: measured 19.66 %, real multi-culture units (Nagash's legions, the Chaos gods, Daemons). Limit: measurement + 1 pp.
        Assert.True(ambiguous * 100.0 / total <= 21.0, $"{ambiguous} of {total} units are ambiguous ({Share(ambiguous, total)})");
        Assert.All(set.Candidates.Where(c => c.Faction.Origin == FactionOrigin.Ambiguous), c => Assert.True(c.Faction.CultureKeys.Count >= 2, c.Key));
        Assert.All(set.Candidates.Where(c => c.Faction.Origin is FactionOrigin.Chain or FactionOrigin.Prefix),
            c => Assert.Single(c.Faction.CultureKeys));
    }

    [RealDataFact] public void Technologies_get_a_culture_by_chain_or_prefix()
    {
        var context = Shared.Value;
        var set = Get(NewProvider(context), context, TechnologiesSection);
        PrintSet("Technologies", set);
        PrintExamples(set, FactionOrigin.Ambiguous);
        PrintExamples(set, FactionOrigin.None);

        var total = set.Candidates.Count;
        var chain = Count(set, FactionOrigin.Chain);
        var none = Count(set, FactionOrigin.None);
        var named = set.Candidates.Count(c => c.Name is not null);
        Assert.Equal("technologies_tables", set.TargetTable);
        Assert.Empty(set.Problems);
        Assert.True(total >= 2098, $"{total} technology candidates");
        // Measured 3 of 2098 (Wood Elf mini technologies without tree and token).
        Assert.True(none * 100.0 / total <= 1.0, $"{none} of {total} technologies without culture ({Share(none, total)})");
        Assert.True(chain >= 1700, $"{chain} technologies by chain");
        // Measured 2013 of 2098 (95.95 %) with name (2026-10-25). Limit: measurement - 5 pp.
        Assert.True(named * 100.0 / total > 90.9, $"{named} of {total} technologies with name ({Share(named, total)})");
    }

    [RealDataFact] public void Building_sets_are_candidates_and_mostly_named()
    {
        var context = Shared.Value;
        var set = Get(NewProvider(context), context, SetsSection);
        PrintSet("Building sets", set);

        var total = set.Candidates.Count;
        var named = set.Candidates.Count(c => c.Name is not null);
        Assert.Equal("building_sets_tables", set.TargetTable);
        Assert.Empty(set.Problems);
        // Spike 2026-10-28: 317 sets, 240 loc names (spec Härtung 3.2).
        Assert.True(total >= 317, $"{total} set candidates");
        Assert.True(named * 100.0 / total > 70.0, $"{named} of {total} sets with name ({Share(named, total)})");
        Assert.Contains(set.Candidates, c => c.Key == "wh_main_set_empire_military_recruitment" && c.Name is not null);
    }

    [RealDataFact] public void Required_buildings_and_downgrades_offer_building_levels()
    {
        var context = Shared.Value;
        var provider = NewProvider(context);
        foreach (var section in new[] { new SectionKey("building_level_required_buildings_tables", "building_level"), new SectionKey("building_downgrade_junctions_tables", "from") })
        {
            var set = Get(provider, context, section);
            PrintSet(section.Table, set);
            Assert.Equal("building_levels_tables", set.TargetTable);
            Assert.Empty(set.Problems);
            // Spike 2026-10-28: 5678 building levels.
            Assert.True(set.Candidates.Count >= 5678, $"{set.Candidates.Count} candidates for {section.Table}");
        }
    }

    [RealDataFact] public void Effects_are_mostly_without_a_culture_and_build_fast()
    {
        var context = Shared.Value;
        var provider = NewProvider(context);

        var cold = Stopwatch.StartNew();
        var set = Get(provider, context, EffectsSection);
        cold.Stop();
        var warm = Stopwatch.StartNew();
        var again = Get(provider, context, EffectsSection);
        warm.Stop();
        _output.WriteLine($"Effects: first call (fresh table and loc store) {cold.ElapsedMilliseconds} ms, second call (cache) {warm.ElapsedMilliseconds} ms");
        PrintSet("Effects", set);
        PrintExamples(set, FactionOrigin.Ambiguous);

        var total = set.Candidates.Count;
        var none = Count(set, FactionOrigin.None);
        var named = set.Candidates.Count(c => c.Name is not null);
        Assert.Equal("effects_tables", set.TargetTable);
        Assert.Empty(set.Problems);
        Assert.Same(set.Candidates, again.Candidates);
        Assert.True(total >= 17738, $"{total} effect candidates");
        Assert.True(none * 100.0 / total > 50.0, $"{none} of {total} effects without culture ({Share(none, total)})");
        Assert.True(named * 100.0 / total > 90.0, $"{named} of {total} effects with name ({Share(named, total)})");
        // Assumption 2: cold under 3 s, warm under 200 ms.
        Assert.True(cold.ElapsedMilliseconds < 3000, $"first call took {cold.ElapsedMilliseconds} ms");
        Assert.True(warm.ElapsedMilliseconds < 200, $"second call took {warm.ElapsedMilliseconds} ms");
    }

    [RealDataFact] public void Cultures_have_a_display_name()
    {
        var context = Shared.Value;
        var set = Get(NewProvider(context), context, UnitsSection);

        var named = set.Cultures.Where(c => c.Name != c.Key).ToList();
        var unnamed = set.Cultures.Where(c => c.Name == c.Key).ToList();
        _output.WriteLine($"Cultures of the unit candidates: {set.Cultures.Count}, {named.Count} with name ({Share(named.Count, set.Cultures.Count)}), {unnamed.Count} without");
        foreach (var (key, name) in named)
        {
            _output.WriteLine($"  named: {key} = '{name}'");
        }

        foreach (var (key, _) in unnamed)
        {
            _output.WriteLine($"  without name: {key}");
        }

        // Assumption 6: the culture has a loc text under cultures_name_<key>.
        Assert.NotEmpty(set.Cultures);
        Assert.True(named.Count * 100.0 / set.Cultures.Count >= 90.0,
            $"{named.Count} of {set.Cultures.Count} cultures with name ({Share(named.Count, set.Cultures.Count)})");
    }

    // The passed-through section of the shipped trait category and the values of its candidate field, one entry per row that carries one. No
    // table or field name is written here.
    private static (ThroughSection Section, string CandidateField, MergedTable Rows, IReadOnlyList<string> Used) PassedThrough(Context context,
        TableStore tables)
    {
        var section = Assert.Single(ThroughSections.Resolve(context.Trait, context.Graph));
        Assert.NotNull(section.Rule.Candidates);
        var candidateField = section.Rule.Candidates.FieldName;
        var rows = tables.Get(section.Table, context.Order, CancellationToken.None);
        var index = rows.FieldIndex(candidateField);
        Assert.True(index >= 0, $"{candidateField} is not a field of {section.Table}");
        var used = rows.Rows.Select(row => CellText.Format(rows.Definition!.Fields[index].Type, row.Cells[index])).Where(v => v.Length > 0).ToList();
        return (section, candidateField, rows, used);
    }

    // Spec trait level effects, assumption 3.
    [RealDataFact] public void The_marker_splits_the_effects_of_the_trait_levels()
    {
        var context = Shared.Value;
        var (section, _, _, usedRows) = PassedThrough(context, new TableStore(context.Schema, context.Graph, CacheBytes));

        var set = NewProvider(context).Get(context.Trait, new SectionKey(section.Table, section.FieldName), null, context.Order, null,
            CancellationToken.None);

        PrintSet("Trait effects", set);
        // An effect key can occur twice (duplicate rows of one source): the first candidate counts.
        var categories = set.Candidates.GroupBy(c => c.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Category, StringComparer.Ordinal);
        var used = usedRows.Distinct(StringComparer.Ordinal).ToList();
        var withCategory = used.Where(key => categories.GetValueOrDefault(key) is { Length: > 0 }).ToList();
        var unknown = used.Count(key => !categories.ContainsKey(key));
        _output.WriteLine($"Candidates: {set.Candidates.Count}, categories: {set.Categories.Count}");
        _output.WriteLine($"Effects used in {section.Table}: {used.Count}, {withCategory.Count} with category ({Share(withCategory.Count, used.Count)}), "
            + $"{unknown} without a candidate");
        foreach (var group in withCategory.GroupBy(key => categories[key]).OrderByDescending(g => g.Count()))
        {
            _output.WriteLine($"  category {group.Key}: {group.Count()} used effects");
        }

        foreach (var key in used.Where(key => categories.GetValueOrDefault(key) is not { Length: > 0 }).Take(ExampleCount))
        {
            _output.WriteLine($"  used without category: {key}");
        }

        Assert.Empty(set.Problems);
        Assert.True(set.Categories.Count > 1, $"{set.Categories.Count} categories");
    }

    // Spec trait level effects, assumption 4.
    [RealDataFact] public void A_common_effect_of_a_trait_level_gets_its_values_from_a_template()
    {
        var context = Shared.Value;
        var tables = new TableStore(context.Schema, context.Graph, CacheBytes);
        var (section, candidateField, rows, used) = PassedThrough(context, tables);

        var templates = new RowTemplateSource(context.Graph, tables).For(section.Table, candidateField, section.FieldName, context.Order,
            CancellationToken.None);

        var common = used.GroupBy(key => key, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(2).ToList();
        var fields = rows.Definition!.Fields
            .Where(f => !f.IsKey && !string.Equals(f.Name, candidateField, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(f.Name, section.FieldName, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Name)
            .ToList();
        _output.WriteLine($"{templates.Count} templates of {section.Table}");
        foreach (var effect in common)
        {
            var values = templates.GetValueOrDefault(effect.Key)?.Values;
            _output.WriteLine($"  {effect.Key} ({effect.Count()} rows): "
                + (values is null ? "no template" : string.Join(" | ", values.Select(v => v.Key + "=" + v.Value))));
        }

        Assert.Equal(2, common.Count);
        Assert.NotEmpty(fields);
        foreach (var effect in common)
        {
            Assert.True(templates.TryGetValue(effect.Key, out var template), $"no template for {effect.Key}");
            foreach (var field in fields)
            {
                Assert.True(template.Values.TryGetValue(field, out var value) && value.Length > 0, $"{effect.Key}: no value for {field}");
            }
        }
    }

    private sealed record IndexMeasurement(int TableCount, int Entries, int Named, int ObjectTables, int Texts, TimeSpan Duration, long Estimated,
        long MemoryBefore, long MemoryAfter, long MemoryWithoutStores, TimeSpan Signature, bool Current, WeakReference Index);

    /// <summary>Builds the index with fresh stores and measures it; a method of its own, so no local keeps the index alive after it returns.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IndexMeasurement MeasureIndex(Context context)
    {
        var tables = new TableStore(context.Schema, context.Graph, TableStore.DefaultMaxCacheBytes);
        var loc = new LocStore();

        var memoryBefore = GC.GetTotalMemory(true);
        var index = WorkspaceIndex.Build(context.Schema, context.Graph, tables, loc, context.Order, context.ObjectTables, null, CancellationToken.None);
        var memoryAfter = GC.GetTotalMemory(true);
        tables.Clear();
        loc.Clear();
        var memoryWithoutStores = GC.GetTotalMemory(true);
        WorkspaceIndex.SignatureOf(context.Order);
        var signature = Stopwatch.StartNew();
        var current = index.IsCurrent(context.Order);
        signature.Stop();
        return new IndexMeasurement(index.TableCount, index.Entries.Count, index.Entries.Count(e => e.Name is not null), index.ObjectTables.Count,
            index.Texts.Count, index.BuildDuration, index.EstimatedBytes, memoryBefore, memoryAfter, memoryWithoutStores, signature.Elapsed, current,
            new WeakReference(index));
    }

    [RealDataFact] public void The_workspace_index_builds_under_ten_seconds_and_300_mb()
    {
        const double MegaByte = 1024.0 * 1024.0;
        var m = MeasureIndex(Shared.Value);
        var memoryWithoutIndex = GC.GetTotalMemory(true);
        var indexAlone = m.MemoryWithoutStores - memoryWithoutIndex;

        _output.WriteLine($"Workspace index: {m.TableCount} tables, {m.Entries} entries ({m.Named} with name, {m.ObjectTables} object tables), {m.Texts} texts");
        _output.WriteLine($"  build {m.Duration.TotalMilliseconds:0} ms");
        _output.WriteLine($"  GC total memory before {m.MemoryBefore / MegaByte:0.0} MB, after {m.MemoryAfter / MegaByte:0.0} MB "
            + $"(difference {(m.MemoryAfter - m.MemoryBefore) / MegaByte:0.0} MB with the table cache of at most {TableStore.DefaultMaxCacheBytes / MegaByte:0} MB and the loc store), "
            + $"after clearing both stores {m.MemoryWithoutStores / MegaByte:0.0} MB (difference {(m.MemoryWithoutStores - m.MemoryBefore) / MegaByte:0.0} MB), "
            + $"after releasing the index {memoryWithoutIndex / MegaByte:0.0} MB (index released: {!m.Index.IsAlive})");
        _output.WriteLine($"  index alone: measured {indexAlone / MegaByte:0.0} MB, estimated {m.Estimated / MegaByte:0.0} MB "
            + $"({100.0 * (m.Estimated - indexAlone) / indexAlone:+0.0;-0.0} %)");
        _output.WriteLine($"  signature (second call) {m.Signature.TotalMilliseconds:0.0} ms, current {m.Current}");

        // Assumption 3, limit raised to 300 MB of real memory (spec section 10, row 3): measured 277.7 MB on 2026-10-25, every table stays in the index.
        Assert.True(m.Current);
        Assert.True(m.Duration < TimeSpan.FromSeconds(10), $"build took {m.Duration.TotalMilliseconds:0} ms");
        // The difference only measures the index when the index is gone afterwards.
        Assert.False(m.Index.IsAlive, "the index was not released, the memory difference does not measure it");
        Assert.True(indexAlone > 0, $"the index alone measured {indexAlone} bytes");
        Assert.True(indexAlone < 300L * 1024 * 1024, $"the index alone holds {indexAlone / MegaByte:0.0} MB");
        // The size model of EstimatedBytes (WorkspaceIndex) claims 10 % of the real memory.
        var deviation = Math.Abs(m.Estimated - indexAlone) / (double)indexAlone;
        Assert.True(deviation <= 0.10, $"estimated {m.Estimated / MegaByte:0.0} MB is {100.0 * deviation:0.0} % off the measured {indexAlone / MegaByte:0.0} MB");
        Assert.True(m.Entries >= 900_000, $"{m.Entries} entries");
        Assert.True(m.Texts >= 200_000, $"{m.Texts} texts");
        Assert.True(m.Signature < TimeSpan.FromMilliseconds(100), $"signature took {m.Signature.TotalMilliseconds:0.0} ms");
    }

    /// <summary>The real index, built once per test run; the search test only reads it.</summary>
    private static readonly Lazy<WorkspaceIndex> SharedIndex = new(() =>
    {
        var context = Shared.Value;
        return WorkspaceIndex.Build(context.Schema, context.Graph, new TableStore(context.Schema, context.Graph, TableStore.DefaultMaxCacheBytes),
            new LocStore(), context.Order, context.ObjectTables, null, CancellationToken.None);
    });

    [RealDataFact] public void A_search_over_the_real_index_answers_under_300_ms()
    {
        var index = SharedIndex.Value;
        var results = new List<(string Query, SearchResult Result, long Milliseconds)>();
        foreach (var query in new[] { "barracks", "kaserne", "gdp" })
        {
            WorkspaceSearch.Run(index, query, SearchScope.All, CancellationToken.None);
            var watch = Stopwatch.StartNew();
            var result = WorkspaceSearch.Run(index, query, SearchScope.All, CancellationToken.None);
            watch.Stop();
            results.Add((query, result, watch.ElapsedMilliseconds));
            _output.WriteLine($"Search '{query}': {watch.ElapsedMilliseconds} ms, objects {result.ObjectsTotal} (shown {result.Objects.Count}), "
                + $"rows {result.RowsTotal} (shown {result.Rows.Count}), texts {result.TextsTotal} (shown {result.Texts.Count})");
        }

        foreach (var (query, result, milliseconds) in results)
        {
            Assert.True(milliseconds < 300, $"'{query}' took {milliseconds} ms");
            // Which group is filled depends on the loc pack language, so only "at least one" is checked.
            Assert.True(result.ObjectsTotal + result.RowsTotal + result.TextsTotal > 0, $"'{query}' found nothing");
        }

        Assert.True(results.Single(r => r.Query == "barracks").Result.RowsTotal > 0);
    }

    private sealed record SuggestionField(string Table, int Index, string Name);

    private static bool IsText(FieldType type) => type is FieldType.StringU8 or FieldType.StringU16 or FieldType.OptionalStringU8;

    private static List<(SuggestionField Field, Suggestions Suggestions)> SuggestAll(SuggestionSource source, Context context, List<SuggestionField> fields) =>
        fields.Select(f => (f, source.For(f.Table, f.Index, context.Order, CancellationToken.None))).ToList();

    private static int DistinctValues(TableStore tables, Context context, SuggestionField field)
    {
        var table = tables.Get(field.Table, context.Order, CancellationToken.None);
        var type = table.Definition!.Fields[field.Index].Type;
        return table.Rows.Select(r => CellText.Format(type, r.Cells[field.Index])).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).Count();
    }

    [RealDataFact] public void The_fifty_value_limit_marks_the_enumeration_like_fields_of_the_building_tables()
    {
        var context = Shared.Value;
        var tables = new TableStore(context.Schema, context.Graph, CacheBytes);
        var source = new SuggestionSource(context.Schema, context.Graph, tables, new LocStore());
        var tableNames = context.Building.Sections.Select(r => r.Table).Prepend(context.Building.RootTable)
            .Select(t => context.Graph.ResolveTableName(ObjectText.ShortTableName(t)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var fields = new List<SuggestionField>();
        foreach (var table in tableNames)
        {
            var definition = context.Graph.Current(table);
            _output.WriteLine($"{table}: {(definition is null ? "not in the schema" : $"version {definition.Version}, {definition.Fields.Count} fields")}");
            for (var index = 0; index < (definition?.Fields.Count ?? 0); index++)
            {
                var field = definition!.Fields[index];
                if (IsText(field.Type) && field.Reference is null && !field.IsKey)
                {
                    fields.Add(new SuggestionField(table, index, field.Name));
                }
            }
        }

        SuggestAll(source, context, fields);
        var warm = Stopwatch.StartNew();
        var results = SuggestAll(source, context, fields);
        warm.Stop();

        _output.WriteLine($"Text fields without reference and not key: {fields.Count}, second loop {warm.ElapsedMilliseconds} ms");
        foreach (var (field, suggestions) in results)
        {
            var distinct = suggestions.Kind == SuggestionKind.None ? $", {DistinctValues(tables, context, field)} distinct values" : "";
            _output.WriteLine($"  {ObjectText.ShortTableName(field.Table)}.{field.Name}: {suggestions.Kind} ({suggestions.Items.Count}{distinct})");
        }

        // The two fields the spec names (5.5 and assumption 4), whatever their schema entry: version, key, reference and what For gives.
        var named = new[] { ("building_effects_junction_tables", "effect_scope"), ("building_levels_tables", "building_instance_key") }
            .Select(n => (n.Item1, n.Item2, Index: context.Graph.Current(n.Item1)!.Fields.ToList().FindIndex(f => f.Name == n.Item2)))
            .ToDictionary(n => n.Item2, n => (Table: n.Item1, n.Index));
        foreach (var (name, (table, index)) in named)
        {
            var field = context.Graph.Current(table)!.Fields[index];
            var suggestions = source.For(table, index, context.Order, CancellationToken.None);
            _output.WriteLine($"Named field {ObjectText.ShortTableName(table)}.{name} (version {context.Graph.Current(table)!.Version}): {field.Type}, key {field.IsKey}, "
                + $"reference {(field.Reference is { } r ? r.Table + "." + r.Column : "none")} -> {suggestions.Kind} ({suggestions.Items.Count}), "
                + $"the column holds {DistinctValues(tables, context, new SuggestionField(table, index, name))} distinct values");
        }

        // Assumption 4 (spec section 10, row 4): the enumeration-like text field gets its values, the free-text icon path none. The example
        // effect_scope references campaign_effect_scopes, so its suggestions come from the reference (measured 545 keys).
        Assert.Equal(SuggestionKind.Values, results.Single(r => r.Field.Name == "building_frame_override").Suggestions.Kind);
        Assert.Equal(SuggestionKind.None, results.Single(r => r.Field.Table == "building_culture_variants_tables" && r.Field.Name == "icon").Suggestions.Kind);
        var scope = named["effect_scope"];
        var scopeSuggestions = source.For(scope.Table, scope.Index, context.Order, CancellationToken.None);
        Assert.Equal(SuggestionKind.Reference, scopeSuggestions.Kind);
        Assert.True(scopeSuggestions.Items.Count >= 100, $"{scopeSuggestions.Items.Count} effect scopes");
        Assert.True(warm.Elapsed < TimeSpan.FromSeconds(5), $"the second loop took {warm.ElapsedMilliseconds} ms");

        // Ruling R8: the candidate fields of two catalog sections are keys and references at once; they get the keys of the target table.
        foreach (var (table, name) in new[] { ("building_effects_junction_tables", "effect"), ("building_level_required_technology_junctions_tables", "technology_key") })
        {
            var definition = context.Graph.Current(table)!;
            var index = definition.Fields.ToList().FindIndex(f => f.Name == name);
            var keyReference = source.For(table, index, context.Order, CancellationToken.None);
            _output.WriteLine($"Key field {ObjectText.ShortTableName(table)}.{name}: key {definition.Fields[index].IsKey}, "
                + $"reference {definition.Fields[index].Reference?.Table ?? "none"} -> {keyReference.Kind} ({keyReference.Items.Count})");
            Assert.True(definition.Fields[index].IsKey, $"{table}.{name} is no key");
            Assert.NotNull(definition.Fields[index].Reference);
            Assert.Equal(SuggestionKind.Reference, keyReference.Kind);
            Assert.NotEmpty(keyReference.Items);
        }
    }

    // Spec Härtung 5.9 and assumption 6: the catalog lists every value of a field, without the limit of the suggestion popup.
    [RealDataFact] public void The_unlimited_filter_over_the_effects_of_a_building_stays_fast()
    {
        const string Table = "building_effects_junction_tables";
        var context = Shared.Value;
        var source = new SuggestionSource(context.Schema, context.Graph, new TableStore(context.Schema, context.Graph, CacheBytes), new LocStore());
        var index = context.Graph.Current(Table)!.Fields.ToList().FindIndex(f => f.Name == "effect");
        var names = ObjectText.RuleFor(context.Building, Table, null)?.Candidates;
        Assert.Equal("effect", names?.FieldName);

        var cold = Stopwatch.StartNew();
        source.For(Table, index, context.Order, CancellationToken.None, names);
        cold.Stop();
        var warm = Stopwatch.StartNew();
        var suggestions = source.For(Table, index, context.Order, CancellationToken.None, names);
        warm.Stop();
        var unfiltered = Stopwatch.StartNew();
        var all = SuggestionSource.Filter(suggestions, "", int.MaxValue);
        unfiltered.Stop();
        var filtered = Stopwatch.StartNew();
        var gold = SuggestionSource.Filter(suggestions, "gold", int.MaxValue);
        filtered.Stop();
        _output.WriteLine($"Values of effect: first call (fresh table and loc store) {cold.ElapsedMilliseconds} ms, second call (cache) {warm.ElapsedMilliseconds} ms");
        _output.WriteLine($"  without filter {all.Count} in {unfiltered.Elapsed.TotalMilliseconds:0.0} ms, 'gold' {gold.Count} in {filtered.Elapsed.TotalMilliseconds:0.0} ms");

        Assert.True(all.Count > 10_000, $"{all.Count} effects");
        Assert.True(warm.ElapsedMilliseconds < 250, $"second call took {warm.ElapsedMilliseconds} ms");
        Assert.True(unfiltered.ElapsedMilliseconds < 250, $"the empty filter took {unfiltered.ElapsedMilliseconds} ms");
        Assert.True(filtered.ElapsedMilliseconds < 250, $"the filter 'gold' took {filtered.ElapsedMilliseconds} ms");
    }
}
