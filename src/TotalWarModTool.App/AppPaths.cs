using System.IO;

namespace TotalWarModTool.App;

/// <summary>
/// The folders the app works in. All file access of the app starts from one of these roots, so tests can use a temp folder instead.
/// </summary>
/// <param name="RoamingRoot">User data (settings, own language files): <c>%APPDATA%\TotalWarModTool</c>.</param>
/// <param name="LocalRoot">Large or machine-bound data (logs): <c>%LocalAppData%\TotalWarModTool</c>.</param>
/// <param name="ProgramRoot">The program folder, read-only at run time (locale files, game profiles, schemas).</param>
public sealed record AppPaths(string RoamingRoot, string LocalRoot, string ProgramRoot)
{
    public const string AppFolderName = "TotalWarModTool";

    public static AppPaths Default() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName),
        AppContext.BaseDirectory);

    public string LogDirectory => Path.Combine(LocalRoot, "logs");

    /// <summary>The trash of the files that were deleted from a project (<c>&lt;project id&gt;\&lt;entry&gt;\&lt;file&gt;</c> below it).</summary>
    public string TrashDirectory => Path.Combine(LocalRoot, "trash");

    /// <summary>The start packs of the game launch (the pack with the launch options, written before the game starts).</summary>
    public string LaunchDirectory => Path.Combine(LocalRoot, "launch");

    /// <summary>Caches that can be rebuilt at any time (for example the table versions of the game).</summary>
    public string CacheDirectory => Path.Combine(LocalRoot, "cache");

    /// <summary>
    /// Downloads, staging folders, lock and logs of the self-update. The old and the new version compute it on their own and must find the
    /// same place (it is not on the command line), so it is part of the contract between the versions and must never move.
    /// </summary>
    public string UpdatesDirectory => Path.Combine(LocalRoot, "updates");

    /// <summary>The backups of unsaved work, one folder per running instance.</summary>
    public string RecoveryDirectory => Path.Combine(LocalRoot, "recovery");

    public string LocalesDirectory => Path.Combine(ProgramRoot, "locales");

    /// <summary>Language files of the user. They add to the ones of the program, are only read and may be missing.</summary>
    public string UserLocalesDirectory => Path.Combine(RoamingRoot, "locales");

    public string ProfilesDirectory => Path.Combine(ProgramRoot, "profiles");

    public string SchemasDirectory => Path.Combine(ProgramRoot, "schemas");
}
