namespace TotalWarModTool.Categories.Tests;

public class TabAssignmentStoreTests
{
    private static readonly Guid P = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Q = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static void WriteFile(TabAssignmentStore store, Guid project, string content)
    {
        var path = store.FilePathOf(project);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void Set_writes_the_project_file_and_Get_reads_it_back_ignoring_key_case()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        Assert.Equal(Path.Combine(dir.Path, "projects", P.ToString("D"), "tab-categories.json"), store.FilePathOf(P));
        Assert.Null(store.Get(P, "db/a"));

        store.Set(P, @"db\Units", "loc");
        Assert.Equal("loc", store.Get(P, @"DB\UNITS"));
        Assert.Null(store.Get(Q, @"db\Units"));
        Assert.Contains("\"schemaVersion\": 1", File.ReadAllText(store.FilePathOf(P)));

        var fresh = new TabAssignmentStore(dir.Path);
        Assert.Equal("loc", fresh.Get(P, @"db\units"));
        Assert.Equal(new Dictionary<string, string> { [@"db\Units"] = "loc" }, fresh.Snapshot(P));
    }

    [Fact]
    public void Set_null_removes_the_entry_and_Changed_comes_only_on_a_real_change()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        var changed = 0;
        store.Changed += (_, _) => changed++;

        store.Set(P, "a", null);
        Assert.Equal(0, changed);
        store.Set(P, "a", "loc");
        Assert.Equal(1, changed);
        store.Set(P, "A", "loc");
        Assert.Equal(1, changed);
        store.Set(P, "a", "tables");
        Assert.Equal(2, changed);
        store.Set(P, "a", null);
        Assert.Equal(3, changed);
        Assert.Null(store.Get(P, "a"));
        Assert.Empty(new TabAssignmentStore(dir.Path).Snapshot(P));
    }

    [Fact]
    public void Sanitize_drops_entries_of_deleted_categories_in_memory_and_on_disk()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        store.Set(P, "a", "loc");
        store.Set(P, "b", "c-1");
        store.Set(Q, "c", "c-1");
        var changed = 0;
        store.Changed += (_, _) => changed++;

        var removed = store.Sanitize(new HashSet<string> { "loc", "tables", "other" });

        Assert.Equal(["b", "c"], removed.Order());
        Assert.Equal(1, changed);
        Assert.Null(store.Get(P, "b"));
        Assert.Null(store.Get(Q, "c"));
        Assert.Equal("loc", store.Get(P, "a"));
        var fresh = new TabAssignmentStore(dir.Path);
        Assert.Equal(["a"], fresh.Snapshot(P).Keys);
        Assert.Empty(fresh.Snapshot(Q));

        // Nothing left to remove: no further event.
        Assert.Empty(store.Sanitize(new HashSet<string> { "loc", "tables", "other" }));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void A_broken_project_file_goes_to_bad_and_starts_empty()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        WriteFile(store, P, "{ broken");

        Assert.Empty(store.Snapshot(P));
        Assert.True(File.Exists(store.FilePathOf(P) + ".bad"));
        store.Set(P, "a", "loc");
        Assert.Equal("loc", new TabAssignmentStore(dir.Path).Get(P, "a"));
    }

    [Fact]
    public void A_file_is_cleaned_against_the_known_categories_when_it_is_loaded()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        const string content = """{"schemaVersion":1,"assignments":{"a":"loc","b":"c-1","":"loc","c":"","d":null}}""";
        WriteFile(store, P, content);
        WriteFile(store, Q, content);

        // Before any Sanitize the built-in ids are the known ones.
        Assert.Equal(new Dictionary<string, string> { ["a"] = "loc" }, store.Snapshot(P));

        // Later loads are cleaned against the set given last.
        store.Sanitize(new HashSet<string> { "loc", "c-1" });
        Assert.Equal(new Dictionary<string, string> { ["a"] = "loc", ["b"] = "c-1" }, store.Snapshot(Q));
    }

    [Fact]
    public void A_newer_project_file_is_never_overwritten()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        const string newer = """{"schemaVersion":99,"assignments":{"a":"loc"}}""";
        WriteFile(store, P, newer);
        var changed = 0;
        store.Changed += (_, _) => changed++;

        Assert.Empty(store.Snapshot(P));
        var ex = Assert.Throws<InvalidOperationException>(() => store.Set(P, "b", "loc"));
        Assert.Contains("tab-categories.json", ex.Message);
        Assert.Null(store.Get(P, "b"));
        Assert.Equal(newer, File.ReadAllText(store.FilePathOf(P)));
        Assert.Equal(0, changed);

        // Other projects are not affected.
        store.Set(Q, "b", "loc");
        Assert.Equal("loc", store.Get(Q, "b"));
    }

    [Fact]
    public void A_write_error_leaves_the_assignment_in_memory_and_Changed_is_raised()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        // A file where the project folder belongs: nothing can be read from it, and creating the folder fails.
        Directory.CreateDirectory(Path.Combine(dir.Path, "projects"));
        File.WriteAllText(Path.Combine(dir.Path, "projects", P.ToString("D")), "x");
        var changed = 0;
        store.Changed += (_, _) => changed++;

        var failure = Record.Exception(() => store.Set(P, "a", "loc"));
        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
        Assert.Equal("loc", store.Get(P, "a"));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void A_broken_project_file_is_reported_once_with_its_bad_copy()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        WriteFile(store, P, "{ broken");
        var problems = new List<string>();
        store.Problem += (_, message) => problems.Add(message);

        Assert.Empty(store.Snapshot(P));
        Assert.Empty(store.Snapshot(P));                                                    // loaded once: reported once

        var problem = Assert.Single(problems);
        Assert.Contains(P.ToString("D"), problem);
        Assert.Contains(store.FilePathOf(P) + ".bad", problem);
        Assert.False(store.IsProtected(P));
    }

    [Fact]
    public void A_newer_project_file_is_reported_and_protected()
    {
        using var dir = new TempDir();
        var store = new TabAssignmentStore(dir.Path);
        WriteFile(store, P, """{"schemaVersion":99,"assignments":{"a":"loc"}}""");
        var problems = new List<string>();
        store.Problem += (_, message) => problems.Add(message);

        Assert.True(store.IsProtected(P));
        Assert.False(store.IsProtected(Q));
        Assert.Contains(P.ToString("D"), Assert.Single(problems));
        Assert.Contains("newer version", problems[0]);

        // A missing file is no problem.
        Assert.Empty(store.Snapshot(Q));
        Assert.Single(problems);
    }
}
