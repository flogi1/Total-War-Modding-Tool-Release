using TotalWarModTool.Objects;

namespace TotalWarModTool.GameCrash;

public enum CrashResolveState { NoRow, PackNotFound, TableNotInSchema, RowNotFound, RowFound }

public enum RowNotFoundReason { None, NoSuchKey, TableWithoutKey }

/// <summary>
/// Order: the current load order without a root pack. OwnPackNames: the pack files the active project installs (empty without one).
/// OrderWithPack: the load order with the pack of this file name added as root pack, or null when no such pack is known.
/// OtherProjectPacks: pack file name to project name (the resolver ignores case, whatever the dictionary compares), for the projects that are not active.
/// RequiredFields: of every loaded category. CategoryTables: the root tables that have a category.
/// </summary>
public sealed record CrashResolveRequest(BadModsReport Report, LoadOrder Order, IReadOnlyCollection<string> OwnPackNames,
    Func<string, LoadOrder?> OrderWithPack, IReadOnlyDictionary<string, string> OtherProjectPacks,
    IReadOnlyList<RequiredField> RequiredFields, IReadOnlyCollection<string> CategoryTables);

/// <summary>
/// One row of the named source with the reported key. RowId: the table (as the graph spells it) and the formatted key cells.
/// KeyUncertain: matched through the joined values of several key fields. OverriddenBy: the later source whose row with the same key wins.
/// Findings: of the row check against the whole order. ObjectTargets: the objects that show the row, the best first (the row itself only when
/// its table has a category).
/// </summary>
public sealed record ResolvedRow(MergedRow Row, ObjectId RowId, bool KeyUncertain, TableSource? OverriddenBy,
    IReadOnlyList<RowFinding> Findings, IReadOnlyList<ObjectId> ObjectTargets);

/// <summary>
/// Order: the load order that was checked against (with the root pack when PackAdded). Table: as the graph spells it, null before
/// TableNotInSchema is passed. Source: the source of the named pack, null for NoRow and PackNotFound; Kind Project means the active project.
/// OtherProjectName: the project that builds the named pack but is not active. Rows is non-empty exactly for RowFound.
/// KeyUncertain: the reported table has several key fields, so the key was compared with their joined values, whether a row was found or not.
/// Problems: of the reported table over the whole order, then those only its view up to the named source has, then those of the target
/// tables behind an uncertain ReferenceNotFound, each once.
/// </summary>
public sealed record CrashResolveResult(CrashResolveState State, BadModsReport Report, LoadOrder Order, string? Table, TableSource? Source,
    string? OtherProjectName, bool PackAdded, RowNotFoundReason NotFoundReason, bool KeyUncertain, IReadOnlyList<ResolvedRow> Rows,
    IReadOnlyList<SourceProblem> Problems);
