using TotalWarModTool.Objects;

namespace TotalWarModTool.Catalog;

/// <summary>
/// The templates for new rows of a section table over a load order (spec Vorbelegen 5.2), read through the table store and cached per table,
/// candidate field and root field as long as the signature of the table stays the same. Thread-safe; reads tables, so it runs on a pool thread.
/// </summary>
public sealed class RowTemplateSource
{
    private static readonly IReadOnlyDictionary<string, RowTemplate> Empty = new Dictionary<string, RowTemplate>();

    private readonly ReferenceGraph _graph;
    private readonly TableStore _tables;
    private readonly object _gate = new();
    private readonly Dictionary<(string Table, string Field, string Root), (string Signature, IReadOnlyDictionary<string, RowTemplate> Templates)> _cache = [];

    public RowTemplateSource(ReferenceGraph graph, TableStore tables)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(tables);
        _graph = graph;
        _tables = tables;
    }

    /// <summary>
    /// The templates of the section table (spelled with or without "_tables") by candidate key; empty for an unknown table or candidate field.
    /// Throws only <see cref="OperationCanceledException"/>.
    /// </summary>
    public IReadOnlyDictionary<string, RowTemplate> For(string table, string candidateField, string? rootField, LoadOrder order, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(candidateField);
        ArgumentNullException.ThrowIfNull(order);
        ct.ThrowIfCancellationRequested();

        var canonical = _graph.ResolveTableName(ObjectText.ShortTableName(table));
        if (_graph.Current(canonical) is not { } definition)
        {
            return Empty;
        }

        var fieldIndex = -1;
        for (var i = 0; i < definition.Fields.Count && fieldIndex < 0; i++)
        {
            if (string.Equals(definition.Fields[i].Name, candidateField, StringComparison.OrdinalIgnoreCase))
            {
                fieldIndex = i;
            }
        }

        if (fieldIndex < 0)
        {
            return Empty;
        }

        var key = (canonical.ToLowerInvariant(), definition.Fields[fieldIndex].Name.ToLowerInvariant(), rootField?.ToLowerInvariant() ?? string.Empty);
        var signature = _tables.SignatureOf(canonical, order, ct);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var cached) && cached.Signature == signature)
            {
                return cached.Templates;
            }
        }

        var merged = _tables.Get(canonical, order, ct);
        // The merged table may be read with an older layout; the templates are made over the definition it carries.
        var templates = merged.Definition is { } mergedDefinition && merged.FieldIndex(candidateField) is var index and >= 0
            ? RowTemplates.Compute(mergedDefinition, merged.Rows, index, rootField)
            : Empty;
        lock (_gate)
        {
            _cache[key] = (signature, templates);
        }

        return templates;
    }
}
