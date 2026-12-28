using TotalWarModTool.Objects;

namespace TotalWarModTool.ProjectCheck.Tests;

public class IgnoredFindingsStoreTests
{
    private static readonly Guid P = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Q = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static FindingIdentity Finding(string value = "u_gone", string key = "7") =>
        new("allowed_tables", [key], null, "unit", value, RowFindingKind.ReferenceNotFound);

    private static void WriteFile(IgnoredFindingsStore store, Guid project, string content)
    {
        var path = store.FilePathOf(project);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void Set_writes_the_project_file_and_a_new_store_reads_it_back()
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        Assert.Equal(Path.Combine(dir.Path, "projects", P.ToString("D"), "ignored-findings.json"), store.FilePathOf(P));
        Assert.False(store.IsIgnored(P, Finding()));

        store.Set(P, Finding(), true);
        Assert.True(store.IsIgnored(P, Finding()));
        Assert.False(store.IsIgnored(Q, Finding()));
        Assert.Contains("\"schemaVersion\": 1", File.ReadAllText(store.FilePathOf(P)));

        var fresh = new IgnoredFindingsStore(dir.Path);
        Assert.True(fresh.IsIgnored(P, Finding()));
        Assert.False(fresh.IsIgnored(Q, Finding()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_finding_without_a_field_is_refused_before_any_change(string? field)
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        var changed = 0;
        store.Changed += (_, _) => changed++;
        var finding = Finding() with { Field = field };

        Assert.Throws<ArgumentException>(() => store.Set(P, finding, true));

        Assert.False(store.IsIgnored(P, finding));
        Assert.Equal(0, changed);
        Assert.False(File.Exists(store.FilePathOf(P)));
    }

    [Theory]
    [InlineData("Größe")]
    [InlineData("a\"b")]
    [InlineData(@"a\b")]
    [InlineData(" x ")]
    public void Special_characters_survive(string text)
    {
        using var dir = new TempDir();
        new IgnoredFindingsStore(dir.Path).Set(P, Finding(value: text, key: text), true);

        Assert.True(new IgnoredFindingsStore(dir.Path).IsIgnored(P, Finding(value: text, key: text)));
    }

    [Fact]
    public void Another_value_is_not_ignored()
    {
        using var dir = new TempDir();
        new IgnoredFindingsStore(dir.Path).Set(P, Finding(), true);

        var fresh = new IgnoredFindingsStore(dir.Path);
        Assert.False(fresh.IsIgnored(P, Finding(value: "u_other")));
        Assert.False(fresh.IsIgnored(P, Finding(value: "U_GONE")));
        Assert.False(fresh.IsIgnored(P, Finding(key: "8")));
    }

    [Fact]
    public void A_finding_of_a_table_without_key_is_kept_by_file()
    {
        using var dir = new TempDir();
        var finding = new FindingIdentity("loose_tables", [], @"db\loose_tables\a.tsv", "unit", "", RowFindingKind.RequiredValueEmpty);
        new IgnoredFindingsStore(dir.Path).Set(P, finding, true);

        var fresh = new IgnoredFindingsStore(dir.Path);
        Assert.True(fresh.IsIgnored(P, finding));
        Assert.False(fresh.IsIgnored(P, finding with { EntryPath = @"db\loose_tables\b.tsv" }));
    }

    [Fact]
    public void Set_false_removes_it_and_Changed_comes_only_on_a_real_change()
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        var changed = 0;
        store.Changed += (_, _) => changed++;

        store.Set(P, Finding(), false);
        Assert.Equal(0, changed);
        Assert.False(File.Exists(store.FilePathOf(P)));
        store.Set(P, Finding(), true);
        Assert.Equal(1, changed);
        store.Set(P, Finding(), true);
        Assert.Equal(1, changed);
        store.Set(P, Finding(), false);
        Assert.Equal(2, changed);
        Assert.False(store.IsIgnored(P, Finding()));
        Assert.False(new IgnoredFindingsStore(dir.Path).IsIgnored(P, Finding()));
    }

    [Fact]
    public void The_file_keeps_the_order_in_which_findings_were_ignored()
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        store.Set(P, Finding("v_a"), true);
        store.Set(P, Finding("v_b"), true);
        store.Set(P, Finding("v_c"), true);
        store.Set(P, Finding("v_a"), false);
        store.Set(P, Finding("v_d"), true);

        var content = File.ReadAllText(store.FilePathOf(P));
        Assert.DoesNotContain("v_a", content);
        var positions = new[] { "v_b", "v_c", "v_d" }.Select(v => content.IndexOf(v, StringComparison.Ordinal)).ToList();
        Assert.All(positions, p => Assert.True(p >= 0));
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void A_broken_file_is_copied_to_bad_and_starts_empty()
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        WriteFile(store, P, "{ broken");
        var problems = new List<string>();
        store.Problem += (_, message) => problems.Add(message);

        Assert.False(store.IsIgnored(P, Finding()));
        Assert.False(store.IsProtected(P));
        Assert.True(File.Exists(store.FilePathOf(P) + ".bad"));
        store.Set(P, Finding(), true);
        Assert.True(new IgnoredFindingsStore(dir.Path).IsIgnored(P, Finding()));

        var problem = Assert.Single(problems);
        Assert.Contains(P.ToString("D"), problem);
        Assert.Contains(store.FilePathOf(P) + ".bad", problem);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_newer_or_locked_file_is_never_written(bool locked)
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        var content = $$"""{"schemaVersion":{{(locked ? 1 : 2)}},"ignored":[{"table":"allowed_tables","key":["7"],"field":"unit","value":"u_gone","kind":"ReferenceNotFound"}]}""";
        WriteFile(store, P, content);
        var changed = 0;
        var problems = new List<string>();
        store.Changed += (_, _) => changed++;
        store.Problem += (_, message) => problems.Add(message);

        using (locked ? new FileStream(store.FilePathOf(P), FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            Assert.True(store.IsProtected(P));
            Assert.False(store.IsIgnored(P, Finding()));
        }

        var ex = Assert.Throws<InvalidOperationException>(() => store.Set(P, Finding("u_other"), true));
        Assert.Contains("ignored-findings.json", ex.Message);
        Assert.False(store.IsIgnored(P, Finding("u_other")));
        Assert.Equal(0, changed);
        Assert.Equal(content, File.ReadAllText(store.FilePathOf(P)));
        Assert.Contains(P.ToString("D"), Assert.Single(problems));
        Assert.False(store.IsProtected(Q));
    }

    [Fact]
    public void A_failed_save_keeps_the_change_for_the_session()
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        // A file where the project folder belongs: nothing can be read from it, and creating the folder fails.
        Directory.CreateDirectory(Path.Combine(dir.Path, "projects"));
        File.WriteAllText(Path.Combine(dir.Path, "projects", P.ToString("D")), "x");
        var changed = 0;
        store.Changed += (_, _) => changed++;

        var failure = Record.Exception(() => store.Set(P, Finding(), true));
        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
        Assert.True(store.IsIgnored(P, Finding()));
        Assert.Equal(1, changed);
    }

    [Theory]
    [InlineData("""{"key":["7"],"field":"unit","value":"x","kind":"ReferenceNotFound"}""")]
    [InlineData("""{"table":"allowed_tables","key":["7"],"value":"x","kind":"ReferenceNotFound"}""")]
    [InlineData("""{"table":"allowed_tables","key":["7"],"field":"unit","value":"x","kind":"Nope"}""")]
    [InlineData("""{"table":"allowed_tables","key":["7"],"field":"unit","value":"x","kind":"0"}""")]
    [InlineData("""{"table":"allowed_tables","key":["7"],"field":"unit","value":"x","kind":0}""")]
    [InlineData("""{"table":"allowed_tables","key":[null],"field":"unit","value":"x","kind":"ReferenceNotFound"}""")]
    [InlineData("null")]
    public void Unusable_entries_are_skipped(string unusable)
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        const string valid = """{"table":"allowed_tables","key":["7"],"field":"unit","value":"u_gone","kind":"ReferenceNotFound"}""";
        WriteFile(store, P, $$"""{"schemaVersion":1,"ignored":[{{unusable}},{{valid}}]}""");

        Assert.True(store.IsIgnored(P, Finding()));
        Assert.False(File.Exists(store.FilePathOf(P) + ".bad"));

        // Only the valid entry is kept, so it is all that a save writes back.
        store.Set(P, Finding("u_other"), true);
        Assert.DoesNotContain("\"x\"", File.ReadAllText(store.FilePathOf(P)));
    }

    [Fact]
    public void A_missing_key_value_and_file_count_as_empty()
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        WriteFile(store, P, """{"schemaVersion":1,"ignored":[{"table":"allowed_tables","field":"unit","kind":"RequiredValueEmpty"}]}""");

        Assert.True(store.IsIgnored(P, new FindingIdentity("allowed_tables", [], null, "unit", "", RowFindingKind.RequiredValueEmpty)));
    }

    [Fact]
    public void A_duplicate_entry_is_gone_after_one_removal()
    {
        using var dir = new TempDir();
        var store = new IgnoredFindingsStore(dir.Path);
        const string entry = """{"table":"allowed_tables","key":["7"],"field":"unit","value":"u_gone","kind":"ReferenceNotFound"}""";
        WriteFile(store, P, $$"""{"schemaVersion":1,"ignored":[{{entry}},{{entry}}]}""");

        store.Set(P, Finding(), false);

        Assert.False(store.IsIgnored(P, Finding()));
        Assert.False(new IgnoredFindingsStore(dir.Path).IsIgnored(P, Finding()));
    }
}
