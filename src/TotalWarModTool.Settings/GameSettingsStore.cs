using TotalWarModTool.Storage;

namespace TotalWarModTool.Settings;

public sealed record GameSettingsLoadResult(GameSettings Settings, LoadStatus Status, string? BadCopyPath);

/// <summary>
/// Loads and saves <see cref="GameSettings"/> as game-settings.json in the folder of one game below the roaming root.
/// A broken file never blocks the start: it is copied to a .bad file and defaults are used.
/// </summary>
public sealed class GameSettingsStore
{
    public const int SchemaVersion = 1;
    public const string FileName = "game-settings.json";

    public GameSettingsStore(string roamingRoot, string profileId)
    {
        FilePath = Path.Combine(roamingRoot, "games", profileId, FileName);
    }

    public string FilePath { get; }

    public GameSettingsLoadResult Load()
    {
        var result = JsonFileStore.Load(FilePath, SchemaVersion, () => new GameSettingsFile());
        return new GameSettingsLoadResult(ToSettings(result.Value), result.Status, result.BadCopyPath);
    }

    /// <summary>Creates the game folder when it is missing.</summary>
    public void Save(GameSettings settings)
    {
        JsonFileStore.Save(FilePath, SchemaVersion, new GameSettingsFile
        {
            InstallPath = settings.InstallPath,
            SelectedPlaysetId = settings.SelectedPlaysetId?.ToString(),
            SeenCrashReport = settings.SeenCrashReport?.ToFileText(),
        });
    }

    private static GameSettings ToSettings(GameSettingsFile file) => new()
    {
        InstallPath = file.InstallPath,
        // Anything that is not a GUID loads as "no playset chosen".
        SelectedPlaysetId = Guid.TryParse(file.SelectedPlaysetId, out var playsetId) ? playsetId : null,
        // Anything unreadable loads as "nothing seen".
        SeenCrashReport = ReportStamp.TryParse(file.SeenCrashReport),
    };

    // The file format: all members nullable so that the file can be read leniently. schemaVersion is added by JsonFileStore.
    private sealed class GameSettingsFile
    {
        public string? InstallPath { get; set; }
        public string? SelectedPlaysetId { get; set; }
        public string? SeenCrashReport { get; set; }
    }
}
