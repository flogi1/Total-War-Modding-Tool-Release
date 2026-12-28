using TotalWarModTool.Objects;

namespace TotalWarModTool.Catalog;

/// <summary>Which sources of the index a search looks at: the three kinds of source and the game texts.</summary>
public sealed record SearchScope(bool Project, bool Mods, bool Vanilla, bool Texts)
{
    public static readonly SearchScope All = new(true, true, true, true);
}

/// <summary>
/// The hits of one search in three groups. Each list holds at most <see cref="WorkspaceSearch.MaxHitsPerGroup"/> hits, sorted; the totals count
/// all hits of the group. TooShort: the query was below <see cref="WorkspaceSearch.MinQueryLength"/> characters and nothing was searched.
/// </summary>
public sealed record SearchResult(IReadOnlyList<IndexEntry> Objects, int ObjectsTotal, IReadOnlyList<IndexEntry> Rows, int RowsTotal,
    IReadOnlyList<LocIndexEntry> Texts, int TextsTotal, bool TooShort)
{
    public static readonly SearchResult Empty = new([], 0, [], 0, [], 0, false);
}

/// <summary>
/// The substring search over a <see cref="WorkspaceIndex"/> (spec 4.2b, 5.4). Pure: reads the index, changes nothing. The query is never a pattern,
/// every character is literal.
/// </summary>
public static class WorkspaceSearch
{
    public const int MinQueryLength = 2;
    public const int MaxHitsPerGroup = 200;

    /// <summary>The token is checked once per this many entries.</summary>
    public const int CancellationStride = 10_000;

    /// <summary>
    /// Objects: entries of an object table whose key or name contains the query. Rows: entries of every other table whose key contains it.
    /// Texts: game texts whose key or text contains it (case-insensitive, ordinal). Sorted per group by source (project, mod, vanilla), then by
    /// key ordinal. Throws only <see cref="OperationCanceledException"/>.
    /// </summary>
    public static SearchResult Run(WorkspaceIndex index, string query, SearchScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(scope);
        ct.ThrowIfCancellationRequested();

        query = query.Trim();
        if (query.Length < MinQueryLength)
        {
            return SearchResult.Empty with { TooShort = true };
        }

        var objects = new TopHits<IndexEntry>(CompareEntries);
        var rows = new TopHits<IndexEntry>(CompareEntries);
        var entries = index.Entries;
        var objectTables = index.ObjectTables;

        // The table name is one string instance per table: the set is asked once per run of entries of the same table.
        string? lastTable = null;
        var lastIsObject = false;
        for (var i = 0; i < entries.Count; i++)
        {
            if (i % CancellationStride == 0)
            {
                ct.ThrowIfCancellationRequested();
            }

            var entry = entries[i];
            if (!InScope(entry.Source, scope))
            {
                continue;
            }

            if (!ReferenceEquals(entry.Table, lastTable))
            {
                lastTable = entry.Table;
                lastIsObject = objectTables.Contains(entry.Table);
            }

            if (lastIsObject)
            {
                if (entry.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || (entry.Name is not null && entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    objects.Add(entry);
                }
            }
            else if (entry.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                rows.Add(entry);
            }
        }

        var texts = new TopHits<LocIndexEntry>(CompareTexts);
        if (scope.Texts)
        {
            var all = index.Texts;
            for (var i = 0; i < all.Count; i++)
            {
                if (i % CancellationStride == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                var text = all[i];
                if (InScope(text.Source, scope)
                    && (text.Key.Contains(query, StringComparison.OrdinalIgnoreCase) || text.Text.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    texts.Add(text);
                }
            }
        }

        return new SearchResult(objects.Hits, objects.Total, rows.Hits, rows.Total, texts.Hits, texts.Total, false);
    }

    private static bool InScope(SourceKind source, SearchScope scope) => source switch
    {
        SourceKind.Project => scope.Project,
        SourceKind.Mod => scope.Mods,
        _ => scope.Vanilla,
    };

    private static int Rank(SourceKind source) => source switch
    {
        SourceKind.Project => 0,
        SourceKind.Mod => 1,
        _ => 2,
    };

    private static int CompareEntries(IndexEntry a, IndexEntry b)
    {
        var bySource = Rank(a.Source).CompareTo(Rank(b.Source));
        return bySource != 0 ? bySource : string.CompareOrdinal(a.Key, b.Key);
    }

    private static int CompareTexts(LocIndexEntry a, LocIndexEntry b)
    {
        var bySource = Rank(a.Source).CompareTo(Rank(b.Source));
        return bySource != 0 ? bySource : string.CompareOrdinal(a.Key, b.Key);
    }

    /// <summary>
    /// Counts every hit and keeps the best <see cref="MaxHitsPerGroup"/> in sorted order by binary insertion. A hit that is not better than the
    /// last of a full buffer costs one comparison; equal hits keep their index order.
    /// </summary>
    private sealed class TopHits<T>(Comparison<T> compare)
    {
        private readonly List<T> hits = new(16);

        public IReadOnlyList<T> Hits => hits;

        public int Total { get; private set; }

        public void Add(T hit)
        {
            Total++;
            if (hits.Count == MaxHitsPerGroup && compare(hit, hits[^1]) >= 0)
            {
                return;
            }

            // First position whose element is greater than the hit: equal elements stay in front.
            int low = 0, high = hits.Count;
            while (low < high)
            {
                var mid = (low + high) >>> 1;
                if (compare(hits[mid], hit) <= 0)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid;
                }
            }

            hits.Insert(low, hit);
            if (hits.Count > MaxHitsPerGroup)
            {
                hits.RemoveAt(hits.Count - 1);
            }
        }
    }
}
