using TotalWarModTool.Storage;

namespace TotalWarModTool.Launch.Tests;

public class PlaysetStoreTests
{
    private static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid B = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid P = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static void WriteFile(PlaysetStore store, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, json);
    }

    [Fact]
    public void Save_then_Load_round_trips_entries_in_order()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        var set = new Playset(A, "Test", [PlaysetEntry.Pack("a.pack", "123"), PlaysetEntry.Pack("b.pack", null), PlaysetEntry.Project(P)]);

        store.Save([set]);

        Assert.Equal(Path.Combine(dir.Path, "games", "wh3", "playsets.json"), store.FilePath);
        var loaded = store.Load();
        Assert.Equal((LoadStatus.Loaded, 0), (loaded.Status, loaded.Repairs.Count));
        Assert.Equal([set], loaded.Playsets);
    }

    [Fact]
    public void Save_writes_the_documented_file_form()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");

        store.Save([new Playset(A, "Test", [PlaysetEntry.Pack("a.pack", "123"), PlaysetEntry.Project(P)])]);

        var text = File.ReadAllText(store.FilePath);
        Assert.Contains("\"schemaVersion\": 1", text);
        Assert.Contains("\"kind\": \"pack\"", text);
        Assert.Contains("\"kind\": \"project\"", text);
        Assert.Contains("\"packName\": \"a.pack\"", text);
        Assert.Contains("\"workshopId\": \"123\"", text);
        Assert.Contains("\"projectId\": \"" + P.ToString("D") + "\"", text);
    }

    [Fact]
    public void Missing_file_gives_empty_list()
    {
        using var dir = new TempDir();

        var loaded = new PlaysetStore(dir.Path, "wh3").Load();

        Assert.Equal(LoadStatus.Missing, loaded.Status);
        Assert.Empty(loaded.Playsets);
        Assert.Null(loaded.BadCopyPath);
    }

    [Fact]
    public void Corrupt_file_is_copied_to_bad_and_gives_empty_list()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, "{ broken");

        var loaded = store.Load();

        Assert.Equal(LoadStatus.Corrupt, loaded.Status);
        Assert.Empty(loaded.Playsets);
        Assert.True(File.Exists(loaded.BadCopyPath));
    }

    [Fact]
    public void Newer_version_still_loads_what_is_readable()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""{ "schemaVersion": 2, "playsets": [ { "id": "{{A}}", "name": "Future", "entries": [ { "kind": "pack", "packName": "a.pack" } ] } ] }""");

        var loaded = store.Load();

        Assert.Equal(LoadStatus.NewerVersion, loaded.Status);
        Assert.Equal([new Playset(A, "Future", [PlaysetEntry.Pack("a.pack", null)])], loaded.Playsets);
    }

    [Fact]
    public void Load_repairs_bad_entries_and_keeps_the_rest_in_order()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""
            { "schemaVersion": 1, "playsets": [ { "id": "{{A}}", "name": "Test", "entries": [
              { "kind": "pack" },
              { "kind": "pack", "packName": "a.pack" },
              { "kind": "x", "packName": "x.pack" },
              { "kind": "pack", "packName": "..\\e.pack" },
              { "kind": "pack", "packName": "b.pack", "workshopId": "" },
              { "kind": "pack", "packName": "a.pack" }
            ] } ] }
            """);

        var loaded = store.Load();

        Assert.Single(loaded.Playsets);
        Assert.Equal([PlaysetEntry.Pack("a.pack", null), PlaysetEntry.Pack("b.pack", null)], loaded.Playsets[0].Entries);
        // The four removed entries plus the empty workshopId.
        Assert.Equal(5, loaded.Repairs.Count);
    }

    [Fact]
    public void Load_removes_project_entries_without_a_valid_id_and_duplicate_projects()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""
            { "schemaVersion": 1, "playsets": [ { "id": "{{A}}", "name": "Test", "entries": [
              { "kind": "project" },
              { "kind": "project", "projectId": "nope" },
              { "kind": "project", "projectId": "{{Guid.Empty}}" },
              { "kind": "project", "projectId": "{{P}}" },
              { "kind": "project", "projectId": "{{P}}" }
            ] } ] }
            """);

        var loaded = store.Load();

        Assert.Equal([PlaysetEntry.Project(P)], loaded.Playsets[0].Entries);
        Assert.Equal(4, loaded.Repairs.Count);
    }

    [Fact]
    public void Load_treats_a_pack_name_that_differs_only_in_case_as_a_duplicate()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""
            { "schemaVersion": 1, "playsets": [ { "id": "{{A}}", "name": "Test", "entries": [
              { "kind": "pack", "packName": "a.pack" }, { "kind": "pack", "packName": "A.PACK" }
            ] } ] }
            """);

        var loaded = store.Load();

        Assert.Equal([PlaysetEntry.Pack("a.pack", null)], loaded.Playsets[0].Entries);
        Assert.Single(loaded.Repairs);
    }

    [Fact]
    public void Load_keeps_a_workshop_and_a_data_entry_with_the_same_pack_name()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""
            { "schemaVersion": 1, "playsets": [ { "id": "{{A}}", "name": "Test", "entries": [
              { "kind": "pack", "packName": "a.pack", "workshopId": "123" }, { "kind": "pack", "packName": "a.pack" }
            ] } ] }
            """);

        var loaded = store.Load();

        Assert.Equal([PlaysetEntry.Pack("a.pack", "123"), PlaysetEntry.Pack("a.pack", null)], loaded.Playsets[0].Entries);
        Assert.Empty(loaded.Repairs);
    }

    [Fact]
    public void Load_removes_a_second_entry_with_the_same_pack_name_and_workshop_id()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""
            { "schemaVersion": 1, "playsets": [ { "id": "{{A}}", "name": "Test", "entries": [
              { "kind": "pack", "packName": "a.pack", "workshopId": "123" }, { "kind": "pack", "packName": "A.pack", "workshopId": "123" },
              { "kind": "pack", "packName": "a.pack", "workshopId": "456" }
            ] } ] }
            """);

        var loaded = store.Load();

        Assert.Equal([PlaysetEntry.Pack("a.pack", "123"), PlaysetEntry.Pack("a.pack", "456")], loaded.Playsets[0].Entries);
        Assert.Single(loaded.Repairs);
    }

    [Fact]
    public void Load_keeps_the_first_of_two_playsets_with_the_same_id_and_names_an_unnamed_one()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""
            { "schemaVersion": 1, "playsets": [
              { "id": "{{A}}", "name": null, "entries": [] },
              { "id": "{{A}}", "name": "Second", "entries": [] },
              { "id": "{{B}}", "name": "Other", "entries": [] },
              { "id": "not-a-guid", "name": "Broken id", "entries": [] },
              { "name": "No id", "entries": [] }
            ] }
            """);

        var loaded = store.Load();

        Assert.Equal([new Playset(A, "Playset", []), new Playset(B, "Other", [])], loaded.Playsets);
        // Unnamed, duplicate id, invalid id, missing id.
        Assert.Equal(4, loaded.Repairs.Count);
    }

    [Fact]
    public void Load_shortens_a_name_that_is_too_long()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""{ "schemaVersion": 1, "playsets": [ { "id": "{{A}}", "name": "{{new string('x', 150)}}" } ] }""");

        var loaded = store.Load();

        Assert.Equal(new string('x', PlaysetRules.MaxNameLength), loaded.Playsets[0].Name);
        Assert.Empty(loaded.Playsets[0].Entries);
        Assert.Single(loaded.Repairs);
    }

    [Fact]
    public void Load_survives_null_playsets_and_null_items()
    {
        using var dir = new TempDir();
        var store = new PlaysetStore(dir.Path, "wh3");
        WriteFile(store, $$"""{ "schemaVersion": 1, "playsets": [ null, { "id": "{{A}}", "name": "T", "entries": [ null ] } ] }""");

        var loaded = store.Load();

        Assert.Equal([new Playset(A, "T", [])], loaded.Playsets);
        Assert.Equal(2, loaded.Repairs.Count);
    }
}
