using TotalWarModTool.Storage;

namespace TotalWarModTool.Settings.Tests;

public class GameSettingsStoreTests
{
    [Fact] public void Round_trip_writes_below_the_game_folder()
    {
        using var dir = new TempDir();
        var store = new GameSettingsStore(dir.Path, "testgame");
        Assert.Equal(Path.Combine(dir.Path, "games", "testgame", "game-settings.json"), store.FilePath);
        store.Save(new GameSettings { InstallPath = @"D:\Games\Test" });
        var loaded = store.Load();
        Assert.Equal((LoadStatus.Loaded, @"D:\Games\Test"), (loaded.Status, loaded.Settings.InstallPath));
    }

    [Fact] public void Missing_file_gives_defaults()
    {
        using var dir = new TempDir();
        var loaded = new GameSettingsStore(dir.Path, "testgame").Load();
        Assert.Equal((LoadStatus.Missing, (string?)null), (loaded.Status, loaded.Settings.InstallPath));
    }

    [Fact] public void Corrupt_file_is_copied_to_bad_and_defaults_are_used()
    {
        using var dir = new TempDir();
        var store = new GameSettingsStore(dir.Path, "testgame");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "{ broken");
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Corrupt, loaded.Status);
        Assert.True(File.Exists(loaded.BadCopyPath));
        Assert.Null(loaded.Settings.InstallPath);
    }

    [Fact] public void InstallPath_raises_Changed_once_and_blank_becomes_null()
    {
        var s = new GameSettings(); var changes = new List<string>();
        s.Changed += (_, name) => changes.Add(name);
        s.InstallPath = @"D:\x"; s.InstallPath = @"D:\x "; s.InstallPath = "  ";
        Assert.Equal(["InstallPath", "InstallPath"], changes);
        Assert.Null(s.InstallPath);
    }

    [Fact] public void SelectedPlaysetId_round_trips_and_a_missing_or_bad_value_loads_as_null()
    {
        using var dir = new TempDir();
        var store = new GameSettingsStore(dir.Path, "testgame");
        var id = Guid.NewGuid();
        store.Save(new GameSettings { SelectedPlaysetId = id });
        Assert.Equal(id, store.Load().Settings.SelectedPlaysetId);

        File.WriteAllText(store.FilePath, """{"schemaVersion":1,"installPath":null}""");
        Assert.Null(store.Load().Settings.SelectedPlaysetId);

        File.WriteAllText(store.FilePath, """{"schemaVersion":1,"selectedPlaysetId":"nope"}""");
        var loaded = store.Load();
        Assert.Equal((LoadStatus.Loaded, (Guid?)null), (loaded.Status, loaded.Settings.SelectedPlaysetId));
    }

    [Fact] public void SelectedPlaysetId_raises_Changed_only_for_a_real_change()
    {
        var s = new GameSettings(); var changes = new List<string>();
        s.Changed += (_, name) => changes.Add(name);
        var id = Guid.NewGuid();
        s.SelectedPlaysetId = id; s.SelectedPlaysetId = id; s.SelectedPlaysetId = null; s.SelectedPlaysetId = null;
        Assert.Equal(["SelectedPlaysetId", "SelectedPlaysetId"], changes);
    }

    [Fact] public void SeenCrashReport_round_trips_and_a_missing_or_bad_value_loads_as_null()
    {
        using var dir = new TempDir();
        var store = new GameSettingsStore(dir.Path, "testgame");
        var stamp = new ReportStamp(142, new DateTime(2026, 12, 22, 17, 41, 3, DateTimeKind.Utc));
        store.Save(new GameSettings { SeenCrashReport = stamp });
        Assert.Equal(stamp, store.Load().Settings.SeenCrashReport);

        File.WriteAllText(store.FilePath, """{"schemaVersion":1,"installPath":"D:\\Games\\Test"}""");
        var missing = store.Load();
        Assert.Equal((LoadStatus.Loaded, @"D:\Games\Test", (ReportStamp?)null),
            (missing.Status, missing.Settings.InstallPath, missing.Settings.SeenCrashReport));

        File.WriteAllText(store.FilePath, """{"schemaVersion":1,"installPath":"D:\\Games\\Test","seenCrashReport":"kaputt"}""");
        var bad = store.Load();
        Assert.Equal((LoadStatus.Loaded, @"D:\Games\Test", (ReportStamp?)null),
            (bad.Status, bad.Settings.InstallPath, bad.Settings.SeenCrashReport));
    }

    [Fact] public void SeenCrashReport_raises_Changed_only_for_a_real_change()
    {
        var s = new GameSettings(); var changes = new List<string>();
        s.Changed += (_, name) => changes.Add(name);
        var time = new DateTime(2026, 12, 22, 17, 41, 3, DateTimeKind.Utc);
        s.SeenCrashReport = new ReportStamp(142, time); s.SeenCrashReport = new ReportStamp(142, time);
        s.SeenCrashReport = null; s.SeenCrashReport = null;
        Assert.Equal(["SeenCrashReport", "SeenCrashReport"], changes);
    }
}
