using TotalWarModTool.Objects;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.GameCrash;

/// <summary>Tells whether a report still describes the pack on the disk. Pure: the caller reads the write time of the pack.</summary>
public static class ReportStaleness
{
    /// <summary>
    /// The pack file the game loaded for this pack name, or null when the pack is unknown. An own pack (ownPackNames, ignoring case) is
    /// dataFolder\&lt;own name&gt;; otherwise the pack the order loads under this file name, as <see cref="CrashReportResolver"/> picks it;
    /// otherwise the first catalog pack with this file name (ignoring case). Pure: does not touch the disk.
    /// </summary>
    public static string? PackFile(string packName, string dataFolder, IReadOnlyCollection<string> ownPackNames, LoadOrder order,
        IReadOnlyList<PackSource> catalogPacks)
    {
        ArgumentNullException.ThrowIfNull(packName);
        ArgumentNullException.ThrowIfNull(dataFolder);
        ArgumentNullException.ThrowIfNull(ownPackNames);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(catalogPacks);

        var own = ownPackNames.FirstOrDefault(name => string.Equals(name, packName, StringComparison.OrdinalIgnoreCase));
        if (own is not null)
        {
            return Path.Combine(dataFolder, own);
        }

        var loaded = CrashReportResolver.PackIndex(order, packName);
        return loaded >= 0
            ? order.Sources[loaded].Path
            : catalogPacks.FirstOrDefault(pack => string.Equals(pack.Name, packName, StringComparison.OrdinalIgnoreCase))?.Path;
    }

    /// <summary>
    /// True when the pack file is gone (null) or was written after the report. Equal times are not outdated. Only for a pack PackFile
    /// found a path for: a report whose pack is unknown or that names no pack is never outdated, and the caller does not ask.
    /// </summary>
    public static bool IsOutdated(DateTime reportWriteTimeUtc, DateTime? packWriteTimeUtc) =>
        packWriteTimeUtc is null || packWriteTimeUtc > reportWriteTimeUtc;
}
