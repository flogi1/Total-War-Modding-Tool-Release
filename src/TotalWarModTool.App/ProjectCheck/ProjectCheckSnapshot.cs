using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.ProjectCheck;

namespace TotalWarModTool.App;

internal enum ProjectCheckRun { Done, Cancelled, Failed }

/// <summary>
/// What the window shows. Result, Warnings, Files and MissingActive are of the last finished run; Run is how the last run ended. Result is
/// null until one has finished. Warnings: those of the passes that explain findings (a missing mod, no used_mods.txt), each once.
/// MissingActive: the name of the active project when a check on request left it out because it cannot be loaded; null when it is a missing
/// entry of the result already.
/// </summary>
internal sealed record ProjectCheckSnapshot(DateTimeOffset CheckedAt, Playset? Playset, ProjectCheckResult? Result,
    IReadOnlyList<LoadOrderWarning> Warnings, CheckedFiles? Files, bool Stale, ProjectCheckRun Run, string? MissingActive = null);
