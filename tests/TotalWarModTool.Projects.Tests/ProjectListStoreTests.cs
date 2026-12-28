using TotalWarModTool.Storage;

namespace TotalWarModTool.Projects.Tests;

public class ProjectListStoreTests
{
    private static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid B = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Save_then_Load_keeps_everything_to_the_tick()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "warhammer_3");
        Assert.Equal(Path.Combine(dir.Path, "games", "warhammer_3", "projects.json"), store.FilePath);
        var time = new DateTime(638_000_000_000_000_001, DateTimeKind.Utc);
        var list = new ProjectList([new(A, @"C:\a", new InstalledPack("a.pack", 12345, time)), new(B, @"D:\b", null)], B);
        store.Save(list);
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(list.Projects, loaded.List.Projects);
        Assert.Equal((B, DateTimeKind.Utc), (loaded.List.ActiveId!.Value, loaded.List.Projects[0].Installed!.LastWriteTimeUtc.Kind));
    }

    [Fact]
    public void Save_then_Load_keeps_InstalledFrom_and_writes_schema_version_2()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        var time = new DateTime(638_000_000_000_000_001, DateTimeKind.Utc);
        store.Save(new ProjectList([new(A, @"C:\a", new InstalledPack("a.pack", 1, time), new InstalledPack("a.pack", 2, time))], A));
        Assert.Contains("\"schemaVersion\": 2", File.ReadAllText(store.FilePath));
        var loaded = store.Load();
        Assert.Equal((LoadStatus.Loaded, 2L, DateTimeKind.Utc), (loaded.Status, loaded.List.Projects[0].InstalledFrom!.Length, loaded.List.Projects[0].InstalledFrom!.LastWriteTimeUtc.Kind));
    }

    // Regression file of schema 1: the only new field is optional, so it loads as it is.
    [Fact]
    public void A_version_1_file_loads_with_Installed_kept_and_InstalledFrom_null()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """
            {"schemaVersion":1,"activeId":"11111111-1111-1111-1111-111111111111","projects":[
              {"id":"11111111-1111-1111-1111-111111111111","path":"C:\\a","installed":{"fileName":"a.pack","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}}
            ]}
            """);
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal((7L, (InstalledPack?)null), (loaded.List.Projects[0].Installed!.Length, loaded.List.Projects[0].InstalledFrom));
    }

    [Fact]
    public void Load_drops_an_InstalledFrom_without_a_valid_Installed()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """
            {"schemaVersion":2,"projects":[
              {"id":"11111111-1111-1111-1111-111111111111","path":"C:\\a","installedFrom":{"fileName":"a.pack","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}},
              {"id":"22222222-2222-2222-2222-222222222222","path":"C:\\b","installed":{"fileName":"b.pack","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"},"installedFrom":{"fileName":"b.pack","length":-1,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}},
              {"id":"33333333-3333-3333-3333-333333333333","path":"C:\\c","installed":{"fileName":"c.pack","length":-1,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"},"installedFrom":{"fileName":"c.pack","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}},
              {"id":"44444444-4444-4444-4444-444444444444","path":"C:\\d","installed":{"fileName":"d.pack","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"},"installedFrom":{"fileName":"d.pack","length":8,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}}
            ]}
            """);
        var projects = store.Load().List.Projects;
        Assert.Equal([(false, false), (true, false), (false, false), (true, true)], projects.Select(p => (p.Installed is not null, p.InstalledFrom is not null)));
    }

    [Fact]
    public void A_missing_file_is_an_empty_list_and_a_broken_file_goes_to_bad()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        Assert.Equal((LoadStatus.Missing, 0), (store.Load().Status, store.Load().List.Projects.Count));
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "{ broken");
        var loaded = store.Load();
        Assert.Equal((LoadStatus.Corrupt, 0), (loaded.Status, loaded.List.Projects.Count));
        Assert.True(File.Exists(store.FilePath + ".bad"));
    }

    [Fact]
    public void An_entry_of_a_wrong_type_is_dropped_alone_and_the_file_is_copied_to_bad()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "wh3");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        var good = Guid.NewGuid();
        File.WriteAllText(store.FilePath,
            $"{{\"schemaVersion\":2,\"activeId\":5,\"projects\":[{{\"id\":\"{good}\",\"path\":\"C:\\\\mods\\\\a\"}},{{\"id\":\"{Guid.NewGuid()}\",\"path\":7}},\"text\"]}}");

        var result = store.Load();

        Assert.Equal(LoadStatus.Loaded, result.Status);
        Assert.Equal([good], result.List.Projects.Select(p => p.Id));
        Assert.Equal(good, result.List.ActiveId);
        Assert.Equal(2, result.DroppedEntries);
        Assert.True(File.Exists(result.BadCopyPath));
    }

    [Fact]
    public void A_clean_file_drops_nothing_and_makes_no_bad_copy()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "wh3");
        var time = new DateTime(638_000_000_000_000_001, DateTimeKind.Utc);
        store.Save(new ProjectList([new(A, @"C:\a", new InstalledPack("a.pack", 12345, time)), new(B, @"D:\b", null)], B));

        var result = store.Load();

        Assert.Equal(LoadStatus.Loaded, result.Status);
        Assert.Equal(2, result.List.Projects.Count);
        Assert.Equal(0, result.DroppedEntries);
        Assert.Null(result.BadCopyPath);
        Assert.False(File.Exists(store.FilePath + ".bad"));
    }

    [Fact]
    public void A_projects_value_that_is_not_an_array_still_makes_the_whole_file_corrupt()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "wh3");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "{\"schemaVersion\":2,\"projects\":\"text\"}");

        var result = store.Load();

        Assert.Equal(LoadStatus.Corrupt, result.Status);
        Assert.Empty(result.List.Projects);
        Assert.True(File.Exists(store.FilePath + ".bad"));
    }

    [Fact]
    public void Load_repairs_the_list()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """
            {"schemaVersion":1,"activeId":"99999999-9999-9999-9999-999999999999","projects":[
              null,
              {"id":"nope","path":"C:\\x"},
              {"id":"11111111-1111-1111-1111-111111111111","path":"relative\\a"},
              {"id":"11111111-1111-1111-1111-111111111111","path":"C:\\a","installed":{"fileName":"","length":1,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}},
              {"id":"11111111-1111-1111-1111-111111111111","path":"C:\\again"},
              {"id":"22222222-2222-2222-2222-222222222222","path":"c:\\A"},
              {"id":"22222222-2222-2222-2222-222222222222","path":"C:\\b","installed":{"fileName":"b.pack","length":-1,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}}
            ]}
            """);
        var list = store.Load().List;
        Assert.Equal([(A, @"C:\a"), (B, @"C:\b")], list.Projects.Select(p => (p.Id, p.Path)));
        Assert.All(list.Projects, p => Assert.Null(p.Installed));
        Assert.Equal(A, list.ActiveId);
    }

    [Fact]
    public void Load_drops_an_installed_record_whose_file_name_is_not_a_pack_name()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """
            {"schemaVersion":1,"projects":[
              {"id":"11111111-1111-1111-1111-111111111111","path":"C:\\a","installed":{"fileName":"..\\..\\x.pack","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}},
              {"id":"22222222-2222-2222-2222-222222222222","path":"C:\\b","installed":{"fileName":"notes.txt","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}},
              {"id":"33333333-3333-3333-3333-333333333333","path":"C:\\c","installed":{"fileName":"c.pack","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}}
            ]}
            """);
        var list = store.Load().List;
        Assert.Equal([false, false, true], list.Projects.Select(p => p.Installed is not null));
    }

    [Fact]
    public void Load_turns_an_offset_time_into_the_same_instant_in_utc()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """
            {"schemaVersion":1,"projects":[
              {"id":"11111111-1111-1111-1111-111111111111","path":"C:\\a","installed":{"fileName":"a.pack","length":7,"lastWriteTimeUtc":"2026-01-02T05:04:05+02:00"}}
            ]}
            """);
        var installed = store.Load().List.Projects[0].Installed!;
        Assert.Equal((new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), DateTimeKind.Utc), (installed.LastWriteTimeUtc, installed.LastWriteTimeUtc.Kind));
    }

    [Fact]
    public void The_smallest_and_the_largest_time_survive_save_and_load()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        // DateTime.MinValue and MaxValue are of kind Unspecified, so they are marked as UTC first.
        var min = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var max = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var list = new ProjectList(
            [new(A, @"C:\a", new InstalledPack("a.pack", 0, min)), new(B, @"C:\b", new InstalledPack("b.pack", long.MaxValue, max))],
            A);
        store.Save(list);
        var loaded = store.Load().List;
        Assert.Equal(list.Projects, loaded.Projects);
        Assert.All(loaded.Projects, p => Assert.Equal(DateTimeKind.Utc, p.Installed!.LastWriteTimeUtc.Kind));
    }

    [Fact]
    public void Load_reads_an_installed_pack_given_as_iso_text()
    {
        using var dir = new TempDir();
        var store = new ProjectListStore(dir.Path, "g");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """
            {"schemaVersion":1,"projects":[
              {"id":"11111111-1111-1111-1111-111111111111","path":"C:\\a","installed":{"fileName":"a.pack","length":7,"lastWriteTimeUtc":"2026-01-02T03:04:05Z"}},
              {"id":"22222222-2222-2222-2222-222222222222","path":"C:\\b","installed":{"fileName":"b.pack","length":7,"lastWriteTimeUtc":"not a time"}}
            ]}
            """);
        var list = store.Load().List;
        Assert.Equal(new InstalledPack("a.pack", 7, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)), list.Projects[0].Installed);
        Assert.Null(list.Projects[1].Installed);
    }
}