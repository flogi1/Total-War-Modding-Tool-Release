using System.Text.Json;
using TotalWarModTool.GameProfiles;
using static TotalWarModTool.Objects.JsonReading;

namespace TotalWarModTool.Objects;

public enum SectionMode
{
    List,
    Sentence,
}

/// <summary>The parent section of a passed-through section: its table and, when the table points at the root with several fields, its field.</summary>
public sealed record ThroughRule(string Table, string? FieldName);

/// <summary>
/// FieldName null means every section of the table. Pattern holds {fieldName} placeholders for Sentence.
/// For one section the first matching rule (in file order) wins: a rule with FieldName null matches every section of its table, so later rules for that table are ignored.
/// CopyOwned ("copy": "owned"): the rows of the section belong to the object and are copied with it (spec 5.8).
/// Candidates (optional, file version 2): how the rows that can be attached to this section are found and shown.
/// Through (optional): the rows of the section point at a row of another section of the same object instead of at the root; FieldName is then
/// the field that holds that row's key.
/// </summary>
public sealed record SectionRule(string Table, string? FieldName, string? TitleKey, SectionMode Mode, string? Pattern, bool Hidden,
    bool CopyOwned = false, CandidateRule? Candidates = null)
{
    public ThroughRule? Through { get; init; }
}

/// <summary>One step on the way from a candidate to its faction: in Table, the row whose Join field holds the candidate key; Take is the field handed on.</summary>
public sealed record FactionHop(string Table, string Join, string Take);

/// <summary>
/// FieldName is the field of the section table that holds the candidate key. NameText is the loc column that names a candidate, reached through the
/// table NameVia when the key is not the key of NameText.Table itself. At most one of CategoryField (a field of the candidate table) and
/// CategoryKeyMarker (a marker inside the candidate key) says how candidates are grouped. FactionPath leads from a candidate to its faction.
/// Prefill ("prefill": true): a new row of the section takes the values of a template row of the same candidate (spec Vorbelegen 5.1).
/// </summary>
public sealed record CandidateRule(string FieldName, TextRef? NameText, string? NameVia, string? CategoryField, string? CategoryKeyMarker,
    IReadOnlyList<FactionHop> FactionPath)
{
    public bool Prefill { get; init; }
}

/// <summary>An explanation text for a field of a table; Certain false marks it as a best guess that is shown as such.</summary>
public sealed record Explanation(string Table, string Field, string TextKey, bool Certain);

/// <summary>
/// A field the game needs a value in although the schema allows it empty (for example a reference no vanilla row leaves empty); an empty value is a
/// warning. Certain false marks the rule as a best guess.
/// </summary>
public sealed record RequiredField(string Table, string Field, bool Certain);

/// <summary>
/// A field of Table that holds a key into a loc table: the text of key K is the loc entry named Prefix + K (spec 5.1). Text is not checked
/// against the schema because the loc tables are missing there.
/// </summary>
public sealed record CategoryTextField(string Table, string Field, TextRef Text)
{
    private const string TablesSuffix = "_tables";

    /// <summary>The loc key prefix: the text table without a trailing "_tables", an underscore, the text column and an underscore.</summary>
    public string Prefix { get; } =
        (Text.Table.EndsWith(TablesSuffix, StringComparison.Ordinal) ? Text.Table[..^TablesSuffix.Length] : Text.Table) + "_" + Text.Column + "_";
}

/// <summary>RequiredFields (optional, file version 2): fields an object row must not leave empty, see <see cref="RequiredField"/>.</summary>
public sealed record CategoryDefinition(string RootTable, string TitleKey, IReadOnlyList<SectionRule> Sections, IReadOnlyList<Explanation> Explanations)
{
    public IReadOnlyList<RequiredField> RequiredFields { get; init; } = [];

    /// <summary>TextFields (optional): fields whose value is a key into a loc table, see <see cref="CategoryTextField"/>.</summary>
    public IReadOnlyList<CategoryTextField> TextFields { get; init; } = [];

    /// <summary>
    /// RootKeyRows (optional): tables the single key of the root references and that need a row of their own for it. A copy adds that row
    /// (spec 2026-12-23, trait_info).
    /// </summary>
    public IReadOnlyList<string> RootKeyRows { get; init; } = [];

    /// <summary>The text field entry for the field of the table (spelled as the category spells it), or null; names ignore case.</summary>
    public CategoryTextField? TextFieldOf(string table, string field) =>
        TextFields.FirstOrDefault(t => string.Equals(t.Table, table, StringComparison.OrdinalIgnoreCase) && string.Equals(t.Field, field, StringComparison.OrdinalIgnoreCase));

    /// <summary>The names (as the category spells them) of the text fields of the table whose prefix is exactly <paramref name="prefix"/>; the table ignores case.</summary>
    public IReadOnlyList<string> FieldsWithPrefix(string table, string prefix) =>
        TextFields
            .Where(t => string.Equals(t.Table, table, StringComparison.OrdinalIgnoreCase) && string.Equals(t.Prefix, prefix, StringComparison.Ordinal))
            .Select(t => t.Field)
            .ToList();

    /// <summary>Whether the field of the table (spelled as the category spells it) must not be empty; names ignore case.</summary>
    public bool IsRequired(string table, string field) =>
        RequiredFields.Any(r => string.Equals(r.Table, table, StringComparison.OrdinalIgnoreCase) && string.Equals(r.Field, field, StringComparison.OrdinalIgnoreCase));
}

public sealed record CategoryProblem(string FileName, string Detail);

public sealed record CategoryLoadResult(IReadOnlyDictionary<string, CategoryDefinition> ByRootTable, IReadOnlyList<CategoryProblem> Problems);

/// <summary>Loads the category files that shape how an object kind is shown. A broken file becomes a problem, it never throws.</summary>
public static class CategoryDefinitions
{
    public const int SchemaVersion = 2;
    public const int MinSchemaVersion = 1;
    public const int MaxFactionHops = 3;

    /// <summary>Loads every top-level *.json of the folder in ordinal name order; a null, blank or missing folder gives an empty result. Never throws.</summary>
    public static CategoryLoadResult LoadAll(string folder)
    {
        var byRoot = new Dictionary<string, CategoryDefinition>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<CategoryProblem>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return new CategoryLoadResult(byRoot, problems);
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(folder, "*.json", SearchOption.TopDirectoryOnly);
        }
        catch (IOException ex)
        {
            problems.Add(new CategoryProblem(folder, "Category folder cannot be listed: " + ex.Message));
            return new CategoryLoadResult(byRoot, problems);
        }
        catch (UnauthorizedAccessException ex)
        {
            problems.Add(new CategoryProblem(folder, "Category folder cannot be listed: " + ex.Message));
            return new CategoryLoadResult(byRoot, problems);
        }

        var names = files.Select(Path.GetFileName).OfType<string>().ToList();
        names.Sort(StringComparer.Ordinal);

        foreach (var name in names)
        {
            var category = TryLoad(Path.Combine(folder, name), out var detail);
            if (category is null)
            {
                problems.Add(new CategoryProblem(name, detail));
            }
            else if (!byRoot.TryAdd(category.RootTable, category))
            {
                problems.Add(new CategoryProblem(name, "Root table '" + category.RootTable + "' is already defined by an earlier file."));
            }
        }

        return new CategoryLoadResult(byRoot, problems);
    }

    private static CategoryDefinition? TryLoad(string path, out string detail)
    {
        string text;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
        }
        catch (IOException ex)
        {
            detail = "File cannot be read: " + ex.Message;
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            detail = "File cannot be read: " + ex.Message;
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            return Parse(document.RootElement, out detail);
        }
        catch (JsonException ex)
        {
            detail = "Not valid JSON: " + ex.Message;
            return null;
        }
        catch (InvalidOperationException ex)
        {
            // JsonElement.GetString() throws this for a lone escaped surrogate, which JsonDocument.Parse accepts.
            detail = "Contains text that is not valid Unicode: " + ex.Message;
            return null;
        }
    }

    private static CategoryDefinition? Parse(JsonElement root, out string detail)
    {
        detail = string.Empty;
        if (root.ValueKind != JsonValueKind.Object)
        {
            detail = "The category must be a JSON object.";
            return null;
        }

        if (!TryGetProperty(root, "schemaVersion", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var versionNumber)
            || versionNumber < MinSchemaVersion
            || versionNumber > SchemaVersion)
        {
            detail = "schemaVersion is missing or not " + MinSchemaVersion + " to " + SchemaVersion + ".";
            return null;
        }

        if (!TryGetRequiredString(root, "rootTable", out var rootTable, out detail)
            || !TryGetRequiredString(root, "titleKey", out var titleKey, out detail))
        {
            return null;
        }

        var rules = new List<SectionRule>();
        if (TryGetProperty(root, "sections", out var sections) && sections.ValueKind != JsonValueKind.Null)
        {
            if (sections.ValueKind != JsonValueKind.Array)
            {
                detail = "sections must be an array.";
                return null;
            }

            var index = 0;
            foreach (var item in sections.EnumerateArray())
            {
                var rule = ParseRule(item, index, out detail);
                if (rule is null)
                {
                    return null;
                }

                rules.Add(rule);
                index++;
            }
        }

        if (!TryCheckThroughParents(rules, out detail)
            || !TryParseExplanations(root, out var explanations, out detail)
            || !TryParseRequiredFields(root, out var required, out detail)
            || !TryParseTextFields(root, out var textFields, out detail)
            || !TryParseRootKeyRows(root, out var rootKeyRows, out detail))
        {
            return null;
        }

        return new CategoryDefinition(rootTable, titleKey, rules, explanations) 
        {
            RequiredFields = required,
            TextFields = textFields,
            RootKeyRows = rootKeyRows,
        };
    }

    // The parent section must be copied with the object, or a copy would leave the passed-through rows behind.
    private static bool TryCheckThroughParents(IReadOnlyList<SectionRule> rules, out string detail)
    {
        detail = string.Empty;
        for (var index = 0; index < rules.Count; index++)
        {
            var through = rules[index].Through;
            if (through is null)
            {
                continue;
            }

            var hasParent = rules.Any(parent => parent.Through is null && parent.CopyOwned
                && string.Equals(ObjectText.ShortTableName(parent.Table), ObjectText.ShortTableName(through.Table), StringComparison.OrdinalIgnoreCase)
                && (through.FieldName is null || parent.FieldName is null
                    || string.Equals(parent.FieldName, through.FieldName, StringComparison.OrdinalIgnoreCase)));
            if (!hasParent)
            {
                detail = "sections[" + index + "]: through.table needs a section rule with copy \"owned\" that is not passed through itself.";
                return false;
            }
        }

        return true;
    }

    private static bool TryParseRequiredFields(JsonElement root, out List<RequiredField> required, out string detail)
    {
        required = [];
        detail = string.Empty;
        if (!TryGetProperty(root, "requiredFields", out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            detail = "requiredFields must be an array.";
            return false;
        }

        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var where = "requiredFields[" + index + "]: ";
            if (item.ValueKind != JsonValueKind.Object)
            {
                detail = where + "must be an object.";
                return false;
            }

            if (!TryGetRequiredString(item, "table", out var table, out detail)
                || !TryGetRequiredString(item, "field", out var field, out detail))
            {
                detail = where + detail;
                return false;
            }

            if (!TryGetCertain(item, out var certain))
            {
                detail = where + "certain must be true or false.";
                return false;
            }

            required.Add(new RequiredField(table, field, certain));
            index++;
        }

        return true;
    }

    private static bool TryParseTextFields(JsonElement root, out List<CategoryTextField> textFields, out string detail)
    {
        textFields = [];
        detail = string.Empty;
        if (!TryGetProperty(root, "textFields", out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            detail = "textFields must be an array.";
            return false;
        }

        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var where = "textFields[" + index + "]: ";
            if (item.ValueKind != JsonValueKind.Object)
            {
                detail = where + "must be an object.";
                return false;
            }

            // The text table is deliberately not checked against the schema (spec 5.1).
            if (!TryGetRequiredString(item, "table", out var table, out detail)
                || !TryGetRequiredString(item, "field", out var field, out detail)
                || !TryGetTextRef(item, "text", out var text, out _, out detail)
                || text is null)
            {
                detail = where + detail;
                return false;
            }

            if (textFields.Any(t => string.Equals(t.Table, table, StringComparison.OrdinalIgnoreCase) && string.Equals(t.Field, field, StringComparison.OrdinalIgnoreCase)))
            {
                detail = where + "the field '" + table + "." + field + "' is already a text field.";
                return false;
            }

            textFields.Add(new CategoryTextField(table, field, text));
            index++;
        }

        return true;
    }

    private static bool TryParseRootKeyRows(JsonElement root, out List<string> tables, out string detail)
    {
        tables = [];
        detail = string.Empty;
        if (!TryGetProperty(root, "rootKeyRows", out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (array.ValueKind != JsonValueKind.Array
            || array.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString())))
        {
            detail = "rootKeyRows must be an array of table names.";
            return false;
        }

        tables = array.EnumerateArray().Select(item => item.GetString()!).ToList();
        return true;
    }

    // "certain" is optional and false when missing or null.
    private static bool TryGetCertain(JsonElement item, out bool certain)
    {
        certain = false;
        if (!TryGetProperty(item, "certain", out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return false;
        }

        certain = element.GetBoolean();
        return true;
    }

    private static bool TryParseExplanations(JsonElement root, out List<Explanation> explanations, out string detail)
    {
        explanations = [];
        detail = string.Empty;
        if (!TryGetProperty(root, "explanations", out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            detail = "explanations must be an array.";
            return false;
        }

        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var where = "explanations[" + index + "]: ";
            if (item.ValueKind != JsonValueKind.Object)
            {
                detail = where + "must be an object.";
                return false;
            }

            if (!TryGetRequiredString(item, "table", out var table, out detail)
                || !TryGetRequiredString(item, "field", out var field, out detail)
                || !TryGetRequiredString(item, "textKey", out var textKey, out detail))
            {
                detail = where + detail;
                return false;
            }

            if (!TryGetCertain(item, out var certain))
            {
                detail = where + "certain must be true or false.";
                return false;
            }

            explanations.Add(new Explanation(table, field, textKey, certain));
            index++;
        }

        return true;
    }

    private static SectionRule? ParseRule(JsonElement item, int index, out string detail)
    {
        var where = "sections[" + index + "]: ";
        if (item.ValueKind != JsonValueKind.Object)
        {
            detail = where + "must be an object.";
            return null;
        }

        if (!TryGetRequiredString(item, "table", out var table, out detail)
            || !TryGetOptionalString(item, "field", out var fieldName, out detail)
            || !TryGetOptionalString(item, "titleKey", out var titleKey, out detail)
            || !TryGetOptionalString(item, "pattern", out var pattern, out detail))
        {
            detail = where + detail;
            return null;
        }

        var mode = SectionMode.List;
        if (TryGetProperty(item, "mode", out var modeElement) && modeElement.ValueKind != JsonValueKind.Null)
        {
            var modeText = modeElement.ValueKind == JsonValueKind.String ? modeElement.GetString() : null;
            if (string.Equals(modeText, "list", StringComparison.OrdinalIgnoreCase))
            {
                mode = SectionMode.List;
            }
            else if (string.Equals(modeText, "sentence", StringComparison.OrdinalIgnoreCase))
            {
                mode = SectionMode.Sentence;
            }
            else
            {
                detail = where + "mode must be \"list\" or \"sentence\".";
                return null;
            }
        }

        if (mode == SectionMode.Sentence)
        {
            if (pattern is null)
            {
                detail = where + "pattern is required for mode \"sentence\".";
                return null;
            }

            if (!ObjectText.TryParsePattern(pattern, out var parts))
            {
                detail = where + "pattern has an unclosed or empty {placeholder}.";
                return null;
            }

            for (var i = 1; i < parts.Count; i++)
            {
                if (parts[i].IsPlaceholder && parts[i - 1].IsPlaceholder)
                {
                    detail = where + "pattern has two placeholders without text between them.";
                    return null;
                }
            }
        }

        var hidden = false;
        if (TryGetProperty(item, "hidden", out var hiddenElement) && hiddenElement.ValueKind != JsonValueKind.Null)
        {
            if (hiddenElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                detail = where + "hidden must be true or false.";
                return null;
            }

            hidden = hiddenElement.GetBoolean();
        }

        var copyOwned = false;
        if (TryGetProperty(item, "copy", out var copyElement) && copyElement.ValueKind != JsonValueKind.Null)
        {
            if (copyElement.ValueKind != JsonValueKind.String || !string.Equals(copyElement.GetString(), "owned", StringComparison.OrdinalIgnoreCase))
            {
                detail = where + "copy must be \"owned\".";
                return null;
            }

            copyOwned = true;
        }

        if (hidden && copyOwned)
        {
            detail = where + "a hidden section cannot be copied.";
            return null;
        }

        CandidateRule? candidates = null;
        if (TryGetProperty(item, "candidates", out var candidatesElement) && candidatesElement.ValueKind != JsonValueKind.Null)
        {
            if (hidden)
            {
                detail = where + "a hidden section cannot have candidates.";
                return null;
            }

            candidates = ParseCandidates(candidatesElement, out detail);
            if (candidates is null)
            {
                detail = where + detail;
                return null;
            }
        }

        ThroughRule? through = null;
        if (TryGetProperty(item, "through", out var throughElement) && throughElement.ValueKind != JsonValueKind.Null)
        {
            through = ParseThrough(throughElement, out detail);
            if (through is null)
            {
                detail = where + detail;
                return null;
            }

            var conflict = fieldName is null ? "through needs field."
                : hidden ? "a hidden section cannot be passed through."
                : copyOwned ? "a passed-through section cannot be copied."
                : mode == SectionMode.Sentence ? "a passed-through section must be a list."
                : null;
            if (conflict is not null)
            {
                detail = where + conflict;
                return null;
            }
        }

        detail = string.Empty;
        return new SectionRule(table, fieldName, titleKey, mode, pattern, hidden, copyOwned, candidates) { Through = through };
    }

    private static ThroughRule? ParseThrough(JsonElement element, out string detail)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            detail = "through must be an object.";
            return null;
        }

        if (!TryGetRequiredString(element, "table", out var table, out detail, "through"))
        {
            return null;
        }

        if (!TryGetOptionalString(element, "field", out var fieldName, out detail))
        {
            detail = "through." + detail;
            return null;
        }

        return new ThroughRule(table, fieldName);
    }

    private static CandidateRule? ParseCandidates(JsonElement element, out string detail)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            detail = "candidates must be an object.";
            return null;
        }

        if (!TryGetRequiredString(element, "field", out var fieldName, out detail))
        {
            detail = "candidates." + detail;
            return null;
        }

        TextRef? nameText = null;
        string? nameVia = null;
        if (TryGetProperty(element, "nameText", out var nameTextElement) && nameTextElement.ValueKind != JsonValueKind.Null
            && !TryGetTextRef(element, "nameText", out nameText, out nameVia, out detail))
        {
            detail = "candidates." + detail;
            return null;
        }

        if (!TryGetOptionalString(element, "categoryField", out var categoryField, out detail)
            || !TryGetOptionalString(element, "categoryKeyMarker", out var categoryKeyMarker, out detail))
        {
            detail = "candidates." + detail;
            return null;
        }

        if (categoryField is not null && categoryKeyMarker is not null)
        {
            detail = "candidates has both categoryField and categoryKeyMarker; use one.";
            return null;
        }

        var prefill = false;
        if (TryGetProperty(element, "prefill", out var prefillElement) && prefillElement.ValueKind != JsonValueKind.Null)
        {
            if (prefillElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                detail = "candidates.prefill must be true or false.";
                return null;
            }

            prefill = prefillElement.GetBoolean();
        }

        var path = ParseFactionPath(element, out detail);
        return path is null ? null : new CandidateRule(fieldName, nameText, nameVia, categoryField, categoryKeyMarker, path) { Prefill = prefill };
    }

    private static List<FactionHop>? ParseFactionPath(JsonElement candidates, out string detail)
    {
        var path = new List<FactionHop>();
        detail = string.Empty;
        if (!TryGetProperty(candidates, "factionPath", out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return path;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            detail = "candidates.factionPath must be an array.";
            return null;
        }

        if (array.GetArrayLength() > MaxFactionHops)
        {
            detail = "candidates.factionPath has more than " + MaxFactionHops + " hops.";
            return null;
        }

        var index = 0;
        foreach (var hop in array.EnumerateArray())
        {
            var where = "candidates.factionPath[" + index + "].";
            if (hop.ValueKind != JsonValueKind.Object)
            {
                detail = "candidates.factionPath[" + index + "] must be an object.";
                return null;
            }

            if (!TryGetRequiredString(hop, "table", out var table, out detail)
                || !TryGetRequiredString(hop, "join", out var join, out detail)
                || !TryGetRequiredString(hop, "take", out var take, out detail))
            {
                detail = where + detail;
                return null;
            }

            path.Add(new FactionHop(table, join, take));
            index++;
        }

        return path;
    }
}
