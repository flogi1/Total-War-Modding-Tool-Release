using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.Objects.Tests;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Projects;
using TotalWarModTool.Workspace;
using static TotalWarModTool.Objects.Tests.LoadOrderFixture;

namespace TotalWarModTool.ProjectCheck.Tests;

public class CheckPlannerTests
{
    private static LaunchProjectInfo Project(TempDir tmp, string name, string? installedAs = null) =>
        new(Guid.NewGuid(), name, Path.Combine(tmp.Path, "projects", name), name.ToLowerInvariant() + ".pack",
            installedAs is null ? null : new InstalledPack(installedAs, 0, default));

    private static PlaysetEntry Entry(LaunchProjectInfo project) => PlaysetEntry.Project(project.Id);

    private static PlaysetEntry Pack(string name) => PlaysetEntry.Pack(name, null);

    private static Playset Playset(params PlaysetEntry[] entries) => new(Guid.NewGuid(), "Set", entries);

    /// <summary>Vanilla plus the given packs of the data folder as mods.</summary>
    private static PackCatalogResult Catalog(string game, params string[] dataMods) =>
        LoadOrderFixture.Catalog(
        [
            .. VanillaCatalog(game).Packs,
            .. dataMods.Select(name => new PackSource(Path.Combine(game, "data", name), name, PackOrigin.DataFolderMod, null, null, null,
                PackProblem.None, null)),
        ]);

    private static CheckPlanRequest Request(string game, Playset? playset, IReadOnlyList<LaunchProjectInfo> projects,
        LaunchProjectInfo? active, bool includeActive, params string[] dataMods) =>
        new(Profile(), game, Catalog(game, dataMods), playset, projects, active, includeActive);

    private static TableSource[] VanillaSources(string game) =>
    [
        new(SourceKind.Vanilla, "data.pack", Path.Combine(game, "data", "data.pack")),
        new(SourceKind.Vanilla, "local_en.pack", Path.Combine(game, "data", "local_en.pack")),
    ];

    private static TableSource DataMod(string game, string name) => new(SourceKind.Mod, name, Path.Combine(game, "data", name));

    private static TableSource Source(LaunchProjectInfo project) => new(SourceKind.Project, project.Name, project.Folder);

    [Fact]
    public void The_start_checks_the_projects_of_the_playset_in_one_pass()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m.pack");
        var (a, b, c) = (Project(tmp, "A"), Project(tmp, "B"), Project(tmp, "C"));

        var plan = CheckPlanner.Plan(Request(game, Playset(Entry(a), Pack("m.pack"), Entry(b)), [a, b, c], c, false, "m.pack"));

        var pass = Assert.Single(plan.Passes);
        Assert.Equal([a, b], pass.Projects);
        Assert.Equal([.. VanillaSources(game), Source(a), DataMod(game, "m.pack"), Source(b)], pass.Order.Sources);
        Assert.Empty(plan.MissingEntries);
    }

    [Fact]
    public void On_request_an_active_project_outside_the_playset_gets_its_own_pass()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack");
        var (a, b, c) = (Project(tmp, "A"), Project(tmp, "B"), Project(tmp, "C"));
        var playset = Playset(Entry(a), Entry(b));
        var start = Assert.Single(CheckPlanner.Plan(Request(game, playset, [a, b, c], c, false)).Passes);

        var plan = CheckPlanner.Plan(Request(game, playset, [a, b, c], c, true));

        Assert.Equal(2, plan.Passes.Count);
        Assert.Equal([a, b], plan.Passes[0].Projects);
        Assert.Equal(start.Order.Sources, plan.Passes[0].Order.Sources);
        Assert.Equal([c], plan.Passes[1].Projects);
        Assert.Equal([.. VanillaSources(game), Source(a), Source(b), Source(c)], plan.Passes[1].Order.Sources);
    }

    [Fact]
    public void An_active_project_of_the_playset_needs_no_second_pass()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack");
        var (a, b) = (Project(tmp, "A"), Project(tmp, "B"));

        // Another instance with the same id: the project is recognised by its id.
        var plan = CheckPlanner.Plan(Request(game, Playset(Entry(a), Entry(b)), [a, b], b with { Name = "B renamed" }, true));

        var pass = Assert.Single(plan.Passes);
        Assert.Equal([a, b], pass.Projects);
    }

    [Fact]
    public void A_project_listed_twice_is_checked_once()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack");
        var a = Project(tmp, "A");

        var plan = CheckPlanner.Plan(Request(game, Playset(Entry(a), Entry(a)), [a], null, false));

        var pass = Assert.Single(plan.Passes);
        Assert.Equal([a], pass.Projects);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_projects_there_is_no_pass(bool includeActive)
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m.pack");

        var plan = CheckPlanner.Plan(Request(game, Playset(Pack("m.pack")), [], null, includeActive, "m.pack"));

        Assert.Empty(plan.Passes);
        Assert.Empty(plan.MissingEntries);
    }

    [Fact]
    public void A_playset_without_projects_still_checks_the_active_one_on_request()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m.pack", "c.pack");
        var c = Project(tmp, "C");

        // The installed pack of the active project stands in the playset: the project folder replaces it.
        var plan = CheckPlanner.Plan(Request(game, Playset(Pack("c.pack"), Pack("m.pack")), [c], c, true, "c.pack", "m.pack"));

        var pass = Assert.Single(plan.Passes);
        Assert.Equal([c], pass.Projects);
        Assert.Equal([.. VanillaSources(game), DataMod(game, "m.pack"), Source(c)], pass.Order.Sources);
    }

    [Fact]
    public void Without_a_playset_the_order_of_the_object_view_is_used()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m1.pack", "c.pack", "c_old.pack");
        var c = Project(tmp, "C", installedAs: "c_old.pack");
        WriteUsedMods(game, "mod \"m1.pack\";\nmod \"c.pack\";\nmod \"c_old.pack\";\n");

        var plan = CheckPlanner.Plan(Request(game, null, [c], c, true));

        var pass = Assert.Single(plan.Passes);
        Assert.Equal([c], pass.Projects);
        Assert.Equal([.. VanillaSources(game), DataMod(game, "m1.pack"), Source(c)], pass.Order.Sources);
        Assert.Empty(pass.Order.Warnings);
        Assert.Empty(plan.MissingEntries);
        Assert.Empty(CheckPlanner.Plan(Request(game, null, [c], c, false)).Passes);
        Assert.Empty(CheckPlanner.Plan(Request(game, null, [c], null, true)).Passes);
    }

    [Fact]
    public void Missing_entries_are_named_and_left_out()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack");
        var a = Project(tmp, "A");
        var gonePack = Pack("gone.pack");
        var unknown = PlaysetEntry.Project(Guid.NewGuid());

        var plan = CheckPlanner.Plan(Request(game, Playset(gonePack, Entry(a), unknown), [a], null, false));

        Assert.Equal([gonePack, unknown], plan.MissingEntries.Select(e => e.Entry));
        var pass = Assert.Single(plan.Passes);
        Assert.Equal([a], pass.Projects);
        Assert.Equal([.. VanillaSources(game), Source(a)], pass.Order.Sources);
    }

    [Fact]
    public void A_playset_whose_projects_are_all_missing_has_no_first_pass()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack");
        var c = Project(tmp, "C");
        var playset = Playset(PlaysetEntry.Project(Guid.NewGuid()));

        var start = CheckPlanner.Plan(Request(game, playset, [c], c, false));
        var requested = CheckPlanner.Plan(Request(game, playset, [c], c, true));

        Assert.Empty(start.Passes);
        Assert.Single(start.MissingEntries);
        Assert.Equal([c], Assert.Single(requested.Passes).Projects);
        Assert.Single(requested.MissingEntries);
    }
}
