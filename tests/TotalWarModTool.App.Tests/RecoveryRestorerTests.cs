using TotalWarModTool.Projects;
using TotalWarModTool.Schema;
using TotalWarModTool.Session;
using TotalWarModTool.Tables;
using TotalWarModTool.UndoRedo;

namespace TotalWarModTool.App.Tests;

public class RecoveryRestorerTests
{
    private const int Value = 0;
    private const int LocValue = 1;
    private const string GameId = "testgame";
    private const string FileA = @"db\x_tables\a.tsv";
    private const string FileB = @"db\x_tables\b.tsv";
    private const string FileLoc = @"text\db\a.loc.tsv";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private static readonly DateTimeOffset Noon = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    private static readonly TableDefinition Def = new(0, [new FieldDefinition("value", FieldType.I32, nameof(FieldType.I32), false, null)]);

    private sealed record Setup(TestGame Game, WorkspaceController Workspace, ProjectsController Projects, TabsViewModel Tabs, ActionHistory History,
        FakeEditDialogs EditDialogs, DocumentsController Documents, ProjectState Project, string Root) : IDisposable
    {
        private readonly List<IDisposable> _owned = [];

        public FakeRecoveryDialogs Dialogs { get; } = new();
        public bool Settled { get; set; } = true;
        public bool Paused { get; set; }

        /// <summary>What a wait does; without it the restorer must not wait.</summary>
        public Func<Task>? Pause { get; set; }

        public int Pauses { get; private set; }

        public void Dispose()
        {
            foreach (var owned in Enumerable.Reverse(_owned))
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

        public RecoveryRestorer NewRestorer(ObjectsController? objects = null)
        {
            var controller = new RecoveryController(Documents, objects, Projects, Own(new RecoveryWriter(Root)), GameId, () => Paused, TimeProvider.System,
                Game.Log);
            return Own(new RecoveryRestorer(Root, GameId, Workspace, Projects, Documents, objects, () => false, controller, Game.Runner, Dialogs, () => Settled,
                () => Paused, () =>
                {
                    Pauses++;
                    return Pause is { } pause && Pauses < 20 ? pause() : throw new InvalidOperationException("the restorer must not wait");
                }, Game.Log, Game.Texts));
        }

        public async Task<int> RestoreAsync(RecoveryRestorer? restorer = null)
        {
            restorer ??= NewRestorer();
            await restorer.ReadAsync().WaitAsync(Guard);
            return await restorer.RestoreAsync().WaitAsync(Guard);
        }

        public string PathOf(string relativeFile) => Path.Combine(Project.Folder, "pack", relativeFile);

        public async Task<EditableRowsTabViewModel> OpenAsync(string relativeFile)
        {
            var opened = await Projects.OpenFileAsync(Project.Id, relativeFile);
            Assert.NotNull(opened);
            Tabs.Add(TabSource.ForProject(Project.Id, Project.DisplayName), opened, Workspace.Schema);
            return Assert.IsType<EditableRowsTabViewModel>(Tabs.Tabs[^1]);
        }

        public EditableRowsTabViewModel SingleTab() => Assert.IsType<EditableRowsTabViewModel>(Assert.Single(Tabs.Tabs));

        /// <summary>
        /// Writes a backup the way an earlier instance left it: based on the file as it is now unless <paramref name="knownBase"/> is false.
        /// Returns the path of the backup file.
        /// </summary>
        public string Backup(string relativeFile, string text, bool knownBase = true, Guid? project = null, DateTimeOffset? savedAt = null,
            string game = GameId, bool marked = false)
        {
            var basedOn = knownBase && File.Exists(PathOf(relativeFile)) ? ProjectFileWriter.Fingerprint(Project.Folder, relativeFile) : null;
            var id = Guid.NewGuid();
            var folder = RecoveryFolder.Create(Root);
            folder.Write(new RecoveryEntry(id, game, savedAt ?? Noon,
                new RecoveryFileState(project ?? Project.Id, relativeFile, basedOn?.Length, basedOn?.ContentHash, text)));
            if (marked)
            {
                folder.Mark(id);
            }

            folder.Dispose();
            return Assert.Single(Directory.GetFiles(Root, id.ToString("D") + ".json", SearchOption.AllDirectories));
        }

        public string[] Files() => Directory.Exists(Root)
            ? Directory.GetFiles(Root, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray()
            : [];
    }

    private static string TableText(string relativeFile, params int[] values) =>
        TableTsv.Write("x_tables", 0, relativeFile.Replace('\\', '/').Replace(".tsv", string.Empty), Def,
            values.Select(value => new object?[] { value }).ToList()).Text!;

    private static string LocText(string text) => TableTsv.WriteLoc("text/db/a.loc", [new LocRow("k", text, false)]).Text!;

    private static async Task<Setup> CreateAsync(TestGame? game = null)
    {
        game ??= new TestGame();
        var workspace = game.NewController();
        await workspace.LoadAsync();
        var projects = game.NewProjects(workspace);
        var project = game.NewProject(projects, "Alpha",
            (FileA, TableText(FileA, 42)),
            (FileB, TableText(FileB, 7)),
            (FileLoc, LocText("Text")));
        var tabs = new TabsViewModel(game.Texts);
        var history = new ActionHistory();
        var dialogs = new FakeEditDialogs();
        var documents = new DocumentsController(tabs, projects, history, game.Runner, dialogs, game.Log, game.Texts);
        return new Setup(game, workspace, projects, tabs, history, dialogs, documents, project, game.Root.File("recovery"));
    }

    // ---- restoring without a question ------------------------------------------------------------------------------------------

    [Fact] public async Task A_closed_file_is_opened_and_restored_silently()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50));
        var runs = setup.Game.Runner.Titles.Count;

        var restored = await setup.RestoreAsync();

        Assert.Equal(1, restored);
        var tab = setup.SingleTab();
        Assert.True(tab.IsModified);
        Assert.Equal("50", tab.Rows[0][Value]);
        Assert.Empty(setup.Dialogs.Asks);
        Assert.Equal(runs, setup.Game.Runner.Titles.Count);
        Assert.True(File.Exists(backup));                                           // until the tab has a backup of its own
        setup.Documents.UndoCommand.Execute(null);
        Assert.Equal("42", tab.Rows[0][Value]);
        Assert.False(tab.IsModified);
    }

    [Fact] public async Task An_open_tab_is_used()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        var open = await setup.OpenAsync(FileA);

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Same(open, setup.SingleTab());
        Assert.Equal("50", open.Rows[0][Value]);
    }

    [Fact] public async Task A_loc_file_is_restored()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileLoc, LocText("Changed"));

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal("Changed", setup.SingleTab().Rows[0][LocValue]);
    }

    [Fact] public async Task An_empty_table_is_restored()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA));

        Assert.Equal(1, await setup.RestoreAsync());

        var tab = setup.SingleTab();
        Assert.Empty(tab.Rows);
        Assert.True(tab.IsModified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Saving_after_a_restore_asks_nothing(bool changedBase)
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        if (changedBase)
        {
            File.WriteAllText(setup.PathOf(FileA), TableText(FileA, 99));
            setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);
        }

        Assert.Equal(1, await setup.RestoreAsync());
        var tab = setup.SingleTab();

        Assert.True(await setup.Documents.SaveAsync([tab]));

        Assert.Empty(setup.EditDialogs.ConflictAsks);
        Assert.Equal(TableText(FileA, 50), File.ReadAllText(setup.PathOf(FileA)));
        Assert.Empty(setup.Files());
    }

    [Fact] public async Task The_same_rows_are_dropped_silently()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 42));

        Assert.Equal(0, await setup.RestoreAsync());

        Assert.Empty(setup.Tabs.Tabs);
        Assert.Empty(setup.Files());
        Assert.Empty(setup.Dialogs.Asks);
    }

    // Without an object view nobody can take the backup of an object tab: it stays, alone in its folder or beside the backup of a file.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_object_backup_survives_a_restore_run(bool besideAFile)
    {
        using var setup = await CreateAsync();
        var id = Guid.NewGuid();
        using (var folder = RecoveryFolder.Create(setup.Root))
        {
            var tab = new SessionObjectTab([new SessionObjectRef("x_tables", ["k"], null)], 0);
            folder.Write(new RecoveryEntry(id, GameId, Noon, null, new RecoveryObjectState(tab, "text", string.Empty, setup.Project.Id, "Alpha")));
            if (besideAFile)
            {
                folder.Write(new RecoveryEntry(Guid.NewGuid(), GameId, Noon,
                    new RecoveryFileState(setup.Project.Id, FileA, null, null, TableText(FileA, 42))));
            }
        }

        var backup = Assert.Single(Directory.GetFiles(setup.Root, id.ToString("D") + ".json", SearchOption.AllDirectories));
        var written = File.ReadAllText(backup);
        var restorer = setup.NewRestorer();

        Assert.Equal(0, await setup.RestoreAsync(restorer));
        restorer.Dispose();

        Assert.Equal(written, File.ReadAllText(Assert.Single(setup.Files())));    // the file backup said what the file says and is gone
        Assert.Empty(setup.Tabs.Tabs);
        Assert.Empty(setup.Dialogs.Asks);
        using var claimed = Assert.Single(RecoveryFolder.ClaimOrphans(setup.Root));
        Assert.NotNull(Assert.Single(claimed.Read().Entries).Object);
    }

    [Fact] public async Task A_new_tab_is_counted_together_with_the_files()
    {
        var game = new TestGame();
        game.EnsureTableVersions();                                                  // or the object text would wait for them
        using var setup = await CreateAsync(game);
        var objects = new ObjectsController(setup.Workspace, setup.Projects, setup.Documents, setup.Tabs, setup.Game.Runner, setup.Game.Paths,
            setup.Game.Log, setup.Game.Texts, key => key, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask);
        setup.Backup(FileA, TableText(FileA, 50));
        using (var folder = RecoveryFolder.Create(setup.Root))
        {
            var tab = new SessionObjectTab([new SessionObjectRef("x_tables", ["k"], null)], 0);
            folder.Write(new RecoveryEntry(Guid.NewGuid(), GameId, Noon, null, new RecoveryObjectState(tab, "text", string.Empty, null, null)));
        }

        Assert.Equal(2, await setup.RestoreAsync(setup.NewRestorer(objects)));

        Assert.Equal("text", Assert.IsType<ObjectTabViewModel>(setup.Tabs.Tabs[0]).Text);                // the objects first
        Assert.Equal("50", Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.Tabs[1]).Rows[0][Value]);
    }

    // ---- questions -------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(RecoveryAnswer.Use, false)]
    [InlineData(RecoveryAnswer.Drop, false)]
    [InlineData(RecoveryAnswer.Later, false)]
    [InlineData(RecoveryAnswer.Use, true)]
    [InlineData(RecoveryAnswer.Drop, true)]
    [InlineData(RecoveryAnswer.Later, true)]
    public async Task A_changed_base_asks(RecoveryAnswer answer, bool unknownBase)
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50), knownBase: !unknownBase);
        if (!unknownBase)
        {
            File.WriteAllText(setup.PathOf(FileA), TableText(FileA, 99));
        }

        setup.Dialogs.Answers.Enqueue(answer);
        var current = unknownBase ? "42" : "99";

        var restored = await setup.RestoreAsync();

        Assert.Equal(RecoveryQuestion.BaseChanged, Assert.Single(setup.Dialogs.Asks).Question);
        Assert.Equal(answer == RecoveryAnswer.Use ? 1 : 0, restored);
        var tab = setup.SingleTab();                                                // the question about a base leaves the tab open
        Assert.Equal(answer == RecoveryAnswer.Use ? "50" : current, tab.Rows[0][Value]);
        Assert.Equal(answer == RecoveryAnswer.Use, tab.IsModified);
        Assert.Equal(answer != RecoveryAnswer.Drop, File.Exists(backup));
    }

    [Fact] public async Task A_tab_with_changes_asks()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        var tab = await setup.OpenAsync(FileA);
        tab.Rows[0][Value] = "60";
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal(RecoveryQuestion.TabHasChanges, Assert.Single(setup.Dialogs.Asks).Question);
        Assert.Equal("50", tab.Rows[0][Value]);
    }

    [Fact] public async Task A_typed_cell_counts_as_a_change()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        var tab = await setup.OpenAsync(FileA);
        tab.SetPendingEdit(true);

        Assert.Equal(0, await setup.RestoreAsync());

        Assert.Equal(RecoveryQuestion.TabHasChanges, Assert.Single(setup.Dialogs.Asks).Question);
        Assert.Equal("42", tab.Rows[0][Value]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Work_done_while_the_file_was_read_is_not_overwritten(bool onlyTyping)
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        var tab = await setup.OpenAsync(FileA);
        var restorer = setup.NewRestorer();
        var done = false;
        restorer.AfterRead = () =>
        {
            if (done)
            {
                return;
            }

            done = true;
            if (onlyTyping)
            {
                tab.SetPendingEdit(true);
            }
            else
            {
                tab.Rows[0][Value] = "60";
            }
        };

        Assert.Equal(0, await setup.RestoreAsync(restorer));

        Assert.True(done);
        Assert.Equal(RecoveryQuestion.TabHasChanges, Assert.Single(setup.Dialogs.Asks).Question);
        Assert.Equal(onlyTyping ? "42" : "60", tab.Rows[0][Value]);
    }

    [Fact] public async Task A_tab_closed_during_the_question_is_opened_again()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50), knownBase: false);
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);
        var closed = false;
        setup.Dialogs.WhileAsking = () =>
        {
            if (!closed)
            {
                closed = true;
                setup.Tabs.CloseWithoutAsking(setup.Tabs.Tabs[^1]);
            }
        };

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal(2, setup.Dialogs.Asks.Count);
        Assert.Equal("50", setup.SingleTab().Rows[0][Value]);
    }

    [Fact] public async Task A_missing_file_opens_as_deleted_and_stays_modified()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        File.Delete(setup.PathOf(FileA));
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal(RecoveryQuestion.FileMissing, Assert.Single(setup.Dialogs.Asks).Question);
        var tab = setup.SingleTab();
        Assert.True(tab.IsStaleOutside);
        Assert.True(tab.IsModified);
        Assert.False(setup.History.CanUndo);
        setup.EditDialogs.CreateAgainAnswer = true;
        Assert.True(await setup.Documents.SaveAsync([tab]));
        Assert.Single(setup.EditDialogs.CreateAgainAsks);
        Assert.Equal(TableText(FileA, 50), File.ReadAllText(setup.PathOf(FileA)));
        Assert.False(tab.IsModified);
        Assert.Empty(setup.Files());
    }

    [Fact] public async Task A_missing_file_can_be_dropped()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        File.Delete(setup.PathOf(FileA));
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Drop);

        Assert.Equal(0, await setup.RestoreAsync());

        Assert.Empty(setup.Tabs.Tabs);
        Assert.Empty(setup.Files());
    }

    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    [InlineData(RecoveryAnswer.Later)]
    public async Task A_marked_backup_asks_first(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50), marked: true);
        setup.Dialogs.Answers.Enqueue(answer);

        var restored = await setup.RestoreAsync();

        Assert.Equal(RecoveryQuestion.Interrupted, Assert.Single(setup.Dialogs.Asks).Question);
        Assert.Equal(answer == RecoveryAnswer.Use ? 1 : 0, restored);
        Assert.Equal(answer == RecoveryAnswer.Use ? 1 : 0, setup.Tabs.Tabs.Count);
        Assert.Equal(answer != RecoveryAnswer.Drop, File.Exists(backup));
    }

    [Fact] public async Task The_mark_is_set_before_the_rows_are_put_in()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50));
        var mark = Path.ChangeExtension(backup, ".restoring");
        var tab = await setup.OpenAsync(FileA);
        bool? marked = null;
        tab.Document.Changed += (_, _) => marked ??= File.Exists(mark);

        await setup.RestoreAsync();

        Assert.True(marked);
    }

    // ---- what cannot be used ---------------------------------------------------------------------------------------------------

    public static TheoryData<string, bool> Unusable()
    {
        var cases = new TheoryData<string, bool>();
        foreach (var name in new[] { "project", "folder", "binary", "version", "text" })
        {
            cases.Add(name, false);
            cases.Add(name, true);
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task Unusable_backups_are_listed_with_their_reason(string what, bool drop)
    {
        using var setup = await CreateAsync();
        var texts = setup.Game.Texts;
        var text = what switch
        {
            "version" => TableText(FileA, 50).Replace(";0;", ";7;"),
            "text" => "garbage",
            _ => TableText(FileA, 50),
        };
        var backup = setup.Backup(FileA, text, project: what == "project" ? Guid.NewGuid() : null);
        if (what == "folder")
        {
            Directory.Delete(setup.Project.Folder, recursive: true);
        }
        else if (what == "binary")
        {
            File.WriteAllBytes(setup.PathOf(FileA), TestGame.TableBytes);
        }

        setup.Dialogs.DropUnusableAnswer = drop;

        Assert.Equal(0, await setup.RestoreAsync());

        var line = Assert.Single(Assert.Single(setup.Dialogs.UnusableAsks));
        var reason = what switch
        {
            "project" or "folder" => texts.RecoveryReasonProject,
            "binary" => texts.RecoveryReasonFile,
            "version" => texts.RecoveryReasonVersion,
            _ => texts.RecoveryReasonText,
        };
        Assert.Contains(reason, line, StringComparison.Ordinal);
        Assert.Contains("a.tsv", line, StringComparison.Ordinal);
        Assert.Empty(setup.Dialogs.Asks);
        Assert.Empty(setup.Tabs.Tabs);
        Assert.Equal(!drop, File.Exists(backup));
    }

    [Fact] public async Task The_newer_of_two_backups_is_used()
    {
        using var setup = await CreateAsync();
        var newer = setup.Backup(FileA, TableText(FileA, 60), savedAt: Noon.AddMinutes(1));
        var older = setup.Backup(FileA, TableText(FileA, 50), savedAt: Noon);
        setup.Dialogs.DropUnusableAnswer = true;

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal("60", setup.SingleTab().Rows[0][Value]);
        var line = Assert.Single(Assert.Single(setup.Dialogs.UnusableAsks));
        Assert.Contains(setup.Game.Texts.RecoveryReasonOlder, line, StringComparison.Ordinal);
        Assert.False(File.Exists(older));
        Assert.True(File.Exists(newer));
    }

    [Fact] public async Task A_broken_backup_is_shown()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50));
        File.WriteAllText(backup, "not json");

        Assert.Equal(0, await setup.RestoreAsync());

        var line = Assert.Single(Assert.Single(setup.Dialogs.BrokenShown));
        Assert.EndsWith(".bad", line, StringComparison.Ordinal);
        Assert.Empty(setup.Dialogs.UnusableAsks);
    }

    [Fact] public async Task A_newer_format_is_listed()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50));
        File.WriteAllText(backup, "{\"schemaVersion\": 99, \"gameId\": \"testgame\"}");

        Assert.Equal(0, await setup.RestoreAsync());

        var line = Assert.Single(Assert.Single(setup.Dialogs.UnusableAsks));
        Assert.Contains(setup.Game.Texts.RecoveryReasonNewerVersion, line, StringComparison.Ordinal);
        Assert.True(File.Exists(backup));
    }

    // ---- failures, waiting, other games ----------------------------------------------------------------------------------------

    [Fact] public async Task A_failure_leaves_the_backup_and_goes_on_with_the_next()
    {
        using var setup = await CreateAsync();
        var failing = setup.Backup(FileA, TableText(FileA, 50), savedAt: Noon);
        setup.Backup(FileLoc, LocText("Changed"), savedAt: Noon.AddMinutes(1));
        var tab = await setup.OpenAsync(FileA);
        tab.Document.Changed += (_, _) => throw new InvalidOperationException("a broken observer");

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.True(File.Exists(failing));
        Assert.True(File.Exists(Path.ChangeExtension(failing, ".restoring")));
        Assert.Contains(setup.Game.Log.Exceptions, exception => exception is InvalidOperationException);
        var loc = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.Tabs[^1]);
        Assert.Equal("Changed", loc.Rows[0][LocValue]);
    }

    [Fact] public async Task A_running_operation_is_waited_for()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        setup.Game.Runner.IsRunning = true;
        setup.Pause = () =>
        {
            setup.Game.Runner.IsRunning = false;
            return Task.CompletedTask;
        };

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal(1, setup.Pauses);
    }

    [Fact] public async Task An_open_error_dialog_is_waited_for()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        setup.Paused = true;
        setup.Pause = () =>
        {
            setup.Paused = false;
            return Task.CompletedTask;
        };

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal(1, setup.Pauses);
    }

    [Fact] public async Task The_session_is_waited_for()
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50));
        setup.Settled = false;
        setup.Pause = () =>
        {
            setup.Settled = true;
            return Task.CompletedTask;
        };

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal(1, setup.Pauses);
    }

    [Fact] public async Task Without_a_schema_everything_waits()
    {
        var game = new TestGame();
        var file = Path.Combine(game.Paths.SchemasDirectory, TestGame.Profile.SchemaFile);
        var schema = File.ReadAllText(file);
        File.Delete(file);
        using var setup = await CreateAsync(game);
        setup.Backup(FileA, TableText(FileA, 50));
        var source = TabSource.ForProject(setup.Project.Id, setup.Project.DisplayName);
        var opened = await setup.Projects.OpenFileAsync(setup.Project.Id, FileA);
        setup.Tabs.Add(source, opened!, setup.Workspace.Schema);
        Assert.IsNotType<EditableRowsTabViewModel>(setup.Tabs.Tabs[0]);                          // a hint tab, as the session opens it
        var other = await setup.Projects.OpenFileAsync(setup.Project.Id, FileB);
        setup.Tabs.Add(source, other!, setup.Workspace.Schema);
        setup.Pause = async () =>
        {
            File.WriteAllText(file, schema);
            await setup.Workspace.ReloadSchemaAsync();
        };

        Assert.Equal(1, await setup.RestoreAsync());

        Assert.Equal(2, setup.Tabs.Tabs.Count);
        var tab = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.Tabs[0]);
        Assert.Equal("50", tab.Rows[0][Value]);
    }

    [Fact] public async Task Nothing_waits_without_backups()
    {
        using var setup = await CreateAsync();
        setup.Paused = true;

        Assert.Equal(0, await setup.RestoreAsync());

        Assert.Equal(0, setup.Pauses);
    }

    [Fact] public async Task Another_game_stays_untouched()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50), game: "othergame");
        setup.Paused = true;

        Assert.Equal(0, await setup.RestoreAsync());

        Assert.True(File.Exists(backup));
        Assert.Equal(0, setup.Pauses);
        var folders = RecoveryFolder.ClaimOrphans(setup.Root);                                   // free again
        Assert.Single(folders).Dispose();
    }

    [Fact] public async Task A_disposed_restorer_stops_waiting()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50));
        setup.Paused = true;
        var restorer = setup.NewRestorer();
        setup.Pause = () =>
        {
            restorer.Dispose();
            return Task.CompletedTask;
        };

        Assert.Equal(0, await setup.RestoreAsync(restorer));

        Assert.True(File.Exists(backup));
        Assert.Empty(setup.Tabs.Tabs);
        Assert.Single(RecoveryFolder.ClaimOrphans(setup.Root)).Dispose();                        // the lock is released
    }

    // ---- what happens around an open question ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(SaveChoice.Cancel)]
    [InlineData(SaveChoice.Discard)]
    public async Task Nothing_is_restored_while_the_app_is_closing(SaveChoice choice)
    {
        using var setup = await CreateAsync();
        setup.Backup(FileB, TableText(FileB, 50));
        var a = await setup.OpenAsync(FileA);
        a.Rows[0][Value] = "60";
        var restorer = setup.NewRestorer();
        await restorer.ReadAsync().WaitAsync(Guard);
        var gate = new TaskCompletionSource();
        setup.Pause = () => gate.Task;
        Task<int>? restoring = null;
        var pausesInTheQuestion = 0;
        setup.EditDialogs.WhileAsking = () =>
        {
            restoring = restorer.RestoreAsync();
            pausesInTheQuestion = setup.Pauses;
        };
        setup.EditDialogs.UnsavedAnswer = choice;

        Assert.False(setup.Documents.RequestAppClose(() => { }));

        Assert.Equal(1, pausesInTheQuestion);                                       // it waits behind the question
        Assert.Single(setup.Tabs.Tabs);
        Assert.Equal(choice == SaveChoice.Discard, setup.Documents.IsClosing);      // confirmed, the window has not closed yet
        if (choice == SaveChoice.Discard)
        {
            Assert.True(setup.Documents.RequestAppClose(() => { }));
        }

        gate.SetResult();
        Assert.Equal(1, await restoring!.WaitAsync(Guard));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_question_opens_over_an_operation_that_started_during_the_read(bool missing)
    {
        using var setup = await CreateAsync();
        setup.Backup(FileA, TableText(FileA, 50), knownBase: false);
        if (missing)
        {
            File.Delete(setup.PathOf(FileA));
        }
        else
        {
            await setup.OpenAsync(FileA);
        }

        var restorer = setup.NewRestorer();
        var started = false;
        restorer.AfterRead = () =>
        {
            if (!started)
            {
                started = true;
                setup.Game.Runner.IsRunning = true;
            }
        };
        setup.Pause = () =>
        {
            setup.Game.Runner.IsRunning = false;
            return Task.CompletedTask;
        };
        var runningAtTheQuestion = false;
        setup.Dialogs.WhileAsking = () => runningAtTheQuestion |= setup.Game.Runner.IsRunning;

        await setup.RestoreAsync(restorer);

        Assert.True(started);
        Assert.Single(setup.Dialogs.Asks);
        Assert.False(runningAtTheQuestion);
    }

    [Fact] public async Task No_tab_opens_for_a_project_that_left_the_list_during_the_read()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(FileA, TableText(FileA, 50));
        var restorer = setup.NewRestorer();
        restorer.AfterRead = () => setup.Projects.Remove(setup.Project.Id);

        Assert.Equal(0, await setup.RestoreAsync(restorer));

        Assert.Empty(setup.Tabs.Tabs);
        Assert.Contains(setup.Game.Texts.RecoveryReasonProject, Assert.Single(Assert.Single(setup.Dialogs.UnusableAsks)), StringComparison.Ordinal);
        Assert.True(File.Exists(backup));
    }
}
