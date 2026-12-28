using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.ProjectCheck;

namespace TotalWarModTool.App.Tests;

/// <summary>A loaded game that can be started, and the controller of the project check over it, shared by the tests of the check.</summary>
internal static class ProjectCheckFixture
{
    internal static readonly GameProfile Profile = ObjectsTestSchema.Profile with { Launch = LaunchViewModelTests.LaunchGame.Launch };

    internal sealed class Setup(TestGame game, WorkspaceController workspace, MainSetup main, PlaysetsController playsets, ObjectsController objects,
        IgnoredFindingsStore ignored, ProjectCheckController controller, LaunchController launch, FakeProcessRunner process, bool keyless) : IDisposable
    {
        public TestGame Game => game;

        public AppTexts Texts => game.Texts;

        public FakeOperationRunner Runner => game.Runner;

        public WorkspaceController Workspace => workspace;

        public ProjectsController Projects => main.Projects;

        public FakeProjectDialogs Dialogs => main.Dialogs;

        public TabsViewModel Tabs => main.Main.Tabs;

        public PlaysetsController Playsets => playsets;

        public ObjectsController Objects => objects;

        public IgnoredFindingsStore Ignored => ignored;

        public ProjectCheckController Controller => controller;

        public LaunchController Launch => launch;

        public FakeProcessRunner Process => process;

        public ProjectCheckSnapshot Snapshot => controller.Snapshot!;

        public string UsedMods => Path.Combine(game.InstallPath, GameLauncher.ModListFileName);

        /// <summary>How many checks went through the runner.</summary>
        public int CheckRuns => game.Runner.Titles.Count(title => title == game.Texts.ProjectCheckOperation);

        public void Dispose() => game.Dispose();

        /// <summary>A project with these rows in <see cref="RowsFile"/>; the first project becomes the active one. Rows of the same key override each other.</summary>
        public ProjectState AddProject(string name, params object?[][] rows)
        {
            var project = game.NewProject(main.Projects, name);
            if (rows.Length > 0)
            {
                WriteRows(project, rows);
            }

            return project;
        }

        /// <summary>upgrades_tables (from, to), or y_tables (x, value) of the schema without a key.</summary>
        public void WriteRows(ProjectState project, params object?[][] rows) =>
            GameCrashFixture.WriteProjectRows(project, Table, keyless ? ObjectsTestSchema.Y : ObjectsTestSchema.Upgrades, rows, FileOf(project));

        public string RowsFile(ProjectState project) => Path.Combine(project.Folder, "pack", "db", Table, FileOf(project) + ".tsv");

        /// <summary>Makes a playset with the entries in this order and selects it.</summary>
        public Playset Select(params PlaysetEntry[] entries)
        {
            var set = playsets.Create();
            foreach (var entry in entries)
            {
                playsets.SetEntryActive(set.Id, entry, true);
            }

            playsets.Select(set.Id);
            return playsets.Selected!;
        }

        /// <summary>The check before the start, of the selected playset.</summary>
        public Task<ProjectCheckRun> CheckForStartAsync() => controller.CheckForStartAsync(playsets.Selected!, workspace.Catalog!);

        /// <summary>Asks for the comparison and waits for it.</summary>
        public async Task CompareAsync()
        {
            controller.RequestStaleCheck();
            await controller.StaleCheckAsync();
        }

        private string Table => keyless ? "y_tables" : "upgrades_tables";

        private static string FileOf(ProjectState project) => Path.GetFileNameWithoutExtension(project.Project!.PackName);
    }

    // The building schema and its vanilla rows, an empty used_mods.txt, an empty game.exe and a running Steam; the controllers wired like the
    // composition root wires them. keyless: the x/y schema, where y_tables has no key. beforeLoad: files the catalog must have.
    internal static async Task<Setup> CreateAsync(bool keyless = false, Action<TestGame>? beforeLoad = null)
    {
        var game = new TestGame(withSchema: false);
        if (keyless)
        {
            ObjectsTestSchema.WriteSchema(game);
            ObjectsTestSchema.WriteVanillaPack(game, "data.pack", ObjectsTestSchema.XRows, ObjectsTestSchema.YRows);
            ObjectsTestSchema.WriteLocPack(game);
        }
        else
        {
            ObjectsTestSchema.WriteBuildingSchema(game);
            ObjectsTestSchema.WriteBuildingVanilla(game);
        }

        File.WriteAllBytes(Path.Combine(game.InstallPath, "game.exe"), []);
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        game.EnsureTableVersions();
        beforeLoad?.Invoke(game);
        var workspace = game.NewController(profile: Profile);
        await workspace.LoadAsync();

        var main = game.NewMain(workspace, withDocuments: true);
        var store = new PlaysetStore(game.Paths.RoamingRoot, Profile.Id);
        var playsets = new PlaysetsController(store, store.Load(), game.GameSettings, main.Projects, game.Log);
        var process = new FakeProcessRunner { Running = { "steam" }, NextStart = new(true, null, null) };
        var launch = new LaunchController(workspace, main.Projects, playsets, game.Settings, game.Runner, process, game.Paths.LaunchDirectory,
            game.Log, game.Texts, TimeProvider.System);
        var objects = new ObjectsController(workspace, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync, playsets);
        main.Main.Tabs.ObjectOpener = objects;
        var ignored = new IgnoredFindingsStore(game.Paths.RoamingRoot);
        var controller = new ProjectCheckController(workspace, main.Projects, playsets, objects, ignored, game.Runner, game.Log, game.Texts,
            TimeProvider.System);
        return new Setup(game, workspace, main, playsets, objects, ignored, controller, launch, process, keyless);
    }
}
