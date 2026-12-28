namespace TotalWarModTool.Catalog;

/// <summary>How the culture of a candidate was found (spec 5.3).</summary>
public enum FactionOrigin
{
    /// <summary>The declared reference chain gives exactly one culture.</summary>
    Chain,

    /// <summary>The key holds exactly one prefix token of a subculture; a best guess.</summary>
    Prefix,

    /// <summary>The chain gives several cultures, or the key holds several prefix tokens.</summary>
    Ambiguous,

    /// <summary>Neither the chain nor the prefix gives a culture.</summary>
    None,
}

/// <summary>
/// The culture of a candidate. CultureKey is the primary culture (the most frequent of an ambiguous chain, ties to the ordinal-smallest key); it is
/// null for <see cref="FactionOrigin.None"/> and for an ambiguous prefix. CultureKeys holds every distinct culture found, ordinal ascending: one
/// for Chain and Prefix, all of them for Ambiguous, none for None. Two assignments are equal when their keys are equal in order.
/// </summary>
public sealed record FactionAssignment(string? CultureKey, FactionOrigin Origin, IReadOnlyList<string> CultureKeys)
{
    public static readonly FactionAssignment Unknown = new(null, FactionOrigin.None, []);

    public bool Equals(FactionAssignment? other) =>
        other is not null
        && string.Equals(CultureKey, other.CultureKey, StringComparison.Ordinal)
        && Origin == other.Origin
        && CultureKeys.SequenceEqual(other.CultureKeys, StringComparer.Ordinal);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(CultureKey, StringComparer.Ordinal);
        hash.Add(Origin);
        foreach (var key in CultureKeys)
        {
            hash.Add(key, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}
