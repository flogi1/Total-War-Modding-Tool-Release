using TotalWarModTool.GameCrash;

namespace TotalWarModTool.App;

internal enum GameCrashRun { Done, Cancelled, Failed }

/// <summary>
/// What the window shows. Read is null when nothing was read: a first run that was cancelled or failed. Result is null when the report could
/// not be read (Read.Status says why) and for Cancelled and Failed without an earlier result. Run: how the last run ended; after Cancelled or
/// Failed the rest is that of the run before. Outdated follows the silent checks; OutdatedWhenResolved stays what it was when Result was
/// looked up. ProjectChanged: the source is the active project and its build chain is not all done.
/// </summary>
internal sealed record GameCrashSnapshot(string ReportPath, ReportReadResult? Read, CrashResolveResult? Result, bool Outdated,
    bool OutdatedWhenResolved, bool ProjectChanged, GameCrashRun Run);
