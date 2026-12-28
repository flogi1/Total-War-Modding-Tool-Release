using System.Security.Cryptography;
using TotalWarModTool.Projects;
using TotalWarModTool.Schema;
using TotalWarModTool.Session;
using TotalWarModTool.Tables;
using TotalWarModTool.UndoRedo;

namespace TotalWarModTool.App.Tests;

public partial class RecoveryControllerTests
{
    private const int Value = 0;
    private const int LocValue = 1;
    private const string Game = "warhammer3";
    private const string FileA = @"db\x_tables\a.tsv";
    private const string FileB = @"db\x_tables\b.tsv";
    private const string FileLoc = @"text\db\a.loc.tsv";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    private static readonly TableDefinition Def = new(0, [new FieldDefinition("value", FieldType.I32, nameof(FieldType.I32), false, null)]);

    private sealed record Setup(TestGame Game, WorkspaceController Workspace, ProjectsController Projects, TabsViewModel Tabs, ActionHistory History,
        FakeEditDialogs Dialogs, DocumentsController Documents, ProjectState Project, string Root) : IDisposable
    {
        private readonly List<IDisposable> _owned = [];

        public bool Paused { get; set; }
        public int Failures { get; private set; }

        public void Dispose()
        {
            foreach (var owned in _owned)
            {
                owned.Dispose();
            }

            Game.Dispose();
        }

        public T Own<T>(T owned) where T : IDisposable
        {
            _owned.Add(owned);
            return owned;
        }

        public RecoveryController NewController(RecoveryWriter? writer = null)
        {
            var controller = new RecoveryController(Documents, null, Projects, Own(writer ?? new RecoveryWriter(Root)), RecoveryControllerTests.Game,
                () => Paused, TimeProvider.System, Game.Log);
            controller.Failed += (_, _) => Failures++;
            return controller;
        }

        public string PathOf(string relativeFile) => Path.Combine(Project.Folder, "pack", relativeFile);

        public async Task<EditableRowsTabViewModel> OpenAsync(string relativeFile)
        {
            var opened = await Projects.OpenFileAsync(Project.Id, relativeFile);
            Assert.NotNull(opened);
            Tabs.Add(TabSource.ForProject(Project.Id, Project.DisplayName), opened, Workspace.Schema);
            return Assert.IsType<EditableRowsTabViewModel>(Tabs.Tabs[^1]);
        }

        /// <summary>The backup files below the folder of all instances.</summary>
        public string[] Files() => BackupFiles(Root);

        /// <summary>The backups as the next start would read them, from a copy: the folder of a running writer is locked.</summary>
        public IReadOnlyList<RecoveryEntry> Backups() => ReadBackups(Root, Game.Root.File("read-" + Guid.NewGuid().ToString("N")));

        /// <summary>A backup left by an earlier instance, claimed the way the restorer does.</summary>
        public (RecoveryFolder Folder, Guid Id) Orphan(string relativeFile)
        {
            var id = Guid.NewGuid();
            var old = RecoveryFolder.Create(Root);
            old.Write(new RecoveryEntry(id, RecoveryControllerTests.Game, DateTimeOffset.UtcNow,
                new RecoveryFileState(Project.Id, relativeFile, null, null, "old")));
            old.Dispose();
            var claimed = Own(Assert.Single(RecoveryFolder.ClaimOrphans(Root)));
            return (claimed, id);
        }
    }

    private static string[] BackupFiles(string root) => Directory.Exists(root)
        ? Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray()
        : [];

    private static IReadOnlyList<RecoveryEntry> ReadBackups(string root, string copy)
    {
        foreach (var file in BackupFiles(root))
        {
            var folder = Path.Combine(copy, Path.GetFileName(Path.GetDirectoryName(file)!));
            Directory.CreateDirectory(folder);
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }

        var entries = new List<RecoveryEntry>();
        foreach (var folder in RecoveryFolder.ClaimOrphans(copy))
        {
            using (folder)
            {
                var content = folder.Read();
                Assert.Empty(content.Problems);
                entries.AddRange(content.Entries);
            }
        }

        return entries;
    }

    private static string TableText(string relativeFile, int value) =>
        TableTsv.Write("x_tables", 0, relativeFile.Replace('\\', '/').Replace(".tsv", string.Empty), Def, [[value]]).Text!;

    private static async Task<Setup> CreateAsync()
    {
        var game = new TestGame();
        var workspace = game.NewController();
        await workspace.LoadAsync();
        var projects = game.NewProjects(workspace);
        var project = game.NewProject(projects, "Alpha",
            (FileA, TableText(FileA, 42)),
            (FileB, TableText(FileB, 7)),
            (FileLoc, TableTsv.WriteLoc("text/db/a.loc", [new LocRow("k", "Text", false)]).Text!));
        var tabs = new TabsViewModel(game.Texts);
        var history = new ActionHistory();
        var dialogs = new FakeEditDialogs();
        var documents = new DocumentsController(tabs, projects, history, game.Runner, dialogs, game.Log, game.Texts);
        return new Setup(game, workspace, projects, tabs, history, dialogs, documents, project, game.Root.File("recovery"));
    }

    private static async Task Round(RecoveryController controller) => await controller.RunRoundAsync().WaitAsync(Guard);

    private static async Task Save(Setup setup, EditableRowsTabViewModel tab) => Assert.True(await setup.Documents.SaveAsync([tab]));

    // Holds the write until Release, so that the test can act while it runs.
    private sealed class Gate : IDisposable
    {
        public ManualResetEventSlim Entered { get; } = new();
        public ManualResetEventSlim Release { get; } = new();

        public void Block()
        {
            Entered.Set();
            Assert.True(Release.Wait(Guard));
        }

        public void Dispose()
        {
            Entered.Dispose();
            Release.Dispose();
        }
    }

    // ---- writing ---------------------------------------------------------------------------------------------------------------

    [Fact] public async Task A_modified_table_is_written_with_its_base()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";

        await Round(controller);

        var entry = Assert.Single(setup.Backups());
        var bytes = File.ReadAllBytes(setup.PathOf(FileA));
        Assert.Equal(Game, entry.GameId);
        Assert.NotEqual(default, entry.SavedAt);
        Assert.Equal(setup.Project.Id, entry.File!.ProjectId);
        Assert.Equal(FileA, entry.File!.RelativeFile);
        Assert.Equal(bytes.Length, entry.File!.BaseLength);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), entry.File!.BaseHash, ignoreCase: true);
        Assert.Equal(a.Document.ToText().Text, entry.File!.Text);
    }

    [Fact] public async Task A_modified_loc_file_is_written_with_its_base()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var loc = await setup.OpenAsync(FileLoc);
        loc.Rows[0][LocValue] = "Changed";

        await Round(controller);

        var entry = Assert.Single(setup.Backups());
        Assert.Equal(FileLoc, entry.File!.RelativeFile);
        Assert.Equal(new FileInfo(setup.PathOf(FileLoc)).Length, entry.File!.BaseLength);
        Assert.NotNull(entry.File!.BaseHash);
        Assert.Equal(loc.Document.ToText().Text, entry.File!.Text);
    }

    [Fact] public async Task An_unchanged_state_is_not_written_again()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);
        var file = Assert.Single(setup.Files());
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, old);

        await Round(controller);

        Assert.Equal(old, File.GetLastWriteTimeUtc(file));
    }

    [Fact] public async Task A_second_edit_is_written()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);

        a.Rows[0][Value] = "51";
        await Round(controller);

        Assert.Equal(a.Document.ToText().Text, Assert.Single(setup.Backups()).File!.Text);
    }

    [Fact] public async Task A_typed_cell_is_neither_committed_nor_written()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.SetPendingEdit(true);

        await Round(controller);

        Assert.Empty(setup.Files());
        Assert.True(a.HasPendingEdit);
    }

    [Fact] public async Task Nothing_happens_while_an_error_is_reported()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);
        setup.Documents.UndoCommand.Execute(null);
        setup.Paused = true;

        await Round(controller);

        Assert.Single(setup.Files());                                               // neither deleted
        setup.Paused = false;
        await Round(controller);
        Assert.Empty(setup.Files());
    }

    // ---- deleting --------------------------------------------------------------------------------------------------------------

    [Fact] public async Task Saving_deletes_at_once()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);

        await Save(setup, a);

        Assert.Empty(setup.Files());
    }

    [Fact] public async Task Closing_a_tab_deletes_at_once()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);

        setup.Tabs.CloseWithoutAsking(a);

        Assert.Empty(setup.Files());
    }

    [Fact] public async Task Reloading_deletes_at_once()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);

        File.WriteAllText(setup.PathOf(FileA), TableText(FileA, 99));
        setup.Dialogs.ConflictAnswers.Enqueue(ConflictChoice.Reload);         // the question of a save over an outside change
        await setup.Documents.SaveAsync([a]);

        Assert.Empty(setup.Files());
    }

    [Fact] public async Task Undo_deletes_only_in_the_next_round()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);

        setup.Documents.UndoCommand.Execute(null);
        Assert.Single(setup.Files());

        await Round(controller);
        Assert.Empty(setup.Files());
    }

    [Fact] public async Task Undo_and_redo_between_two_rounds_leave_no_gap()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);
        var file = Assert.Single(setup.Files());

        setup.Documents.UndoCommand.Execute(null);
        setup.Documents.RedoCommand.Execute(null);

        Assert.Equal(file, Assert.Single(setup.Files()));
        await Round(controller);
        Assert.Equal(a.Document.ToText().Text, Assert.Single(setup.Backups()).File!.Text);
    }

    [Fact] public async Task Redo_after_the_round_that_deleted_is_written_again()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);
        setup.Documents.UndoCommand.Execute(null);
        await Round(controller);

        setup.Documents.RedoCommand.Execute(null);
        await Round(controller);

        Assert.Equal(a.Document.ToText().Text, Assert.Single(setup.Backups()).File!.Text);
    }

    [Fact] public async Task Saving_during_the_write_leaves_nothing()
    {
        using var setup = await CreateAsync();
        using var gate = new Gate();
        var controller = setup.NewController(new RecoveryWriter(setup.Root, gate.Block, null));
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        var round = controller.RunRoundAsync();
        Assert.True(gate.Entered.Wait(Guard));

        await Save(setup, a);
        gate.Release.Set();
        await round.WaitAsync(Guard);

        Assert.Empty(setup.Files());
        Assert.Equal(0, setup.Failures);
    }

    [Fact] public async Task A_state_that_was_backed_up_before_a_save_is_written_again_after_undo()
    {
        using var setup = await CreateAsync();
        using var gate = new Gate();
        var controller = setup.NewController(new RecoveryWriter(setup.Root, null, gate.Block));
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        var stateA = a.Document.ToText().Text;
        var round = controller.RunRoundAsync();
        Assert.True(gate.Entered.Wait(Guard));

        a.Rows[0][Value] = "51";
        await Save(setup, a);
        gate.Release.Set();
        await round.WaitAsync(Guard);
        setup.Documents.UndoCommand.Execute(null);
        await Round(controller);

        Assert.Equal(stateA, Assert.Single(setup.Backups()).File!.Text);
    }

    // ---- failures --------------------------------------------------------------------------------------------------------------

    [Fact] public async Task A_folder_that_cannot_be_written_is_reported_once()
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        File.WriteAllText(setup.Root, "in the way");
        var logged = setup.Game.Log.Errors.Count;

        await Round(controller);
        await Round(controller);

        Assert.Equal(1, setup.Failures);
        Assert.Equal(logged + 2, setup.Game.Log.Errors.Count);
        File.Delete(setup.Root);
        await Round(controller);
        Assert.Equal(a.Document.ToText().Text, Assert.Single(setup.Backups()).File!.Text);
    }

    [Fact] public async Task A_failed_tab_does_not_stop_the_others()
    {
        using var setup = await CreateAsync();
        var writes = 0;
        var controller = setup.NewController(new RecoveryWriter(setup.Root, () =>
        {
            if (Interlocked.Increment(ref writes) == 1)
            {
                throw new IOException("locked");                                   // the first tab of the round
            }
        }, null));
        var loc = await setup.OpenAsync(FileLoc);
        var a = await setup.OpenAsync(FileA);
        loc.Rows[0][LocValue] = "Changed";
        a.Rows[0][Value] = "50";

        await Round(controller);

        Assert.Equal(FileA, Assert.Single(setup.Backups()).File!.RelativeFile);
        Assert.Equal(1, setup.Failures);
    }

    // ---- adopted while a round is writing ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_backup_adopted_while_a_round_writes_stays_until_the_next_one(bool sameRows)
    {
        using var setup = await CreateAsync();
        using var gate = new Gate();
        var (folder, id) = setup.Orphan(FileA);
        var controller = setup.NewController(new RecoveryWriter(setup.Root, gate.Block, null));
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        var round = controller.RunRoundAsync();
        Assert.True(gate.Entered.Wait(Guard));

        if (!sameRows)
        {
            a.Rows[0][Value] = "51";                                                // the restore: not in what is being written
        }

        controller.Adopt(a, folder, id);
        gate.Release.Set();
        await round.WaitAsync(Guard);

        Assert.Contains(setup.Backups(), entry => entry.Id == id);
        await Round(controller);
        var entry = Assert.Single(setup.Backups());
        Assert.NotEqual(id, entry.Id);
        Assert.Equal(a.Document.ToText().Text, entry.File!.Text);
    }

    [Fact] public async Task An_adopted_one_with_the_rows_that_are_backed_up_already_goes_in_the_next_round()
    {
        using var setup = await CreateAsync();
        var (folder, id) = setup.Orphan(FileA);
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);

        controller.Adopt(a, folder, id);
        await Round(controller);

        Assert.NotEqual(id, Assert.Single(setup.Backups()).Id);
    }

    // ---- backups taken over from an earlier instance ---------------------------------------------------------------------------

    [Fact] public async Task The_own_backup_replaces_the_adopted_one()
    {
        using var setup = await CreateAsync();
        var (folder, id) = setup.Orphan(FileA);
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        controller.Adopt(a, folder, id);

        await Round(controller);

        var entry = Assert.Single(setup.Backups());
        Assert.NotEqual(id, entry.Id);
        Assert.Equal(a.Document.ToText().Text, entry.File!.Text);
    }

    [Fact] public async Task The_adopted_one_stays_when_the_write_fails()
    {
        using var setup = await CreateAsync();
        var (folder, id) = setup.Orphan(FileA);
        var controller = setup.NewController(new RecoveryWriter(setup.Root, () => throw new IOException("disk full"), null));
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        controller.Adopt(a, folder, id);

        await Round(controller);

        Assert.Equal(id, Assert.Single(setup.Backups()).Id);
        Assert.Equal(1, setup.Failures);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_table_whose_write_failed_counts_until_it_is_saved_or_undone(bool saved)
    {
        using var setup = await CreateAsync();
        var controller = setup.NewController(new RecoveryWriter(setup.Root, () => throw new IOException("disk full"), null));
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        await Round(controller);
        Assert.False(controller.IsWorking);
        await Round(controller);                                                    // goes through as a round, but the write fails again
        Assert.False(controller.IsWorking);

        if (saved)
        {
            await Save(setup, a);                                                   // at once, without a round
        }
        else
        {
            setup.Documents.UndoCommand.Execute(null);
            Assert.False(controller.IsWorking);                                     // a redo may follow: the next round decides
            await Round(controller);
        }

        Assert.True(controller.IsWorking);
    }

    [Fact] public async Task An_adopted_one_goes_when_the_tab_is_saved()
    {
        using var setup = await CreateAsync();
        var (folder, id) = setup.Orphan(FileA);
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        controller.Adopt(a, folder, id);

        await Save(setup, a);

        Assert.Empty(setup.Files());
        Assert.Empty(Directory.GetDirectories(setup.Root));
    }

    [Fact] public async Task Undo_of_a_restored_tab_deletes_the_adopted_one_in_the_next_round()
    {
        using var setup = await CreateAsync();
        var (folder, id) = setup.Orphan(FileA);
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        controller.Adopt(a, folder, id);

        setup.Documents.UndoCommand.Execute(null);
        Assert.Single(setup.Files());
        await Round(controller);

        Assert.Empty(setup.Files());
    }

    [Fact] public async Task The_end_removes_the_own_and_the_adopted_backups_only()
    {
        using var setup = await CreateAsync();
        var (folder, id) = setup.Orphan(FileA);
        var left = Guid.NewGuid();
        folder.Write(new RecoveryEntry(left, Game, DateTimeOffset.UtcNow, new RecoveryFileState(setup.Project.Id, FileB, null, null, "waiting")));
        var controller = setup.NewController();
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "50";
        controller.Adopt(a, folder, id);
        var loc = await setup.OpenAsync(FileLoc);
        loc.Rows[0][LocValue] = "Changed";
        await Round(controller);
        a.Rows[0][Value] = "51";

        controller.End();

        Assert.Equal(left, Assert.Single(setup.Backups()).Id);
        await Round(controller);                                                    // nothing comes back
        Assert.Single(setup.Files());
    }
}
