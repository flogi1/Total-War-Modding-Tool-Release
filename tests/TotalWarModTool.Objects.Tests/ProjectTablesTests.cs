namespace TotalWarModTool.Objects.Tests;

public class ProjectTablesTests
{
    private static void Write(TempDir tmp, params string[] relative)
    {
        var path = Path.Combine([tmp.Path, "pack", "db", .. relative]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
    }

    [Fact]
    public void The_folders_with_a_file_the_build_packs_are_listed_sorted()
    {
        using var tmp = new TempDir();
        Write(tmp, "b_tables", "a.tsv");
        Write(tmp, "B_upper_tables", "a.TSV");
        Write(tmp, "a_tables", "x.tsv");
        Write(tmp, "c_binary_tables", "data__");

        var (tables, problems) = ProjectTables.List(TestSources.Project(tmp.Path));

        Assert.Equal(["B_upper_tables", "a_tables", "b_tables", "c_binary_tables"], tables);
        Assert.Empty(problems);
    }

    [Fact]
    public void Folders_without_a_packed_file_and_files_below_db_do_not_count()
    {
        using var tmp = new TempDir();
        Write(tmp, "a_tables", "x.tsv");
        Write(tmp, "notes_tables", "readme.txt.bak");
        Write(tmp, "loose.tsv");
        Directory.CreateDirectory(Path.Combine(tmp.Path, "pack", "db", "empty_tables"));

        var (tables, problems) = ProjectTables.List(TestSources.Project(tmp.Path));

        Assert.Equal(["a_tables"], tables);
        Assert.Empty(problems);
    }

    [Fact]
    public void Without_a_db_folder_the_list_is_empty()
    {
        using var tmp = new TempDir();

        var (tables, problems) = ProjectTables.List(TestSources.Project(tmp.Path));

        Assert.Empty(tables);
        Assert.Empty(problems);
    }
}
