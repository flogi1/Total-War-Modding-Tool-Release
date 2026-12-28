using System.Text;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Launch;

public enum LaunchPreCheck { Ok, SteamNotRunning, GameRunning }

public enum LaunchOutcome { Started, ExecutableMissing, ModListUnwritable, ExitedEarly, StartFailed }

/// <summary>
/// Result of <see cref="GameLauncher.Launch"/>. <see cref="ModListFileName"/> is set once the list was written,
/// <see cref="ExitCode"/> only for <see cref="LaunchOutcome.ExitedEarly"/>, <see cref="Detail"/> for the failures that have a reason text.
/// </summary>
public sealed record LaunchResult(LaunchOutcome Outcome, string? ModListFileName, int? ExitCode, string? Detail);

/// <summary>Writes the mod list into the game folder and starts the game with it.</summary>
public static class GameLauncher
{
    public const string ModListFileName = "used_mods.txt";
    public const string FallbackModListFileName = "my_mods.txt";
    public const string TempSuffix = ".twmt-tmp";
    public const string SteamProcessName = "steam";

    public static readonly TimeSpan EarlyExitWindow = TimeSpan.FromSeconds(1.5);

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>Checks the state the game needs before it is started: Steam running first, then no second game instance.</summary>
    public static LaunchPreCheck PreCheck(IProcessRunner runner, LaunchProfile profile)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(profile);

        if (!runner.IsRunning(SteamProcessName))
        {
            return LaunchPreCheck.SteamNotRunning;
        }

        return runner.IsRunning(Path.GetFileNameWithoutExtension(profile.Executable)) ? LaunchPreCheck.GameRunning : LaunchPreCheck.Ok;
    }

    /// <summary>
    /// Writes the mod list as <see cref="ModListFileName"/> into <paramref name="installPath"/> (UTF-8 without BOM, via a temp file).
    /// If that file cannot be replaced, it is written as <see cref="FallbackModListFileName"/> instead. Returns the file name that worked;
    /// when both fail, the error of the second try is thrown. Throws ArgumentException for names <see cref="UsedModsFile.Format"/> rejects.
    /// </summary>
    public static string WriteModList(string installPath, UsedMods mods)
    {
        ArgumentException.ThrowIfNullOrEmpty(installPath);
        ArgumentNullException.ThrowIfNull(mods);

        var bytes = Utf8NoBom.GetBytes(UsedModsFile.Format(mods));
        try
        {
            WriteFile(installPath, ModListFileName, bytes);
            return ModListFileName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteFile(installPath, FallbackModListFileName, bytes);
            return FallbackModListFileName;
        }
    }

    /// <summary>
    /// Writes the mod list and starts the game executable from <paramref name="installPath"/>, passing the list's file name.
    /// The caller checks cancellation before calling; the start itself cannot be cancelled. An early exit with code 0 counts as started,
    /// any other early exit code is <see cref="LaunchOutcome.ExitedEarly"/>.
    /// </summary>
    public static LaunchResult Launch(string installPath, LaunchProfile profile, UsedMods mods, IProcessRunner runner)
    {
        ArgumentException.ThrowIfNullOrEmpty(installPath);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(mods);
        ArgumentNullException.ThrowIfNull(runner);

        var executable = Path.Combine(installPath, profile.Executable);
        if (!File.Exists(executable))
        {
            return new LaunchResult(LaunchOutcome.ExecutableMissing, null, null, executable);
        }

        string fileName;
        try
        {
            fileName = WriteModList(installPath, mods);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // ArgumentException: the list carries a name or directory UsedModsFile.Format rejects; it fails before any file is touched.
            return new LaunchResult(LaunchOutcome.ModListUnwritable, null, null, ex.Message);
        }

        var start = runner.StartDetached(executable, fileName + profile.ModListArgumentSuffix, installPath, EarlyExitWindow);
        if (start.Started || start.EarlyExitCode == 0)
        {
            return new LaunchResult(LaunchOutcome.Started, fileName, null, null);
        }

        return start.EarlyExitCode is { } code
            ? new LaunchResult(LaunchOutcome.ExitedEarly, fileName, code, null)
            : new LaunchResult(LaunchOutcome.StartFailed, fileName, null, start.Error);
    }

    private static void WriteFile(string installPath, string fileName, byte[] bytes)
    {
        var target = Path.Combine(installPath, fileName);
        var temp = target + TempSuffix;
        try
        {
            File.WriteAllBytes(temp, bytes);
            AtomicFile.Replace(temp, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cleanup is best effort; the write error is the one that matters.
        }
    }
}
