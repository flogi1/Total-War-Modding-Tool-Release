using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects;

/// <summary>
/// The lines of a new row without the section's indent: line 0 is the row head (relative indent 0), field lines carry two leading spaces
/// (relative indent 1). CursorLine and CursorColumn are relative to Lines.
/// </summary>
public sealed record CandidateLines(IReadOnlyList<string> Lines, int CursorLine, int CursorColumn);

/// <summary>Text for the editor to insert: a new row with a catalog candidate, and the head of an empty section (spec 5.7, 5.8).</summary>
public static partial class ObjectText
{
    private const string FieldLineIndent = "  ";

    /// <summary>
    /// A new row of the section with <paramref name="candidateKey"/> in <paramref name="candidateField"/>, in the form the parser reads back as
    /// exactly one new row:
    /// a sentence row (the pattern with the candidate in its placeholder; a candidate the pattern does not name goes on a field line below
    /// the pattern; below the key lines a field line with the default text for every other field whose default text is not empty, in schema
    /// order, as a rendered row of the block shows it), a junction row (the key alone), or a list row (the empty key fields and the candidate on
    /// the head, a field line with the default text for every other field). Key fields the line does not carry get a field line with an empty
    /// value, except an integer key that a sentence omits (the diff opens it). The cursor stands behind the first empty field line that is not
    /// an open integer key, otherwise at the end of line 0. The section table may be spelled with or without "_tables"; an unknown table gives
    /// "candidateField = candidateKey". A <paramref name="template"/> (field name → text, spec Vorbelegen 5.3) gives a field that is no key and not
    /// on the head its value instead of the default text; an empty template value acts like an empty default. Without it the text is as before.
    /// A <paramref name="parentValue"/> makes it a row of a passed-through section, whose <paramref name="rootFieldName"/> names the parent row:
    /// always a list row, whatever the rule or the form of the table, with "rootFieldName = parentValue", the candidate and every key field
    /// (empty otherwise) on the head, in schema order.
    /// </summary>
    public static CandidateLines RenderCandidateLine(ReferenceGraph graph, CategoryDefinition? category, string sectionTable, string rootFieldName,
        string candidateField, string candidateKey, IReadOnlyDictionary<string, string>? template = null, string? parentValue = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(sectionTable);
        ArgumentNullException.ThrowIfNull(rootFieldName);
        ArgumentNullException.ThrowIfNull(candidateField);
        ArgumentNullException.ThrowIfNull(candidateKey);

        // Spelled with or without "_tables", like the catalog helpers.
        sectionTable = graph.ResolveTableName(ShortTableName(sectionTable));
        var definition = graph.Current(sectionTable);
        if (definition is null)
        {
            var line = candidateField + " = " + candidateKey;
            if (parentValue is not null)
            {
                line = rootFieldName + " = " + parentValue + Gap + line;
            }

            return new CandidateLines([line], 0, line.Length);
        }

        var rule = RuleFor(category, sectionTable, rootFieldName);
        IReadOnlyList<PatternPart>? pattern = parentValue is null && rule is { Mode: SectionMode.Sentence, Pattern: { } text }
            && TryParsePattern(text, out var parts)
            ? parts
            : null;

        // The names line 0 carries or that never get a field line.
        var onHead = new List<string> { rootFieldName };
        var fieldLines = new List<(string Text, bool CursorTarget)>();
        string head;
        if (parentValue is not null)
        {
            // The parent field and the candidate stand on the head even when the schema has them as no key.
            var assignments = definition.Fields
                .Where(field => field.IsKey || Contains([rootFieldName, candidateField], field.Name))
                .Select(field => field.Name + " = " + (Contains([field.Name], rootFieldName) ? parentValue
                    : Contains([field.Name], candidateField) ? candidateKey
                    : string.Empty));
            head = string.Join(Gap, assignments);
            AddDefaultLines(definition, [rootFieldName, candidateField], fieldLines, keepEmpty: true, template);
        }
        else if (pattern is not null)
        {
            head = SentenceHead(definition, pattern, rootFieldName, candidateField, candidateKey, onHead, template);
            if (!Contains(onHead, candidateField))
            {
                fieldLines.Add((FieldLineIndent + candidateField + " = " + candidateKey, false));
                onHead.Add(candidateField);
            }

            AddKeyLines(definition, onHead, fieldLines, skipOpenIntegerKeys: true);
            // An empty default stays out like an empty field of a rendered row; the parser gives the row the defaults either way.
            AddDefaultLines(definition, onHead, fieldLines, keepEmpty: false, template);
        }
        else if (graph.IsJunction(sectionTable))
        {
            head = candidateKey;
            onHead.Add(candidateField);
            AddKeyLines(definition, onHead, fieldLines, skipOpenIntegerKeys: false);
        }
        else
        {
            var assignments = definition.Fields
                .Where(field => field.IsKey && !Contains([rootFieldName, candidateField], field.Name))
                .Select(field => field.Name + " = ")
                .Append(candidateField + " = " + candidateKey);
            head = string.Join(Gap, assignments);
            AddDefaultLines(definition, [rootFieldName, candidateField], fieldLines, keepEmpty: true, template);
        }

        var lines = new List<string> { head };
        lines.AddRange(fieldLines.Select(line => line.Text));
        var target = fieldLines.FindIndex(line => line.CursorTarget);
        return target < 0
            ? new CandidateLines(lines, 0, head.Length)
            : new CandidateLines(lines, target + 1, fieldLines[target].Text.Length);
    }

    /// <summary>
    /// The token the parser reads as a section head: the short table name, with "." and the field when the table points at the root with more
    /// than one field (the parser then requires the field). The section table may be spelled with or without "_tables".
    /// </summary>
    public static string RenderSectionHead(ReferenceGraph graph, string rootTable, string sectionTable, string fieldName)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(rootTable);
        ArgumentNullException.ThrowIfNull(sectionTable);
        ArgumentNullException.ThrowIfNull(fieldName);

        // Spelled with or without "_tables", like the catalog helpers.
        sectionTable = graph.ResolveTableName(ShortTableName(sectionTable));
        var name = ShortTableName(sectionTable);
        var references = graph.Incoming(rootTable).Count(reference => string.Equals(reference.SourceTable, sectionTable, StringComparison.OrdinalIgnoreCase));
        return references > 1 ? name + "." + fieldName : name;
    }

    /// <summary>
    /// The pattern with the candidate in its placeholder; the other placeholders get the default text of their field, except key fields and
    /// the root field, which stay empty (an open integer key stays open, an empty reference key stays visible as an error).
    /// </summary>
    private static string SentenceHead(TableDefinition definition, IReadOnlyList<PatternPart> pattern, string rootFieldName, string candidateField,
        string candidateKey, List<string> named, IReadOnlyDictionary<string, string>? template)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var part in pattern)
        {
            if (!part.IsPlaceholder)
            {
                sb.Append(part.Text);
                continue;
            }

            named.Add(part.Text);
            if (string.Equals(part.Text, candidateField, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(candidateKey);
            }
            else if (definition.Fields.FirstOrDefault(f => string.Equals(f.Name, part.Text, StringComparison.OrdinalIgnoreCase)) is { IsKey: false } field
                && !string.Equals(field.Name, rootFieldName, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(ValueText(field, template));
            }
        }

        return sb.ToString();
    }

    /// <summary>"  key = " for every key field the row does not carry yet; the row is identified by them, so the diff needs them even when empty.</summary>
    private static void AddKeyLines(TableDefinition definition, List<string> carried, List<(string Text, bool CursorTarget)> fieldLines,
        bool skipOpenIntegerKeys)
    {
        foreach (var field in definition.Fields)
        {
            if (!field.IsKey || Contains(carried, field.Name))
            {
                continue;
            }

            var open = field.Type is FieldType.I32 or FieldType.I64 && field.Reference is null;
            if (open && skipOpenIntegerKeys)
            {
                continue;
            }

            fieldLines.Add((FieldLineIndent + field.Name + " = ", !open));
        }
    }

    /// <summary>
    /// "  name = default" for every field that is no key and not carried, in schema order; an empty default is the cursor target. Without
    /// <paramref name="keepEmpty"/> a field whose default text is empty gets no line.
    /// </summary>
    private static void AddDefaultLines(TableDefinition definition, IReadOnlyList<string> carried, List<(string Text, bool CursorTarget)> fieldLines,
        bool keepEmpty, IReadOnlyDictionary<string, string>? template)
    {
        foreach (var field in definition.Fields)
        {
            if (field.IsKey || Contains(carried, field.Name))
            {
                continue;
            }

            var value = ValueText(field, template);
            if (value.Length > 0 || keepEmpty)
            {
                fieldLines.Add((FieldLineIndent + field.Name + " = " + value, value.Length == 0));
            }
        }
    }

    private static bool Contains(IEnumerable<string> names, string name) =>
        names.Any(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase));

    // The template value of the field (its name ignoring case), else the default text.
    private static string ValueText(FieldDefinition field, IReadOnlyDictionary<string, string>? template)
    {
        if (template is not null)
        {
            if (template.TryGetValue(field.Name, out var value))
            {
                return value;
            }

            foreach (var (name, text) in template)
            {
                if (string.Equals(name, field.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return text;
                }
            }
        }

        return DefaultText(field.Type);
    }

    private static string DefaultText(FieldType type) => type == FieldType.Unsupported ? string.Empty : CellText.Format(type, CellText.DefaultValue(type));
}
