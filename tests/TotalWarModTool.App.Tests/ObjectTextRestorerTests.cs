using TotalWarModTool.Objects;
using TotalWarModTool.Projects;
using TotalWarModTool.Session;
using TotalWarModTool.Tables;

namespace TotalWarModTool.App.Tests;

/// <summary>The way of a backed up object text into its tab: through the restorer, with the session and the build of the app, and the questions after it.</summary>
public class ObjectTextRestorerTests
{
    private const string GameId = "testgame";
    private const string ProjectFile = @"db\x_tables\a.tsv";
    private const string BrokenPack = "broken.pack";
    private const string First = "x k1\n  label = Typed first";
    private const string Second = "x k1\n  label = Typed second";
    private const string OldBase = "x k1\n  label = Before the crash";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private static readonly DateTimeOffset Noon = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    private sealed class Setup : IDisposable
    {
        private readonly RecoveryWriter _writer;
        private SessionCoordinator? _session;

        /// <param name="root">The folder of the backups when it is the one of another app.</param>
        public Setup(ObjectApplySetup.Setup app, string? root = null)
        {
            App = app;
            Root = root ?? app.Game.Root.File("recovery");
            _writer = new RecoveryWriter(Root);
            Controller = new RecoveryController(app.Main.Documents!, app.Objects, app.Main.Projects, _writer, GameId, () => Paused,
                TimeProvider.System, app.Game.Log);
            Restorer = new RecoveryRestorer(Root, GameId, app.Workspace, app.Main.Projects, app.Main.Documents!, app.Objects,
                () => app.Apply.IsDeciding, Controller, app.Runner, Dialogs, () => _session is null || _session.HasSettled, () => Paused, () =>
                {
                    Pauses++;
                    return Pause is { } pause && Pauses < 20 ? pause() : throw new InvalidOperationException("the restorer must not wait");
                }, app.Game.Log, app.Texts);
        }

        public ObjectApplySetup.Setup App { get; }
        public string Root { get; }
        public RecoveryController Controller { get; }
        public RecoveryRestorer Restorer { get; }
        public FakeRecoveryDialogs Dialogs { get; } = new();
        public bool Paused { get; set; }

        /// <summary>What a wait does; without it the restorer must not wait.</summary>
        public Func<Task>? Pause { get; set; }

        public int Pauses { get; private set; }

        public IReadOnlyList<ObjectTabViewModel> ObjectTabs => App.Objects.ObjectTabs;

        public void Dispose()
        {
            Restorer.Dispose();
            _writer.Dispose();
            App.Dispose();
        }

        /// <summary>The coordinator of a stored session with these object tabs, wired like the composition root wires it.</summary>
        public SessionCoordinator NewSession(int active, params SessionObjectTab[] tabs)
        {
            var stored = tabs.Select(tab =>
            {
                var shown = tab.History[tab.Position];
                return new SessionTab(TabSource.ObjectPrefix + shown.Table, new ObjectId(shown.Table, shown.KeyValues).ToString(), tab);
            }).ToList();
            var store = Store;
            store.Save(new SessionState(stored, active, []));
            return _session = new SessionCoordinator(store, store.Load(), App.Workspace, App.Main.Main.Explorer, App.Tabs, App.Game.Log,
                App.Main.Projects, App.Objects)
            {
                BeforeRestore = Restorer.ReadAsync,
                TabsRestored = Restorer.AttachToSession,
            };
        }

        public SessionStore Store => new(App.Game.Paths.RoamingRoot, GameId);

        /// <summary>As the start of the app does it: the session (if there is one), then the rest of the backups.</summary>
        public async Task<int> StartAsync()
        {
            _ = Restorer.ReadAsync();
            if (_session is not null)
            {
                await _session.RestoreAsync().WaitAsync(Guard);
            }

            return await Restorer.RestoreAsync().WaitAsync(Guard);
        }

        /// <summary>The app is gone: its locks are free and its backups stay.</summary>
        public void Crash()
        {
            Restorer.Dispose();
            _writer.Dispose();
        }

        /// <summary>
        /// Writes a backup the way an earlier instance left it, in a folder of its own. Returns the path of the backup file. With the defaults
        /// nothing is asked after the build: the base is unknown and the project is the active one.
        /// </summary>
        public string Backup(string text, SessionObjectTab? tab = null, int minute = 0, bool marked = false, string game = GameId,
            string baseText = "", (Guid? Id, string? Name)? project = null)
        {
            var id = Guid.NewGuid();
            var (projectId, projectName) = project ?? (App.Project.Id, "Old name");
            using (var folder = RecoveryFolder.Create(Root))
            {
                folder.Write(new RecoveryEntry(id, game, Noon.AddMinutes(minute), null,
                    new RecoveryObjectState(tab ?? Tab("k1"), text, baseText, projectId, projectName)));
                if (marked)
                {
                    folder.Mark(id);
                }
            }

            return Assert.Single(Directory.GetFiles(Root, id.ToString("D") + ".json", SearchOption.AllDirectories));
        }

        /// <summary>A backup of <see cref="ProjectFile"/> with this label in its only row, based on the file as it is.</summary>
        public void FileBackup(string label)
        {
            var based = ProjectFileWriter.Fingerprint(App.Project.Folder, ProjectFile)!;
            var text = TableTsv.Write("x_tables", 0, ProjectFile.Replace('\\', '/')[..^".tsv".Length], ObjectsTestSchema.X, [["k2", label]]).Text!;
            using var folder = RecoveryFolder.Create(Root);
            folder.Write(new RecoveryEntry(Guid.NewGuid(), GameId, Noon,
                new RecoveryFileState(App.Project.Id, ProjectFile, based.Length, based.ContentHash, text)));
        }

        /// <summary>One vanilla pack more that cannot be read: the pack list and the schema are there, only the table versions are missing.</summary>
        public Task LoseVersionsAsync()
        {
            App.Game.AddBrokenVanillaPack(BrokenPack);
            return ReloadAsync(complete: false);
        }

        public Task RepairVersionsAsync()
        {
            File.Delete(Path.Combine(App.Game.DataPath, BrokenPack));
            return ReloadAsync(complete: true);
        }

        private async Task ReloadAsync(bool complete)
        {
            await App.Workspace.RefreshAsync();
            Assert.NotNull(App.Workspace.Catalog);
            Assert.NotNull(App.Workspace.Schema?.Schema);
            Assert.Equal(complete, App.Workspace.TableVersionsMissingReason is null);
        }

        public string[] Files() => Directory.Exists(Root) ? Directory.GetFiles(Root, "*.json", SearchOption.AllDirectories) : [];

        /// <summary>An object tab in the list, not built and not selected.</summary>
        public ObjectTabViewModel IdleTab(string key = "k1")
        {
            var tab = App.Objects.CreateTab([new ObjectRef("x_tables", [key], null)], 0);
            using (App.Objects.SuppressLazyBuilds())
            {
                App.Tabs.AddTab(tab, select: false);
                App.Tabs.SelectedTab = null;
            }

            return tab;
        }

        public Task RoundAsync() => Controller.RunRoundAsync().WaitAsync(Guard);
    }

    private static SessionObjectTab Tab(params string[] keys) => TabAt(keys.Length - 1, keys);

    private static SessionObjectTab TabAt(int position, params string[] keys) =>
        new(keys.Select(key => new SessionObjectRef("x_tables", [key], null)).ToList(), position);

    private static string MarkOf(string backup) => Path.ChangeExtension(backup, ".restoring");

    private static async Task<Setup> CreateAsync() => new(await ObjectApplySetup.CreateAsync());

    // An observer that fails when the text is set: the tab has the text then, but does not know yet that it is unapplied.
    private static void BreakOnText(ObjectTabViewModel tab, bool always)
    {
        var broken = true;
        tab.PropertyChanged += (_, e) =>
        {
            if (broken && e.PropertyName == nameof(ObjectTabViewModel.Text))
            {
                broken = always;
                throw new InvalidOperationException("a broken observer");
            }
        };
    }

    // ---- with the session --------------------------------------------------------------------------------------------------------

    [Fact] public async Task The_text_is_there_before_the_build_the_session_starts()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(First);
        setup.NewSession(0, Tab("k1"));
        RestoredBase? source = null;
        setup.App.Objects.BuildStarting += (_, building) => source = building.RestoredBase;

        Assert.Equal(1, await setup.StartAsync());

        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.Equal(First, tab.Text);
        Assert.NotEmpty(tab.BaselineText);
        Assert.True(tab.HasUnappliedText);
        Assert.Equal(new RestoredBase(string.Empty, setup.App.Project.Id, "Old name", Noon), source);
        Assert.Equal(1, setup.App.Builds("k1"));
        Assert.Empty(setup.Dialogs.Asks);
        Assert.Equal(0, setup.Pauses);
        Assert.True(File.Exists(backup));                                            // until the tab has a backup of its own
        await setup.RoundAsync();
        Assert.False(File.Exists(backup));
        Assert.Contains("Typed first", File.ReadAllText(Assert.Single(setup.Files())), StringComparison.Ordinal);
    }

    [Fact] public async Task A_tab_that_is_not_selected_waits_unbuilt()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);
        setup.NewSession(1, Tab("k1"), Tab("k2"));

        Assert.Equal(1, await setup.StartAsync());

        var tab = setup.ObjectTabs[0];
        Assert.Equal((ObjectTabState.Idle, true, First), (tab.State, tab.IsModified, tab.Text));
        setup.App.Tabs.SelectedTab = tab;
        Assert.Equal((ObjectTabState.Ready, true, First), (tab.State, tab.IsModified, tab.Text));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_tabs_of_one_object_get_their_own_texts(bool bothInTheSession)
    {
        using var setup = await CreateAsync();
        setup.Backup(Second, minute: 1);
        setup.Backup(First);
        setup.NewSession(0, bothInTheSession ? [Tab("k1"), Tab("k1")] : [Tab("k1")]);

        Assert.Equal(2, await setup.StartAsync());

        Assert.Equal([First, Second], setup.ObjectTabs.Select(tab => tab.Text));      // the oldest first
        Assert.All(setup.ObjectTabs, tab => Assert.True(tab.HasUnappliedText));
        Assert.Same(setup.ObjectTabs[0], setup.App.Tabs.SelectedTab);
        Assert.Empty(setup.Dialogs.Asks);
    }

    [Fact] public async Task A_session_that_comes_late_attaches_each_text_once()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);
        var settings = setup.App.Game.GameSettings;
        var installPath = settings.InstallPath;
        settings.InstallPath = setup.App.Game.Root.File("nowhere");
        Assert.Null(setup.App.Workspace.Catalog);
        var session = setup.NewSession(0, Tab("k1"));
        setup.Pause = () =>
        {
            settings.InstallPath = installPath;                                       // the catalog comes, and with it the session
            return session.RestoreAsync();
        };

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal(1, setup.Pauses);
        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Equal((ObjectTabState.Ready, First), (tab.State, tab.Text));
        Assert.True(tab.HasUnappliedText);
    }

    [Fact] public async Task A_text_that_was_attached_during_a_wait_is_not_put_in_again()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);
        setup.App.Runner.IsRunning = true;
        setup.Pause = () =>
        {
            setup.IdleTab();
            setup.Restorer.AttachToSession();
            setup.App.Runner.IsRunning = false;
            return Task.CompletedTask;
        };

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal(First, Assert.Single(setup.ObjectTabs).Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_backup_that_fails_does_not_stop_the_session(bool always)
    {
        using var setup = await CreateAsync();
        var failing = setup.Backup(First);
        setup.Backup("x k2\n  label = Other", Tab("k2"), minute: 1);
        var session = setup.NewSession(1, Tab("k1"), Tab("k2"));
        setup.App.Tabs.Tabs.CollectionChanged += (_, e) =>
        {
            if (e.NewItems?[0] is ObjectTabViewModel tab && tab.Current.JoinedKey == "k1" && setup.App.Tabs.Tabs.Count == 1)
            {
                BreakOnText(tab, always);
            }
        };

        await session.RestoreAsync().WaitAsync(Guard);

        Assert.Equal(["k1", "k2"], setup.ObjectTabs.Select(tab => tab.Current.JoinedKey));
        Assert.Equal("x k2\n  label = Other", setup.ObjectTabs[1].Text);
        Assert.Contains(setup.App.Game.Log.Exceptions, exception => exception is InvalidOperationException);
        File.Delete(setup.Store.FilePath);
        session.Save();
        Assert.Equal(2, setup.Store.Load().State.Tabs.Count);
        await setup.RoundAsync();
        Assert.True(File.Exists(failing));

        // It is still waiting: the second try takes a new tab, because nobody knows what the first one holds. The text is never lost.
        Assert.Equal(2, await setup.StartAsync());
        var restored = Assert.Single(setup.ObjectTabs, tab => tab.HasUnappliedText && tab.Text == First);
        Assert.Same(setup.ObjectTabs[2], restored);
        await setup.RoundAsync();
        Assert.Single(setup.Files(), file => File.ReadAllText(file).Contains("Typed first", StringComparison.Ordinal));
    }

    [Fact] public async Task Another_position_in_the_same_history_is_another_tab()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, TabAt(0, "k1", "k2"));
        setup.NewSession(0, TabAt(1, "k1", "k2"));

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal([1, 0], setup.ObjectTabs.Select(tab => tab.Position));
        Assert.False(setup.ObjectTabs[0].HasUnappliedText);
        Assert.Equal(First, setup.ObjectTabs[1].Text);
        Assert.Equal(["k1", "k2"], setup.ObjectTabs[1].History.Select(entry => entry.JoinedKey));
    }

    // ---- without the session ----------------------------------------------------------------------------------------------------

    [Fact] public async Task A_tab_with_text_of_its_own_is_left_alone()
    {
        using var setup = await CreateAsync();
        var own = await ObjectApplySetup.ShowK1Async(setup.App);
        ObjectApplySetup.Edit(own, "label = First", "label = Mine");
        var text = own.Text;
        setup.Backup(First);

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal([text, First], setup.ObjectTabs.Select(tab => tab.Text));
        Assert.Null(own.RestoredBase);
        Assert.Same(own, setup.App.Tabs.SelectedTab);
        Assert.Equal(ObjectTabState.Idle, setup.ObjectTabs[1].State);
    }

    [Fact] public async Task Without_a_session_a_new_tab_is_made()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);

        Assert.Equal(1, await setup.StartAsync());

        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Same(tab, setup.App.Tabs.SelectedTab);                                 // nothing else was open
        Assert.Equal((ObjectTabState.Ready, First, true), (tab.State, tab.Text, tab.HasUnappliedText));
    }

    [Fact] public async Task A_cancelled_first_build_is_not_started_again()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(First);
        setup.App.Runner.CancelNext = true;

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal((ObjectTabState.Cancelled, First), (Assert.Single(setup.ObjectTabs).State, setup.ObjectTabs[0].Text));
        Assert.Equal(1, setup.App.Builds("k1"));
        Assert.True(File.Exists(MarkOf(backup)));                                     // marked from the start of the build to the next round
    }

    [Fact] public async Task A_text_for_a_built_tab_goes_over_its_base()
    {
        using var setup = await CreateAsync();
        var tab = await ObjectApplySetup.ShowK1Async(setup.App);
        var baseline = tab.BaselineText;
        var backup = setup.Backup(First);
        bool? marked = null;
        tab.PropertyChanged += (_, e) => marked ??= e.PropertyName == nameof(ObjectTabViewModel.Text) ? File.Exists(MarkOf(backup)) : null;

        Assert.Equal(1, await setup.StartAsync());

        Assert.Same(tab, Assert.Single(setup.ObjectTabs));
        Assert.Equal((ObjectTabState.Ready, First, baseline), (tab.State, tab.Text, tab.BaselineText));
        Assert.True(marked);                                                          // the editor draws it at once
        Assert.Equal(1, setup.App.Builds("k1"));
        Assert.Empty(setup.Dialogs.Asks);
        await setup.RoundAsync();
        Assert.False(File.Exists(backup) || File.Exists(MarkOf(backup)));
    }

    [Fact] public async Task A_mark_that_cannot_be_set_does_not_stop_the_text()
    {
        using var setup = await CreateAsync();
        var tab = await ObjectApplySetup.ShowK1Async(setup.App);
        Directory.CreateDirectory(MarkOf(setup.Backup(First)));

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal(First, tab.Text);
        Assert.Single(setup.App.Game.Log.Errors);
    }

    [Fact] public async Task A_failure_leaves_the_backup_and_goes_on_with_the_next()
    {
        using var setup = await CreateAsync();
        BreakOnText(await ObjectApplySetup.ShowK1Async(setup.App), always: true);
        var failing = setup.Backup(First);
        setup.Backup("x k2\n  label = Other", Tab("k2"), minute: 1);

        Assert.Equal(1, await setup.StartAsync());

        Assert.Contains(setup.App.Game.Log.Exceptions, exception => exception is InvalidOperationException);
        Assert.Equal("x k2\n  label = Other", setup.ObjectTabs[^1].Text);
        await setup.RoundAsync();
        Assert.True(File.Exists(failing));
        Assert.True(File.Exists(MarkOf(failing)));                                    // the next start asks
    }

    [Fact] public async Task Another_game_stays_untouched()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(First, game: "othergame");
        setup.Paused = true;

        Assert.Equal(0, await setup.StartAsync());

        Assert.True(File.Exists(backup));
        Assert.Empty(setup.ObjectTabs);
        Assert.Equal(0, setup.Pauses);
        Assert.Single(RecoveryFolder.ClaimOrphans(setup.Root)).Dispose();             // free again
    }

    // ---- duplicates and marks ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_same_backup_twice_gives_one_tab(bool olderMarked, bool newerMarked)
    {
        using var setup = await CreateAsync();
        var newer = setup.Backup(First, minute: 1, marked: newerMarked);
        var older = setup.Backup(First, marked: olderMarked);
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);
        await setup.Restorer.ReadAsync().WaitAsync(Guard);

        Assert.False(File.Exists(older) || File.Exists(MarkOf(older)));
        Assert.False(Directory.Exists(Path.GetDirectoryName(older)));
        Assert.True(File.Exists(newer));
        Assert.Equal(olderMarked || newerMarked, File.Exists(MarkOf(newer)));

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal(First, Assert.Single(setup.ObjectTabs).Text);
        Assert.Equal(olderMarked || newerMarked ? [Noon.AddMinutes(1)] : [], setup.Dialogs.Asks.Select(ask => ask.SavedAt));
    }

    [Fact] public async Task A_duplicate_whose_mark_cannot_be_passed_on_stays_on_disk()
    {
        using var setup = await CreateAsync();
        Directory.CreateDirectory(MarkOf(setup.Backup(First, minute: 1)));
        var older = setup.Backup(First, marked: true);
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);

        Assert.Equal(1, await setup.StartAsync());

        Assert.Single(setup.ObjectTabs);
        Assert.Equal(RecoveryQuestion.Interrupted, Assert.Single(setup.Dialogs.Asks).Question);
        Assert.True(File.Exists(older) && File.Exists(MarkOf(older)));
    }

    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    [InlineData(RecoveryAnswer.Later)]
    public async Task A_marked_backup_asks_first(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(First, marked: true);
        setup.NewSession(0, Tab("k1"));
        setup.Dialogs.Answers.Enqueue(answer);
        bool? modified = null;
        setup.Dialogs.WhileAsking = () => modified = Assert.Single(setup.ObjectTabs).IsModified;

        Assert.Equal(answer == RecoveryAnswer.Use ? 1 : 0, await setup.StartAsync());

        Assert.Equal((RecoveryQuestion.Interrupted, "x_tables: k1", Noon), Assert.Single(setup.Dialogs.Asks));
        Assert.False(modified);
        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Equal(answer == RecoveryAnswer.Use, tab.Text == First && tab.HasUnappliedText);
        Assert.Equal(answer != RecoveryAnswer.Drop, File.Exists(backup));
        await setup.RoundAsync();
        Assert.Equal(answer == RecoveryAnswer.Later, File.Exists(backup) && File.Exists(MarkOf(backup)));
    }

    [Fact] public async Task The_name_in_a_question_is_escaped()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, Tab("k\n1"), marked: true);

        await setup.StartAsync();

        Assert.Equal("x_tables: k\\u000A1", Assert.Single(setup.Dialogs.Asks).File);
    }

    // The session brings its tabs while the question is open, and the answer meets the new state.
    [Fact] public async Task A_tab_that_comes_during_the_question_is_used()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, marked: true);
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);
        ObjectTabViewModel? come = null;
        setup.Dialogs.WhileAsking = () =>
        {
            come = setup.IdleTab();
            setup.Restorer.AttachToSession();
            Assert.False(come.IsModified);                                            // not answered yet
        };

        Assert.Equal(1, await setup.StartAsync());

        Assert.Same(come, Assert.Single(setup.ObjectTabs));
        Assert.Equal((ObjectTabState.Idle, First), (come!.State, come.Text));
    }

    // ---- waiting ----------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_a_schema_everything_waits(bool selected)
    {
        using var setup = await CreateAsync();
        var workspace = setup.App.Workspace;
        File.Delete(Path.Combine(setup.App.Game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile));
        await workspace.ReloadSchemaAsync();
        Assert.Null(workspace.Schema?.Schema);
        setup.Backup(First);
        setup.NewSession(selected ? 0 : 1, Tab("k1"), Tab("k2"));
        (ObjectTabState State, bool Modified)? before = null;
        setup.Pause = () =>
        {
            before = (setup.ObjectTabs[0].State, setup.ObjectTabs[0].IsModified);
            ObjectsTestSchema.WriteSchema(setup.App.Game);
            return workspace.ReloadSchemaAsync();
        };

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal((selected ? ObjectTabState.Failed : ObjectTabState.Idle, false), before);
        Assert.Equal(2, setup.ObjectTabs.Count);
        var tab = setup.ObjectTabs[0];
        Assert.Equal((selected ? ObjectTabState.Ready : ObjectTabState.Idle, First, true), (tab.State, tab.Text, tab.HasUnappliedText));
    }

    // Without the versions no object can be built, like without a schema, but tables and loc files do not need them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_the_table_versions_only_the_object_texts_wait(bool selected)
    {
        using var setup = new Setup(await ObjectApplySetup.CreateAsync((ProjectFile, "x_tables", [["k2", "Project label"]])));
        await setup.LoseVersionsAsync();
        var backup = setup.Backup(First);
        setup.FileBackup("Label of the backup");
        setup.NewSession(selected ? 0 : 1, Tab("k1"), Tab("k2"));

        Assert.Equal(1, await setup.StartAsync());                                    // the file, without a wait

        var grid = Assert.Single(setup.App.Tabs.Tabs.OfType<EditableRowsTabViewModel>());
        Assert.Equal("Label of the backup", grid.Rows[0][1]);
        var tab = setup.ObjectTabs[0];
        Assert.Equal((selected ? ObjectTabState.Failed : ObjectTabState.Idle, false), (tab.State, tab.IsModified));
        await setup.RoundAsync();
        Assert.True(File.Exists(backup));
        setup.Pause = setup.RepairVersionsAsync;

        Assert.Equal(2, await setup.Restorer.RestorePostponedAsync().WaitAsync(Guard));

        Assert.Equal(1, setup.Pauses);
        Assert.Equal(2, setup.ObjectTabs.Count);
        Assert.Same(tab, setup.ObjectTabs[0]);
        Assert.Equal((selected ? ObjectTabState.Ready : ObjectTabState.Idle, First, true), (tab.State, tab.Text, tab.HasUnappliedText));
        Assert.Empty(setup.Dialogs.Asks);
        await setup.RoundAsync();
        Assert.False(File.Exists(backup));                                            // the tab has a backup of its own
    }

    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    [InlineData(RecoveryAnswer.Later)]
    public async Task A_marked_backup_asks_once_when_the_table_versions_are_there(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        await setup.LoseVersionsAsync();
        var backup = setup.Backup(First, marked: true);
        setup.NewSession(0, Tab("k1"));
        setup.Dialogs.Answers.Enqueue(answer);
        Assert.Equal(0, await setup.StartAsync());
        Assert.Empty(setup.Dialogs.Asks);
        setup.Pause = setup.RepairVersionsAsync;

        Assert.Equal(answer == RecoveryAnswer.Use ? 1 : 0, await setup.Restorer.RestorePostponedAsync().WaitAsync(Guard));

        Assert.Equal(RecoveryQuestion.Interrupted, Assert.Single(setup.Dialogs.Asks).Question);
        Assert.Equal(answer == RecoveryAnswer.Use, Assert.Single(setup.ObjectTabs).Text == First);
        Assert.Equal(answer != RecoveryAnswer.Drop, Directory.Exists(Path.GetDirectoryName(backup)));      // an empty folder goes
    }

    [Fact] public async Task The_wait_for_the_table_versions_ends_with_the_app()
    {
        using var setup = await CreateAsync();
        await setup.LoseVersionsAsync();
        var backup = setup.Backup(First);
        Assert.Equal(0, await setup.StartAsync());
        setup.Pause = () =>
        {
            setup.Restorer.Dispose();
            return Task.CompletedTask;
        };

        Assert.Equal(0, await setup.Restorer.RestorePostponedAsync().WaitAsync(Guard));

        Assert.Empty(setup.ObjectTabs);
        Assert.True(File.Exists(backup));
        Assert.Single(RecoveryFolder.ClaimOrphans(setup.Root)).Dispose();             // the lock is released
    }

    [Fact] public async Task A_backup_that_failed_is_not_tried_again_with_the_postponed_ones()
    {
        using var setup = await CreateAsync();
        BreakOnText(await ObjectApplySetup.ShowK1Async(setup.App), always: true);
        setup.Backup(First);
        Assert.Equal(0, await setup.StartAsync());

        Assert.Equal(0, await setup.Restorer.RestorePostponedAsync().WaitAsync(Guard));

        Assert.Single(setup.ObjectTabs);
    }

    [Fact] public async Task A_running_operation_is_waited_for()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);
        setup.App.Runner.IsRunning = true;
        setup.Pause = () =>
        {
            Assert.Empty(setup.ObjectTabs);
            setup.App.Runner.IsRunning = false;
            return Task.CompletedTask;
        };

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal(1, setup.Pauses);
    }

    // The runner is free before the tab has its result: the tab would be passed over, and the text would come in a second one.
    [Fact] public async Task The_end_of_a_build_is_waited_for()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);
        var tab = setup.IdleTab();
        tab.BeginBuild();
        setup.Pause = () =>
        {
            tab.ApplyCancelled();
            return Task.CompletedTask;
        };

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal(First, Assert.Single(setup.ObjectTabs).Text);
        Assert.Equal(1, setup.Pauses);
    }

    // The answer to a close covers the texts that were there when it was asked: a text that came later would be closed away unasked.
    [Fact] public async Task Nothing_is_attached_while_a_question_about_unapplied_text_is_open()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);
        await setup.Restorer.ReadAsync().WaitAsync(Guard);
        var waiting = setup.IdleTab();
        var typed = setup.IdleTab("k2");
        typed.Text = "typed";
        bool? attached = null;
        setup.App.Dialogs.WhileAsking = () =>
        {
            setup.Restorer.AttachToSession();
            attached = waiting.IsModified;
        };

        Assert.False(await setup.App.Apply.LeaveAsync(typed));

        Assert.False(attached);
        Assert.Equal(1, await setup.StartAsync());
        Assert.Equal(First, waiting.Text);
    }

    // The other half: the question belongs to a table tab, and the object tabs decide nothing.
    [Fact] public async Task Nothing_is_attached_while_a_table_tab_asks_before_it_closes()
    {
        const string file = @"db\x_tables\a.tsv";
        using var setup = new Setup(await ObjectApplySetup.CreateAsync((file, "x_tables", [["k2", "Project label"]])));
        setup.Backup(First);
        await setup.Restorer.ReadAsync().WaitAsync(Guard);
        await setup.App.Main.Main.OpenProjectFileAsync(setup.App.Project.Id, file);
        var grid = Assert.IsType<EditableRowsTabViewModel>(setup.App.Tabs.SelectedTab);
        grid.Rows[0][1] = "Edited in the grid";
        var waiting = setup.IdleTab();
        (bool Objects, bool Documents, bool Attached)? during = null;
        setup.App.Main.EditDialogs!.WhileAsking = () =>
        {
            setup.Restorer.AttachToSession();
            during = (setup.App.Apply.IsDeciding, setup.App.Main.Documents!.IsClosing, waiting.IsModified);
        };

        setup.App.Tabs.Close(grid);                                                   // the default answer is Cancel

        Assert.Equal((false, true, false), during);
        Assert.Contains(grid, setup.App.Tabs.Tabs);
        Assert.Equal(1, await setup.StartAsync());
        Assert.Equal(First, waiting.Text);
    }

    [Fact] public async Task Nothing_is_attached_before_the_read_or_after_the_end()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(First);
        var tab = setup.IdleTab();

        setup.Restorer.AttachToSession();
        Assert.False(tab.IsModified);
        await setup.Restorer.ReadAsync().WaitAsync(Guard);
        setup.Restorer.Dispose();
        setup.Restorer.AttachToSession();

        Assert.False(tab.IsModified);
        Assert.Equal(0, await setup.StartAsync());
        Assert.True(File.Exists(backup));
        Assert.Single(RecoveryFolder.ClaimOrphans(setup.Root)).Dispose();             // the lock is released
    }

    // ---- the questions after the build ------------------------------------------------------------------------------------------

    /// <summary>A wait that lasts until the test ends it; what waits then goes on inside <see cref="Release"/>.</summary>
    private sealed class HeldPause
    {
        private List<TaskCompletionSource> _held = [];

        // One source for each wait: two waits on one task would go on at the same time, the second on a pool thread. In the app both go on one
        // after the other, on the UI thread.
        public Task Wait()
        {
            var wait = new TaskCompletionSource();
            _held.Add(wait);
            return wait.Task;
        }

        public void Release()
        {
            var held = _held;
            _held = [];
            held.ForEach(wait => wait.SetResult());
        }
    }

    private static (Guid?, string?) OtherProject(string name = "Old mod") => (Guid.NewGuid(), name);

    private static async Task<string> BaselineOfK1Async()
    {
        using var setup = await CreateAsync();
        return (await ObjectApplySetup.ShowK1Async(setup.App)).BaselineText;
    }

    // The session has built its selected tab, and the question of that tab waits for the release of the pause.
    private static async Task<(ObjectTabViewModel Tab, HeldPause Pause)> StartWithWaitingQuestionAsync(Setup setup, params SessionObjectTab[] tabs)
    {
        var pause = new HeldPause();
        setup.Pause = pause.Wait;
        setup.NewSession(0, tabs.Length == 0 ? [Tab("k1")] : tabs);
        await setup.StartAsync();
        Assert.Empty(setup.Dialogs.Asks);
        Assert.Empty(setup.Dialogs.ProjectAsks);
        Assert.Equal(1, setup.Pauses);
        Assert.Equal(ObjectTabState.Ready, setup.ObjectTabs[0].State);
        Assert.NotNull(setup.ObjectTabs[0].RestoredBase);
        return (setup.ObjectTabs[0], pause);
    }

    private static void AssertNothingAsked(Setup setup)
    {
        Assert.Empty(setup.Dialogs.Asks);
        Assert.Empty(setup.Dialogs.ProjectAsks);
        Assert.Empty(setup.App.Game.Log.Errors);
    }

    private static void AssertAccepted(Setup setup, ObjectTabViewModel tab)
    {
        Assert.Null(tab.RestoredBase);
        Assert.Equal((First, true, true), (tab.Text, tab.HasUnappliedText, tab.HasRestoredText));
        Assert.Null(tab.ApplyDisabledReason);
        Assert.Empty(setup.App.Game.Log.Errors);
    }

    private static void AssertStillOpen(Setup setup, ObjectTabViewModel tab)
    {
        Assert.NotNull(tab.RestoredBase);
        Assert.Equal((First, true), (tab.Text, tab.HasUnappliedText));
        Assert.Equal(setup.App.Texts.RecoveryQuestionOpen, tab.ApplyDisabledReason);
    }

    [Fact] public async Task The_same_base_and_project_ask_nothing()
    {
        var baseline = await BaselineOfK1Async();
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: baseline);

        await setup.StartAsync();

        AssertNothingAsked(setup);
        AssertAccepted(setup, Assert.Single(setup.ObjectTabs));
    }

    [Fact] public async Task An_unknown_base_asks_nothing()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: string.Empty);

        await setup.StartAsync();

        AssertNothingAsked(setup);
        AssertAccepted(setup, Assert.Single(setup.ObjectTabs));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_text_equal_to_the_new_base_is_dropped_silently(bool alreadyBuilt)
    {
        var baseline = await BaselineOfK1Async();
        using var setup = await CreateAsync();
        setup.Backup(baseline, baseText: OldBase, project: OtherProject());
        if (alreadyBuilt)
        {
            await ObjectApplySetup.ShowK1Async(setup.App);
        }

        await setup.StartAsync();

        AssertNothingAsked(setup);
        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Null(tab.RestoredBase);
        Assert.Equal((false, false), (tab.IsModified, tab.HasRestoredText));
        await setup.RoundAsync();
        Assert.Empty(setup.Files());
    }

    [Theory]
    [InlineData(RecoveryAnswer.Use, false)]
    [InlineData(RecoveryAnswer.Drop, false)]
    [InlineData(RecoveryAnswer.Later, false)]
    [InlineData(RecoveryAnswer.Use, true)]
    [InlineData(RecoveryAnswer.Drop, true)]
    [InlineData(RecoveryAnswer.Later, true)]
    public async Task A_changed_object_asks_after_the_build(RecoveryAnswer answer, bool alreadyBuilt)
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        if (alreadyBuilt)
        {
            await ObjectApplySetup.ShowK1Async(setup.App);
        }

        setup.Dialogs.Answers.Enqueue(answer);
        setup.Dialogs.WhileAsking = () => AssertStillOpen(setup, Assert.Single(setup.ObjectTabs));

        Assert.Equal(1, await setup.StartAsync());

        Assert.Equal((RecoveryQuestion.ObjectChanged, "x_tables: k1", Noon), Assert.Single(setup.Dialogs.Asks));
        Assert.Empty(setup.Dialogs.ProjectAsks);
        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Equal(1, setup.App.Builds("k1"));
        switch (answer)
        {
            case RecoveryAnswer.Use:
                AssertAccepted(setup, tab);
                await setup.RoundAsync();
                Assert.DoesNotContain("Before the crash", File.ReadAllText(Assert.Single(setup.Files())), StringComparison.Ordinal);
                break;
            case RecoveryAnswer.Drop:
                Assert.Empty(setup.Files());                                          // at once, not with the next round
                Assert.Equal((tab.BaselineText, false, false), (tab.Text, tab.IsModified, tab.HasRestoredText));
                Assert.Null(tab.RestoredBase);
                await setup.RoundAsync();
                Assert.Empty(setup.Files());
                break;
            default:
                AssertStillOpen(setup, tab);
                await setup.RoundAsync();
                var backup = File.ReadAllText(Assert.Single(setup.Files()));
                Assert.Contains("Before the crash", backup, StringComparison.Ordinal);
                Assert.Contains("Old name", backup, StringComparison.Ordinal);
                Assert.Contains("Typed first", backup, StringComparison.Ordinal);
                break;
        }
    }

    [Fact] public async Task Another_active_project_asks_with_both_names()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, Tab("k1"), project: OtherProject("Old\nmod"));

        await setup.StartAsync();

        Assert.Equal(("x_tables: k1", Noon, "Old\\u000Amod", "Flo"), Assert.Single(setup.Dialogs.ProjectAsks));
        AssertStillOpen(setup, Assert.Single(setup.ObjectTabs));
    }

    [Fact] public async Task No_active_project_asks_too()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);
        Assert.True(setup.App.Main.Projects.Remove(setup.App.Project.Id).Ok);
        Assert.Null(setup.App.Main.Projects.Active);

        await setup.StartAsync();

        Assert.Equal(("x_tables: k1", Noon, "Old name", null), Assert.Single(setup.Dialogs.ProjectAsks));
        Assert.NotNull(Assert.Single(setup.ObjectTabs).RestoredBase);
    }

    // The project is the active one, it only cannot be used right now.
    [Fact] public async Task An_unusable_active_project_is_still_the_same_one()
    {
        using var setup = await CreateAsync();
        setup.Backup(First);
        Directory.Delete(setup.App.Project.Folder, recursive: true);
        setup.App.Main.Projects.Reload();
        Assert.False(setup.App.Main.Projects.Active!.IsUsable);

        await setup.StartAsync();

        AssertNothingAsked(setup);
        Assert.Null(Assert.Single(setup.ObjectTabs).RestoredBase);
    }

    [Fact] public async Task No_project_at_the_backup_asks_nothing()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, project: (null, null));

        await setup.StartAsync();

        AssertNothingAsked(setup);
        AssertAccepted(setup, Assert.Single(setup.ObjectTabs));
    }

    // An id without a name reads without an error.
    [Fact] public async Task A_project_without_a_name_in_the_backup_is_asked_about()
    {
        using var setup = await CreateAsync();
        var id = Guid.NewGuid();
        setup.Backup(First, project: (id, null));

        await setup.StartAsync();

        Assert.Equal(id.ToString(), Assert.Single(setup.Dialogs.ProjectAsks).SavedProject);
    }

    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    public async Task Project_and_base_changed_ask_once(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase, project: OtherProject());
        setup.Dialogs.Answers.Enqueue(answer);

        await setup.StartAsync();

        Assert.Single(setup.Dialogs.ProjectAsks);
        Assert.Empty(setup.Dialogs.Asks);
        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Null(tab.RestoredBase);
        Assert.Equal(answer == RecoveryAnswer.Use ? First : tab.BaselineText, tab.Text);
    }

    [Fact] public async Task A_second_crash_after_later_asks_again()
    {
        using var first = await CreateAsync();
        first.Backup(First, baseText: OldBase, project: OtherProject());
        await first.StartAsync();
        await first.RoundAsync();                                                     // the backup of the restored tab replaces the old one
        await first.RoundAsync();                                                     // and the build that went well leaves no mark
        first.Crash();
        Assert.Single(first.Files());

        using var second = new Setup(await ObjectApplySetup.CreateAsync(), first.Root);
        await second.StartAsync();

        Assert.Empty(second.Dialogs.Asks);
        foreach (var setup in new[] { first, second })
        {
            var (name, _, saved, active) = Assert.Single(setup.Dialogs.ProjectAsks);
            Assert.Equal(("x_tables: k1", "Old mod", "Flo"), (name, saved, active));
            Assert.Equal(OldBase, Assert.Single(setup.ObjectTabs).RestoredBase!.BaselineText);
        }
    }

    [Fact] public async Task Refresh_brings_the_question_back()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        await setup.StartAsync();
        var tab = Assert.Single(setup.ObjectTabs);

        setup.App.Runner.CancelNext = true;
        tab.RefreshCommand.Execute(null);
        Assert.Equal((ObjectTabState.Cancelled, First), (tab.State, tab.Text));
        Assert.Single(setup.Dialogs.Asks);                                            // a cancelled build has nothing to compare with

        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);
        tab.RefreshCommand.Execute(null);
        Assert.Equal(2, setup.Dialogs.Asks.Count);
        AssertAccepted(setup, tab);

        tab.RefreshCommand.Execute(null);
        Assert.Equal(2, setup.Dialogs.Asks.Count);
    }

    [Fact] public async Task The_question_waits_for_the_session_and_the_runner()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        var (tab, pause) = await StartWithWaitingQuestionAsync(setup);                // the session builds before it has settled
        setup.App.Runner.IsRunning = true;

        pause.Release();
        Assert.Empty(setup.Dialogs.Asks);
        Assert.Equal(2, setup.Pauses);
        setup.App.Runner.IsRunning = false;
        pause.Release();

        Assert.Single(setup.Dialogs.Asks);
        AssertStillOpen(setup, tab);
        Assert.Empty(setup.App.Game.Log.Errors);
    }

    [Fact] public async Task The_old_project_active_again_asks_nothing()
    {
        using var setup = await CreateAsync();
        var old = setup.App.Game.NewProject(setup.App.Main.Projects, "Old");
        setup.Backup(First, project: (old.Id, "Old"));
        var (tab, pause) = await StartWithWaitingQuestionAsync(setup);

        Assert.True(setup.App.Main.Projects.SetActive(old.Id).Ok);
        pause.Release();

        AssertNothingAsked(setup);
        Assert.Null(tab.RestoredBase);
        Assert.Equal(First, tab.Text);
        await setup.App.Objects.CheckStaleAsync().WaitAsync(Guard);
    }

    // A build that ends while the question of its tab waits: the one question is about what is there when it is asked.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_build_while_the_question_waits_asks_once(bool cancelledFirst)
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        var (tab, pause) = await StartWithWaitingQuestionAsync(setup);

        setup.App.Runner.CancelNext = cancelledFirst;
        tab.RefreshCommand.Execute(null);
        if (cancelledFirst)
        {
            Assert.Equal(ObjectTabState.Cancelled, tab.State);
            tab.RefreshCommand.Execute(null);
        }

        Assert.Equal(1, setup.Pauses);                                                // still the one that waits
        pause.Release();

        Assert.Single(setup.Dialogs.Asks);
        AssertStillOpen(setup, tab);
    }

    // The gate opens on a cancelled tab: nothing to ask, and the next build is not taken for one that somebody waits for.
    [Fact] public async Task A_question_whose_tab_is_not_built_any_more_comes_with_the_next_build()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        var (tab, pause) = await StartWithWaitingQuestionAsync(setup);
        setup.App.Runner.CancelNext = true;
        tab.RefreshCommand.Execute(null);

        pause.Release();
        Assert.Empty(setup.Dialogs.Asks);
        tab.RefreshCommand.Execute(null);

        Assert.Single(setup.Dialogs.Asks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_one_question_is_open_at_a_time(bool secondEndsWhileAsking)
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        setup.Backup("x k2\n  label = Other", Tab("k2"), minute: 1, baseText: OldBase);
        var (_, pause) = await StartWithWaitingQuestionAsync(setup, Tab("k1"), Tab("k2"));
        var open = 0;
        void BuildTheSecond()
        {
            setup.App.Tabs.SelectedTab = setup.ObjectTabs[1];
            Assert.Equal(ObjectTabState.Ready, setup.ObjectTabs[1].State);
        }

        setup.Dialogs.WhileAsking = () =>
        {
            Assert.Equal(1, ++open);
            if (secondEndsWhileAsking && setup.Dialogs.Asks.Count == 1)
            {
                BuildTheSecond();
                pause.Release();                                                      // it looks again, and the first question is still open
                Assert.Single(setup.Dialogs.Asks);
            }

            open--;
        };
        if (!secondEndsWhileAsking)
        {
            setup.Paused = true;
            BuildTheSecond();
            Assert.Equal(2, setup.Pauses);                                            // both wait, for the same release
            setup.Paused = false;
        }

        pause.Release();
        if (secondEndsWhileAsking)
        {
            Assert.Single(setup.Dialogs.Asks);
            pause.Release();
        }

        Assert.Equal(["x_tables: k1", "x_tables: k2"], setup.Dialogs.Asks.Select(ask => ask.File));
        Assert.Empty(setup.App.Game.Log.Errors);
    }

    [Fact] public async Task A_tab_closed_before_the_question_is_not_asked_about()
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        var (tab, pause) = await StartWithWaitingQuestionAsync(setup);

        setup.App.Tabs.CloseWithoutAsking(tab);
        pause.Release();

        AssertNothingAsked(setup);
        Assert.Equal(1, setup.Pauses);
    }

    [Fact] public async Task After_the_end_nothing_is_asked_and_nothing_dropped()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(First, baseText: OldBase);
        var (tab, pause) = await StartWithWaitingQuestionAsync(setup);

        setup.Restorer.Dispose();
        pause.Release();
        tab.RefreshCommand.Execute(null);

        AssertNothingAsked(setup);
        AssertStillOpen(setup, tab);
        Assert.True(File.Exists(backup));
    }

    // With a round the tab has a backup of its own, without one there is only the adopted one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Drop_removes_the_own_and_the_adopted_backup(bool roundBetween)
    {
        using var setup = await CreateAsync();
        var adopted = setup.Backup(First, baseText: OldBase);
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Later);
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Drop);
        await setup.StartAsync();
        var tab = Assert.Single(setup.ObjectTabs);
        if (roundBetween)
        {
            await setup.RoundAsync();
            Assert.False(File.Exists(adopted));
            Assert.NotEqual(adopted, Assert.Single(setup.Files()));
        }
        else
        {
            Assert.Equal(adopted, Assert.Single(setup.Files()));
        }

        tab.RefreshCommand.Execute(null);

        Assert.Equal(2, setup.Dialogs.Asks.Count);
        Assert.Equal(tab.BaselineText, tab.Text);
        Assert.Empty(setup.Files());
        Assert.Empty(Directory.Exists(setup.Root) ? Directory.GetFiles(setup.Root, "*.restoring", SearchOption.AllDirectories) : []);
    }

    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    public async Task A_tab_closed_while_its_question_is_open_is_left_alone(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        setup.Dialogs.Answers.Enqueue(answer);
        setup.Dialogs.WhileAsking = () => setup.App.Tabs.CloseWithoutAsking(Assert.Single(setup.ObjectTabs));

        await setup.StartAsync();

        Assert.Single(setup.Dialogs.Asks);
        Assert.Empty(setup.ObjectTabs);
        Assert.Empty(setup.App.Game.Log.Errors);
    }

    // ---- answers that come too late ----

    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    public async Task An_answer_after_the_end_changes_nothing(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(First, baseText: OldBase);
        setup.Dialogs.Answers.Enqueue(answer);
        setup.Dialogs.WhileAsking = setup.Restorer.Dispose;

        await setup.StartAsync();

        Assert.Single(setup.Dialogs.Asks);
        AssertStillOpen(setup, Assert.Single(setup.ObjectTabs));
        Assert.True(File.Exists(backup));
    }

    // "Keep" was said to a text for one project; for another one it is asked again. "Discard" does not depend on the project.
    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    public async Task Another_project_during_the_question(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        var third = setup.App.Game.NewProject(setup.App.Main.Projects, "Third");
        setup.Backup(First, project: OtherProject());
        setup.Dialogs.Answers.Enqueue(answer);
        setup.Dialogs.WhileAsking = () => setup.App.Main.Projects.SetActive(third.Id);

        await setup.StartAsync();

        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Equal(answer == RecoveryAnswer.Use ? ["Flo", "Third"] : ["Flo"], setup.Dialogs.ProjectAsks.Select(ask => ask.ActiveProject));
        Assert.Equal(answer == RecoveryAnswer.Use, tab.RestoredBase is not null);
        Assert.Equal(answer == RecoveryAnswer.Use ? First : tab.BaselineText, tab.Text);
        await setup.App.Objects.CheckStaleAsync().WaitAsync(Guard);
    }

    // The restored text went while the question was open, and another one came: the answer does not belong to it.
    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    [InlineData(RecoveryAnswer.Later)]
    public async Task Another_text_during_the_question_is_asked_about_itself(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        setup.Dialogs.Answers.Enqueue(answer);
        var later = Noon.AddHours(1);
        setup.Dialogs.WhileAsking = () =>
        {
            if (setup.Dialogs.Asks.Count == 1)
            {
                var tab = Assert.Single(setup.ObjectTabs);
                tab.DiscardText();
                tab.RestoreText(Second, new RestoredBase(OldBase, null, null, later));
            }
        };

        await setup.StartAsync();

        Assert.Equal([Noon, later], setup.Dialogs.Asks.Select(ask => ask.SavedAt));
        var shown = Assert.Single(setup.ObjectTabs);
        Assert.Equal((Second, later), (shown.Text, shown.RestoredBase!.SavedAt));
    }

    [Theory]
    [InlineData(RecoveryAnswer.Use)]
    [InlineData(RecoveryAnswer.Drop)]
    public async Task An_answer_for_a_tab_that_builds_waits_for_that_build(RecoveryAnswer answer)
    {
        using var setup = await CreateAsync();
        setup.Backup(First, baseText: OldBase);
        setup.Dialogs.Answers.Enqueue(answer);
        setup.Dialogs.WhileAsking = () =>
        {
            setup.Dialogs.WhileAsking = null;
            Assert.Single(setup.ObjectTabs).BeginBuild();
        };

        await setup.StartAsync();

        var tab = Assert.Single(setup.ObjectTabs);
        Assert.Equal((ObjectTabState.Building, First), (tab.State, tab.Text));
        Assert.NotNull(tab.RestoredBase);
        tab.ApplyCancelled();
        Assert.Single(setup.Dialogs.Asks);
        tab.RefreshCommand.Execute(null);
        Assert.Equal(2, setup.Dialogs.Asks.Count);
        AssertStillOpen(setup, tab);
    }

    [Fact] public async Task A_question_that_fails_leaves_everything_as_it_is()
    {
        using var setup = await CreateAsync();
        var backup = setup.Backup(First, baseText: OldBase);
        setup.Dialogs.WhileAsking = () => throw new InvalidOperationException("no window");

        Assert.Equal(1, await setup.StartAsync());

        var tab = Assert.Single(setup.ObjectTabs);
        AssertStillOpen(setup, tab);
        Assert.True(File.Exists(backup));
        Assert.Single(setup.App.Game.Log.Errors);
        Assert.IsType<InvalidOperationException>(Assert.Single(setup.App.Game.Log.Exceptions));

        setup.Dialogs.WhileAsking = null;
        setup.Dialogs.Answers.Enqueue(RecoveryAnswer.Use);
        tab.RefreshCommand.Execute(null);
        Assert.Null(tab.RestoredBase);
    }

    // ---- the gate ---------------------------------------------------------------------------------------------------------------

    [Fact] public async Task An_open_question_closes_the_gate_for_everybody_else()
    {
        var pauses = 0;
        var gate = new RecoveryGate(() => true, () =>
        {
            pauses++;
            return Task.CompletedTask;
        });
        bool? readyInside = null;

        var answer = await gate.AskAsync(() => true, () =>
        {
            readyInside = gate.IsReady;
            return 7;
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.AskAsync<int>(() => true, () => throw new InvalidOperationException()));

        Assert.Equal((7, false, true, 0), (answer, readyInside, gate.IsReady, pauses));
    }

    [Fact] public async Task A_question_that_is_not_wanted_any_more_or_comes_after_the_end_is_not_asked()
    {
        var ready = false;
        var wanted = true;
        var gate = new RecoveryGate(() => ready, () =>
        {
            ready = true;
            wanted = false;
            return Task.CompletedTask;
        });

        Assert.Null(await gate.AskAsync<int>(() => wanted, () => throw new InvalidOperationException()));
        gate.Close();

        Assert.Null(await gate.AskAsync<int>(() => true, () => throw new InvalidOperationException()));
        Assert.False(gate.IsReady);
        Assert.False(await gate.WaitAsync());
    }
}
