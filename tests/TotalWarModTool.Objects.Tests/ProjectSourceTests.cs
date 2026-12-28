using TotalWarModTool.PackFiles;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.TestSchema;

namespace TotalWarModTool.Objects.Tests;

/// <summary>What a project source reports: table files that stayed binary, ignored files and a folder that is gone.</summary>
public sealed class ProjectSourceTests : IDisposable
{
    private static readonly GameSchema Schema = Build(("units_tables", 1, [Field("key", key: true)]));

    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly string Binary = Path.Combine("pack", "db", "units_tables", "data__");

    private readonly TempDir _tmp = new();
    private readonly TableStore _store = new(Schema, ReferenceGraph.Build(Schema, GameTableVersions.Empty));

    public void Dispose() => _tmp.Dispose();

    private string Folder => _tmp.File("proj");

    private TableSource Project => TestSources.Project(Folder);

    private void WriteTsv(string name, string key) =>
        TestSources.WriteProjectTable(Folder, Schema, "units_tables", 1, name, [[key]]);

    private string WriteFile(string name, params byte[] bytes)
    {
        var path = Path.Combine(Folder, "pack", "db", "units_tables", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private MergedTable Get(params TableSource[] sources) => _store.Get("units_tables", TestSources.Order(sources), None);

    private string Signature() => _store.SignatureOf("units_tables", TestSources.Order(Project), None);

    private static IEnumerable<string> Keys(MergedTable table) => table.Rows.Select(r => (string)r.Cells[0]!);

    [Fact]
    public void A_table_file_that_stayed_binary_is_a_problem_and_the_tsv_next_to_it_is_read()
    {
        WriteTsv("a", "u1");
        WriteFile("data__", 1, 2, 3);

        var table = Get(Project);

        Assert.Equal(["u1"], Keys(table));
        var problem = Assert.Single(table.Problems);
        Assert.Equal(Project, problem.Source);
        Assert.Equal(Binary, problem.EntryPath);
        Assert.Equal(SourceProblemKind.DecodeFailed, problem.Kind);
        Assert.Contains(".tsv", problem.Detail);
    }

    [Fact]
    public void The_signature_follows_a_binary_table_file()
    {
        WriteTsv("a", "u1");
        var without = Signature();

        var path = WriteFile("data__", 1, 2, 3);
        var added = Signature();
        WriteFile("data__", 1, 2, 3, 4);
        var changed = Signature();
        File.Delete(path);

        Assert.NotEqual(without, added);
        Assert.NotEqual(added, changed);
        Assert.Equal(without, Signature());
    }

    [Fact]
    public void A_cached_table_sees_a_binary_file_that_appears_and_goes_away()
    {
        WriteTsv("a", "u1");
        Assert.Empty(Get(Project).Problems);

        var path = WriteFile("data__", 1, 2, 3);
        Assert.Single(Get(Project).Problems);

        File.Delete(path);
        Assert.Empty(Get(Project).Problems);
    }

    [Fact]
    public void Files_the_build_ignores_are_neither_read_nor_reported()
    {
        WriteTsv("a", "u1");
        WriteTsv("~$lock", "u_lock");
        WriteTsv("hidden", "u_hidden");
        File.SetAttributes(Path.Combine(Folder, "pack", "db", "units_tables", "hidden.tsv"), FileAttributes.Hidden);
        WriteFile("data__.bak", 1);
        WriteFile("data__.tmp", 1);
        WriteFile("data__~", 1);
        WriteFile(".~lock.a.tsv#", 1);
        File.SetAttributes(WriteFile("system", 1), FileAttributes.System);

        var table = Get(Project);

        Assert.Equal(["u1"], Keys(table));
        Assert.Empty(table.Problems);
    }

    [Fact]
    public void A_binary_file_replaces_an_earlier_file_with_the_same_pack_path()
    {
        var first = _tmp.File("first");
        TestSources.WriteProjectTable(first, Schema, "units_tables", 1, "data__", [["u_replaced"]]);
        WriteFile("data__", 1, 2, 3);

        var table = Get(TestSources.Project(first), Project);

        Assert.Empty(table.Rows);
        Assert.Equal(Project, Assert.Single(table.Problems).Source);
    }

    [Fact]
    public void A_missing_project_folder_is_a_problem_until_it_comes_back()
    {
        var order = TestSources.Order(Project);
        var loc = new LocStore();

        var table = Get(Project);
        var problem = Assert.Single(table.Problems);
        Assert.Equal(new SourceProblem(Project, "", SourceProblemKind.Unreadable, problem.Detail), problem);
        Assert.Equal([problem], loc.Get(order, None).Problems);
        Assert.Equal([problem], ProjectTables.List(Project).Problems);

        Directory.CreateDirectory(Folder);

        Assert.Empty(Get(Project).Problems);
        Assert.Empty(loc.Get(order, None).Problems);
        Assert.Empty(ProjectTables.List(Project).Problems);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pack")]
    [InlineData("pack/db")]
    public void An_existing_project_without_the_folders_is_silent(string below)
    {
        Directory.CreateDirectory(Path.Combine(Folder, below));

        Assert.Empty(Get(Project).Problems);
        Assert.Empty(new LocStore().Get(TestSources.Order(Project), None).Problems);
        Assert.Empty(ProjectTables.List(Project).Problems);
    }

    [Fact]
    public void An_empty_project_path_is_silent()
    {
        var project = new TableSource(SourceKind.Project, "empty", "");

        Assert.Empty(Get(project).Problems);
        Assert.Empty(new LocStore().Get(TestSources.Order(project), None).Problems);
        Assert.Empty(ProjectTables.List(project).Problems);
    }

    // ---- a locked pack ----

    [Fact]
    public void A_pack_that_could_not_be_read_is_tried_once_until_a_read_succeeds()
    {
        var path = TestSources.WritePack(_tmp.File("mod.pack"), Schema, ("units_tables", 1, [["u1"]]));
        var source = TestSources.Mod(path);
        var attempts = new List<int>();
        var locked = true;
        var reader = new SourceReader((file, _, count) =>
        {
            attempts.Add(count);
            return locked ? new PackIndexResult(null, PackProblem.Unreadable, "locked") : PackReader.ReadIndex(file);
        });
        void List() => reader.ListTable(source, "units_tables", None);
        void Touch() => File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));

        List();
        List();
        List();
        locked = false;
        List();
        locked = true;
        Touch();
        List();
        List();
        reader.Clear();
        List();

        Assert.Equal([3, 1, 1, 1, 3, 1, 3], attempts);
    }
}
