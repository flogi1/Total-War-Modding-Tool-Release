using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.BlockFixture;
using static TotalWarModTool.Objects.Tests.TestSchema;

namespace TotalWarModTool.Objects.Tests;

/// <summary>
/// The mini game of the passed-through tests: a trait with levels that belong to it, and effects that point at a level instead of at the trait.
/// </summary>
internal static class ThroughFixture
{
    public const string Root = "traits_tables", Levels = "trait_levels_tables", Effects = "level_effects_tables";

    public static readonly GameSchema Schema = TestSchema.Build(
        (Root, 1, [Field("key", key: true), Field("icon")]),
        (Levels, 1, [Field("key", key: true), Field("trait", reference: ("traits", "key")), Field("rank", FieldType.I32)]),
        (Effects, 1, [Field("level", key: true, reference: ("trait_levels", "key")), Field("effect", key: true, reference: ("effects", "effect")),
            Field("scope"), Field("value", FieldType.I32)]),
        ("effects_tables", 1, [Field("effect", key: true)]));

    public static readonly ReferenceGraph Graph = ReferenceGraph.Build(Schema, GameTableVersions.Empty);

    public static readonly CategoryDefinition Category = new(Root, "cat",
    [
        new SectionRule(Levels, null, null, SectionMode.List, null, false, CopyOwned: true),
        new SectionRule(Effects, "level", "title.effects", SectionMode.List, null, false) { Through = new ThroughRule(Levels, null) },
    ], []);

    public static ObjectRow LevelRow(string key, string rank = "1") => new(
        [
            Val("key", key, key: true),
            Val("trait", "t1", refTable: "traits", refColumn: "key", target: Id(Root, "t1")),
            Val("rank", rank, FieldType.I32),
        ],
        From(Vanilla), Id(Levels, key), null);

    public static ObjectRow EffectRow(string level, string effect, string scope = "own", string value = "8") => new(
        [
            Val("level", level, key: true, refTable: "trait_levels", refColumn: "key", target: Id(Levels, level)),
            Val("effect", effect, key: true, refTable: "effects", refColumn: "effect"),
            Val("scope", scope),
            Val("value", value, FieldType.I32),
        ],
        From(Vanilla), new ObjectId(Effects, [level, effect]), null);

    /// <summary>Root t1 (key, icon "ic"); the level section (field "trait") when levels are given; the effect section when effects are given.</summary>
    public static ObjectView View(string[] levels, params (string Level, string Effect)[] effects)
    {
        var root = new ObjectRow([Val("key", "t1", key: true), Val("icon", "ic")], From(Vanilla), Id(Root, "t1"), null);
        var sections = new List<ObjectSection>();
        if (levels.Length > 0)
        {
            sections.Add(new ObjectSection(Levels, "trait", false, levels.Select(level => LevelRow(level)).ToList()));
        }

        if (effects.Length > 0)
        {
            sections.Add(new ObjectSection(Effects, "level", false, effects.Select(e => EffectRow(e.Level, e.Effect)).ToList())
            {
                Through = new SectionParent(Levels, "trait"),
            });
        }

        return new ObjectView(Id(Root, "t1"), root, [], sections, [], Order, [Root]);
    }
}
