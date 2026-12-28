namespace TotalWarModTool.Launch;

public enum PlaysetEntryKind { Pack, Project }

/// <summary>
/// One mod in a playset: a pack file the game finds by name (optionally remembering its Workshop item), or a project of the tool whose
/// built pack is resolved at launch. Only the fields of its kind are set. An entry is identified by kind and key (pack name or project id).
/// Record equality is ordinal on <see cref="PackName"/>, while the store's duplicate check and the planner match pack names
/// case-insensitively. Callers map catalog packs to entries through <c>ResolvedEntry.Entry</c>, never by constructing an entry from the catalog name.
/// </summary>
public sealed record PlaysetEntry(PlaysetEntryKind Kind, string? PackName, string? WorkshopId, Guid? ProjectId)
{
    public static PlaysetEntry Pack(string packName, string? workshopId) => new(PlaysetEntryKind.Pack, packName, workshopId, null);

    public static PlaysetEntry Project(Guid id) => new(PlaysetEntryKind.Project, null, null, id);
}

/// <summary>A named, ordered list of mods. The order is the load order.</summary>
public sealed record Playset(Guid Id, string Name, IReadOnlyList<PlaysetEntry> Entries)
{
    // The generated equality would compare the entry list by reference; two playsets with the same entries in the same order are equal.
    public bool Equals(Playset? other)
    {
        return other is not null && Id == other.Id && Name == other.Name && Entries.SequenceEqual(other.Entries);
    }

    public override int GetHashCode() => HashCode.Combine(Id, Name, Entries.Count);
}
