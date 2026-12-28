using TotalWarModTool.GameCrash;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Projects;
using TotalWarModTool.Schema;
using TotalWarModTool.Session;
using TotalWarModTool.Settings;
using TotalWarModTool.Tables;

namespace TotalWarModTool.App.Tests;

/// <summary>A loaded game with a crash report and the controller over it, shared by the crash report tests.</summary>
internal static class GameCrashFixture
{
    internal const string ReportFile = "crash/bad_mods_report.txt";

    internal static readonly GameProfile Profile = ObjectsTestSchema.Profile with { CrashReport = new CrashReportProfile(ReportFile) };

    /// <summary>The build chain of the active project as the controller asks for it.</summary>
    internal sealed class FakeChain
    {
        public BuildChainState? State { get; set; }

        public int Asks { get; private set; }

        public Task<BuildChainState?> AskAsync()
        {
            Asks++;
            return Task.FromResult(State);
        }
    }

    internal sealed class Setup(TestGame game, WorkspaceController workspace, MainSetup main, ObjectsController objects,
        GameCrashController controller, FakeChain chain) : IDisposable
    {
        private int _runs;

        public TestGame Game => game;

        public WorkspaceController Workspace => workspace;

        public ProjectsController Projects => main.Projects;

        public ObjectsController Objects => objects;

        public GameCrashController Controller => controller;

        public TabsViewModel Tabs => main.Main.Tabs;

        public FakeChain Chain => chain;

        /// <summary>How often the report was read; counted by <see cref="CountRuns"/>.</summary>
        public int Runs => _runs;

        public string ReportPath => Path.Combine(RoamingFolder(game), "crash", "bad_mods_report.txt");

        public void Dispose() => game.Dispose();

        public void CountRuns(Action? before = null)
        {
            var run = controller.Check;
            controller.Check = (path, capture, withStaleness) =>
            {
                Interlocked.Increment(ref _runs);
                before?.Invoke();
                return run(path, capture, withStaleness);
            };
        }

        public void WriteReport(string packFile, params string[] badMods)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
            File.WriteAllText(ReportPath, $"first_invalid_packfile: {packFile}\nBadMods\n{string.Join('\n', badMods)}\n");
        }

        /// <summary>A report that names a row, by default "b_1 to missing" of upgrades_tables.</summary>
        public void WriteRowReport(string packFile, string record = "b_1missing", string table = "upgrades_tables")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
            File.WriteAllText(ReportPath, $"first_invalid_database_record: {record}\n"
                + $"first_invalid_database_table: {table}\nfirst_invalid_packfile: {packFile}\nBadMods\n{packFile}\n");
        }

        /// <summary>The stamp of the report file as it is on disk.</summary>
        public ReportStamp ReportStamp()
        {
            var info = new FileInfo(ReportPath);
            return new ReportStamp(info.Length, info.LastWriteTimeUtc);
        }

        /// <summary>Asks for a check and waits for it.</summary>
        public async Task CheckNowAsync()
        {
            controller.RequestCheck();
            await controller.CheckAsync();
        }
    }

    internal static string RoamingFolder(TestGame game) => game.Root.File("appdata");

    // A loaded game with the object schema and a profile with a crash report; the controller wired like the composition root will wire it.
    // buildings: the mini building schema instead of x/y, for a keyed table with references. beforeLoad: files the catalog must have.
    internal static async Task<Setup> CreateAsync(GameProfile? profile = null, bool load = true,
        Action<WorkspaceController>? subscribeFirst = null, bool buildings = false, Action<TestGame>? beforeLoad = null)
    {
        var game = new TestGame(withSchema: false);
        if (buildings)
        {
            ObjectsTestSchema.WriteBuildingSchema(game);
            ObjectsTestSchema.WriteBuildingVanilla(game);
        }
        else
        {
            ObjectsTestSchema.WriteSchema(game);
            ObjectsTestSchema.WriteVanillaPack(game, "data.pack", ObjectsTestSchema.XRows, ObjectsTestSchema.YRows);
            ObjectsTestSchema.WriteLocPack(game);
        }

        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        beforeLoad?.Invoke(game);
        var workspace = game.NewController(profile: profile ?? Profile);
        if (load)
        {
            await workspace.LoadAsync();
        }

        var main = game.NewMain(workspace, withDocuments: true);
        subscribeFirst?.Invoke(workspace);
        var objects = new ObjectsController(workspace, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync);
        main.Main.Tabs.ObjectOpener = objects;
        var chain = new FakeChain();
        var controller = new GameCrashController(workspace, main.Projects, objects, game.GameSettings, game.Runner, RoamingFolder(game),
            chain.AskAsync, game.Log, game.Texts);
        return new Setup(game, workspace, main, objects, controller, chain);
    }

    internal static readonly object?[][] BrokenUpgrade = [["b_1", "missing"]];

    // The case of the spec: the active project "Flo" adds a row with a broken reference, its pack is installed, and the game names the row.
    internal static async Task<(Setup Setup, ProjectState Project)> CreateProjectCaseAsync()
    {
        var setup = await CreateAsync(buildings: true);
        var project = setup.Game.NewProject(setup.Projects, "Flo");
        WriteProjectRows(project, "upgrades_tables", ObjectsTestSchema.Upgrades, BrokenUpgrade);
        WriteInstalledPack(setup.Game, "flo.pack");
        await setup.Controller.CheckAsync();
        setup.WriteRowReport("flo.pack");
        return (setup, project);
    }

    // file: projects of one load order need different names, a later source replaces the file of an earlier one with the same pack path.
    internal static void WriteProjectRows(ProjectState project, string table, TableDefinition definition, object?[][] rows, string file = "a")
    {
        var path = Path.Combine(project.Folder, "pack", "db", table, file + ".tsv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, TableTsv.Write(table, 0, $"db/{table}/{file}", definition, rows).Text);
    }

    // A pack in the data folder that is older than any report of the test.
    internal static string WriteInstalledPack(TestGame game, string name)
    {
        var path = Path.Combine(game.DataPath, name);
        new PackBuilder().AddEntry("db/x_tables/data__", TestGame.TableBytes).WriteTo(path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-2));
        return path;
    }

    internal static void WriteBrokenMod(TestGame game, string name) => new PackBuilder()
        .AddEntry("db/upgrades_tables/data__", DbTableEncoder.Encode(ObjectsTestSchema.Upgrades, 0, null, BrokenUpgrade))
        .WriteTo(Path.Combine(game.DataPath, name));

    internal static BuildChainState OpenChain() =>
        new([new ChainStepState(ChainStep.Install, ChainStatus.Open, ChainReason.NotInstalled, [], null, null)]);

    internal static void WriteBuiltPack(ProjectState project)
    {
        var build = Path.Combine(project.Folder, "build");
        Directory.CreateDirectory(build);
        new PackBuilder().AddEntry("db/x_tables/data__", TestGame.TableBytes).WriteTo(Path.Combine(build, project.Project!.PackName));
    }
}
