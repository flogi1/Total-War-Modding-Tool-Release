using TotalWarModTool.Objects;

namespace TotalWarModTool.Catalog;

/// <summary>
/// One keyed row of the load order. Key is the key value, or for several key fields the values joined with
/// <see cref="ObjectId.DisplayKeySeparator"/> (the form of <see cref="ObjectId.DisplayKey"/>; <see cref="WorkspaceIndex.IdOf"/> reads it back). Name is the display name for rows of an object table, null for every other table and when no loc text exists.
/// Table is one shared string instance per table.
/// </summary>
public sealed record IndexEntry(string Table, string Key, SourceKind Source, string PackName, string? Name);

/// <summary>One game text of the load order: the loc key, the text and the kind of the source the text won from.</summary>
public sealed record LocIndexEntry(string Key, string Text, SourceKind Source);
