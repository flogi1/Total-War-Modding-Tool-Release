using TotalWarModTool.Objects;
using TotalWarModTool.Session;

namespace TotalWarModTool.App.Tests;

// The backup of the unapplied text of object tabs, over the game and project of the apply tests.
public partial class RecoveryControllerTests
{
    private const string Label = "  label = First";
    private const string OldBase = "x k1\n  label = Before the crash";
    private const string OldText = "x k1\n  label = Typed before the crash";

    private sealed record ObjectSetup(ObjectApplySetup.Setup App, ObjectTabViewModel Tab, string Root) : IDisposable
    {
        private readonly List<IDisposable> _owned = [];

        public void Dispose()
        {
            foreach (var owned in _owned)
            {
                owned.Dispose();
            }

            App.Dispose();
        }

        public T Own<T>(T owned) where T : IDisposable
        {
            _owned.Add(owned);
            return owned;
        }

        public RecoveryController NewController(RecoveryWriter? writer = null) => new(App.Main.Documents!, App.Objects, App.Main.Projects,
            Own(writer ?? new RecoveryWriter(Root)), Game, () => false, TimeProvider.System, App.Game.Log);

        public string[] Files() => BackupFiles(Root);

        public string[] Marks() => Directory.Exists(Root) ? Directory.GetFiles(Root, "*.restoring", SearchOption.AllDirectories) : [];

        public IReadOnlyList<RecoveryEntry> Backups() => ReadBackups(Root, App.Game.Root.File("read-" + Guid.NewGuid().ToString("N")));

        public RecoveryObjectState Backup() => Assert.Single(Backups()).Object!;

        /// <summary>Runs the action once, at the start of the next build of k1 (the tab is building then).</summary>
        public void DuringTheNextBuild(Action action)
        {
            var done = false;
            App.Runner.BeforeRun = title =>
            {
                if (!done && title == App.Texts.ObjectsBuilding("k1"))
                {
                    done = true;
                    action();
                }
            };
        }

        /// <summary>A tab that was never built, with a restored text, in the list but not selected.</summary>
        public ObjectTabViewModel WaitingTab(string text = OldText, RestoredBase? source = null)
        {
            var tab = App.Objects.CreateTab([new ObjectRef("x_tables", ["k1"], null)], 0);
            tab.RestoreText(text, source ?? new RestoredBase(OldBase, Guid.NewGuid(), "Old mod", DateTimeOffset.UtcNow));
            App.Tabs.AddTab(tab, select: false);
            return tab;
        }

        /// <summary>A backup of an object tab left by an earlier instance, claimed the way the restorer does.</summary>
        public (RecoveryFolder Folder, Guid Id) Orphan()
        {
            var id = Guid.NewGuid();
            var old = RecoveryFolder.Create(Root);
            old.Write(new RecoveryEntry(id, Game, DateTimeOffset.UtcNow, null, new RecoveryObjectState(
                new SessionObjectTab([new SessionObjectRef("x_tables", ["k1"], null)], 0), OldText, OldBase, null, null)));
            old.Dispose();
            var claimed = Own(Assert.Single(RecoveryFolder.ClaimOrphans(Root)));
            return (claimed, id);
        }

        /// <summary>A second project, made the active one.</summary>
        public ProjectState OtherProject()
        {
            var other = App.Game.NewProject(App.Main.Projects, "Other");
            Assert.True(App.Main.Projects.SetActive(other.Id).Ok);
            return other;
        }
    }

    private static async Task<ObjectSetup> CreateObjectsAsync()
    {
        var app = await ObjectApplySetup.CreateAsync();
        var tab = await ObjectApplySetup.ShowK1Async(app);
        return new ObjectSetup(app, tab, app.Game.Root.File("recovery"));
    }

    private static void Type(ObjectTabViewModel tab, string label = "Changed") => ObjectApplySetup.Edit(tab, Label, "  label = " + label);

    // ---- objects: writing ------------------------------------------------------------------------------------------------------

    [Fact] public async Task An_unapplied_text_is_written_with_its_base_and_project()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);

        await Round(controller);

        var entry = Assert.Single(setup.Backups());
        Assert.Equal(Game, entry.GameId);
        Assert.Null(entry.File);
        var state = entry.Object!;
        Assert.Equal(setup.Tab.Text, state.Text);
        Assert.Equal(setup.Tab.BaselineText, state.BaselineText);
        Assert.Equal(setup.App.Project.Id, state.ProjectId);
        Assert.Equal(setup.App.Project.DisplayName, state.ProjectName);
        Assert.Equal(0, state.Tab.Position);
        var shown = Assert.Single(state.Tab.History);
        Assert.Equal("x_tables", shown.Table);
        Assert.Equal(["k1"], shown.KeyValues);
    }

    [Fact] public async Task Without_an_active_project_none_is_written()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Assert.True(setup.App.Main.Projects.Remove(setup.App.Project.Id).Ok);
        Type(setup.Tab);

        await Round(controller);

        var state = setup.Backup();
        Assert.Equal(setup.Tab.Text, state.Text);
        Assert.Null(state.ProjectId);
        Assert.Null(state.ProjectName);
    }

    [Fact] public async Task An_unchanged_text_is_not_written_again()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        var file = Assert.Single(setup.Files());
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, old);

        await Round(controller);

        Assert.Equal(old, File.GetLastWriteTimeUtc(file));
    }

    [Fact] public async Task Another_active_project_is_written_again()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        var other = setup.OtherProject();

        await Round(controller);

        var state = setup.Backup();
        Assert.Equal(other.Id, state.ProjectId);
        Assert.Equal(other.DisplayName, state.ProjectName);
    }

    [Fact] public async Task An_active_project_that_cannot_be_used_for_the_moment_is_still_named()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        Directory.Delete(setup.App.Project.Folder, recursive: true);               // a drive that is not there right now
        setup.App.Main.Projects.Reload();
        Assert.False(setup.App.Main.Projects.Active!.IsUsable);

        await Round(controller);

        var state = setup.Backup();
        Assert.Equal(setup.App.Project.Id, state.ProjectId);                        // without it no question at the restore
        Assert.Equal(setup.App.Main.Projects.Active.DisplayName, state.ProjectName);
    }

    [Fact] public async Task An_emptied_text_leaves_the_last_backup()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        var typed = setup.Tab.Text;

        setup.Tab.Text = string.Empty;
        await Round(controller);

        Assert.Equal(typed, setup.Backup().Text);                                   // an empty text would read as a broken backup
    }

    [Fact] public async Task A_building_tab_is_skipped()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        var (folder, id) = setup.Orphan();
        controller.Adopt(setup.Tab, folder, id);                                    // the next round would write and delete
        var before = setup.Files().Select(File.ReadAllText).ToList();
        var during = new List<string>();
        var completed = false;
        setup.DuringTheNextBuild(() =>
        {
            completed = controller.RunRoundAsync().IsCompletedSuccessfully;
            during.AddRange(setup.Files().Select(File.ReadAllText));
        });

        setup.Tab.RefreshCommand.Execute(null);

        Assert.True(completed);
        Assert.Equal(2, before.Count);
        Assert.Equal(before, during);
    }

    [Fact] public async Task A_refresh_leaves_no_gap()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        var file = Assert.Single(setup.Files());
        var during = Array.Empty<string>();
        setup.DuringTheNextBuild(() => during = setup.Files());

        setup.Tab.RefreshCommand.Execute(null);

        Assert.Equal([file], during);
        Assert.Equal([file], setup.Files());
        await Round(controller);
        Assert.Equal(setup.Tab.Text, setup.Backup().Text);
    }

    // ---- objects: deleting -----------------------------------------------------------------------------------------------------

    // The tab with an own backup and an adopted one.
    private static async Task<RecoveryController> WithBothBackupsAsync(ObjectSetup setup)
    {
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        var (folder, id) = setup.Orphan();
        controller.Adopt(setup.Tab, folder, id);
        Assert.Equal(2, setup.Files().Length);
        return controller;
    }

    [Fact] public async Task Applying_deletes_at_once()
    {
        using var setup = await CreateObjectsAsync();
        await WithBothBackupsAsync(setup);
        string[]? atTheRebuild = null;
        setup.DuringTheNextBuild(() => atTheRebuild = setup.Files());

        await ObjectApplySetup.ApplyAsync(setup.Tab);

        Assert.NotNull(atTheRebuild);
        Assert.Empty(atTheRebuild);
    }

    [Fact] public async Task Discarding_deletes_at_once()
    {
        using var setup = await CreateObjectsAsync();
        await WithBothBackupsAsync(setup);

        setup.Tab.DiscardText();

        Assert.Empty(setup.Files());
    }

    [Fact] public async Task Closing_deletes_at_once()
    {
        using var setup = await CreateObjectsAsync();
        await WithBothBackupsAsync(setup);

        setup.App.Tabs.CloseWithoutAsking(setup.Tab);

        Assert.Empty(setup.Files());
    }

    [Fact] public async Task Discarding_during_the_write_leaves_nothing()
    {
        using var setup = await CreateObjectsAsync();
        using var gate = new Gate();
        var controller = setup.NewController(new RecoveryWriter(setup.Root, gate.Block, null));
        Type(setup.Tab);
        var round = controller.RunRoundAsync();
        Assert.True(gate.Entered.Wait(Guard));

        setup.Tab.DiscardText();
        gate.Release.Set();
        await round.WaitAsync(Guard);

        Assert.Empty(setup.Files());
        Assert.True(controller.IsWorking);
    }

    [Fact] public async Task Typing_back_to_the_base_deletes_only_in_the_next_round()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        var typed = setup.Tab.Text;

        setup.Tab.Text = setup.Tab.BaselineText;
        Assert.Single(setup.Files());
        await Round(controller);

        Assert.Empty(setup.Files());
        setup.Tab.Text = typed;
        await Round(controller);
        Assert.Equal(typed, setup.Backup().Text);
    }

    // ---- objects: where a restored text comes from -------------------------------------------------------------------------------

    [Fact] public async Task A_waiting_text_keeps_the_old_base_and_project()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        var source = new RestoredBase(OldBase, Guid.NewGuid(), "Old mod", DateTimeOffset.UtcNow);
        var waiting = setup.WaitingTab(source: source);
        setup.App.Runner.CancelNext = true;
        await setup.App.Objects.BuildAsync(waiting);
        setup.OtherProject();

        await Round(controller);

        var first = setup.Backup();
        Assert.Equal((OldText, OldBase, source.ProjectId, source.ProjectName), (first.Text, first.BaselineText, first.ProjectId, first.ProjectName));

        // Restored a second time from what was just written, and written again.
        setup.App.Tabs.CloseWithoutAsking(waiting);
        setup.WaitingTab(first.Text, new RestoredBase(first.BaselineText, first.ProjectId, first.ProjectName, DateTimeOffset.UtcNow));
        await Round(controller);

        var second = setup.Backup();
        Assert.Equal((OldText, OldBase, source.ProjectId, source.ProjectName), (second.Text, second.BaselineText, second.ProjectId, second.ProjectName));
    }

    [Fact] public async Task An_open_question_keeps_the_old_base_and_project()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        var source = new RestoredBase(OldBase, Guid.NewGuid(), "Old mod", DateTimeOffset.UtcNow);

        setup.Tab.RestoreText(OldText, source);
        await Round(controller);

        var state = setup.Backup();
        Assert.Equal((OldText, OldBase, source.ProjectId, source.ProjectName), (state.Text, state.BaselineText, state.ProjectId, state.ProjectName));
    }

    [Fact] public async Task An_accepted_text_is_written_with_the_new_ones()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        setup.Tab.RestoreText(OldText, new RestoredBase(OldBase, Guid.NewGuid(), "Old mod", DateTimeOffset.UtcNow));
        await Round(controller);

        setup.Tab.AcceptRestoredText();
        await Round(controller);

        var state = setup.Backup();
        Assert.Equal((OldText, setup.Tab.BaselineText, (Guid?)setup.App.Project.Id), (state.Text, state.BaselineText, state.ProjectId));
    }

    [Fact] public async Task An_applied_text_whose_rebuild_was_cancelled_is_backed_up_again()
    {
        using var setup = await CreateObjectsAsync();
        var controller = await WithBothBackupsAsync(setup);
        setup.DuringTheNextBuild(() => setup.App.Runner.CancelNext = true);

        await ObjectApplySetup.ApplyAsync(setup.Tab);

        Assert.Equal(ObjectTabState.Cancelled, setup.Tab.State);
        Assert.True(setup.Tab.HasUnappliedText);
        Assert.Empty(setup.Files());
        await Round(controller);
        Assert.Equal(setup.Tab.Text, setup.Backup().Text);
    }

    // ---- objects: the mark -------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_mark_is_there_from_the_start_of_the_build_to_the_next_round(bool cancelled)
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        var waiting = setup.WaitingTab();
        await Round(controller);
        Assert.Empty(setup.Marks());
        var during = 0;
        setup.DuringTheNextBuild(() => during = setup.Marks().Length);
        setup.App.Runner.CancelNext = cancelled;

        await setup.App.Objects.BuildAsync(waiting);

        Assert.Equal(1, during);
        Assert.Single(setup.Marks());
        await Round(controller);
        Assert.Empty(setup.Marks());
        Assert.Single(setup.Files());
    }

    [Fact] public async Task The_mark_moves_to_the_own_backup()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        var waiting = setup.WaitingTab();
        var (folder, id) = setup.Orphan();
        controller.Adopt(waiting, folder, id);
        await Round(controller);
        var own = Assert.Single(setup.Files());

        await setup.App.Objects.BuildAsync(waiting);

        Assert.Equal(Path.ChangeExtension(own, ".restoring"), Assert.Single(setup.Marks()));
    }

    [Fact] public async Task A_build_that_starts_while_the_own_backup_is_written_marks_it_too()
    {
        using var setup = await CreateObjectsAsync();
        using var gate = new Gate();
        var controller = setup.NewController(new RecoveryWriter(setup.Root, gate.Block, null));
        var waiting = setup.WaitingTab();
        var (folder, id) = setup.Orphan();
        controller.Adopt(waiting, folder, id);
        var round = controller.RunRoundAsync();
        Assert.True(gate.Entered.Wait(Guard));

        await setup.App.Objects.BuildAsync(waiting);
        Assert.True(folder.IsMarked(id));
        gate.Release.Set();
        await round.WaitAsync(Guard);

        var own = Assert.Single(setup.Files());                                      // the adopted one went with its mark
        Assert.Equal(Path.ChangeExtension(own, ".restoring"), Assert.Single(setup.Marks()));
    }

    [Fact] public async Task The_adopted_one_is_marked_and_unmarked_while_the_own_one_cannot_be_written()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController(new RecoveryWriter(setup.Root, () => throw new IOException("disk full"), null));
        var waiting = setup.WaitingTab();
        var (folder, id) = setup.Orphan();
        controller.Adopt(waiting, folder, id);

        await setup.App.Objects.BuildAsync(waiting);
        Assert.True(folder.IsMarked(id));
        await Round(controller);

        Assert.False(folder.IsMarked(id));
        Assert.Equal(id, Assert.Single(setup.Backups()).Id);
    }

    [Fact] public async Task A_mark_that_cannot_be_set_does_not_stop_the_build()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        var waiting = setup.WaitingTab();
        var (folder, id) = setup.Orphan();
        controller.Adopt(waiting, folder, id);
        folder.Dispose();                                                            // marking a released folder throws
        var logged = setup.App.Game.Log.Errors.Count;

        await setup.App.Objects.BuildAsync(waiting);

        Assert.Equal(ObjectTabState.Ready, waiting.State);
        Assert.Equal(logged + 1, setup.App.Game.Log.Errors.Count);
        Assert.True(controller.IsWorking);
    }

    [Fact] public async Task A_rebuild_with_a_result_sets_no_mark()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Type(setup.Tab);
        await Round(controller);
        var during = -1;
        setup.DuringTheNextBuild(() => during = setup.Marks().Length);

        setup.Tab.RefreshCommand.Execute(null);

        Assert.Equal(0, during);
        Assert.Empty(setup.Marks());
    }

    // ---- objects: the end and failures -------------------------------------------------------------------------------------------

    [Fact] public async Task The_end_removes_the_backups_of_object_tabs()
    {
        using var setup = await CreateObjectsAsync();
        var controller = await WithBothBackupsAsync(setup);

        controller.End();

        Assert.Empty(setup.Files());
        Assert.False(controller.IsWorking);
    }

    [Fact] public async Task A_failed_round_is_not_working_until_one_succeeds()
    {
        using var setup = await CreateObjectsAsync();
        var controller = setup.NewController();
        Assert.True(controller.IsWorking);
        Type(setup.Tab);
        File.WriteAllText(setup.Root, "in the way");

        await Round(controller);
        Assert.False(controller.IsWorking);
        File.Delete(setup.Root);
        await Round(controller);

        Assert.True(controller.IsWorking);
        Assert.Single(setup.Files());
    }

    // ---- objects: what counts as working ------------------------------------------------------------------------------------------

    private sealed class Disk
    {
        public bool Full { get; set; }

        public RecoveryController Controller(ObjectSetup setup) => setup.NewController(new RecoveryWriter(setup.Root, () =>
        {
            if (Full)
            {
                throw new IOException("disk full");
            }
        }, null));
    }

    [Fact] public async Task A_round_that_skips_a_failed_tab_that_builds_is_not_working()
    {
        using var setup = await CreateObjectsAsync();
        var disk = new Disk { Full = true };
        var controller = disk.Controller(setup);
        Type(setup.Tab);
        await Round(controller);
        disk.Full = false;
        var during = true;
        setup.DuringTheNextBuild(() =>
        {
            Assert.True(controller.RunRoundAsync().IsCompletedSuccessfully);
            during = controller.IsWorking;
        });

        setup.Tab.RefreshCommand.Execute(null);
        Assert.False(during);
        await Round(controller);

        Assert.True(controller.IsWorking);
        Assert.Single(setup.Files());
    }

    [Fact] public async Task A_round_that_skips_a_failed_tab_with_an_emptied_text_is_not_working()
    {
        using var setup = await CreateObjectsAsync();
        var disk = new Disk { Full = true };
        var controller = disk.Controller(setup);
        Type(setup.Tab);
        await Round(controller);
        disk.Full = false;

        setup.Tab.Text = string.Empty;
        await Round(controller);

        Assert.False(controller.IsWorking);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_tab_that_is_given_up_counts_no_more(bool closed)
    {
        using var setup = await CreateObjectsAsync();
        var disk = new Disk { Full = true };
        var controller = disk.Controller(setup);
        Type(setup.Tab);
        await Round(controller);
        Assert.False(controller.IsWorking);

        if (closed)
        {
            setup.App.Tabs.CloseWithoutAsking(setup.Tab);
        }
        else
        {
            setup.Tab.DiscardText();
        }

        Assert.True(controller.IsWorking);                                           // at once, without a round
    }

    [Fact] public async Task A_failed_tab_that_is_back_at_the_base_counts_no_more_after_a_round()
    {
        using var setup = await CreateObjectsAsync();
        var disk = new Disk { Full = true };
        var controller = disk.Controller(setup);
        Type(setup.Tab);
        await Round(controller);

        setup.Tab.Text = setup.Tab.BaselineText;
        await Round(controller);

        Assert.True(controller.IsWorking);
    }

    [Fact] public async Task A_failed_tab_that_is_back_at_the_written_text_counts_no_more()
    {
        using var setup = await CreateObjectsAsync();
        var disk = new Disk();
        var controller = disk.Controller(setup);
        Type(setup.Tab);
        await Round(controller);
        var written = setup.Tab.Text;
        disk.Full = true;
        setup.Tab.Text = written + " ";
        await Round(controller);
        Assert.False(controller.IsWorking);

        setup.Tab.Text = written;
        await Round(controller);

        Assert.True(controller.IsWorking);
    }

    [Fact] public async Task A_round_that_failed_as_a_whole_counts_until_one_goes_through()
    {
        using var setup = await CreateObjectsAsync();
        var disk = new Disk { Full = true };
        var controller = disk.Controller(setup);
        controller.Failed += (_, _) => throw new InvalidOperationException("handler");      // ends the round in its middle
        Type(setup.Tab);
        await Round(controller);
        disk.Full = false;

        setup.Tab.DiscardText();                                                    // the tab has nothing to miss any more
        Assert.False(controller.IsWorking);
        await Round(controller);

        Assert.True(controller.IsWorking);
    }

    [Fact] public async Task A_tab_given_up_while_its_write_fails_does_not_count()
    {
        using var setup = await CreateObjectsAsync();
        using var gate = new Gate();
        var controller = setup.NewController(new RecoveryWriter(setup.Root, () =>
        {
            gate.Block();
            throw new IOException("disk full");
        }, null));
        Type(setup.Tab);
        var round = controller.RunRoundAsync();
        Assert.True(gate.Entered.Wait(Guard));

        setup.Tab.DiscardText();
        gate.Release.Set();
        await round.WaitAsync(Guard);

        Assert.True(controller.IsWorking);
    }
}
