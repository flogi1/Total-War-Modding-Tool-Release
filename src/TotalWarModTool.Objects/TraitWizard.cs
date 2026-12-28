using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects;

/// <summary>A trait offered as a template. Name is its game text (null without one); Category is the raw cell text of the category field (null
/// without that field); Hidden is true when the hidden field of the trait says so.</summary>
public sealed record TraitTemplate(string Key, string? Name, string? Category, bool Hidden);

/// <summary>The trait wizard (spec 5.8): lists the traits as templates and composes the copy of one. It has no game rule of its own: the levels of a trait
/// are copied by the copy rule of <see cref="ObjectCopy.Rename"/>.</summary>
public static class TraitWizard
{
    private const string TableSuffix = "_tables";

    /// <summary>
    /// Every row of the trait table (each key once). Name = loc text of the first key (ordinal) with the prefix
    /// "&lt;NameText.Table without _tables&gt;_&lt;NameText.Column&gt;_&lt;trait key&gt;_", null without one; sorted by Name ?? Key (OrdinalIgnoreCase, then Key ordinal).
    /// Category and Hidden come from the fields the definition names; a field the table lacks gives null and false.
    /// Empty when the table has no definition or no key field.
    /// </summary>
    public static IReadOnlyList<TraitTemplate> Templates(TraitWizardDefinition definition, MergedTable traits, LocTable loc)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(traits);
        ArgumentNullException.ThrowIfNull(loc);
        if (traits.Definition is null || traits.KeyFields.Count == 0)
        {
            return [];
        }

        var prefix = StripSuffix(definition.NameText.Table) + "_" + definition.NameText.Column + "_";
        var categoryField = definition.CategoryField is { } category ? traits.FieldIndex(category) : -1;
        var hiddenField = definition.HiddenField is { } hidden ? traits.FieldIndex(hidden) : -1;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var templates = new Dictionary<string, TraitTemplate>(StringComparer.Ordinal);
        foreach (var row in traits.Rows)
        {
            var key = Text(traits, row, traits.KeyFields[0]);
            if (!seen.Add(key))
            {
                continue;
            }

            var names = loc.KeysWithPrefix(prefix + key + "_");
            templates.Add(key, new TraitTemplate(key, names.Count > 0 && loc.TryGet(names[0], out var name) ? name.Text : null,
                categoryField < 0 ? null : Text(traits, row, categoryField),
                hiddenField >= 0 && string.Equals(Text(traits, row, hiddenField), "true", StringComparison.Ordinal)));
        }

        // The order of the other wizard lists.
        return BuildingCatalog.Sorted(templates.Values.Select(t => new WizardChoice(t.Key, t.Name))).Select(c => templates[c.Key]).ToList();
    }

    /// <summary>The copy of a trait (<see cref="ObjectCopy.Rename"/> of the template) with nameSuffix appended to the level names (the texts of the NameText column).</summary>
    public static CopyResult Compose(TraitWizardDefinition definition, CopyResult traitCopy, string nameSuffix)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(traitCopy);
        ArgumentNullException.ThrowIfNull(nameSuffix);
        return ObjectCopy.AppendToTexts(traitCopy, definition.NameText.Table, definition.NameText.Column, nameSuffix);
    }

    private static string Text(MergedTable table, MergedRow row, int field) => CellText.Format(table.Definition!.Fields[field].Type, row.Cells[field]);

    private static string StripSuffix(string table) =>
        table.EndsWith(TableSuffix, StringComparison.OrdinalIgnoreCase) ? table[..^TableSuffix.Length] : table;
}
