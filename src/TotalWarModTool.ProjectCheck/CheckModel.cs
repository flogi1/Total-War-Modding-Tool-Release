using TotalWarModTool.Launch;
using TotalWarModTool.Objects;

namespace TotalWarModTool.ProjectCheck;

/// <summary>Alert: asks before the start unless ignored. Hint: shown only.</summary>
public enum CheckLevel { Alert, Hint }

/// <summary>
/// What an ignored finding is recognised by (spec 5.4). EntryPath is set only for a table without key, where KeyValues is empty.
/// Table, Field and EntryPath compare ignoring case, KeyValues and Value ordinal.
/// </summary>
public sealed record FindingIdentity(string Table, IReadOnlyList<string> KeyValues, string? EntryPath, string? Field, string Value,
    RowFindingKind Kind)
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public bool Equals(FindingIdentity? other) =>
        other is not null
        && Kind == other.Kind
        && Names.Equals(Table, other.Table)
        && Names.Equals(Field, other.Field)
        && Names.Equals(EntryPath, other.EntryPath)
        && string.Equals(Value, other.Value, StringComparison.Ordinal)
        && KeyValues.SequenceEqual(other.KeyValues, StringComparer.Ordinal);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind);
        hash.Add(Table, Names);
        hash.Add(Field, Names);
        hash.Add(EntryPath, Names);
        hash.Add(Value, StringComparer.Ordinal);
        foreach (var key in KeyValues)
        {
            hash.Add(key, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}

public sealed record CheckFinding(RowFinding Finding, CheckLevel Level, FindingIdentity Identity);

/// <summary>A row with at least one finding. Row tells apart the rows of a table without key. ObjectTargets: at most one.</summary>
public sealed record CheckedRow(string Table, IReadOnlyList<string> KeyValues, MergedRow Row,
    IReadOnlyList<CheckFinding> Findings, IReadOnlyList<ObjectId> ObjectTargets);

/// <summary>RowCount: every checked row. UncheckedReferences: the ReferenceUnchecked findings, which are only counted.</summary>
public sealed record CheckedProject(LaunchProjectInfo Project, int RowCount, int UncheckedReferences, IReadOnlyList<CheckedRow> Rows)
{
    /// <summary>The alerts that are not ignored: what the question before the start counts.</summary>
    public int OpenAlerts(Func<FindingIdentity, bool> isIgnored)
    {
        ArgumentNullException.ThrowIfNull(isIgnored);
        return Rows.SelectMany(static r => r.Findings).Count(f => f.Level == CheckLevel.Alert && !isIgnored(f.Identity));
    }
}

/// <summary>
/// UncertainBecause: the problems behind missing references that are only hints because a source could not be read; not empty means the
/// references were not checked completely (spec 5.3).
/// </summary>
public sealed record ProjectCheckResult(IReadOnlyList<CheckedProject> Projects, IReadOnlyList<SourceProblem> Problems,
    IReadOnlyList<SourceProblem> UncertainBecause, IReadOnlyList<ResolvedEntry> MissingEntries);
