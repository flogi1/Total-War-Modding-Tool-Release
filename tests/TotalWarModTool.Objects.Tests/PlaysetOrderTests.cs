using TotalWarModTool.Launch;
using TotalWarModTool.Projects;
using static TotalWarModTool.Objects.Tests.LoadOrderFixture;

namespace TotalWarModTool.Objects.Tests;

public class PlaysetOrderTests
{
    private static LaunchProjectInfo Project(TempDir tmp, string name, string packName, string? installedAs = null) =>
        new(Guid.NewGuid(), name, Path.Combine(tmp.Path, "projects", name), packName,
            installedAs is null ? null : new InstalledPack(installedAs, 0, default));

    private static ResolvedEntry DataPack(string name) =>
        new(PlaysetEntry.Pack(name, null), name, null, null, LaunchEntryProblem.None);

    private static ResolvedEntry WorkshopPack(string path) =>
        new(PlaysetEntry.Pack(Path.GetFileName(path), "1"), Path.GetFileName(path), Path.GetDirectoryName(path), null, LaunchEntryProblem.None);

    private static ResolvedEntry Entry(LaunchProjectInfo project) =>
        new(PlaysetEntry.Project(project.Id), project.PackName, null, project, LaunchEntryProblem.None);

    private static LoadOrder Resolve(string game, LaunchProjectInfo? lastProject, params ResolvedEntry[] entries) =>
        LoadOrderResolver.ResolvePlayset(new PlaysetOrderRequest(Profile(), game, VanillaCatalog(game), entries, lastProject));

    private static TableSource[] VanillaSources(string game) =>
    [
        new(SourceKind.Vanilla, "data.pack", Path.Combine(game, "data", "data.pack")),
        new(SourceKind.Vanilla, "local_en.pack", Path.Combine(game, "data", "local_en.pack")),
    ];

    private static TableSource DataMod(string game, string name) => new(SourceKind.Mod, name, Path.Combine(game, "data", name));

    private static TableSource Source(LaunchProjectInfo project) => new(SourceKind.Project, project.Name, project.Folder);

    [Fact]
    public void Projects_stand_at_the_place_of_their_entries()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m2.pack");
        var m1 = Touch(Path.Combine(tmp.Path, "ws", "1", "m1.pack"));
        var a = Project(tmp, "A", "a.pack");
        var b = Project(tmp, "B", "b.pack");

        var order = Resolve(game, null, WorkshopPack(m1), Entry(a), DataPack("m2.pack"), Entry(b));

        Assert.Equal(
            [.. VanillaSources(game), new TableSource(SourceKind.Mod, "m1.pack", m1), Source(a), DataMod(game, "m2.pack"), Source(b)],
            order.Sources);
        Assert.Empty(order.Warnings);
        Assert.Same(order.Sources[1], order.LocPack);
    }

    [Fact]
    public void The_last_project_comes_behind_everything()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m.pack");
        var a = Project(tmp, "A", "a.pack");
        var last = Project(tmp, "Last", "last.pack");

        var order = Resolve(game, last, Entry(a), DataPack("m.pack"));

        Assert.Equal([.. VanillaSources(game), Source(a), DataMod(game, "m.pack"), Source(last)], order.Sources);
    }

    [Theory]
    [InlineData("own.pack", null, "own.pack", false)]
    [InlineData("own.pack", null, "own.pack", true)]
    [InlineData("renamed.pack", "own.pack", "own.pack", false)]
    [InlineData("renamed.pack", "own.pack", "own.pack", true)]
    [InlineData("own.pack", null, "OWN.Pack", false)]
    [InlineData("own.pack", null, "OWN.Pack", true)]
    public void The_installed_pack_of_a_project_of_the_order_is_no_source(string packName, string? installedAs, string entryName, bool asLastProject)
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", entryName, "other.pack");
        var project = Project(tmp, "P", packName, installedAs);
        ResolvedEntry[] entries = asLastProject
            ? [DataPack(entryName), DataPack("other.pack")]
            : [DataPack(entryName), DataPack("other.pack"), Entry(project)];

        var order = Resolve(game, asLastProject ? project : null, entries);

        Assert.Equal([.. VanillaSources(game), DataMod(game, "other.pack"), Source(project)], order.Sources);
    }

    [Fact]
    public void A_workshop_pack_with_the_name_of_a_project_stays()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack");
        var copy = Touch(Path.Combine(tmp.Path, "ws", "1", "own.pack"));
        var project = Project(tmp, "P", "own.pack");

        var order = Resolve(game, null, WorkshopPack(copy), Entry(project));

        Assert.Equal([.. VanillaSources(game), new TableSource(SourceKind.Mod, "own.pack", copy), Source(project)], order.Sources);
    }

    [Fact]
    public void The_pack_of_a_project_outside_the_order_stays()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "outside.pack");
        var project = Project(tmp, "P", "p.pack");

        var order = Resolve(game, null, DataPack("outside.pack"), Entry(project));

        Assert.Equal([.. VanillaSources(game), DataMod(game, "outside.pack"), Source(project)], order.Sources);
    }

    [Fact]
    public void A_project_that_occurs_twice_is_one_source_at_its_first_place()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m.pack");
        var a = Project(tmp, "A", "a.pack");

        var order = Resolve(game, null, Entry(a), DataPack("m.pack"), Entry(a));

        Assert.Equal([.. VanillaSources(game), Source(a), DataMod(game, "m.pack")], order.Sources);
    }

    [Fact]
    public void A_last_project_that_is_already_in_the_entries_keeps_its_place()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m.pack");
        var a = Project(tmp, "A", "a.pack");

        var order = Resolve(game, a, Entry(a), DataPack("m.pack"));

        Assert.Equal([.. VanillaSources(game), Source(a), DataMod(game, "m.pack")], order.Sources);
    }

    [Fact]
    public void Entries_with_a_problem_are_left_out()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "bad name.pack");

        var order = Resolve(game, null,
            new ResolvedEntry(PlaysetEntry.Pack("gone.pack", null), "gone.pack", null, null, LaunchEntryProblem.PackMissing),
            new ResolvedEntry(PlaysetEntry.Project(Guid.NewGuid()), "", null, null, LaunchEntryProblem.ProjectMissing),
            new ResolvedEntry(PlaysetEntry.Pack("bad name.pack", null), "bad name.pack", null, null, LaunchEntryProblem.NameUnusable));

        Assert.Equal(VanillaSources(game), order.Sources);
        Assert.Empty(order.Warnings);
    }

    [Fact]
    public void A_pack_that_is_gone_since_the_catalog_was_read_stays_a_source()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m2.pack");
        var project = Project(tmp, "P", "p.pack");

        var order = Resolve(game, null, DataPack("gone.pack"), DataPack("m2.pack"), Entry(project));

        Assert.Equal([.. VanillaSources(game), DataMod(game, "gone.pack"), DataMod(game, "m2.pack"), Source(project)], order.Sources);
        Assert.Empty(order.Warnings);
    }

    [Fact]
    public void Used_mods_is_not_read()
    {
        using var tmp = new TempDir();
        var game = Game(tmp, "data.pack", "local_en.pack", "m9.pack");
        WriteUsedMods(game, "mod \"m9.pack\";\n");

        var order = Resolve(game, null);

        Assert.Equal(VanillaSources(game), order.Sources);
        Assert.Empty(order.Warnings);
    }
}
