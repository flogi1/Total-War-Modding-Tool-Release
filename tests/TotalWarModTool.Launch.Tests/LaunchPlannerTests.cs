using TotalWarModTool.PackFiles;
using TotalWarModTool.Projects;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.Launch.Tests;

public sealed class LaunchPlannerTests
{
    private static readonly Guid P = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly LaunchOptions Off = new(false, false);

    private static PackSource Ws(string name, string id) =>
        new($@"C:\ws\{id}\{name}", name, PackOrigin.Workshop, id, null, null, PackProblem.None, null);

    private static PackSource DataPack(string name) =>
        new($@"C:\g\data\{name}", name, PackOrigin.DataFolderMod, null, null, null, PackProblem.None, null);

    private static PlaysetEntry WsEntry(string name, string id) => PlaysetEntry.Pack(name, id);

    private static PlaysetEntry DataEntry(string name) => PlaysetEntry.Pack(name, null);

    private static Playset Set(params PlaysetEntry[] entries) => new(Guid.NewGuid(), "Set", entries);

    private static LaunchProjectInfo Project(Guid id, string packName = "proj.pack", InstalledPack? installed = null) =>
        new(id, "Project", $@"C:\p\{id}", packName, installed);

    private static LaunchRequest Request(
        Playset playset,
        PackSource[]? packs = null,
        LaunchProjectInfo[]? projects = null,
        LaunchOptions? options = null,
        string launchFolder = @"C:\l") =>
        new(playset, new PackCatalogResult(packs ?? [], false, []), projects ?? [], options ?? Off, launchFolder);

    private static PackSource[] StandardPacks() =>
        [Ws("m1.pack", "1"), Ws("m3.pack", "1"), Ws("m4.pack", "2"), DataPack("m2.pack")];

    [Fact]
    public void Compute_resolves_workshop_data_and_project_entries_in_order()
    {
        var plan = LaunchPlanner.Compute(Request(
            Set(WsEntry("m1.pack", "1"), DataEntry("m2.pack"), PlaysetEntry.Project(P)),
            StandardPacks(),
            [Project(P)]));

        Assert.Equal([@"C:\ws\1"], plan.ModList!.WorkingDirectories);
        Assert.Equal(["m1.pack", "m2.pack", "proj.pack"], plan.ModList.ModNames);
        Assert.Equal([P], plan.ProjectsToBuild.Select(p => p.Id));
        Assert.Empty(plan.Problems);
        Assert.Equal(3, plan.Entries.Count);
        Assert.Equal(@"C:\ws\1", plan.Entries[0].Folder);
        Assert.Null(plan.Entries[1].Folder);
        Assert.Null(plan.Entries[2].Folder);
        Assert.NotNull(plan.Entries[2].Project);
    }

    [Fact]
    public void Resolve_returns_one_entry_per_playset_entry_in_order()
    {
        var request = Request(
            Set(WsEntry("m1.pack", "1"), WsEntry("gone.pack", "9"), DataEntry("m2.pack")),
            StandardPacks());

        var resolved = LaunchPlanner.Resolve(request.Playset, request.Catalog, request.Projects);

        Assert.Equal(request.Playset.Entries, resolved.Select(r => r.Entry));
        Assert.Equal(
            [LaunchEntryProblem.None, LaunchEntryProblem.PackMissing, LaunchEntryProblem.None],
            resolved.Select(r => r.Problem));
        Assert.Equal(LaunchPlanner.Compute(request).Problems, resolved.Where(r => r.Problem != LaunchEntryProblem.None));
    }

    [Fact]
    public void Compute_lists_each_workshop_folder_once_in_first_occurrence_order()
    {
        var plan = LaunchPlanner.Compute(Request(
            Set(WsEntry("m4.pack", "2"), WsEntry("m1.pack", "1"), WsEntry("m3.pack", "1")),
            StandardPacks()));

        Assert.Equal([@"C:\ws\2", @"C:\ws\1"], plan.ModList!.WorkingDirectories);
        Assert.Equal(["m4.pack", "m1.pack", "m3.pack"], plan.ModList.ModNames);
    }

    [Fact]
    public void Compute_with_options_appends_launch_folder_and_start_pack_last()
    {
        var plan = LaunchPlanner.Compute(Request(
            Set(WsEntry("m1.pack", "1")),
            StandardPacks(),
            options: new LaunchOptions(true, false),
            launchFolder: @"C:\l"));

        Assert.Equal([@"C:\ws\1", @"C:\l"], plan.ModList!.WorkingDirectories);
        Assert.Equal(["m1.pack", "!!!!twmt_launch.pack"], plan.ModList.ModNames);
    }

    [Fact]
    public void Compute_without_options_has_no_start_pack()
    {
        var plan = LaunchPlanner.Compute(Request(Set(WsEntry("m1.pack", "1")), StandardPacks(), options: Off));

        Assert.Equal([@"C:\ws\1"], plan.ModList!.WorkingDirectories);
        Assert.Equal(["m1.pack"], plan.ModList.ModNames);
        Assert.DoesNotContain(LaunchPlanner.StartPackFileName, plan.ModList.ModNames);
    }

    [Fact]
    public void Compute_with_a_missing_pack_or_project_has_problems_and_no_mod_list()
    {
        var plan = LaunchPlanner.Compute(Request(
            Set(WsEntry("gone.pack", "9"), PlaysetEntry.Project(Guid.NewGuid()), DataEntry("m2.pack")),
            StandardPacks()));

        Assert.Null(plan.ModList);
        Assert.Equal([LaunchEntryProblem.PackMissing, LaunchEntryProblem.ProjectMissing], plan.Problems.Select(p => p.Problem));
        Assert.Equal(3, plan.Entries.Count);
        Assert.Equal("gone.pack", plan.Problems[0].PackName);
        Assert.Null(plan.Problems[0].Folder);
        Assert.Equal("", plan.Problems[1].PackName);
        Assert.Equal(LaunchEntryProblem.None, plan.Entries[2].Problem);
    }

    [Fact]
    public void Compute_keeps_a_workshop_and_a_data_pack_with_the_same_name_apart()
    {
        var packs = new[] { Ws("same.pack", "5"), DataPack("same.pack") };

        var workshop = LaunchPlanner.Compute(Request(Set(WsEntry("same.pack", "5")), packs));
        var data = LaunchPlanner.Compute(Request(Set(DataEntry("same.pack")), packs));
        var onlyData = LaunchPlanner.Compute(Request(Set(WsEntry("same.pack", "5")), [DataPack("same.pack")]));
        var onlyWorkshop = LaunchPlanner.Compute(Request(Set(DataEntry("same.pack")), [Ws("same.pack", "5")]));

        Assert.Equal([@"C:\ws\5"], workshop.ModList!.WorkingDirectories);
        Assert.Empty(data.ModList!.WorkingDirectories);
        Assert.Equal(LaunchEntryProblem.PackMissing, Assert.Single(onlyData.Problems).Problem);
        Assert.Equal(LaunchEntryProblem.PackMissing, Assert.Single(onlyWorkshop.Problems).Problem);
    }

    [Fact]
    public void Compute_uses_the_project_pack_name_not_the_installed_name()
    {
        var installed = new InstalledPack("old.pack", 10, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var plan = LaunchPlanner.Compute(Request(
            Set(PlaysetEntry.Project(P)),
            projects: [Project(P, "new.pack", installed)]));

        Assert.Equal(["new.pack"], plan.ModList!.ModNames);
        Assert.Equal([P], plan.ProjectsToBuild.Select(p => p.Id));
        Assert.Equal("new.pack", plan.Entries[0].PackName);
    }

    [Fact]
    public void ComputeUsedMods_skips_missing_entries_and_keeps_projects()
    {
        var playset = Set(WsEntry("m1.pack", "1"), WsEntry("gone.pack", "9"), PlaysetEntry.Project(P), PlaysetEntry.Project(Guid.NewGuid()));

        var used = LaunchPlanner.ComputeUsedMods(playset, new PackCatalogResult(StandardPacks(), false, []), [Project(P)]);

        Assert.Equal([@"C:\ws\1"], used.WorkingDirectories);
        Assert.Equal(["m1.pack", "proj.pack"], used.ModNames);
    }

    [Fact]
    public void Compute_matches_pack_names_ignoring_case_and_workshop_ids_exactly()
    {
        var caseInsensitive = LaunchPlanner.Compute(Request(Set(WsEntry("M1.PACK", "1")), StandardPacks()));
        var otherIdCase = LaunchPlanner.Compute(Request(Set(WsEntry("m1.pack", "A")), [Ws("m1.pack", "a")]));
        var projectTwice = LaunchPlanner.Compute(Request(
            Set(PlaysetEntry.Project(P), PlaysetEntry.Project(P)),
            projects: [Project(P)]));

        Assert.Empty(caseInsensitive.Problems);
        Assert.Equal(["m1.pack"], caseInsensitive.ModList!.ModNames);
        Assert.Equal(LaunchEntryProblem.PackMissing, Assert.Single(otherIdCase.Problems).Problem);
        Assert.Single(projectTwice.ProjectsToBuild);
    }

    [Fact]
    public void ComputeUsedMods_compares_working_directories_ignoring_case()
    {
        var packs = new[]
        {
            new PackSource(@"C:\WS\1\a.pack", "a.pack", PackOrigin.Workshop, "1", null, null, PackProblem.None, null),
            new PackSource(@"C:\ws\1\b.pack", "b.pack", PackOrigin.Workshop, "1", null, null, PackProblem.None, null),
        };

        var used = LaunchPlanner.ComputeUsedMods(
            Set(WsEntry("a.pack", "1"), WsEntry("b.pack", "1")), new PackCatalogResult(packs, false, []), []);

        Assert.Equal([@"C:\WS\1"], used.WorkingDirectories);
    }

    [Fact]
    public void Compute_reports_a_pack_name_the_mod_list_cannot_carry()
    {
        var plan = LaunchPlanner.Compute(Request(Set(DataEntry("my..mod.pack")), [DataPack("my..mod.pack")]));

        var problem = Assert.Single(plan.Problems);
        Assert.Equal(LaunchEntryProblem.NameUnusable, problem.Problem);
        Assert.Equal("my..mod.pack", problem.PackName);
        Assert.Null(problem.Folder);
        Assert.Null(plan.ModList);
    }

    [Fact]
    public void ComputeUsedMods_skips_a_name_the_mod_list_cannot_carry()
    {
        var used = LaunchPlanner.ComputeUsedMods(
            Set(DataEntry("my..mod.pack"), WsEntry("m1.pack", "1")),
            new PackCatalogResult([DataPack("my..mod.pack"), Ws("m1.pack", "1")], false, []),
            []);

        Assert.Equal(["m1.pack"], used.ModNames);
        Assert.Equal([@"C:\ws\1"], used.WorkingDirectories);
    }

    [Fact]
    public void Compute_trims_a_trailing_separator_from_the_launch_folder()
    {
        var plan = LaunchPlanner.Compute(Request(
            Set(WsEntry("m1.pack", "1")), StandardPacks(), options: new LaunchOptions(true, false), launchFolder: @"C:\l\"));

        Assert.Equal([@"C:\ws\1", @"C:\l"], plan.ModList!.WorkingDirectories);
    }
}
