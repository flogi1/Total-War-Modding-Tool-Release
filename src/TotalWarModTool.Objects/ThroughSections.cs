using TotalWarModTool.Schema;

namespace TotalWarModTool.Objects;

/// <summary>A passed-through section the schema confirms. Table and ParentTable are spelled as the graph spells them (with suffix).</summary>
public sealed record ThroughSection(SectionRule Rule, string Table, string FieldName, string ParentTable, string ParentField);

/// <summary>Checks the through rules of a category against the schema.</summary>
public static class ThroughSections
{
    /// <summary>The through rules of the category the schema confirms, in rule order. Only the first through rule of a table and field counts. A rule that does not fit adds one line to problems and is left out. Never throws.</summary>
    public static IReadOnlyList<ThroughSection> Resolve(CategoryDefinition? category, ReferenceGraph graph, ICollection<string>? problems = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var sections = new List<ThroughSection>();
        if (category is null)
        {
            return sections;
        }

        var seen = new List<SectionRule>();
        foreach (var rule in category.Sections)
        {
            if (rule.Through is null)
            {
                continue;
            }

            // The first through rule of a section wins, also when the schema does not confirm it. Rules without through are not looked at,
            // unlike in ObjectText.RuleFor, where an earlier one would win.
            ThroughSection? section = null;
            string problem;
            if (seen.Any(earlier => SameTable(earlier.Table, rule.Table)
                && string.Equals(earlier.FieldName, rule.FieldName, StringComparison.OrdinalIgnoreCase)))
            {
                problem = "an earlier rule already passes this section through.";
            }
            else
            {
                seen.Add(rule);
                section = Check(category.RootTable, rule, rule.Through, graph, out problem);
            }

            if (section is null)
            {
                problems?.Add("through rule for '" + rule.Table + "." + rule.FieldName + "' skipped: " + problem);
            }
            else
            {
                sections.Add(section);
            }
        }

        return sections;
    }

    /// <summary>The confirmed through section of the table (names compare like ObjectText.RuleFor; a null field matches any), or null.</summary>
    public static ThroughSection? Find(CategoryDefinition? category, ReferenceGraph graph, string table, string? fieldName)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Resolve(category, graph).FirstOrDefault(section => SameTable(section.Table, table)
            && (fieldName is null || SameName(section.FieldName, fieldName)));
    }

    private static ThroughSection? Check(string rootName, SectionRule rule, ThroughRule through, ReferenceGraph graph, out string problem)
    {
        problem = string.Empty;
        var table = Canonical(graph, rule.Table);
        var parentTable = Canonical(graph, through.Table);
        var rootTable = Canonical(graph, rootName);

        var definition = graph.Current(table);
        var parent = graph.Current(parentTable);
        var root = graph.Current(rootTable);
        if (definition is null || parent is null || root is null)
        {
            problem = "table '" + (definition is null ? rule.Table : parent is null ? through.Table : rootName) + "' is not in the schema.";
            return null;
        }

        if (SameTable(parentTable, rootTable))
        {
            problem = "the parent table is the root table.";
            return null;
        }

        var parentKeys = graph.KeyFields(parentTable);
        if (parentKeys.Count != 1 || !ObjectCopy.IsText(parent.Fields[parentKeys[0]].Type))
        {
            problem = "the parent table needs exactly one key field, a text field.";
            return null;
        }

        var rootKeys = graph.KeyFields(rootTable);
        if (rootKeys.Count != 1)
        {
            problem = "the root table needs exactly one key field.";
            return null;
        }

        var parentKey = parent.Fields[parentKeys[0]].Name;
        var rootKey = root.Fields[rootKeys[0]].Name;

        var field = definition.Fields.FirstOrDefault(f => rule.FieldName is not null && SameName(f.Name, rule.FieldName));
        if (field is null || !PointsAt(graph, field, parentTable, parentKey))
        {
            problem = "the field does not point at the key of the parent table.";
            return null;
        }

        var parentFields = parent.Fields
            .Where(f => PointsAt(graph, f, rootTable, rootKey) && (through.FieldName is null || SameName(f.Name, through.FieldName)))
            .ToList();
        if (parentFields.Count != 1)
        {
            problem = parentFields.Count == 0
                ? "the parent table does not point at the key of the root."
                : "the parent table points at the root with several fields; through.field must name one.";
            return null;
        }

        // The block never shows the field on the root, so a row under the parent could not name its key.
        if (SameName(parentKey, parentFields[0].Name))
        {
            problem = "the key of the parent table is its field on the root.";
            return null;
        }

        if (definition.Fields.Any(f => PointsAt(graph, f, rootTable, rootKey)))
        {
            problem = "the table points at the key of the root itself.";
            return null;
        }

        return new ThroughSection(rule, table, field.Name, parentTable, parentFields[0].Name);
    }

    private static string Canonical(ReferenceGraph graph, string table) => graph.ResolveTableName(ObjectText.ShortTableName(table));

    private static bool PointsAt(ReferenceGraph graph, FieldDefinition field, string table, string column) =>
        field.Reference is { } reference && SameTable(graph.ResolveTableName(reference.Table), table) && SameName(reference.Column, column);

    private static bool SameTable(string a, string b) => SameName(ObjectText.ShortTableName(a), ObjectText.ShortTableName(b));

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
