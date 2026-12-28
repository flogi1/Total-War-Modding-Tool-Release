using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.Objects.Tests;
using TotalWarModTool.Operations;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.TestSchema;

namespace TotalWarModTool.ProjectCheck.Tests;

/// <summary>Small schema, sources in a temp folder and one store for the checker tests.</summary>
internal sealed class CheckFixture : IDisposable
{
    public static readonly GameSchema Schema = Build(
        ("units_tables", 1, [Field("unit", key: true)]),
        ("units_tables", 2, [Field("unit", key: true), Field("caste")]),
        ("allowed_tables", 1,
        [
            Field("key", FieldType.I32, key: true),
            Field("unit", reference: ("units", "unit")),
            Field("alt", reference: ("units", "unit")),
            Field("note", reference: ("note_texts", "key")),
            Field("ghost", reference: ("units", "nope")),
        ]),
        ("plain_tables", 1, [Field("unit", reference: ("units", "unit"))]));

    public static readonly ReferenceGraph Graph = ReferenceGraph.Build(Schema, GameTableVersions.Empty);

    private readonly TempDir _tmp = new();

    public TableStore Store { get; } = new(Schema, Graph);

    public string File(string name) => _tmp.File(name);

    public void Dispose() => _tmp.Dispose();

    public static object?[] Unit(string unit) => [unit, ""];

    public static object?[] Allowed(int key, string unit = "", string alt = "", string note = "", string ghost = "") =>
        [key, unit, alt, note, ghost];

    /// <summary>A pack whose one file per table is named after the pack.</summary>
    public TableSource Vanilla(params (string Table, object?[][] Rows)[] tables) =>
        TestSources.Vanilla(TestSources.WritePack(File("vanilla.pack"), Schema, Versioned(tables)));

    public TableSource Mod(string name, params (string Table, object?[][] Rows)[] tables) =>
        TestSources.Mod(TestSources.WritePack(File(name + ".pack"), Schema, Versioned(tables)));

    public LaunchProjectInfo Project(string name) =>
        new(Guid.NewGuid(), name, Path.Combine(_tmp.Path, "projects", name), name.ToLowerInvariant() + ".pack", null);

    /// <summary>Writes pack\db\&lt;table&gt;\&lt;file&gt;.tsv of the project.</summary>
    public static void Write(LaunchProjectInfo project, string table, object?[][] rows, string file = "a", int? version = null) =>
        TestSources.WriteProjectTable(project.Folder, Schema, table, version ?? Graph.Current(table)!.Version, file, rows);

    /// <summary>Writes any text to a file below pack\db of the project.</summary>
    public static void WriteText(LaunchProjectInfo project, string table, string file, string text)
    {
        var path = Path.Combine(project.Folder, "pack", "db", table, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
    }

    public static TableSource Source(LaunchProjectInfo project) => new(SourceKind.Project, project.Name, project.Folder);

    public static CheckPass Pass(LaunchProjectInfo[] projects, params TableSource[] sources) => new(TestSources.Order(sources), projects);

    public ProjectCheckResult Run(CheckPlan plan, IReadOnlyList<RequiredField>? required = null, IReadOnlyCollection<string>? categories = null,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default) =>
        ProjectChecker.Run(plan, Store, Graph, required ?? [], categories ?? [], progress, cancellationToken);

    public ProjectCheckResult Run(params CheckPass[] passes) => Run(new CheckPlan(passes, []));

    private static (string Table, int Version, object?[][] Rows)[] Versioned((string Table, object?[][] Rows)[] tables) =>
        tables.Select(t => (t.Table, Graph.Current(t.Table)!.Version, t.Rows)).ToArray();
}
