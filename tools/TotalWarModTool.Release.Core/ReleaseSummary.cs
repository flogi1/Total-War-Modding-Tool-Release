using System.Globalization;
using System.Text;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>The text of the last question before publishing.</summary>
public static class ReleaseSummary
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Version, target, files with size, public identity, what stays private and the notes.</summary>
    public static string Text(AppVersion version, string repository, IReadOnlyList<(string Path, long Bytes)> files, string notes)
    {
        var text = new StringBuilder()
            .AppendLine($"v{version} im öffentlichen Repository {repository} veröffentlichen.")
            .AppendLine()
            .AppendLine("Dateien:");
        foreach (var (path, bytes) in files)
        {
            text.AppendLine($"  {System.IO.Path.GetFileName(path)} ({Size(bytes)})");
        }

        return text
            .AppendLine()
            .AppendLine($"Öffentlicher Commit \"Release v{version}\" als {ReleaseProduct.PublicName} <{ReleaseProduct.PublicEmail}>.")
            .AppendLine($"Privat bleiben: {string.Join(", ", RootEntries.Private)}.")
            .AppendLine()
            .AppendLine("Notizen:")
            .AppendLine(notes.TrimEnd())
            .AppendLine()
            .Append("Danach gibt es kein Zurück. Commit, Tag, Push und Release-Seite jetzt ausführen?")
            .ToString();
    }

    // The signature has less than a hundred bytes: in MB it would read as empty.
    private static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Bytes",
        < 1024 * 1024 => string.Create(German, $"{bytes / 1024.0:0.0} KB"),
        _ => string.Create(German, $"{bytes / (1024.0 * 1024.0):0.0} MB"),
    };
}
