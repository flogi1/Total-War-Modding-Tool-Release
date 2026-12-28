using System.Globalization;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Updates;

/// <summary>The sign of life of the new version, written and read by the same version. Its content is only the process ID.</summary>
public static class UpdateStartMarker
{
    /// <summary>Throws if the file cannot be written; the caller logs that.</summary>
    public static void Write(UpdatePaths paths, AppVersion version, int processId) =>
        AtomicFile.WriteAllText(paths.StartMarker(version), processId.ToString(CultureInfo.InvariantCulture));

    /// <summary>False while the file is missing, unreadable or from another process.</summary>
    public static bool IsFrom(UpdatePaths paths, AppVersion version, int processId)
    {
        try
        {
            var text = File.ReadAllText(paths.StartMarker(version));
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id == processId;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
