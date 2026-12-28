using TotalWarModTool.Objects;

namespace TotalWarModTool.Catalog;

/// <summary>
/// The identity of a section rule (spec 5.11 A): its table and, as in <see cref="SectionRule"/>, the field that points at the root or null for
/// every section of the table. Both parts compare ignoring case.
/// </summary>
public sealed record SectionKey(string Table, string? FieldName)
{
    public bool Equals(SectionKey? other) =>
        other is not null
        && string.Equals(Table, other.Table, StringComparison.OrdinalIgnoreCase)
        && string.Equals(FieldName, other.FieldName, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(
        Table is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Table),
        FieldName is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(FieldName));
}

/// <summary>
/// One row of the target table that can be attached to a section. Name is the loc text, null when it is missing. Source and PackName tell
/// where the merged row comes from. Category is "" when the rule declares none or the row has none.
/// </summary>
public sealed record Candidate(string Key, string? Name, SourceKind Source, string PackName, string Category, FactionAssignment Faction);

/// <summary>
/// The candidates of one section over a load order (spec 5.3). TargetTable is the table the candidates come from ("" when the section has
/// none). Categories and Cultures are the distinct values that occur, sorted ordinal (a culture without name text carries its key as name).
/// Present holds the keys the object already has in the section. Problems are English texts on the rule and its faction path. Signature is
/// the state of the tables and loc texts the set was built from ("" when nothing was built).
/// </summary>
public sealed record CandidateSet(string TargetTable, IReadOnlyList<Candidate> Candidates, IReadOnlyList<string> Categories,
    IReadOnlyList<(string Key, string Name)> Cultures, IReadOnlySet<string> Present, IReadOnlyList<string> Problems, string Signature);
