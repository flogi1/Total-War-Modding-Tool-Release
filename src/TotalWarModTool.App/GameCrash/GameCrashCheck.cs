using TotalWarModTool.GameCrash;
using TotalWarModTool.Objects;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>Stamp: of Read.Fingerprint, null without one. Outdated is false when it was not asked for.</summary>
internal sealed record GameCrashStatus(ReportReadResult Read, ReportStamp? Stamp, bool Outdated);

/// <summary>The silent check of the crash report of the game: what the badge needs to know. Writes nothing.</summary>
internal static class GameCrashCheck
{
    private const int MaxBadge = 99;

    /// <summary>
    /// Reads the report; when it is readable and names a pack and withStaleness says so for its stamp, tells whether the pack file the
    /// order loads is gone or newer than the report. A report that names no pack, or a pack nobody knows, is never outdated.
    /// Touches the disk. Never throws for file problems.
    /// </summary>
    public static GameCrashStatus Run(string reportPath, OrderCapture capture, Func<ReportStamp?, bool> withStaleness)
    {
        var read = BadModsReportFile.Read(reportPath);
        var stamp = StampOf(read);

        // The order reads files: it is only built for a report that can be outdated.
        var outdated = read is { Status: ReportReadStatus.Ok, Report.PackFile: not null }
            && withStaleness(stamp)
            && IsOutdated(read, capture.Order(), capture);
        return new GameCrashStatus(read, stamp, outdated);
    }

    /// <summary>The stamp of the file that was read; null when there was none to take.</summary>
    public static ReportStamp? StampOf(ReportReadResult read) =>
        read.Fingerprint is { } fingerprint ? new ReportStamp(fingerprint.Length, fingerprint.LastWriteTimeUtc) : null;

    /// <summary>The staleness rule of Run for a report already read and an order already built. Reads the write time of one pack file.</summary>
    public static bool IsOutdated(ReportReadResult read, LoadOrder order, OrderCapture capture)
    {
        if (read is not { Status: ReportReadStatus.Ok, Report.PackFile: { } packName, Fingerprint: { } report })
        {
            return false;
        }

        var pack = ReportStaleness.PackFile(packName, capture.DataFolder, capture.OwnPackNames, order, capture.CatalogPacks);
        return pack is not null && ReportStaleness.IsOutdated(report.LastWriteTimeUtc, FileFingerprint.TryRead(pack)?.LastWriteTimeUtc);
    }

    /// <summary>0 unless the report is readable, not seen and not outdated; otherwise the number of bad mods, at least 1 and at most 99.</summary>
    public static int BadgeOf(GameCrashStatus status, ReportStamp? seen) =>
        status.Read is { Status: ReportReadStatus.Ok, Report: { } report } && !status.Outdated && status.Stamp != seen
            ? Math.Clamp(report.BadMods.Count, 1, MaxBadge)
            : 0;
}
