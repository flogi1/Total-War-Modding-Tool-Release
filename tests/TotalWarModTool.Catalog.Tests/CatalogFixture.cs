using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Catalog.Tests;

/// <summary>Packs, load orders and a small schema for the catalog tests (trimmed copies of the Objects test helpers).</summary>
internal static class CatalogFixture
{
    public const string Units = "main_units_tables";
    public const string Permissions = "units_custom_battle_permissions_tables";
    public const string Factions = "factions_tables";
    public const string Subcultures = "cultures_subcultures_tables";
    public const string Cultures = "cultures_tables";
    public const string LandUnits = "land_units_tables";
    public const string Levels = "building_levels_tables";
    public const string UnitsAllowed = "building_units_allowed_tables";
    public const string Effects = "effects_tables";
    public const string EffectsJunction = "building_effects_junction_tables";
    public const string Upgrades = "building_upgrades_junction_tables";

    /// <summary>A target with two key fields (set, item) and a section table whose fields reference its second key, an unknown column, an unknown table and a keyless table.</summary>
    public const string SetItems = "unit_set_items_tables";
    public const string ItemPicks = "item_picks_tables";
    public const string Notes = "notes_tables";

    /// <summary>A table with one field of every suggestion kind: key, a reference to main_units.unit, two text fields, a bool and a number.</summary>
    public const string UnitNotes = "unit_notes_tables";

    public static readonly FactionProfile Profile = new(Cultures, Subcultures, "culture", Factions, "subculture", "_sc_", null);

    /// <summary>Like <see cref="Profile"/>, with the culture names from the loc column cultures_tables.name (loc key cultures_name_&lt;key&gt;).</summary>
    public static readonly FactionProfile ProfileWithNames = Profile with { CultureNameText = new TextRef(Cultures, "name") };

    /// <summary>Permissions v1 lacks the faction column (an older file version); v2 is the current one.</summary>
    public static readonly GameSchema MiniSchema = Build(
        (Units, 1, [Field("unit", key: true), Field("land_unit", reference: ("land_units", "key")), Field("caste")]),
        (LandUnits, 1, [Field("key", key: true)]),
        (Levels, 1, [Field("level_name", key: true)]),
        (UnitsAllowed, 1,
        [
            Field("key", key: true), Field("building", reference: ("building_levels", "level_name")), Field("unit", reference: ("main_units", "unit")),
        ]),
        (Effects, 1, [Field("effect", key: true)]),
        (EffectsJunction, 1,
        [
            Field("building", key: true, reference: ("building_levels", "level_name")), Field("effect", key: true, reference: ("effects", "effect")),
            Field("value"),
        ]),
        (Upgrades, 1,
        [
            Field("from", key: true, reference: ("building_levels", "level_name")), Field("to", key: true, reference: ("building_levels", "level_name")),
        ]),
        (SetItems, 1, [Field("set", key: true), Field("item", key: true)]),
        (ItemPicks, 1,
        [
            Field("key", key: true), Field("item", reference: ("unit_set_items", "item")), Field("odd", reference: ("unit_set_items", "missing")),
            Field("ghost", reference: ("ghosts", "key")), Field("note", reference: ("notes", "text")),
        ]),
        (Notes, 1, [Field("text")]),
        (UnitNotes, 1,
        [
            Field("key", key: true), Field("unit", reference: ("main_units", "unit")), Field("scope"), Field("note"), Field("flag", FieldType.Boolean),
            Field("count", FieldType.I32),
        ]),
        (Permissions, 1, [Field("unit", key: true, reference: ("main_units", "unit"))]),
        (Permissions, 2, [Field("unit", key: true, reference: ("main_units", "unit")), Field("faction", key: true, reference: ("factions", "key"))]),
        (Factions, 1, [Field("key", key: true), Field("subculture", reference: ("cultures_subcultures", "subculture"))]),
        (Subcultures, 1, [Field("subculture", key: true), Field("culture", reference: ("cultures", "key"))]),
        (Cultures, 1, [Field("key", key: true), Field("name")]));

    /// <summary>One entry db/&lt;table&gt;/&lt;pack file name without extension&gt; per table, encoded with the definition of that version.</summary>
    public static string WritePack(string path, params (string Table, int Version, object?[][] Rows)[] tables) => WritePack(path, [], tables);

    /// <summary>Like the other overload, plus one entry text/&lt;pack file name without extension&gt;.loc with the loc rows (none when empty).</summary>
    public static string WritePack(string path, LocRow[] locs, params (string Table, int Version, object?[][] Rows)[] tables)
    {
        var builder = new PackBuilder();
        if (locs.Length > 0)
        {
            builder.AddEntry($"text/{Path.GetFileNameWithoutExtension(path)}.loc", LocEncoder.Encode(locs));
        }

        foreach (var (table, version, rows) in tables)
        {
            var definition = MiniSchema.Find(table, version) ?? throw new ArgumentException($"{table} v{version} is not in the test schema");
            builder.AddEntry($"db/{table}/{Path.GetFileNameWithoutExtension(path)}", DbTableEncoder.Encode(definition, version, guid: null, rows));
        }

        return builder.WriteTo(path);
    }

    /// <summary>Writes pack\db\&lt;table&gt;\&lt;fileName&gt;.tsv below the project folder and returns the file path.</summary>
    public static string WriteProjectTable(string projectFolder, string table, int version, string fileName, object?[][] rows)
    {
        var definition = MiniSchema.Find(table, version) ?? throw new ArgumentException($"{table} v{version} is not in the test schema");
        var result = TableTsv.Write(table, version, $"db/{table}/{fileName}", definition, rows);
        var path = Path.Combine(projectFolder, "pack", "db", table, fileName + ".tsv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, result.Text ?? throw new InvalidOperationException(result.Detail));
        return path;
    }

    public static TableSource Vanilla(string path) => new(SourceKind.Vanilla, Path.GetFileName(path), path);

    public static TableSource Project(string folder) => new(SourceKind.Project, Path.GetFileName(folder), folder);

    public static TableSource Mod(string path) => new(SourceKind.Mod, Path.GetFileName(path), path);

    public static LoadOrder Order(params TableSource[] sources) => new(sources, null, []);

    /// <summary>A load order whose loc texts come from locPack (and the mods); the loc pack is a table source only when listed in sources too.</summary>
    public static LoadOrder OrderWithLoc(TableSource locPack, params TableSource[] sources) => new(sources, locPack, []);

    public static LocRow Loc(string key, string text) => new(key, text, false);

    /// <summary>Empire (two factions) and Skaven (one faction): the culture, subculture and faction rows for a pack.</summary>
    public static (string Table, int Version, object?[][] Rows)[] EmpireAndSkavenTables() =>
    [
        (Cultures, 1, [["wh_main_emp", "Empire"], ["wh2_main_skv", "Skaven"]]),
        (Subcultures, 1, [["wh_main_sc_emp_empire", "wh_main_emp"], ["wh2_main_sc_skv_skaven", "wh2_main_skv"]]),
        (Factions, 1,
        [
            ["wh_main_emp_empire", "wh_main_sc_emp_empire"],
            ["wh_main_emp_middenland", "wh_main_sc_emp_empire"],
            ["wh2_main_skv_clan_mors", "wh2_main_sc_skv_skaven"],
        ]),
    ];

    public static GameSchema Build(params (string Table, int Version, FieldDefinition[] Fields)[] defs)
    {
        var tables = new Dictionary<string, IReadOnlyList<TableDefinition>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (table, version, fields) in defs)
        {
            if (!tables.TryGetValue(table, out var list))
            {
                list = new List<TableDefinition>();
                tables[table] = list;
            }

            ((List<TableDefinition>)list).Add(new TableDefinition(version, fields));
        }

        return new GameSchema(tables);
    }

    public static FieldDefinition Field(string name, FieldType type = FieldType.StringU8, bool key = false, (string Table, string Column)? reference = null) =>
        new(name, type, type.ToString(), key, reference is { } r ? new TableReference(r.Table, r.Column) : null);
}
