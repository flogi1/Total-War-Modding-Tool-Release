using TotalWarModTool.Launch;
using TotalWarModTool.ProjectCheck;
using TotalWarModTool.Projects;
using static TotalWarModTool.App.Tests.ProjectCheckFixture;

namespace TotalWarModTool.App.Tests;

/// <summary>The check before the start, all the way through <see cref="LaunchController.StartAsync"/>.</summary>
public class StartCheckTests
{
    private const string SecondLine = "\nThe game may crash while loading.";

    private static readonly object?[] Broken = ["b_1", "missing"];
    private static readonly object?[] Sound = ["b_1", "solo"];

    // Sets the check as the composition root does. Returns the results the window was opened with.
    private static List<ProjectCheckSnapshot> Wire(Setup setup)
    {
        var shown = new List<ProjectCheckSnapshot>();
        setup.Launch.CheckBefore = new StartCheck(setup.Controller, setup.Dialogs, () => shown.Add(setup.Snapshot), setup.Texts).RunAsync;
        return shown;
    }

    private static string StartTitle(Setup setup) => setup.Texts.OperationStartGame(setup.Playsets.Selected!.Name);

    private static string Started(Setup setup) => setup.Texts.LaunchStarted(setup.Playsets.Selected!.Name);

    // The built pack, the installed pack, the mod list and the game process: what a start leaves behind.
    private static (bool Built, bool Installed, string UsedMods, int Processes) Traces(Setup setup, ProjectState project)
    {
        var pack = project.Project!.PackName;
        return (File.Exists(Path.Combine(project.Folder, ProjectFile.BuildFolder, pack)), File.Exists(Path.Combine(setup.Game.DataPath, pack)),
            File.ReadAllText(setup.UsedMods), setup.Process.Calls.Count);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("ignored")]
    [InlineData("hint")]
    public void Without_an_open_alert_nothing_is_asked(string findings) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = findings switch
        {
            "none" => setup.AddProject("Flo", Sound),
            "ignored" => setup.AddProject("Flo", Broken),
            _ => setup.AddProject("Flo", Sound, Sound),
        };
        setup.Select(PlaysetEntry.Project(flo.Id));
        var shown = Wire(setup);
        if (findings == "ignored")
        {
            await setup.CheckForStartAsync();
            var alert = Assert.Single(Assert.Single(Assert.Single(setup.Snapshot.Result!.Projects).Rows).Findings);
            Assert.True(setup.Controller.SetIgnored(flo.Id, alert.Identity, true));
        }

        var report = await setup.Launch.StartAsync();

        Assert.True(report!.Started, report.Message);
        Assert.Equal(Started(setup), report.Message);
        Assert.Empty(setup.Dialogs.StartCheckMessages);
        Assert.Empty(shown);
        CheckLevel[] expected = findings switch { "none" => [], "ignored" => [CheckLevel.Alert], _ => [CheckLevel.Hint] };
        Assert.Equal(expected, Assert.Single(setup.Snapshot.Result!.Projects).Rows.SelectMany(row => row.Findings).Select(found => found.Level).Distinct());
    }, 40);

    [Fact]
    public void Nothing_is_built_before_the_answer() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        File.WriteAllText(setup.UsedMods, "mod \"old.pack\";\n");
        var untouched = (false, false, "mod \"old.pack\";\n", 0);
        var shown = Wire(setup);
        var asked = new List<(bool, bool, string, int)>();
        setup.Dialogs.WhileAsking = () => asked.Add(Traces(setup, flo));
        setup.Dialogs.StartCheckAnswers.Enqueue(StartCheckAnswer.Cancel);

        var report = await setup.Launch.StartAsync();

        Assert.Null(report);
        Assert.Equal([untouched], asked);
        Assert.Equal(untouched, Traces(setup, flo));
        Assert.Equal([setup.Texts.ProjectCheckOperation], setup.Runner.Titles);
        Assert.Empty(shown);
    }, 40);

    [Fact]
    public void Start_anyway_builds_and_starts() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        var shown = Wire(setup);
        setup.Dialogs.StartCheckAnswers.Enqueue(StartCheckAnswer.StartAnyway);

        var report = await setup.Launch.StartAsync();

        Assert.True(report!.Started, report.Message);
        Assert.Equal(Started(setup), report.Message);
        Assert.Equal((true, true, "mod \"flo.pack\";\n", 1), Traces(setup, flo));
        Assert.Equal([setup.Texts.ProjectCheckOperation, StartTitle(setup)], setup.Runner.Titles);
        Assert.Empty(shown);
    }, 40);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_game_started_or_Steam_closed_during_the_question_ends_the_start(bool gameStarted) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        File.WriteAllText(setup.UsedMods, "mod \"old.pack\";\n");
        Wire(setup);
        setup.Dialogs.WhileAsking = () => Assert.True(gameStarted ? setup.Process.Running.Add("game") : setup.Process.Running.Remove("steam"));
        setup.Dialogs.StartCheckAnswers.Enqueue(StartCheckAnswer.StartAnyway);

        var report = await setup.Launch.StartAsync();

        Assert.Equal(new LaunchOutcomeReport(false, gameStarted ? setup.Texts.LaunchGameRunning : setup.Texts.LaunchSteamNotRunning, null, null), report);
        Assert.Single(setup.Dialogs.StartCheckMessages);
        Assert.Equal([setup.Texts.ProjectCheckOperation], setup.Runner.Titles);
        Assert.Equal((false, false, "mod \"old.pack\";\n", 0), Traces(setup, flo));
    }, 40);

    [Fact]
    public void Show_opens_the_window_with_this_result_and_ends_the_start() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        var shown = Wire(setup);
        ProjectCheckSnapshot? asked = null;
        setup.Dialogs.WhileAsking = () => asked = setup.Snapshot;
        setup.Dialogs.StartCheckAnswers.Enqueue(StartCheckAnswer.Show);

        Assert.Null(await setup.Launch.StartAsync());

        Assert.NotNull(asked);
        Assert.Same(asked, Assert.Single(shown));
        Assert.Same(asked, setup.Snapshot);
        Assert.Equal([setup.Texts.ProjectCheckOperation], setup.Runner.Titles);
        Assert.Empty(setup.Process.Calls);
    }, 40);

    [Theory]
    [InlineData(1, 0, "1 finding in Flo.")]
    [InlineData(3, 1, "3 findings in Flo, 1 in Bo.")]
    [InlineData(0, 2, "2 findings in Bo.")]
    public void The_question_names_each_project(int inFlo, int inBo, string firstLine) => Sta.RunAsync(async () =>
    {
        // Every row has a key of its own: the same key in both projects would leave only one of them.
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", [.. Enumerable.Range(1, inFlo).Select(i => new object?[] { "b_1", $"flo_{i}" })]);
        var bo = setup.AddProject("Bo", [.. Enumerable.Range(1, inBo).Select(i => new object?[] { "b_1", $"bo_{i}" })]);
        setup.Select(PlaysetEntry.Project(flo.Id), PlaysetEntry.Project(bo.Id));
        Wire(setup);

        await setup.Launch.StartAsync();

        Assert.Equal([firstLine + SecondLine], setup.Dialogs.StartCheckMessages);
    }, 40);

    [Fact]
    public void A_long_project_name_is_cut_and_escaped_in_the_question() => Sta.RunAsync(async () =>
    {
        // 104 characters, the fourth is a bell. The cut counts the characters before the escaping.
        using var setup = await CreateAsync();
        var created = setup.Projects.Create(setup.Game.NewFolder("flo"), "Flo\u0007" + new string('x', 100), "flo.pack");
        Assert.True(created.Ok, created.Message);
        var flo = setup.Projects.Projects[^1];
        setup.WriteRows(flo, Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        Wire(setup);

        await setup.Launch.StartAsync();

        Assert.Equal([@"1 finding in Flo\u0007" + new string('x', 96) + " (shortened)." + SecondLine], setup.Dialogs.StartCheckMessages);
    }, 40);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cancel_ends_the_start(bool afterWork) => Sta.RunAsync(async () =>
    {
        // The earlier result has an open alert: it must not lead to a question.
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        await setup.CheckForStartAsync();
        setup.Runner.Titles.Clear();
        Wire(setup);
        setup.Runner.CancelNext = !afterWork;
        setup.Runner.CancelAfterWork = afterWork;

        var report = await setup.Launch.StartAsync();

        Assert.Equal((false, setup.Texts.LaunchCancelled), (report!.Started, report.Message));
        Assert.Empty(setup.Dialogs.StartCheckMessages);
        Assert.Equal([setup.Texts.ProjectCheckOperation], setup.Runner.Titles);
        Assert.Equal((false, false, string.Empty, 0), Traces(setup, flo));
    }, 40);

    [Fact]
    public void A_failed_check_starts_the_game_and_says_so() => Sta.RunAsync(async () =>
    {
        // As above: the open alert of the earlier result does not count.
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Project(flo.Id));
        await setup.CheckForStartAsync();
        Wire(setup);
        setup.Runner.FailNext = new InvalidOperationException("boom");

        var report = await setup.Launch.StartAsync();

        Assert.True(report!.Started, report.Message);
        Assert.Equal(Started(setup) + "\nThe projects were not checked before the start.", report.Message);
        Assert.Empty(setup.Dialogs.StartCheckMessages);
        Assert.Single(setup.Process.Calls);
    }, 40);

    [Theory]
    [InlineData("index")]
    [InlineData("tables")]
    public void An_unreadable_mod_is_named_in_the_start_message(string broken) => Sta.RunAsync(async () =>
    {
        // A pack with an encrypted index, or one with two files of the target table that cannot be decoded: two problems of one source.
        using var setup = await CreateAsync(beforeLoad: game =>
        {
            var pack = new PackBuilder();
            if (broken == "index")
            {
                pack.WithFlags(0x80);
            }
            else
            {
                pack.AddEntry("db/levels_tables/one", [0x01]).AddEntry("db/levels_tables/two", [0x01]);
            }

            pack.WriteTo(Path.Combine(game.DataPath, "bad.pack"));
        });
        var flo = setup.AddProject("Flo", Broken);
        setup.Select(PlaysetEntry.Pack("bad.pack", null), PlaysetEntry.Project(flo.Id));
        Wire(setup);

        var report = await setup.Launch.StartAsync();

        Assert.True(report!.Started, report.Message);
        Assert.Equal(broken == "index" ? 1 : 2, setup.Snapshot.Result!.UncertainBecause.Count);
        Assert.Equal(Started(setup) + "\nReferences were not checked completely. Not readable: bad.pack", report.Message);
        Assert.Empty(setup.Dialogs.StartCheckMessages);
    }, 40);

    [Fact]
    public void Start_anyway_still_names_the_unreadable_mod() => Sta.RunAsync(async () =>
    {
        // The mod makes the missing level uncertain; the missing trait stays certain, so the check asks about that one.
        using var setup = await CreateAsync(beforeLoad: game => WriteModWithBrokenLevels(game, "bad.pack"));
        var flo = setup.AddProject("Flo", Broken);
        GameCrashFixture.WriteProjectRows(flo, "trait_levels_tables", ObjectsTestSchema.TraitLevels, [["flo_1", "missing", 1]], "flo");
        setup.Select(PlaysetEntry.Pack("bad.pack", null), PlaysetEntry.Project(flo.Id));
        Wire(setup);
        setup.Dialogs.StartCheckAnswers.Enqueue(StartCheckAnswer.StartAnyway);

        var report = await setup.Launch.StartAsync();

        Assert.Equal(["1 finding in Flo." + SecondLine], setup.Dialogs.StartCheckMessages);
        Assert.True(report!.Started, report.Message);
        Assert.Equal(Started(setup) + "\nReferences were not checked completely. Not readable: bad.pack", report.Message);
    }, 40);

    [Fact]
    public void A_long_list_of_unreadable_mods_is_cut_as_a_whole() => Sta.RunAsync(async () =>
    {
        // Six names of 65 characters: each is short enough for itself, together they are too long.
        string[] mods = [.. "abcdef".Select(letter => new string(letter, 60) + ".pack")];
        using var setup = await CreateAsync(beforeLoad: game => Array.ForEach(mods, mod => WriteModWithBrokenLevels(game, mod)));
        var flo = setup.AddProject("Flo", Broken);
        setup.Select([.. mods.Select(mod => PlaysetEntry.Pack(mod, null)), PlaysetEntry.Project(flo.Id)]);
        Wire(setup);

        var report = await setup.Launch.StartAsync();

        Assert.True(report!.Started, report.Message);
        Assert.Equal(Started(setup) + "\nReferences were not checked completely. Not readable: " + string.Join(", ", mods)[..300] + " (shortened)",
            report.Message);
    }, 40);

    // The file is named after the mod: of files with the same path only the one of the last mod counts.
    private static void WriteModWithBrokenLevels(TestGame game, string name) =>
        new PackBuilder().AddEntry("db/levels_tables/" + Path.GetFileNameWithoutExtension(name), [0x01]).WriteTo(Path.Combine(game.DataPath, name));
}
