using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Catalog;

/// <summary>
/// Maps a candidate key to a culture (spec 5.3): first through the declared reference chain over the merged tables, else through the
/// prefix token of a subculture inside the key, else no culture. One resolver per load order and call; not thread-safe.
/// </summary>
public sealed class FactionResolver
{
    private const char PathSeparator = '\u0001';
    private const char HopSeparator = '\u0002';

    private readonly FactionProfile _profile;
    private readonly GameSchema _schema;
    private readonly ReferenceGraph _graph;
    private readonly TableStore _tables;
    private readonly LoadOrder _order;
    private readonly CancellationToken _cancellationToken;
    // Every merged table this resolver walks, asked from the store once: TableStore.Get stats every source per call.
    private readonly Dictionary<string, MergedTable> _merged = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _prefixTokens = new(StringComparer.Ordinal);
    private readonly List<(string Inner, string Tail, string Culture)> _tokenPatterns = [];
    private readonly Dictionary<string, string?> _targetByPath = new(StringComparer.Ordinal);
    private readonly List<string> _problems = [];

    /// <summary>
    /// Loads the subculture table of the profile to build <see cref="PrefixTokens"/>; other tables are loaded on first use. Each table is asked
    /// from the store once per resolver, so all candidates resolve against the same state of the files.
    /// </summary>
    public FactionResolver(FactionProfile profile, GameSchema schema, ReferenceGraph graph, TableStore tables, LoadOrder order, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(order);
        _profile = profile;
        _schema = schema;
        _graph = graph;
        _tables = tables;
        _order = order;
        _cancellationToken = ct;
        BuildPrefixTokens();
    }

    /// <summary>Prefix token (the text after the profile's prefix marker in a subculture key, up to the next '_') → culture key. The first subculture of a token wins.</summary>
    public IReadOnlyDictionary<string, string> PrefixTokens => _prefixTokens;

    /// <summary>Declaration errors of the faction paths seen so far, as English texts; one per distinct path.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>
    /// The culture of the candidate: the chain over <paramref name="path"/> when it gives a culture (Chain, or Ambiguous with the most frequent
    /// culture), else the prefix token in the key (Prefix, or Ambiguous without culture for several tokens), else <see cref="FactionAssignment.Unknown"/>.
    /// An empty path skips the chain; a path with a table the schema has no definition for, or whose last take does not reference a faction,
    /// subculture or culture table, is recorded in <see cref="Problems"/> and skipped too.
    /// </summary>
    public FactionAssignment Resolve(string candidateKey, IReadOnlyList<FactionHop> path)
    {
        ArgumentNullException.ThrowIfNull(candidateKey);
        ArgumentNullException.ThrowIfNull(path);
        if (string.IsNullOrWhiteSpace(candidateKey))
        {
            return FactionAssignment.Unknown;
        }

        if (path.Count > 0 && ValidTargetTable(path) is { } target && ResolveChain(candidateKey, path, target) is { } chain)
        {
            return chain;
        }

        return ResolvePrefix(candidateKey);
    }

    /// <summary>
    /// The culture key a value of the table stands for: a faction through its subculture, a subculture through its culture field, a culture is
    /// itself. Table names compare ignoring case. Null for any other table and for a row that does not exist.
    /// </summary>
    public string? NormalizeToCulture(string table, string value)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(value);
        if (IsTable(table, _profile.CultureTable))
        {
            return value;
        }

        if (IsTable(table, _profile.SubcultureTable))
        {
            return Lookup(Table(_profile.SubcultureTable), value, _profile.SubcultureCultureField);
        }

        if (IsTable(table, _profile.FactionTable))
        {
            var subculture = Lookup(Table(_profile.FactionTable), value, _profile.FactionSubcultureField);
            return subculture is null ? null : Lookup(Table(_profile.SubcultureTable), subculture, _profile.SubcultureCultureField);
        }

        return null;
    }

    /// <summary>The table the take field of the last hop references (canonical name, see <see cref="ReferenceGraph.ResolveTableName"/>); null for an empty path or an unknown table, field or reference.</summary>
    public static string? LastHopTargetTable(IReadOnlyList<FactionHop> path, GameSchema schema, ReferenceGraph graph)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(graph);
        if (path.Count == 0)
        {
            return null;
        }

        var last = path[^1];
        var field = graph.Current(last.Table)?.Fields.FirstOrDefault(f => string.Equals(f.Name, last.Take, StringComparison.OrdinalIgnoreCase));
        return field?.Reference is { } reference ? graph.ResolveTableName(reference.Table) : null;
    }

    private void BuildPrefixTokens()
    {
        var marker = _profile.PrefixMarker;
        var subcultures = Table(_profile.SubcultureTable);
        var cultureIndex = subcultures.FieldIndex(_profile.SubcultureCultureField);
        if (string.IsNullOrEmpty(marker) || subcultures.KeyFields.Count == 0 || cultureIndex < 0)
        {
            return;
        }

        var definition = subcultures.Definition!;
        var keyIndex = subcultures.KeyFields[0];
        foreach (var row in subcultures.Rows)
        {
            var key = CellText.Format(definition.Fields[keyIndex].Type, row.Cells[keyIndex]);
            var at = key.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0)
            {
                continue;
            }

            var start = at + marker.Length;
            var end = key.IndexOf('_', start);
            var token = end < 0 ? key[start..] : key[start..end];
            var culture = CellText.Format(definition.Fields[cultureIndex].Type, row.Cells[cultureIndex]);
            if (token.Length == 0 || culture.Length == 0 || !_prefixTokens.TryAdd(token, culture))
            {
                continue;
            }

            _tokenPatterns.Add(("_" + token + "_", "_" + token, culture));
        }
    }

    /// <summary>
    /// The validated target table of the path, checked once per distinct path; null (and one problem) when a hop names a table without
    /// definition or the last take is no faction, subculture or culture table.
    /// </summary>
    private string? ValidTargetTable(IReadOnlyList<FactionHop> path)
    {
        var pathKey = string.Join(PathSeparator, path.Select(static h => h.Table + HopSeparator + h.Join + HopSeparator + h.Take));
        if (_targetByPath.TryGetValue(pathKey, out var known))
        {
            return known;
        }

        // A hop table without current definition is a declaration error; a hop column the definition lacks is not (older files, no hit).
        if (path.FirstOrDefault(h => _graph.Current(h.Table) is null) is { } unknown)
        {
            _problems.Add("factionPath names table '" + unknown.Table + "', which has no definition in the schema.");
            _targetByPath[pathKey] = null;
            return null;
        }

        var target = LastHopTargetTable(path, _schema, _graph);
        if (target is null || !(IsTable(target, _profile.FactionTable) || IsTable(target, _profile.SubcultureTable) || IsTable(target, _profile.CultureTable)))
        {
            var last = path[^1];
            _problems.Add("factionPath ends in '" + last.Table + "." + last.Take + "', which does not reference a faction, subculture or culture table.");
            target = null;
        }

        _targetByPath[pathKey] = target;
        return target;
    }

    /// <summary>Null when the chain gives no culture: a hop without hit, a column the merged table lacks, or values that map to no culture.</summary>
    private FactionAssignment? ResolveChain(string candidateKey, IReadOnlyList<FactionHop> path, string targetTable)
    {
        IReadOnlyCollection<string> values = [candidateKey];
        foreach (var hop in path)
        {
            var table = Table(hop.Table);
            var joinIndex = table.FieldIndex(hop.Join);
            var takeIndex = table.FieldIndex(hop.Take);
            if (joinIndex < 0 || takeIndex < 0)
            {
                return null;
            }

            var takeType = table.Definition!.Fields[takeIndex].Type;
            var next = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in values)
            {
                foreach (var row in table.FindByField(joinIndex, value))
                {
                    var text = CellText.Format(takeType, row.Cells[takeIndex]);
                    if (text.Length > 0)
                    {
                        next.Add(text);
                    }
                }
            }

            if (next.Count == 0)
            {
                return null;
            }

            values = next;
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            if (NormalizeToCulture(targetTable, value) is { } culture)
            {
                counts[culture] = counts.GetValueOrDefault(culture) + 1;
            }
        }

        if (counts.Count == 0)
        {
            return null;
        }

        var cultures = counts.Keys.Order(StringComparer.Ordinal).ToArray();
        if (cultures.Length == 1)
        {
            return new FactionAssignment(cultures[0], FactionOrigin.Chain, cultures);
        }

        var best = counts.OrderByDescending(static c => c.Value).ThenBy(static c => c.Key, StringComparer.Ordinal).First().Key;
        return new FactionAssignment(best, FactionOrigin.Ambiguous, cultures);
    }

    /// <summary>One matching token gives Prefix; several tokens give Ambiguous without primary culture, listing the cultures of all of them.</summary>
    private FactionAssignment ResolvePrefix(string candidateKey)
    {
        var matches = 0;
        var cultures = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (inner, tail, tokenCulture) in _tokenPatterns)
        {
            if (!candidateKey.Contains(inner, StringComparison.Ordinal) && !candidateKey.EndsWith(tail, StringComparison.Ordinal))
            {
                continue;
            }

            matches++;
            cultures.Add(tokenCulture);
        }

        return matches switch
        {
            0 => FactionAssignment.Unknown,
            1 => new FactionAssignment(cultures.Min, FactionOrigin.Prefix, [.. cultures]),
            _ => new FactionAssignment(null, FactionOrigin.Ambiguous, [.. cultures]),
        };
    }

    /// <summary>The merged table, asked from the store on first use only.</summary>
    private MergedTable Table(string name)
    {
        if (!_merged.TryGetValue(name, out var table))
        {
            table = _tables.Get(name, _order, _cancellationToken);
            _merged[name] = table;
        }

        return table;
    }

    /// <summary>The field of the row whose first key field equals the key; null when the table has no key, lacks the field, has no such row or the cell is empty.</summary>
    private static string? Lookup(MergedTable table, string key, string field)
    {
        var fieldIndex = table.FieldIndex(field);
        if (table.KeyFields.Count == 0 || fieldIndex < 0)
        {
            return null;
        }

        var rows = table.FindByField(table.KeyFields[0], key);
        if (rows.Count == 0)
        {
            return null;
        }

        var text = CellText.Format(table.Definition!.Fields[fieldIndex].Type, rows[0].Cells[fieldIndex]);
        return text.Length == 0 ? null : text;
    }

    private static bool IsTable(string table, string profileTable) => string.Equals(table, profileTable, StringComparison.OrdinalIgnoreCase);
}
