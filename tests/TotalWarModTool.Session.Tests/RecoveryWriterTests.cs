namespace TotalWarModTool.Session.Tests;

public class RecoveryWriterTests
{
    private static RecoveryEntry Entry(Guid id, string text = "text") =>
        new(id, "game", DateTimeOffset.UnixEpoch, new RecoveryFileState(Guid.NewGuid(), @"db\x_tables\a.tsv", 1, "h", text));

    private static string RootOf(TempDir dir) => Path.Combine(dir.Path, "recovery");

    private static string[] Backups(TempDir dir) =>
        Directory.Exists(RootOf(dir)) ? Directory.GetFiles(RootOf(dir), "*.json", SearchOption.AllDirectories) : [];

    private static bool Write(RecoveryWriter writer, Guid id, string text = "text") => writer.Write(writer.Begin(id), Entry(id, text));

    private static string[] Marks(TempDir dir) =>
        Directory.Exists(RootOf(dir)) ? Directory.GetFiles(RootOf(dir), "*.restoring", SearchOption.AllDirectories) : [];

    // A writer that runs the hook before or after the file is written.
    private static RecoveryWriter Hooked(TempDir dir, bool beforeWrite, Action hook) =>
        new(RootOf(dir), beforeWrite ? hook : null, beforeWrite ? null : hook);

    [Fact]
    public void A_mark_before_the_first_write_is_there_with_the_backup()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();

        writer.Mark(id);
        Assert.False(Directory.Exists(RootOf(dir)));
        Write(writer, id);

        Assert.Equal(id + ".restoring", Path.GetFileName(Assert.Single(Marks(dir))));
        Assert.Single(Backups(dir));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mark_set_during_a_write_is_there_afterwards(bool beforeWrite)
    {
        using var dir = new TempDir();
        var id = Guid.NewGuid();
        RecoveryWriter? writer = null;
        using (writer = Hooked(dir, beforeWrite, () => writer!.Mark(id)))
        {
            Assert.True(Write(writer, id));

            Assert.Single(Marks(dir));
            Assert.Single(Backups(dir));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_unmark_during_a_write_is_kept(bool beforeWrite)
    {
        using var dir = new TempDir();
        var id = Guid.NewGuid();
        RecoveryWriter? writer = null;
        using (writer = Hooked(dir, beforeWrite, () => writer!.Unmark(id)))
        {
            writer.Mark(id);

            Assert.True(Write(writer, id));

            Assert.Empty(Marks(dir));
            Assert.Single(Backups(dir));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_marked_backup_deleted_during_its_write_leaves_nothing(bool beforeWrite)
    {
        using var dir = new TempDir();
        var id = Guid.NewGuid();
        RecoveryWriter? writer = null;
        using (writer = Hooked(dir, beforeWrite, () => writer!.Delete(id)))
        {
            writer.Mark(id);

            Assert.False(Write(writer, id));

            Assert.Empty(Marks(dir));
            Assert.Empty(Backups(dir));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_marked_write_that_outlives_delete_all_leaves_nothing(bool beforeWrite)
    {
        using var dir = new TempDir();
        var id = Guid.NewGuid();
        RecoveryWriter? writer = null;
        using (writer = Hooked(dir, beforeWrite, () => writer!.DeleteAll()))
        {
            writer.Mark(id);

            Assert.False(Write(writer, id));

            Assert.Empty(Directory.GetDirectories(RootOf(dir)));
        }
    }

    [Fact]
    public void Delete_forgets_the_mark()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        writer.Mark(id);
        Write(writer, id);
        Assert.Single(Marks(dir));

        writer.Delete(id);
        Assert.Empty(Marks(dir));
        Write(writer, id);

        Assert.Empty(Marks(dir));
        Assert.Single(Backups(dir));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unmark_survives_the_next_write(bool writtenBefore)
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        writer.Mark(id);
        if (writtenBefore)
        {
            Write(writer, id);
            Assert.Single(Marks(dir));
        }

        writer.Unmark(id);
        Write(writer, id);

        Assert.Empty(Marks(dir));
    }

    [Fact]
    public void A_mark_that_cannot_be_removed_stays_a_mark()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        writer.Mark(id);
        Write(writer, id);
        var mark = Assert.Single(Marks(dir));

        using (new FileStream(mark, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var thrown = Record.Exception(() => writer.Unmark(id));
            Assert.True(thrown is IOException or UnauthorizedAccessException, thrown?.ToString());
        }

        File.Delete(mark);
        Write(writer, id);
        Assert.Single(Marks(dir));
    }

    [Fact]
    public void A_missing_mark_that_cannot_be_created_stops_the_write()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        Write(writer, id, "previous");
        var file = Assert.Single(Backups(dir));
        Directory.CreateDirectory(Path.ChangeExtension(file, ".restoring"));      // no file can be made there
        Record.Exception(() => writer.Mark(id));

        var thrown = Record.Exception(() => Write(writer, id, "next"));

        Assert.True(thrown is IOException or UnauthorizedAccessException, thrown?.ToString());
        Assert.Contains("previous", File.ReadAllText(file));
    }

    [Fact]
    public void A_mark_that_is_there_but_held_does_not_stop_the_write()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        writer.Mark(id);
        Write(writer, id, "previous");
        var mark = Assert.Single(Marks(dir));

        using (new FileStream(mark, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(Write(writer, id, "next"));
        }

        Assert.Contains("next", File.ReadAllText(Assert.Single(Backups(dir))));
        Assert.Single(Marks(dir));
    }

    [Fact]
    public void An_unwanted_mark_that_cannot_be_removed_does_not_stop_the_write()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        writer.Mark(id);
        Write(writer, id, "previous");
        var mark = Assert.Single(Marks(dir));

        using (new FileStream(mark, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            writer.Delete(id);
            Assert.True(Write(writer, id, "next"));
            Assert.Contains("next", File.ReadAllText(Assert.Single(Backups(dir))));
        }

        Assert.True(Write(writer, id, "later"));
        Assert.Empty(Marks(dir));
    }

    [Fact]
    public void Nothing_is_created_before_the_first_write()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();

        writer.Begin(id);
        writer.Delete(id);
        writer.RetryDeletes();

        Assert.False(Directory.Exists(RootOf(dir)));
        Assert.True(Write(writer, id));
        Assert.Single(Backups(dir));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_delete_around_the_write_wins(bool beforeWrite)
    {
        using var dir = new TempDir();
        RecoveryWriter? writer = null;
        var id = Guid.NewGuid();
        Action delete = () => writer!.Delete(id);
        using (writer = new RecoveryWriter(RootOf(dir), beforeWrite ? delete : null, beforeWrite ? null : delete))
        {
            Assert.False(Write(writer, id));
            Assert.Empty(Backups(dir));
        }
    }

    [Fact]
    public void A_new_write_after_a_delete_works()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        var stale = writer.Begin(id);
        writer.Delete(id);

        Assert.False(writer.Write(stale, Entry(id)));
        Assert.True(Write(writer, id));
        Assert.Single(Backups(dir));
    }

    [Fact]
    public void A_delete_that_failed_is_tried_again()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        Write(writer, id);
        var file = Assert.Single(Backups(dir));

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            writer.Delete(id);
            writer.RetryDeletes();
            Assert.True(File.Exists(file));
        }

        writer.RetryDeletes();
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void A_new_write_is_not_removed_by_an_old_delete()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        Write(writer, id);
        var file = Assert.Single(Backups(dir));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            writer.Delete(id);
        }

        Assert.True(Write(writer, id, "fresh"));
        writer.RetryDeletes();

        Assert.Contains("fresh", File.ReadAllText(file));
    }

    [Fact]
    public void Delete_all_removes_the_folder()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        Write(writer, id);
        var ticket = writer.Begin(id);

        Assert.True(writer.DeleteAll());

        Assert.Empty(Directory.GetDirectories(RootOf(dir)));
        Assert.False(writer.Write(ticket, Entry(id)));
        Assert.False(Write(writer, id));
        Assert.Empty(Directory.GetDirectories(RootOf(dir)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_write_that_outlives_delete_all_leaves_nothing(bool beforeWrite)
    {
        using var dir = new TempDir();
        RecoveryWriter? writer = null;
        Action deleteAll = () => writer!.DeleteAll();
        using (writer = new RecoveryWriter(RootOf(dir), beforeWrite ? deleteAll : null, beforeWrite ? null : deleteAll))
        {
            Assert.False(Write(writer, Guid.NewGuid()));
            Assert.Empty(Directory.GetDirectories(RootOf(dir)));
        }
    }

    [Fact]
    public void Disposing_releases_the_folder_and_keeps_the_backups()
    {
        using var dir = new TempDir();
        var writer = new RecoveryWriter(RootOf(dir));
        Write(writer, Guid.NewGuid());

        writer.Dispose();

        Assert.Single(Backups(dir));
        using var claimed = Assert.Single(RecoveryFolder.ClaimOrphans(RootOf(dir)));
    }

    [Fact]
    public void A_failed_write_keeps_the_previous_backup()
    {
        using var dir = new TempDir();
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();
        Write(writer, id, "previous");
        var file = Assert.Single(Backups(dir));

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var thrown = Record.Exception(() => Write(writer, id, "next"));
            Assert.True(thrown is IOException or UnauthorizedAccessException, thrown?.ToString());
        }

        Assert.Contains("previous", File.ReadAllText(file));
    }

    [Fact]
    public void A_root_that_cannot_be_created_throws_and_works_once_it_can()
    {
        using var dir = new TempDir();
        File.WriteAllText(RootOf(dir), "a file in the way");
        using var writer = new RecoveryWriter(RootOf(dir));
        var id = Guid.NewGuid();

        Assert.ThrowsAny<IOException>(() => Write(writer, id));

        File.Delete(RootOf(dir));
        Assert.True(Write(writer, id));
    }
}
