using System.Text.Json;
using TotalWarModTool.GameProfiles;
using static TotalWarModTool.Objects.JsonReading;

namespace TotalWarModTool.Objects;

/// <summary>
/// The tables and fields of the building sets of the game, which give the building templates their categories. NameText names the loc column of a set.
/// </summary>
public sealed record BuildingSetDefinition(string JunctionTable, string JunctionLevelField, string JunctionChainField, string JunctionSetField,
    string JunctionExcludeField, string SetTable, string SetShownField, TextRef NameText);

/// <summary>
/// The tables and fields the building wizard works on, read from the game profile. The only game rule in code is the chain and stage logic of the wizard.
/// </summary>
public sealed record BuildingWizardDefinition(string LevelTable, string ChainField, string LevelField, string ChainTable, string ChainKeySuffix,
    string UpgradeTable, string UpgradeFromField, string UpgradeToField, string VariantTable, string VariantBuildingField, string VariantCultureField,
    string VariantSubcultureField, string SubcultureTable, string SubcultureCultureField, TextRef NameText, BuildingSetDefinition? Sets = null)
{
    /// <summary>
    /// "table" or "table.field" for every name the graph does not know (Current(table) null or no such field), in declaration order. The names of
    /// <see cref="Sets"/> are not checked: the wizard works without them.
    /// </summary>
    public IReadOnlyList<string> MissingIn(ReferenceGraph graph)
    {
        var missing = new List<string>();
        WizardNames.Check(graph, LevelTable, [ChainField, LevelField], missing);
        WizardNames.Check(graph, ChainTable, [], missing);
        WizardNames.Check(graph, UpgradeTable, [UpgradeFromField, UpgradeToField], missing);
        WizardNames.Check(graph, VariantTable, [VariantBuildingField, VariantCultureField, VariantSubcultureField], missing);
        WizardNames.Check(graph, SubcultureTable, [SubcultureCultureField], missing);

        // The column of a text is a loc column, not a schema field: only the table is checked.
        WizardNames.Check(graph, NameText.Table, [], missing);
        return missing;
    }
}

public sealed record TraitWizardDefinition(string TraitTable, TextRef NameText, string? CategoryField = null, string? HiddenField = null)
{
    /// <summary>
    /// "table" or "table.field" for every name the graph does not know, in declaration order. <see cref="CategoryField"/> and
    /// <see cref="HiddenField"/> are not checked: the wizard works without them.
    /// </summary>
    public IReadOnlyList<string> MissingIn(ReferenceGraph graph)
    {
        var missing = new List<string>();
        WizardNames.Check(graph, TraitTable, [], missing);
        WizardNames.Check(graph, NameText.Table, [], missing);
        return missing;
    }
}

/// <summary>NameSuffix is appended to the copied names; it is data, not a UI text. A wizard whose section is absent is not offered.</summary>
public sealed record WizardDefinitions(string NameSuffix, BuildingWizardDefinition? Building, TraitWizardDefinition? Trait);

/// <summary>Definitions null and Problem null: the file does not exist. Definitions null and Problem set: the file cannot be used.</summary>
public sealed record WizardLoadResult(WizardDefinitions? Definitions, string? Problem);

/// <summary>Loads the wizard file of the game profile. A broken file becomes a problem, it never throws.</summary>
public static class WizardDefinitionLoader
{
    public const int SchemaVersion = 1;
    public const string FileName = "wizards.json";

    /// <summary>Reads the file like CategoryDefinitions reads a category file (shared read, never throws).</summary>
    public static WizardLoadResult Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new WizardLoadResult(null, null);
        }

        string text;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
        }
        catch (FileNotFoundException)
        {
            return new WizardLoadResult(null, null);
        }
        catch (DirectoryNotFoundException)
        {
            return new WizardLoadResult(null, null);
        }
        catch (IOException ex)
        {
            return new WizardLoadResult(null, "File cannot be read: " + ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new WizardLoadResult(null, "File cannot be read: " + ex.Message);
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var definitions = Parse(document.RootElement, out var detail);
            return new WizardLoadResult(definitions, definitions is null ? detail : null);
        }
        catch (JsonException ex)
        {
            return new WizardLoadResult(null, "Invalid JSON: " + ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            // JsonElement.GetString() throws this for a lone escaped surrogate, which JsonDocument.Parse accepts.
            return new WizardLoadResult(null, "Invalid JSON: " + ex.Message);
        }
    }

    private static WizardDefinitions? Parse(JsonElement root, out string detail)
    {
        detail = string.Empty;
        if (root.ValueKind != JsonValueKind.Object)
        {
            detail = "The file must be a JSON object.";
            return null;
        }

        if (!TryGetProperty(root, "schemaVersion", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var versionNumber)
            || versionNumber != SchemaVersion)
        {
            detail = "schemaVersion must be " + SchemaVersion + ".";
            return null;
        }

        var nameSuffix = string.Empty;
        if (TryGetProperty(root, "nameSuffix", out var suffix) && suffix.ValueKind != JsonValueKind.Null)
        {
            if (suffix.ValueKind != JsonValueKind.String)
            {
                detail = "nameSuffix must be a string.";
                return null;
            }

            nameSuffix = suffix.GetString()!;
        }

        BuildingWizardDefinition? building = null;
        if (TryGetSection(root, "building", out var buildingElement, out detail))
        {
            if (buildingElement is { } element)
            {
                building = ParseBuilding(element, out detail);
                if (building is null)
                {
                    return null;
                }
            }
        }
        else
        {
            return null;
        }

        TraitWizardDefinition? trait = null;
        if (TryGetSection(root, "trait", out var traitElement, out detail))
        {
            if (traitElement is { } element)
            {
                trait = ParseTrait(element, out detail);
                if (trait is null)
                {
                    return null;
                }
            }
        }
        else
        {
            return null;
        }

        detail = string.Empty;
        return new WizardDefinitions(nameSuffix, building, trait);
    }

    private static BuildingWizardDefinition? ParseBuilding(JsonElement element, out string detail)
    {
        const string section = "building";
        if (!TryGetRequiredString(element, "levelTable", out var levelTable, out detail, section)
            || !TryGetRequiredString(element, "chainField", out var chainField, out detail, section)
            || !TryGetRequiredString(element, "levelField", out var levelField, out detail, section)
            || !TryGetRequiredString(element, "chainTable", out var chainTable, out detail, section)
            || !TryGetRequiredString(element, "chainKeySuffix", out var chainKeySuffix, out detail, section)
            || !TryGetRequiredString(element, "upgradeTable", out var upgradeTable, out detail, section)
            || !TryGetRequiredString(element, "upgradeFromField", out var upgradeFromField, out detail, section)
            || !TryGetRequiredString(element, "upgradeToField", out var upgradeToField, out detail, section)
            || !TryGetRequiredString(element, "variantTable", out var variantTable, out detail, section)
            || !TryGetRequiredString(element, "variantBuildingField", out var variantBuildingField, out detail, section)
            || !TryGetRequiredString(element, "variantCultureField", out var variantCultureField, out detail, section)
            || !TryGetRequiredString(element, "variantSubcultureField", out var variantSubcultureField, out detail, section)
            || !TryGetRequiredString(element, "subcultureTable", out var subcultureTable, out detail, section)
            || !TryGetRequiredString(element, "subcultureCultureField", out var subcultureCultureField, out detail, section)
            || !TryGetNameText(element, section, "nameText", out var nameText, out detail)
            || !TryGetSets(element, section, out var sets, out detail))
        {
            return null;
        }

        return new BuildingWizardDefinition(levelTable, chainField, levelField, chainTable, chainKeySuffix, upgradeTable, upgradeFromField,
            upgradeToField, variantTable, variantBuildingField, variantCultureField, variantSubcultureField, subcultureTable,
            subcultureCultureField, nameText, sets);
    }

    private static readonly string[] SetProperties =
    [
        "setJunctionTable", "setJunctionLevelField", "setJunctionChainField", "setJunctionSetField", "setJunctionExcludeField", "setTable",
        "setShownField", "setNameText",
    ];

    // The set fields are optional as a whole: with none there are no categories, with some all are required.
    private static bool TryGetSets(JsonElement element, string section, out BuildingSetDefinition? sets, out string detail)
    {
        sets = null;
        detail = string.Empty;
        if (SetProperties.All(name => !TryGetProperty(element, name, out var value) || value.ValueKind == JsonValueKind.Null))
        {
            return true;
        }

        if (!TryGetRequiredString(element, "setJunctionTable", out var junctionTable, out detail, section)
            || !TryGetRequiredString(element, "setJunctionLevelField", out var junctionLevelField, out detail, section)
            || !TryGetRequiredString(element, "setJunctionChainField", out var junctionChainField, out detail, section)
            || !TryGetRequiredString(element, "setJunctionSetField", out var junctionSetField, out detail, section)
            || !TryGetRequiredString(element, "setJunctionExcludeField", out var junctionExcludeField, out detail, section)
            || !TryGetRequiredString(element, "setTable", out var setTable, out detail, section)
            || !TryGetRequiredString(element, "setShownField", out var setShownField, out detail, section)
            || !TryGetNameText(element, section, "setNameText", out var nameText, out detail))
        {
            return false;
        }

        sets = new BuildingSetDefinition(junctionTable, junctionLevelField, junctionChainField, junctionSetField, junctionExcludeField, setTable,
            setShownField, nameText);
        return true;
    }

    private static TraitWizardDefinition? ParseTrait(JsonElement element, out string detail)
    {
        const string section = "trait";
        if (!TryGetRequiredString(element, "traitTable", out var traitTable, out detail, section)
            || !TryGetNameText(element, section, "nameText", out var nameText, out detail)
            || !TryGetOptionalString(element, "categoryField", out var categoryField, out detail)
            || !TryGetOptionalString(element, "hiddenField", out var hiddenField, out detail))
        {
            return null;
        }

        return new TraitWizardDefinition(traitTable, nameText, categoryField, hiddenField);
    }

    // A section that is absent or null is simply not offered; one that is present must be an object.
    private static bool TryGetSection(JsonElement root, string name, out JsonElement? section, out string detail)
    {
        section = null;
        detail = string.Empty;
        if (!TryGetProperty(root, name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            detail = name + " must be an object.";
            return false;
        }

        section = value;
        return true;
    }

    // A wizard names its objects by table and column only; a via is ignored.
    private static bool TryGetNameText(JsonElement section, string sectionName, string propertyName, out TextRef value, out string detail)
    {
        value = new TextRef(string.Empty, string.Empty);
        if (!TryGetTextRef(section, propertyName, out var text, out _, out detail, sectionName))
        {
            return false;
        }

        value = text!;
        return true;
    }
}

internal static class WizardNames
{
    /// <summary>Adds "table" if the graph does not know the table (and then skips its fields), else "table.field" for each unknown field; each entry once.</summary>
    internal static void Check(ReferenceGraph graph, string table, string[] fields, List<string> missing)
    {
        var definition = graph.Current(table);
        if (definition is null)
        {
            AddOnce(missing, table);
            return;
        }

        foreach (var field in fields)
        {
            if (!definition.Fields.Any(f => string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase)))
            {
                AddOnce(missing, table + "." + field);
            }
        }
    }

    private static void AddOnce(List<string> missing, string name)
    {
        if (!missing.Contains(name, StringComparer.Ordinal))
        {
            missing.Add(name);
        }
    }
}
