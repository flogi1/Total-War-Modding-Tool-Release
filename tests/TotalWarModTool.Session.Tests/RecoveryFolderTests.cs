using System.Text;

namespace TotalWarModTool.Session.Tests;

public class RecoveryFolderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 34, 56, TimeSpan.FromHours(1));

    private static RecoveryEntry Entry(string text = "a\tb\r\n", long? length = 12, string? hash = "abc", string file = @"db\x_tables\a.tsv",
        Guid? id = null, Guid? project = null) =>
        new(id ?? Guid.NewGuid(), "game", Now, new RecoveryFileState(project ?? Guid.NewGuid(), file, length, hash, text));

    private static string RootOf(TempDir dir) => Path.Combine(dir.Path, "recovery");

    private static string[] Folders(string root) => Directory.Exists(root) ? Directory.GetDirectories(root) : [];

    // A folder of an instance that is gone: written, then released.
    private static string Orphan(string root, params RecoveryEntry[] entries)
    {
        var before = Folders(root);
        using (var folder = RecoveryFolder.Create(root))
        {
            foreach (var entry in entries)
            {
                folder.Write(entry);
            }
        }

        return Folders(root).Except(before).Single();
    }

    private static string Raw(string root, Guid id, string json)
    {
        var folder = Path.Combine(root, Guid.NewGuid().ToString());
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, id + ".json");
        File.WriteAllText(file, json, new UTF8Encoding(false));
        return file;
    }

    private static RecoveryContent ReadOnly(string root)
    {
        var folder = Assert.Single(RecoveryFolder.ClaimOrphans(root));
        using (folder)
        {
            return folder.Read();
        }
    }

    [Theory]
    [InlineData("Umlaut ä ö ü €\r\nzweite\tZeile\n\"quoted\" \\ back", 12L, "0AF3")]
    [InlineData("", null, null)]
    public void An_entry_comes_back_as_it_was(string text, long? length, string? hash)
    {
        using var dir = new TempDir();
        var entry = Entry(text, length, hash);
        Orphan(RootOf(dir), entry);

        var content = ReadOnly(RootOf(dir));

        Assert.Equal(entry, Assert.Single(content.Entries));
        Assert.Empty(content.Problems);
    }

    private static RecoveryEntry ObjectEntry(SessionObjectTab tab, string text = "block", string baseline = "old", Guid? project = null,
        string? projectName = null) =>
        new(Guid.NewGuid(), "game", Now, null, new RecoveryObjectState(tab, text, baseline, project, projectName));

    private static void AssertSameTab(SessionObjectTab expected, SessionObjectTab actual)
    {
        Assert.Equal(expected.Position, actual.Position);
        Assert.Equal(expected.History.Count, actual.History.Count);
        foreach (var (want, got) in expected.History.Zip(actual.History))
        {
            Assert.Equal((want.Table, want.RootPackPath), (got.Table, got.RootPackPath));
            Assert.Equal(want.KeyValues, got.KeyValues);
        }
    }

    [Theory]
    [InlineData(true, "old\r\n\tblock ö")]
    [InlineData(false, "")]
    public void An_object_backup_comes_back_as_written(bool withProject, string baseline)
    {
        using var dir = new TempDir();
        var tab = new SessionObjectTab(
            [new SessionObjectRef("x_tables", ["k1", "ä"], @"D:\mod.pack"), new SessionObjectRef("y_tables", ["k2"], null)], 1);
        var entry = ObjectEntry(tab, "name = \"Über ß €\"\r\n\tvalue = 1\r\n", baseline,
            withProject ? Guid.NewGuid() : null, withProject ? "Mein Projekt ü" : null);
        Orphan(RootOf(dir), entry);

        var content = ReadOnly(RootOf(dir));

        Assert.Empty(content.Problems);
        var read = Assert.Single(content.Entries);
        Assert.Equal((entry.Id, entry.GameId, entry.SavedAt), (read.Id, read.GameId, read.SavedAt));
        Assert.Null(read.File);
        var (expected, actual) = (entry.Object!, read.Object!);
        Assert.Equal((expected.Text, expected.BaselineText, expected.ProjectId, expected.ProjectName),
            (actual.Text, actual.BaselineText, actual.ProjectId, actual.ProjectName));
        AssertSameTab(expected.Tab, actual.Tab);
    }

    [Fact]
    public void A_file_backup_of_plan_4a_is_still_read()
    {
        using var dir = new TempDir();
        var id = Guid.NewGuid();
        Raw(RootOf(dir), id, """
            {
              "schemaVersion": 1,
              "gameId": "game",
              "savedAt": "2026-12-28T12:34:56+01:00",
              "file": {
                "projectId": "46e87609-af6e-4857-bea4-f29b4fbd55fd",
                "relativeFile": "db\\x_tables\\a.tsv",
                "baseLength": 12,
                "baseHash": "abc",
                "text": "a\tb\r\n"
              }
            }
            """);

        var content = ReadOnly(RootOf(dir));

        var expected = new RecoveryEntry(id, "game", Now,
            new RecoveryFileState(new Guid("46e87609-af6e-4857-bea4-f29b4fbd55fd"), @"db\x_tables\a.tsv", 12, "abc", "a\tb\r\n"));
        Assert.Equal(expected, Assert.Single(content.Entries));
        Assert.Empty(content.Problems);
    }

    private const string GoodRef = """{"table":"x_tables","keyValues":["k"]}""";
    private const string GoodTab = """{"history":[""" + GoodRef + """],"position":0}""";
    private const string GoodObject = """{"tab":""" + GoodTab + ""","text":"t","baselineText":""}""";
    private const string GoodFile = """{"projectId":"46e87609-af6e-4857-bea4-f29b4fbd55fd","relativeFile":"a.tsv","text":"x"}""";

    private static string Body(string rest) =>
        """{"schemaVersion":1,"gameId":"game","savedAt":"2026-12-28T12:00:00+01:00",""" + rest + "}";

    private static string ObjectBody(string tab = GoodTab, string text = "\"t\"", string rest = ",\"baselineText\":\"\"") =>
        Body("\"object\":{\"tab\":" + tab + ",\"text\":" + text + rest + "}");

    private static string TabOf(string history) => "{\"history\":" + history + ",\"position\":0}";

    // The positive control of the theory below: the parts it is built from do load.
    [Fact]
    public void The_parts_of_the_broken_cases_load_when_nothing_is_wrong()
    {
        using var dir = new TempDir();
        Raw(RootOf(dir), Guid.NewGuid(), ObjectBody());
        Raw(RootOf(dir), Guid.NewGuid(), Body("\"object\":" + GoodObject + ",\"file\":null"));
        Raw(RootOf(dir), Guid.NewGuid(), Body("\"file\":" + GoodFile + ",\"object\":null"));

        var folders = RecoveryFolder.ClaimOrphans(RootOf(dir));
        var contents = folders.Select(folder => folder.Read()).ToList();
        foreach (var folder in folders)
        {
            folder.Dispose();
        }

        Assert.Equal(3, contents.Sum(content => content.Entries.Count));
        Assert.All(contents, content => Assert.Empty(content.Problems));
    }

    public static TheoryData<string, string> UnusableBackups => new()
    {
        { "both parts", Body("\"file\":" + GoodFile + ",\"object\":" + GoodObject) },
        { "a file and an empty object", Body("\"file\":" + GoodFile + ",\"object\":{}") },
        { "neither part", Body("\"other\":1") },
        { "both null", Body("\"file\":null,\"object\":null") },
        { "object empty", Body("\"object\":{}") },
        { "object is a number", Body("\"object\":7") },
        { "tab null", ObjectBody(tab: "null") },
        { "history empty", ObjectBody(tab: TabOf("[]")) },
        { "history null entry", ObjectBody(tab: TabOf("[null]")) },
        { "history as text", ObjectBody(tab: TabOf("\"x\"")) },
        { "entry without table", ObjectBody(tab: TabOf("""[{"keyValues":["k"]}]""")) },
        { "entry without keyValues", ObjectBody(tab: TabOf("""[{"table":"x_tables"}]""")) },
        { "null key value", ObjectBody(tab: TabOf("""[{"table":"x_tables","keyValues":["k",null]}]""")) },
        { "text missing", Body("\"object\":{\"tab\":" + GoodTab + ",\"baselineText\":\"\"}") },
        { "text empty", ObjectBody(text: "\"\"") },
        { "baselineText missing", ObjectBody(rest: "") },
        { "projectId empty", ObjectBody(rest: ",\"baselineText\":\"\",\"projectId\":\"00000000-0000-0000-0000-000000000000\"") },
        { "projectId not a GUID", ObjectBody(rest: ",\"baselineText\":\"\",\"projectId\":\"nope\"") },
    };

    [Theory]
    [MemberData(nameof(UnusableBackups))]
    public void A_backup_that_is_not_usable_is_broken(string reason, string json)
    {
        using var dir = new TempDir();
        var root = RootOf(dir);
        var id = Guid.NewGuid();
        Raw(root, id, json);

        var content = ReadOnly(root);

        Assert.True(content.Entries.Count == 0, reason);
        var problem = Assert.Single(content.Problems);
        Assert.Equal((id, "game", RecoveryProblemKind.Broken, Path.Combine(root, id + ".json.bad")),
            (problem.Id, problem.GameId, problem.Kind, problem.Path));
        Assert.Equal(json, File.ReadAllText(problem.Path));
    }

    [Fact]
    public void A_history_that_is_too_long_is_cut_like_the_session()
    {
        using var dir = new TempDir();
        var history = Enumerable.Range(0, 60).Select(i => new SessionObjectRef("x_tables", [$"k{i}"], null)).ToList();
        var tab = new SessionObjectTab(history, 55);
        var store = new SessionStore(dir.Path, "testgame");
        store.Save(new SessionState([new("object:x_tables", "x_tables|k0", tab)], 0, []));
        Orphan(RootOf(dir), ObjectEntry(tab));

        var read = Assert.Single(ReadOnly(RootOf(dir)).Entries).Object!.Tab;

        Assert.Equal(50, read.History.Count);
        AssertSameTab(store.Load().State.Tabs.Single().Object!, read);
    }

    [Theory]
    [InlineData(9, 1)]
    [InlineData(-4, 0)]
    public void A_position_outside_the_history_is_clamped(int stored, int expected)
    {
        using var dir = new TempDir();
        Raw(RootOf(dir), Guid.NewGuid(), ObjectBody(tab: "{\"history\":[" + GoodRef + "," + GoodRef + "],\"position\":" + stored + "}"));

        Assert.Equal(expected, Assert.Single(ReadOnly(RootOf(dir)).Entries).Object!.Tab.Position);
    }

    [Fact]
    public void Unmark_leaves_the_backup()
    {
        using var dir = new TempDir();
        var entry = Entry();
        using var folder = RecoveryFolder.Create(RootOf(dir));
        folder.Write(entry);
        folder.Mark(entry.Id);

        folder.Unmark(entry.Id);

        Assert.False(folder.IsMarked(entry.Id));
        Assert.Equal(entry, Assert.Single(folder.Read().Entries));
    }

    [Fact]
    public void Unmark_without_a_mark_is_no_error()
    {
        using var dir = new TempDir();
        using var folder = RecoveryFolder.Create(RootOf(dir));

        folder.Unmark(Guid.NewGuid());

        Assert.True(folder.RemoveIfEmpty());
        folder.Unmark(Guid.NewGuid());
    }

    [Fact]
    public void A_folder_in_use_is_not_claimed()
    {
        using var dir = new TempDir();
        using var folder = RecoveryFolder.Create(RootOf(dir));
        folder.Write(Entry());

        Assert.Empty(RecoveryFolder.ClaimOrphans(RootOf(dir)));
    }

    [Fact]
    public void A_released_folder_is_claimed()
    {
        using var dir = new TempDir();
        Orphan(RootOf(dir), Entry());

        using var claimed = Assert.Single(RecoveryFolder.ClaimOrphans(RootOf(dir)));
    }

    [Fact]
    public void Only_one_of_two_gets_it()
    {
        using var dir = new TempDir();
        Orphan(RootOf(dir), Entry());

        using var first = Assert.Single(RecoveryFolder.ClaimOrphans(RootOf(dir)));

        Assert.Empty(RecoveryFolder.ClaimOrphans(RootOf(dir)));
    }

    [Fact]
    public void A_folder_without_a_lock_file_is_claimed()
    {
        using var dir = new TempDir();
        var folder = Orphan(RootOf(dir), Entry());
        File.Delete(Path.Combine(folder, "owner.lock"));

        using var claimed = Assert.Single(RecoveryFolder.ClaimOrphans(RootOf(dir)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_empty_folder_is_removed(bool withLock)
    {
        using var dir = new TempDir();
        var folder = Path.Combine(RootOf(dir), Guid.NewGuid().ToString());
        Directory.CreateDirectory(folder);
        if (withLock)
        {
            File.WriteAllBytes(Path.Combine(folder, "owner.lock"), []);
        }

        Assert.Empty(RecoveryFolder.ClaimOrphans(RootOf(dir)));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Other_folders_and_files_are_left_alone()
    {
        using var dir = new TempDir();
        var root = RootOf(dir);
        var other = Path.Combine(root, "not-a-guid");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(root, Guid.NewGuid() + ".json.bad"), "x");
        var target = Path.Combine(dir.Path, "elsewhere");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.tmp"), "x");
        var link = Path.Combine(root, Guid.NewGuid().ToString());
        var linked = JunctionHelper.TryCreate(link, target);
        try
        {
            Assert.Empty(RecoveryFolder.ClaimOrphans(root));

            Assert.True(Directory.Exists(other));
            Assert.Single(Directory.GetFiles(root));
            Assert.True(File.Exists(Path.Combine(target, "keep.tmp")));
            Assert.False(File.Exists(Path.Combine(target, "owner.lock")));
        }
        finally
        {
            if (linked)
            {
                Directory.Delete(link);
            }
        }
    }

    [Fact]
    public void A_missing_root_gives_nothing()
    {
        using var dir = new TempDir();

        Assert.Empty(RecoveryFolder.ClaimOrphans(RootOf(dir)));
        Assert.False(Directory.Exists(RootOf(dir)));
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("""{"schemaVersion":1}""")]
    [InlineData("""{"schemaVersion":1,"gameId":"game","savedAt":"2026-12-28T12:00:00+01:00","file":{"projectId":"00000000-0000-0000-0000-000000000000","relativeFile":"a.tsv","text":"x"}}""")]
    [InlineData("""{"schemaVersion":1,"gameId":"game","savedAt":"2026-12-28T12:00:00+01:00","file":{"projectId":"46e87609-af6e-4857-bea4-f29b4fbd55fd","relativeFile":"","text":"x"}}""")]
    [InlineData("""{"schemaVersion":1,"gameId":"game","savedAt":"2026-12-28T12:00:00+01:00","file":{"projectId":"46e87609-af6e-4857-bea4-f29b4fbd55fd","relativeFile":"a.tsv"}}""")]
    [InlineData("""{"schemaVersion":1,"gameId":"game","savedAt":"2026-12-28T12:00:00+01:00","file":7}""")]
    public void A_broken_backup_is_copied_and_reported_once(string json)
    {
        using var dir = new TempDir();
        var root = RootOf(dir);
        var id = Guid.NewGuid();
        var file = Raw(root, id, json);
        var bad = Path.Combine(root, id + ".json.bad");

        using var folder = Assert.Single(RecoveryFolder.ClaimOrphans(root));
        var content = folder.Read();

        var problem = Assert.Single(content.Problems);
        Assert.Equal((id, RecoveryProblemKind.Broken, bad), (problem.Id, problem.Kind, problem.Path));
        Assert.Empty(content.Entries);
        Assert.Equal(json, File.ReadAllText(bad));
        Assert.False(File.Exists(file));
        Assert.Empty(folder.Read().Problems);
        Assert.True(folder.RemoveIfEmpty());
        Assert.Empty(Folders(root));
    }

    [Theory]
    [InlineData(@"..\x.tsv")]
    [InlineData(@"db\..\..\x.tsv")]
    [InlineData("db/../x.tsv")]
    [InlineData(@"C:\x.tsv")]
    [InlineData(@"\\server\x.tsv")]
    public void A_path_that_leaves_the_pack_folder_is_broken(string path)
    {
        using var dir = new TempDir();
        Orphan(RootOf(dir), Entry(file: path));

        var content = ReadOnly(RootOf(dir));

        Assert.Equal(RecoveryProblemKind.Broken, Assert.Single(content.Problems).Kind);
        Assert.Empty(content.Entries);
        Assert.Equal("game", content.Problems[0].GameId);
    }

    [Theory]
    [InlineData("""{"schemaVersion":2,"gameId":"game"}""", "game")]
    [InlineData("""{"schemaVersion":2,"gameId":"game","savedAt":5,"file":[1,2]}""", "game")]
    [InlineData("""{"schemaVersion":9,"gameId":{"id":"game"},"file":"text"}""", null)]
    public void A_backup_of_a_newer_version_stays_and_is_reported(string json, string? game)
    {
        using var dir = new TempDir();
        var root = RootOf(dir);
        var id = Guid.NewGuid();
        var file = Raw(root, id, json);

        var content = ReadOnly(root);

        var problem = Assert.Single(content.Problems);
        Assert.Equal((id, game, RecoveryProblemKind.NewerVersion, file), (problem.Id, problem.GameId, problem.Kind, problem.Path));
        Assert.Empty(content.Entries);
        Assert.Equal(json, File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(root));
    }

    [Fact]
    public void A_locked_backup_is_left_for_the_next_start()
    {
        using var dir = new TempDir();
        var entry = Entry();
        var folder = Orphan(RootOf(dir), entry);
        var file = Path.Combine(folder, entry.Id + ".json");

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var content = ReadOnly(RootOf(dir));
            Assert.Empty(content.Entries);
            Assert.Empty(content.Problems);
        }

        Assert.Single(ReadOnly(RootOf(dir)).Entries);
    }

    [Fact]
    public void The_mark_goes_with_the_backup()
    {
        using var dir = new TempDir();
        var entry = Entry();
        using var folder = RecoveryFolder.Create(RootOf(dir));
        folder.Write(entry);
        Assert.False(folder.IsMarked(entry.Id));

        folder.Mark(entry.Id);
        Assert.True(folder.IsMarked(entry.Id));
        Assert.False(folder.RemoveIfEmpty());

        Assert.True(folder.Delete(entry.Id));
        Assert.False(folder.IsMarked(entry.Id));
        Assert.True(folder.RemoveIfEmpty());
        Assert.Empty(Folders(RootOf(dir)));
    }

    [Fact]
    public void Leftovers_of_a_write_are_removed()
    {
        using var dir = new TempDir();
        var entry = Entry();
        var folder = Orphan(RootOf(dir), entry);
        var temp = Path.Combine(folder, entry.Id + ".json.1a2b3c4d.tmp");
        var mark = Path.Combine(folder, Guid.NewGuid() + ".restoring");
        File.WriteAllText(temp, "half");
        File.WriteAllBytes(mark, []);

        var content = ReadOnly(RootOf(dir));

        Assert.Single(content.Entries);
        Assert.False(File.Exists(temp));
        Assert.False(File.Exists(mark));
    }

    [Fact]
    public void After_the_folder_is_gone_or_released_delete_and_is_marked_are_harmless()
    {
        using var dir = new TempDir();
        var removed = RecoveryFolder.Create(RootOf(dir));
        Assert.True(removed.RemoveIfEmpty());
        var released = RecoveryFolder.Create(RootOf(dir));
        var entry = Entry();
        released.Write(entry);
        released.Mark(entry.Id);
        released.Dispose();

        foreach (var folder in new[] { removed, released })
        {
            Assert.True(folder.Delete(entry.Id));
            Assert.False(folder.IsMarked(entry.Id));
        }

        using var claimed = Assert.Single(RecoveryFolder.ClaimOrphans(RootOf(dir)));
        Assert.True(claimed.IsMarked(entry.Id));
        Assert.True(claimed.DeleteAll());
        Assert.Empty(Folders(RootOf(dir)));
    }
}
