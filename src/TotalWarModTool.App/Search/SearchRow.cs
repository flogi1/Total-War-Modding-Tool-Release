using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// One line of the hit list of the search (spec 5.4, 5.8): a group header, a hit (object, row, game text), or the "and K more" line at the end of
/// a capped group. Only hits can be opened.
/// </summary>
public abstract record SearchRow
{
    /// <summary>Hits open; headers and the "more" line do not and cannot be selected.</summary>
    public virtual bool IsHit => false;

    /// <summary>The head of a group: its title, the number of all its hits and of those shown. Text ("Objects (12)") is set by the view model.</summary>
    public sealed record Header(string Title, int Count, int Shown) : SearchRow
    {
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>
    /// The last line of a capped group: Count hits are not shown. Group is the title of the group, so the lines of two groups stay different
    /// items of the list. Text ("… and 3 more") is set by the view model.
    /// </summary>
    public sealed record More(string Group, int Count) : SearchRow
    {
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>A keyed row of an object table: opens the object.</summary>
    public sealed record ObjectHit(IndexEntry Entry) : KeyHit(Entry);

    /// <summary>A keyed row of any other table: opens the table at the row.</summary>
    public sealed record RowHit(IndexEntry Entry) : KeyHit(Entry);

    /// <summary>A game text: opens the loc file at its key.</summary>
    public sealed record TextHit(LocIndexEntry Entry) : SearchRow
    {
        public const int MaxShownChars = 120;

        public override bool IsHit => true;

        public string Key => Entry.Key;

        public SourceKind Source => Entry.Source;

        /// <summary>The text cut to <see cref="MaxShownChars"/> characters, control characters escaped.</summary>
        public string ShortText => DisplayText.Safe(Entry.Text, MaxShownChars, "…");
    }

    /// <summary>What object and row hits show: key, name, source and the short table name.</summary>
    public abstract record KeyHit(IndexEntry Entry) : SearchRow
    {
        public override bool IsHit => true;

        public string Key => Entry.Key;

        public string? Name => Entry.Name;

        public bool HasName => !string.IsNullOrEmpty(Entry.Name);

        public SourceKind Source => Entry.Source;

        public string PackName => Entry.PackName;

        public string TableName => ObjectText.ShortTableName(Entry.Table);
    }
}
