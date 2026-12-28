using TotalWarModTool.GameProfiles;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Launch;

public enum StartPackOutcome { Written, Removed, WriteFailed }

/// <summary>
/// Result of <see cref="StartPack.Write"/>. <see cref="Path"/> is the pack file and set only for <see cref="StartPackOutcome.Written"/>;
/// <see cref="Detail"/> says what went wrong and is set only for <see cref="StartPackOutcome.WriteFailed"/>.
/// </summary>
public sealed record StartPackResult(StartPackOutcome Outcome, string? Path, string? Detail);

/// <summary>
/// The generated start pack (<see cref="LaunchPlanner.StartPackFileName"/>): a mod pack that switches on the script console log
/// and replaces the intro movies with an empty one. It is written into the launch folder, never into a folder the user manages.
/// </summary>
public static class StartPack
{
    /// <summary>Length of the empty intro movie in bytes.</summary>
    public const int EmptyMovieLength = 595;

    private const string EmptyMovieResource = "empty_movie.ca_vp8";
    private const string TempSuffix = ".twmt-tmp";

    private static readonly Lazy<byte[]> EmptyMovieBytes = new(LoadEmptyMovie);

    /// <summary>A copy of the minimal valid movie file (CAMV container, one black VP8 frame) that replaces an intro movie.</summary>
    public static byte[] EmptyMovie() => (byte[])EmptyMovieBytes.Value.Clone();

    /// <summary>
    /// Writes the start pack into <paramref name="launchFolder"/> for the options that need it, or removes an old one when none does.
    /// The pack is built under a temp name and then moved over the target, so a failure never leaves a half-written pack behind.
    /// </summary>
    public static StartPackResult Write(string launchFolder, LaunchProfile profile, LaunchOptions options, DateTimeOffset buildTime, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(launchFolder);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(options);

        var target = System.IO.Path.Combine(launchFolder, LaunchPlanner.StartPackFileName);
        return options.NeedsStartPack ? WritePack(launchFolder, target, profile, options, buildTime, ct) : RemovePack(target);
    }

    private static StartPackResult RemovePack(string target)
    {
        try
        {
            File.Delete(target);
            return new StartPackResult(StartPackOutcome.Removed, null, null);
        }
        catch (DirectoryNotFoundException)
        {
            // The launch folder does not exist yet, so there is no old pack to remove.
            return new StartPackResult(StartPackOutcome.Removed, null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new StartPackResult(StartPackOutcome.WriteFailed, null, $"The old start pack {target} could not be removed: {ex.Message}");
        }
    }

    private static StartPackResult WritePack(string launchFolder, string target, LaunchProfile profile, LaunchOptions options, DateTimeOffset buildTime, CancellationToken ct)
    {
        var temp = target + TempSuffix;
        try
        {
            Directory.CreateDirectory(launchFolder);
            var written = PackWriter.Write(temp, [], BuildEntries(profile, options), buildTime, null, ct);
            if (written.Problem != PackWriteProblem.None)
            {
                return Failed(written.Detail ?? written.Problem.ToString());
            }

            AtomicFile.Replace(temp, target);
            return new StartPackResult(StartPackOutcome.Written, target, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failed(ex.Message);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static List<PackWriteEntry> BuildEntries(LaunchProfile profile, LaunchOptions options)
    {
        var entries = new List<PackWriteEntry>();
        if (options.ScriptLogging && profile.ConsoleLoggingFile is { } loggingFile)
        {
            var marker = new byte[] { 0 };
            entries.Add(new PackWriteEntry(ToPackPath(loggingFile), marker.Length, () => new MemoryStream(marker, writable: false)));
        }

        if (options.SkipIntroMovies)
        {
            var movie = EmptyMovieBytes.Value;
            foreach (var path in profile.IntroMovies)
            {
                entries.Add(new PackWriteEntry(ToPackPath(path), movie.Length, () => new MemoryStream(movie, writable: false)));
            }
        }

        return entries;
    }

    private static string ToPackPath(string profilePath) => profilePath.Replace('/', '\\');

    private static StartPackResult Failed(string detail) => new(StartPackOutcome.WriteFailed, null, detail);

    private static byte[] LoadEmptyMovie()
    {
        using var stream = typeof(StartPack).Assembly.GetManifestResourceStream(EmptyMovieResource)
            ?? throw new InvalidOperationException($"The embedded resource {EmptyMovieResource} is missing.");
        using var buffer = new MemoryStream(EmptyMovieLength);
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cleanup is best effort; the result of the write is what matters.
        }
    }
}
