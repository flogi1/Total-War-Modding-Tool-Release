using TotalWarModTool.Storage;

namespace TotalWarModTool.Session;

/// <summary>One object in the history of an object tab: the table, the key values of the row and the pack the chain started from (null: none).</summary>
public sealed record SessionObjectRef(string Table, IReadOnlyList<string> KeyValues, string? RootPackPath);

/// <summary>The part of an object tab that is stored. History has at least one entry; Position indexes it.</summary>
public sealed record SessionObjectTab(IReadOnlyList<SessionObjectRef> History, int Position);

/// <summary>
/// One open tab: the entry <paramref name="EntryPath"/> inside the pack at <paramref name="PackPath"/>. An object tab has the pack path
/// "object:&lt;table&gt;", the id of its current entry as entry path and <paramref name="Object"/> set; it is null for a file tab.
/// </summary>
public sealed record SessionTab(string PackPath, string EntryPath, SessionObjectTab? Object = null);

/// <summary>
/// What is restored after a restart: open tabs, the active tab (index, -1 without tabs), the expanded packs and the filter state
/// (the hidden categories and the hidden file origins; the values are stored as they are, unknown ones are pruned by the caller).
/// </summary>
public sealed record SessionState(
    IReadOnlyList<SessionTab> Tabs,
    int ActiveTab,
    IReadOnlyList<string> ExpandedPacks,
    IReadOnlyList<string> HiddenCategories,
    IReadOnlyList<string> HiddenOrigins)
{
    /// <summary>A state without any filter: nothing hidden.</summary>
    public SessionState(IReadOnlyList<SessionTab> tabs, int activeTab, IReadOnlyList<string> expandedPacks)
        : this(tabs, activeTab, expandedPacks, [], [])
    {
    }

    public static SessionState Empty { get; } = new([], -1, [], [], []);
}

public sealed record SessionLoadResult(SessionState State, LoadStatus Status, string? BadCopyPath);
