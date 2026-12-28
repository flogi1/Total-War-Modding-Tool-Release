using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Operations;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Catalog;

/// <summary>
/// Lists the candidates of one section (spec 5.3): every row of the table the candidate field of the section references, with its loc name,
/// source, category and culture. A built set is cached per (root table, matched section rule) as long as the signature of the target table,
/// the faction path tables, the faction tables of the profile and the loc texts is unchanged. Reads only. Safe for concurrent calls: the
/// cache is locked, and two calls that miss it at the same time may each build (the last one stays cached).
/// </summary>
public sealed class CandidateProvider
{
    private const int ProgressStep = 1000;

    private readonly GameSchema _schema;
    private readonly ReferenceGraph _graph;
    private readonly TableStore _tables;
    private readonly LocStore _loc;
    private readonly FactionProfile? _factions;
    private readonly object _gate = new();
    private readonly Dictionary<CacheKey, (string Signature, CandidateSet Set)> _cache = [];

    /// <summary>Without <paramref name="factions"/> every candidate has <see cref="FactionAssignment.Unknown"/> and no culture is listed.</summary>
    public CandidateProvider(GameSchema schema, ReferenceGraph graph, TableStore tables, LocStore loc, FactionProfile? factions)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(loc);
        _schema = schema;
        _graph = graph;
        _tables = tables;
        _loc = loc;
        _factions = factions;
    }

    /// <summary>
    /// The candidates of the section of the category. The section table may be spelled with or without "_tables"; the rule that decides is
    /// the one <see cref="ObjectText.RuleFor"/> picks for the block. A section without rule, without candidates or whose candidate field has
    /// no reference gives an empty set with one problem. The candidate key is the column the candidate field references (the first key field
    /// when the target table lacks that column). Present is taken from the sections of <paramref name="view"/> with the same table (and field,
    /// when the section names one); empty without view. Reports progress every 1000 rows and at the end. Throws only
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    public CandidateSet Get(CategoryDefinition category, SectionKey section, ObjectView? view, LoadOrder order, IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(category);
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(order);
        ct.ThrowIfCancellationRequested();

        // One canonical name for the rule lookup, the schema, the view and the cache: "main_units" and "main_units_tables" are the same table.
        var table = _graph.ResolveTableName(ObjectText.ShortTableName(section.Table));
        var rule = ObjectText.RuleFor(category, table, section.FieldName);
        if (rule is null)
        {
            return Failed("no rule for section " + section.Table + (section.FieldName is null ? "" : "." + section.FieldName));
        }

        if (rule.Candidates is not { } candidates)
        {
            return Failed("section has no candidates");
        }

        var field = _graph.Current(table)?.Fields.FirstOrDefault(f => string.Equals(f.Name, candidates.FieldName, StringComparison.OrdinalIgnoreCase));
        if (field?.Reference is not { } reference)
        {
            return Failed("field '" + candidates.FieldName + "' of " + table + " has no reference");
        }

        var target = _graph.ResolveTableName(reference.Table);
        var present = PresentKeys(view, table, section.FieldName, candidates.FieldName);
        var signature = Signature(target, candidates, order, ct);
        // Keyed by the rule, not the section: (t, null) and (t, "building") that the same rule decides share one entry.
        var key = new CacheKey(category.RootTable, table, rule.FieldName);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var cached) && cached.Signature == signature)
            {
                return cached.Set with { Present = present };
            }
        }

        var set = Build(target, reference.Column, candidates, signature, order, progress, ct);
        lock (_gate)
        {
            _cache[key] = (signature, set);
        }

        return set with { Present = present };
    }

    /// <summary>Drops every cached set.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _cache.Clear();
        }
    }

    private CandidateSet Build(string target, string keyColumn, CandidateRule rule, string signature, LoadOrder order,
        IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var table = _tables.Get(target, order, ct);
        if (table.Definition is not { } definition || table.KeyFields.Count == 0)
        {
            return new CandidateSet(target, [], [], [], EmptyPresent(), ["target table " + target + " has no definition or no key field"], signature);
        }

        var problems = new List<string>();
        var keyIndex = table.FieldIndex(keyColumn);
        if (keyIndex < 0)
        {
            keyIndex = table.KeyFields[0];
        }

        var loc = _loc.Get(order, ct);
        var names = CandidateNames.For(rule, table, definition, loc, out var namesProblem);
        if (namesProblem is not null)
        {
            problems.Add(namesProblem);
        }

        var categoryIndex = rule.CategoryField is null ? -1 : table.FieldIndex(rule.CategoryField);
        if (rule.CategoryField is not null && categoryIndex < 0)
        {
            problems.Add("categoryField '" + rule.CategoryField + "' is not a field of " + target);
        }

        // A resolver keeps a snapshot of the tables it walked: one per build, never shared.
        var resolver = _factions is null ? null : new FactionResolver(_factions, _schema, _graph, _tables, order, ct);
        var rows = table.Rows;
        var candidates = new List<Candidate>(rows.Count);
        var categories = new SortedSet<string>(StringComparer.Ordinal);
        var cultureKeys = new SortedSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var candidateKey = Cell(definition, row, keyIndex);
            var name = names.Of(row, candidateKey);
            var category = CategoryOf(rule, definition, row, categoryIndex, candidateKey);
            if (category.Length > 0)
            {
                categories.Add(category);
            }

            var faction = resolver?.Resolve(candidateKey, rule.FactionPath) ?? FactionAssignment.Unknown;
            // Every culture, not only the primary one: the culture filter matches on CultureKeys (spec 5.3).
            cultureKeys.UnionWith(faction.CultureKeys);

            var source = row.Provenance.Source;
            candidates.Add(new Candidate(candidateKey, name, source.Kind, source.Name, category, faction));
            var done = index + 1;
            if (done % ProgressStep == 0)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new OperationProgress(done, rows.Count, target));
            }
        }

        if (rows.Count % ProgressStep != 0 || rows.Count == 0)
        {
            progress?.Report(new OperationProgress(rows.Count, rows.Count, target));
        }

        var culturePrefix = _factions?.CultureNameText is { } cultureText ? CandidateNames.LocPrefix(cultureText) : null;
        var cultures = cultureKeys
            .Select(k => (k, culturePrefix is not null && loc.TryGet(culturePrefix + k, out var text) ? text.Text : k))
            .ToList();
        problems.AddRange(resolver?.Problems ?? []);
        return new CandidateSet(target, candidates, categories.ToList(), cultures, EmptyPresent(), problems, signature);
    }

    /// <summary>The cell of the category field, or the word after the first marker in the key up to the next '_'; "" when neither gives one.</summary>
    private static string CategoryOf(CandidateRule rule, TableDefinition definition, MergedRow row, int categoryIndex, string candidateKey)
    {
        if (rule.CategoryField is not null)
        {
            return categoryIndex < 0 ? "" : Cell(definition, row, categoryIndex);
        }

        if (string.IsNullOrEmpty(rule.CategoryKeyMarker))
        {
            return "";
        }

        var at = candidateKey.IndexOf(rule.CategoryKeyMarker, StringComparison.Ordinal);
        if (at < 0)
        {
            return "";
        }

        var start = at + rule.CategoryKeyMarker.Length;
        var end = candidateKey.IndexOf('_', start);
        return end < 0 ? candidateKey[start..] : candidateKey[start..end];
    }

    /// <summary>
    /// The target table, every table of the faction path, the culture, subculture and faction tables of the profile (the resolver reads them for
    /// prefix tokens and cultures) and the loc texts, one line each.
    /// </summary>
    private string Signature(string target, CandidateRule rule, LoadOrder order, CancellationToken ct)
    {
        var parts = new List<string> { _tables.SignatureOf(target, order, ct) };
        IEnumerable<string> walked = rule.FactionPath.Select(static h => h.Table);
        if (_factions is not null)
        {
            walked = walked.Concat([_factions.CultureTable, _factions.SubcultureTable, _factions.FactionTable]);
        }

        foreach (var table in walked.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            parts.Add(_tables.SignatureOf(table, order, ct));
        }

        parts.Add(_loc.SignatureOf(order, ct));
        return string.Join("\n", parts);
    }

    /// <summary>The values of the candidate field in the view sections of the canonical table (and of the section field, when one is given).</summary>
    private static HashSet<string> PresentKeys(ObjectView? view, string table, string? sectionField, string fieldName)
    {
        var present = EmptyPresent();
        if (view is null)
        {
            return present;
        }

        foreach (var viewSection in view.Sections)
        {
            if (!string.Equals(viewSection.SourceTable, table, StringComparison.OrdinalIgnoreCase)
                || (sectionField is not null && !string.Equals(viewSection.FieldName, sectionField, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            foreach (var row in viewSection.Rows)
            {
                if (row.Fields.FirstOrDefault(f => string.Equals(f.Name, fieldName, StringComparison.OrdinalIgnoreCase)) is { } value)
                {
                    present.Add(value.Text);
                }
            }
        }

        return present;
    }

    private static string Cell(TableDefinition definition, MergedRow row, int index) => CellText.Format(definition.Fields[index].Type, row.Cells[index]);

    private static HashSet<string> EmptyPresent() => new(StringComparer.Ordinal);

    private static CandidateSet Failed(string problem) => new("", [], [], [], EmptyPresent(), [problem], "");

    /// <summary>The cache key: the root table, the canonical section table and the field of the matched rule (null for every field), ignoring case.</summary>
    private readonly record struct CacheKey(string RootTable, string Table, string? RuleField)
    {
        public bool Equals(CacheKey other) =>
            string.Equals(RootTable, other.RootTable, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Table, other.Table, StringComparison.OrdinalIgnoreCase)
            && string.Equals(RuleField, other.RuleField, StringComparison.OrdinalIgnoreCase);

        public override int GetHashCode() => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(RootTable),
            StringComparer.OrdinalIgnoreCase.GetHashCode(Table),
            RuleField is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(RuleField));
    }
}
