using TotalWarModTool.Storage;

namespace TotalWarModTool.Categories.Tests;

public class TabCategoryStoreTests
{
    private static string Content(IReadOnlyList<TabCategory> categories) =>
        string.Join("|", categories.Select(c => $"{c.Id};{c.Name};{c.ColorHex};{string.Join(",", c.Rules)}"));

    [Fact]
    public void Before_the_first_load_and_for_a_missing_file_the_defaults_apply()
    {
        using var dir = new TempDir();
        var store = new TabCategoryStore(dir.Path);
        Assert.Equal(dir.File("categories.json"), store.FilePath);
        Assert.Equal(Content(TabCategoryDefaults.Create()), Content(store.Categories));

        var changed = 0;
        store.Changed += (_, _) => changed++;
        var result = store.Load();
        Assert.Equal((LoadStatus.Missing, (string?)null, 0), (result.Status, result.BadCopyPath, result.Notes.Count));
        Assert.Equal(Content(TabCategoryDefaults.Create()), Content(store.Categories));
        Assert.Equal(0, changed);
        Assert.Equal("Tables", store.Find("tables")!.Name);
        Assert.Null(store.Find("nope"));
    }

    [Fact]
    public void Save_then_Load_round_trips_custom_categories_in_order_and_raises_Changed()
    {
        using var dir = new TempDir();
        var store = new TabCategoryStore(dir.Path);
        var changed = 0;
        store.Changed += (_, _) => changed++;
        var custom = new List<TabCategory>
        {
            new("c-1", "Mine", "#112233", ["a/**", "b?"]),
            new("tables", "Tables", "#1565C0", ["db/**"]),
            new("other", "Other", "#808080", []),
        };

        store.Save(custom);
        Assert.Equal(1, changed);
        Assert.Contains("\"schemaVersion\": 1", File.ReadAllText(store.FilePath));
        Assert.Equal(Content(custom), Content(store.Categories));

        var fresh = new TabCategoryStore(dir.Path);
        var freshChanged = 0;
        fresh.Changed += (_, _) => freshChanged++;
        var result = fresh.Load();
        Assert.Equal(LoadStatus.Loaded, result.Status);
        Assert.Equal(Content(custom), Content(fresh.Categories));
        Assert.Equal(1, freshChanged);

        // A second load of the same content is no change.
        fresh.Load();
        Assert.Equal(1, freshChanged);
    }

    [Fact]
    public void A_broken_file_goes_to_bad_and_the_defaults_apply()
    {
        using var dir = new TempDir();
        var store = new TabCategoryStore(dir.Path);
        File.WriteAllText(store.FilePath, "{ broken");
        var result = store.Load();
        Assert.Equal(LoadStatus.Corrupt, result.Status);
        Assert.Equal(store.FilePath + ".bad", result.BadCopyPath);
        Assert.True(File.Exists(store.FilePath + ".bad"));
        Assert.Equal(Content(TabCategoryDefaults.Create()), Content(store.Categories));

        // A broken file is replaceable: the user's next change overwrites it (the copy is kept).
        store.Save([new("c-1", "Mine", "#112233", [])]);
        Assert.Equal(LoadStatus.Loaded, new TabCategoryStore(dir.Path).Load().Status);
    }

    [Fact]
    public void A_file_with_duplicates_and_a_bad_colour_loads_repaired_with_notes()
    {
        using var dir = new TempDir();
        var store = new TabCategoryStore(dir.Path);
        File.WriteAllText(store.FilePath, """
            {"schemaVersion":1,"categories":[
              {"id":"tables","name":"Tables","colorHex":"#zz","rules":["db/**"]},
              {"id":"tables","name":"Again","colorHex":"#112233","rules":null},
              null,
              {"id":"c-1","name":"Mine","colorHex":"#112233","rules":["a/**"]}
            ]}
            """);
        var result = store.Load();
        Assert.Equal(LoadStatus.Loaded, result.Status);
        Assert.True(result.Notes.Count >= 3);
        Assert.Equal(["tables", "c-1", "other"], store.Categories.Select(c => c.Id));
        Assert.Equal("#808080", store.Categories[0].ColorHex);
    }

    [Fact]
    public void A_newer_file_is_never_overwritten()
    {
        using var dir = new TempDir();
        var store = new TabCategoryStore(dir.Path);
        const string newer = """{"schemaVersion":99,"categories":[{"id":"x"}],"future":true}""";
        File.WriteAllText(store.FilePath, newer);
        var changed = 0;
        store.Changed += (_, _) => changed++;

        var result = store.Load();
        Assert.Equal(LoadStatus.NewerVersion, result.Status);
        Assert.Equal(Content(TabCategoryDefaults.Create()), Content(store.Categories));

        var ex = Assert.Throws<InvalidOperationException>(() => store.Save([new("c-1", "Mine", "#112233", [])]));
        Assert.Contains("categories.json", ex.Message);
        Assert.Equal(newer, File.ReadAllText(store.FilePath));
        Assert.Equal(Content(TabCategoryDefaults.Create()), Content(store.Categories));
        Assert.Equal(0, changed);
    }

    [Fact]
    public void Load_of_a_newer_file_sets_ProtectedReason()
    {
        using var dir = new TempDir();
        var store = new TabCategoryStore(dir.Path);
        Assert.Null(store.ProtectedReason);

        File.WriteAllText(store.FilePath, """{"schemaVersion":99,"categories":[]}""");
        store.Load();
        Assert.Contains("categories.json", store.ProtectedReason);

        File.Delete(store.FilePath);
        store.Load();
        Assert.Null(store.ProtectedReason);
    }

    [Fact]
    public void A_write_error_leaves_the_new_list_in_memory_and_Changed_is_raised()
    {
        using var dir = new TempDir();
        var store = new TabCategoryStore(dir.Path);
        Directory.CreateDirectory(store.FilePath); // a folder where the file belongs: the write fails
        var changed = 0;
        store.Changed += (_, _) => changed++;

        var failure = Record.Exception(() => store.Save([new("c-1", "Mine", "#112233", [])]));
        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
        Assert.Equal(["c-1", "other"], store.Categories.Select(c => c.Id));
        Assert.Equal(1, changed);
    }
}
