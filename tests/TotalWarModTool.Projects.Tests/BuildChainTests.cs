namespace TotalWarModTool.Projects.Tests;

public class BuildChainTests
{
    private static readonly Guid Project = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Other = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime Time = new(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);

    private static readonly FolderRead Unreadable = new(FolderReadStatus.Unreadable, "access denied");
    private static readonly FolderRead TimedOut = new(FolderReadStatus.TimedOut, "took too long");
    private static readonly NewerSource Newer = new(@"db\x\a.tsv", Time.AddMinutes(5));

    private static InstalledPack Pack(string name = "my.pack", long length = 10, DateTime? time = null) => new(name, length, time ?? Time);

    private static ChainTab Tab(string title, bool unapplied = false, bool unsaved = false, Guid? project = null)
        => new(project ?? Project, title, unapplied, unsaved);

    private static ChainFiles Files(
        FolderRead? pack = null, FolderRead? build = null, InstalledPack? built = null, NewerSource? newer = null, InstalledPack? data = null)
        => new(pack ?? FolderRead.Ok, build ?? FolderRead.Ok, built, newer, data);

    private static BuildChainInput Input(
        ChainFiles? files = null, InstalledPack? installed = null, InstalledPack? installedFrom = null, params ChainTab[] tabs)
        => new(Project, tabs, "my.pack", installed, installedFrom, files ?? Files());

    [Fact] public void Apply_and_save_follow_the_tabs_of_the_project_only()
    {
        var state = BuildChain.Compute(Input(tabs:
        [
            Tab("a.tsv", unapplied: true, unsaved: true),
            Tab("b.tsv", unsaved: true),
            Tab("c.tsv"),
            Tab("other.tsv", unapplied: true, unsaved: true, project: Other),
        ]));

        Assert.Equal(new ChainStepState(ChainStep.Apply, ChainStatus.Open, ChainReason.UnappliedTabs, ["a.tsv"], null, null), state[ChainStep.Apply], new StepComparer());
        Assert.Equal(["a.tsv", "b.tsv"], state[ChainStep.Save].Tabs);
        Assert.Equal((ChainStatus.Open, ChainReason.UnsavedTabs), (state[ChainStep.Save].Status, state[ChainStep.Save].Reason));

        var clean = BuildChain.Compute(Input(tabs: [Tab("c.tsv"), Tab("other.tsv", unapplied: true, unsaved: true, project: Other)]));
        Assert.Equal(new ChainStepState(ChainStep.Apply, ChainStatus.Done, ChainReason.None, [], null, null), clean[ChainStep.Apply], new StepComparer());
        Assert.Equal(new ChainStepState(ChainStep.Save, ChainStatus.Done, ChainReason.None, [], null, null), clean[ChainStep.Save], new StepComparer());
    }

    // ChainStepState holds a list, so record equality compares it by reference; the tests compare the content.
    private sealed class StepComparer : IEqualityComparer<ChainStepState>
    {
        public bool Equals(ChainStepState? x, ChainStepState? y) =>
            x is not null && y is not null
            && (x.Step, x.Status, x.Reason, x.File, x.Detail) == (y.Step, y.Status, y.Reason, y.File, y.Detail)
            && x.Tabs.SequenceEqual(y.Tabs);

        public int GetHashCode(ChainStepState obj) => (obj.Step, obj.Status, obj.Reason).GetHashCode();
    }

    public static TheoryData<string, bool, bool, bool, bool, ChainStatus, ChainReason> BuildCases => new()
    {
        // case, built, newer, packUnreadable, buildTimedOut, status, reason
        { "no built pack", false, false, false, false, ChainStatus.Open, ChainReason.NoBuiltPack },
        { "built and a newer source", true, true, false, false, ChainStatus.Stale, ChainReason.SourceNewer },
        { "pack folder unreadable", true, false, true, false, ChainStatus.Unknown, ChainReason.PackFolderUnreadable },
        { "build folder timed out", true, false, false, true, ChainStatus.Unknown, ChainReason.TimedOut },
        { "built and no newer source", true, false, false, false, ChainStatus.Done, ChainReason.None },
    };

    [Theory, MemberData(nameof(BuildCases))]
    public void Build_follows_the_files(string name, bool built, bool newer, bool packUnreadable, bool buildTimedOut, ChainStatus status, ChainReason reason)
    {
        var files = Files(
            pack: packUnreadable ? Unreadable : null,
            build: buildTimedOut ? TimedOut : null,
            built: built ? Pack() : null,
            newer: newer ? Newer : null);

        var step = BuildChain.Compute(Input(files))[ChainStep.Build];

        Assert.True((status, reason) == (step.Status, step.Reason), $"{name}: got {step.Status} {step.Reason}");
        Assert.Equal(newer ? @"db\x\a.tsv" : null, step.File);
        Assert.Equal(packUnreadable ? "access denied" : buildTimedOut ? "took too long" : null, step.Detail);
    }

    [Fact] public void Build_reports_an_unreadable_build_folder_and_a_timed_out_pack_folder()
    {
        var buildUnreadable = BuildChain.Compute(Input(Files(build: Unreadable, built: Pack())))[ChainStep.Build];
        Assert.Equal((ChainStatus.Unknown, ChainReason.BuildFolderUnreadable, "access denied"), (buildUnreadable.Status, buildUnreadable.Reason, buildUnreadable.Detail));

        var packTimedOut = BuildChain.Compute(Input(Files(pack: TimedOut)))[ChainStep.Build];
        Assert.Equal((ChainStatus.Unknown, ChainReason.TimedOut, "took too long"), (packTimedOut.Status, packTimedOut.Reason, packTimedOut.Detail));
    }

    public static TheoryData<string, ChainStatus, ChainReason> InstallCases => new()
    {
        { "not installed", ChainStatus.Open, ChainReason.NotInstalled },
        { "data file missing", ChainStatus.Unknown, ChainReason.DataFileMissing },
        { "data file changed", ChainStatus.Unknown, ChainReason.DataFileChanged },
        { "installed from unknown", ChainStatus.Unknown, ChainReason.InstalledFromUnknown },
        { "build folder unreadable", ChainStatus.Unknown, ChainReason.BuildFolderUnreadable },
        { "build folder timed out", ChainStatus.Unknown, ChainReason.TimedOut },
        { "no built pack", ChainStatus.Unknown, ChainReason.NoBuiltPackToCompare },
        { "build changed", ChainStatus.Stale, ChainReason.BuildChanged },
        { "renamed pack", ChainStatus.Stale, ChainReason.BuildChanged },
        { "all equal", ChainStatus.Done, ChainReason.None },
    };

    [Theory, MemberData(nameof(InstallCases))]
    public void Install_follows_the_records_and_the_files(string name, ChainStatus status, ChainReason reason)
    {
        var installed = Pack(length: 20);
        var from = Pack();
        var input = name switch
        {
            "not installed" => Input(Files(built: from, data: installed), null, null),
            "data file missing" => Input(Files(built: from), installed, from),
            "data file changed" => Input(Files(built: from, data: Pack(length: 21)), installed, from),
            "installed from unknown" => Input(Files(built: from, data: installed), installed, null),
            "build folder unreadable" => Input(Files(build: Unreadable, built: from, data: installed), installed, from),
            "build folder timed out" => Input(Files(build: TimedOut, built: from, data: installed), installed, from),
            "no built pack" => Input(Files(data: installed), installed, from),
            "build changed" => Input(Files(built: Pack(length: 11), data: installed), installed, from),
            // The project is my.pack now; the data folder still holds old.pack, read under the name of the record, unchanged since the install.
            "renamed pack" => Input(Files(built: Pack(), data: Pack("old.pack", length: 20)), Pack("old.pack", length: 20), Pack("old.pack")),
            "all equal" => Input(Files(built: from, data: installed), installed, from),
            _ => throw new ArgumentException(name),
        };

        var step = BuildChain.Compute(input)[ChainStep.Install];

        Assert.True((status, reason) == (step.Status, step.Reason), $"{name}: got {step.Status} {step.Reason}");
        if (reason == ChainReason.BuildChanged)
        {
            Assert.Equal("my.pack", step.File);
        }

        if (name == "build folder unreadable")
        {
            Assert.Equal("access denied", step.Detail);
        }

        if (name == "build folder timed out")
        {
            Assert.Equal("took too long", step.Detail);
        }
    }

    // A read that was stopped knows nothing about the data folder: the install says so instead of "missing from the data folder".
    [Fact] public void A_timed_out_read_makes_an_installed_pack_unknown_with_TimedOut_before_the_data_file_is_looked_at()
    {
        var installed = Pack(length: 20);

        var stopped = BuildChain.Compute(Input(ChainFiles.TimedOut("stopped"), installed, Pack()))[ChainStep.Install];
        var packOnly = BuildChain.Compute(Input(Files(pack: TimedOut, built: Pack()), installed, null))[ChainStep.Install];
        var notInstalled = BuildChain.Compute(Input(ChainFiles.TimedOut("stopped")))[ChainStep.Install];

        Assert.Equal((ChainStatus.Unknown, ChainReason.TimedOut, "stopped"), (stopped.Status, stopped.Reason, stopped.Detail));
        Assert.Equal((ChainStatus.Unknown, ChainReason.TimedOut, "took too long"), (packOnly.Status, packOnly.Reason, packOnly.Detail));
        Assert.Equal((ChainStatus.Open, ChainReason.NotInstalled), (notInstalled.Status, notInstalled.Reason));
    }

    [Fact] public void NextOpen_is_the_first_step_that_is_not_done_and_AllDone_needs_all_four()
    {
        var installed = Pack(length: 20);
        var built = Pack();
        var done = BuildChain.Compute(Input(Files(built: built, data: installed), installed, built));
        Assert.Equal([ChainStep.Apply, ChainStep.Save, ChainStep.Build, ChainStep.Install], done.Steps.Select(s => s.Step));
        Assert.True(done.AllDone);
        Assert.Null(done.NextOpen);

        var saveOpen = BuildChain.Compute(Input(Files(built: built, data: installed), installed, built, Tab("a.tsv", unsaved: true)));
        Assert.False(saveOpen.AllDone);
        Assert.Equal(ChainStep.Save, saveOpen.NextOpen);

        var applyOpen = BuildChain.Compute(Input(Files(built: built), null, null, Tab("a.tsv", unapplied: true)));
        Assert.Equal(ChainStep.Apply, applyOpen.NextOpen);

        var onlyInstall = BuildChain.Compute(Input(Files(built: built), null, null));
        Assert.Equal(ChainStep.Install, onlyInstall.NextOpen);
        Assert.False(onlyInstall.AllDone);
    }

    [Fact] public void Fingerprints_compare_the_name_ignoring_case_and_length_and_time_exactly()
    {
        var installed = Pack(length: 20);
        var from = Pack("My.Pack");

        ChainStepState Install(InstalledPack built) =>
            BuildChain.Compute(Input(Files(built: built, data: installed), installed, from))[ChainStep.Install];

        Assert.Equal(ChainStatus.Done, Install(Pack("MY.PACK")).Status);
        Assert.Equal(ChainStatus.Stale, Install(Pack("My.Pack", length: 11)).Status);
        Assert.Equal(ChainStatus.Stale, Install(Pack("My.Pack", time: Time.AddTicks(1))).Status);
        Assert.Equal(ChainStatus.Stale, Install(Pack("Other.Pack")).Status);
    }
}
