namespace TotalWarModTool.ProjectCheck.Tests;

public sealed class CheckedFilesTests : IDisposable
{
    private static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private readonly TempDir _tmp = new();

    public void Dispose() => _tmp.Dispose();

    [Fact]
    public void Unchanged_folders_are_equal()
    {
        var first = Project("first");
        var second = Project("second");

        var before = Read(first, second);
        var after = Read(second.ToUpperInvariant(), first);

        Assert.True(before.Equals(after));
        Assert.True(before.Equals((object)after));
        Assert.Equal(before.GetHashCode(), after.GetHashCode());
        Assert.False(before.Equals(null));
        Assert.NotEqual(before, Read(first));
    }

    [Theory]
    [InlineData("length")]
    [InlineData("time")]
    [InlineData("new")]
    [InlineData("deleted")]
    [InlineData("renamed")]
    public void A_change_below_pack_is_seen(string change)
    {
        var project = Project("first");
        var file = Path.Combine(project, "pack", "db", "units_tables", "a.tsv");
        var before = Read(project);

        switch (change)
        {
            case "length":
                Write(file, "longer content");
                break;
            case "time":
                File.SetLastWriteTimeUtc(file, Time.AddMinutes(1));
                break;
            case "new":
                Write(Path.Combine(project, "pack", "db", "units_tables", "b.tsv"), "content");
                break;
            case "deleted":
                File.Delete(file);
                break;
            case "renamed":
                File.Move(file, Path.Combine(project, "pack", "db", "units_tables", "c.tsv"));
                break;
        }

        Assert.NotEqual(before, Read(project));
    }

    [Fact]
    public void Other_folders_and_ignored_files_do_not_count()
    {
        var project = Project("first");
        var before = Read(project);

        Write(Path.Combine(project, "build", "x.pack"), "content");
        Write(Path.Combine(project, "project.json"), "content");
        Write(Path.Combine(project, "pack", "db", "units_tables", "a.tsv.bak"), "content");

        Assert.Equal(before, Read(project));
    }

    [Fact]
    public void A_missing_project_folder_is_a_state_of_its_own()
    {
        var project = _tmp.File("gone");
        var missing = Read(project);
        Assert.Equal(missing, Read(project));

        Directory.CreateDirectory(Path.Combine(project, "pack"));

        Assert.NotEqual(missing, Read(project));
    }

    [Fact]
    public void A_folder_that_cannot_be_listed_is_seen()
    {
        var project = Project("first");
        var before = Read(project);
        var outside = _tmp.File("outside");
        Directory.CreateDirectory(outside);
        if (!JunctionHelper.TryCreate(Path.Combine(project, "pack", "link"), outside))
        {
            return;
        }

        var linked = Read(project);

        Assert.NotEqual(before, linked);
        Assert.Equal(linked, Read(project));
    }

    [Fact]
    public void A_cancelled_token_stops()
    {
        var cancelled = new CancellationToken(canceled: true);

        Assert.ThrowsAny<OperationCanceledException>(() => CheckedFiles.Read([Project("first")], cancelled));
        Assert.ThrowsAny<OperationCanceledException>(() => CheckedFiles.Read([], cancelled));
    }

    private static CheckedFiles Read(params string[] folders) => CheckedFiles.Read(folders, CancellationToken.None);

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, Time);
    }

    private string Project(string name)
    {
        var folder = _tmp.File(name);
        Write(Path.Combine(folder, "pack", "db", "units_tables", "a.tsv"), "content");
        return folder;
    }
}
