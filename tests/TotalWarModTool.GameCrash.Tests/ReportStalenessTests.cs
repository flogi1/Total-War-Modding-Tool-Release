using TotalWarModTool.Objects;
using TotalWarModTool.Objects.Tests;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.GameCrash.Tests;

public class ReportStalenessTests
{
    private static readonly string Data = Path.Combine("game", "data");
    private static readonly string Workshop = Path.Combine("game", "workshop");
    private static readonly DateTime ReportTime = new(2026, 12, 22, 18, 41, 0, DateTimeKind.Utc);

    private static readonly LoadOrder NoOrder = TestSources.Order();

    private static PackSource Source(string folder, string name, PackOrigin origin) =>
        new(Path.Combine(folder, name), name, origin, null, null, null, PackProblem.None, null);

    [Theory]
    [InlineData(1, true)]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(null, true)]
    public void A_report_is_outdated_when_the_pack_is_newer_or_gone(int? minutesAfterReport, bool expected)
    {
        DateTime? packTime = minutesAfterReport is { } minutes ? ReportTime.AddMinutes(minutes) : null;

        Assert.Equal(expected, ReportStaleness.IsOutdated(ReportTime, packTime));
    }

    [Fact]
    public void An_own_pack_is_looked_up_in_the_data_folder()
    {
        var path = ReportStaleness.PackFile("SCHMIEDE.pack", Data, ["schmiede.pack"], NoOrder, []);

        Assert.Equal(Path.Combine(Data, "schmiede.pack"), path);
    }

    [Fact]
    public void A_foreign_pack_comes_from_the_catalog_ignoring_case()
    {
        PackSource[] catalog =
        [
            Source(Workshop, "other.pack", PackOrigin.Workshop),
            Source(Data, "FlogiBattleAI.pack", PackOrigin.DataFolderMod),
        ];

        var path = ReportStaleness.PackFile("flogibattleai.pack", Data, ["schmiede.pack"], NoOrder, catalog);

        Assert.Equal(catalog[1].Path, path);
    }

    [Fact]
    public void The_first_catalog_pack_with_the_name_wins()
    {
        PackSource[] catalog =
        [
            Source(Data, "Mod.pack", PackOrigin.DataFolderMod),
            Source(Workshop, "mod.pack", PackOrigin.Workshop),
        ];

        var path = ReportStaleness.PackFile("mod.pack", Data, [], NoOrder, catalog);

        Assert.Equal(catalog[0].Path, path);
    }

    [Fact]
    public void The_pack_of_the_load_order_wins_over_the_catalog()
    {
        PackSource[] catalog = [Source(Data, "mod.pack", PackOrigin.DataFolderMod)];
        var loaded = TestSources.Mod(Path.Combine(Workshop, "mod.pack"));
        var earlier = TestSources.Mod(Path.Combine("game", "other", "mod.pack"));

        var path = ReportStaleness.PackFile("MOD.pack", Data, [], TestSources.Order(earlier, loaded), catalog);

        Assert.Equal(loaded.Path, path);
    }

    [Fact]
    public void A_project_source_of_the_order_is_no_pack_file()
    {
        var project = new TableSource(SourceKind.Project, "mod.pack", Path.Combine("projects", "mod.pack"));
        PackSource[] catalog = [Source(Data, "mod.pack", PackOrigin.DataFolderMod)];

        var path = ReportStaleness.PackFile("mod.pack", Data, [], TestSources.Order(project), catalog);

        Assert.Equal(catalog[0].Path, path);
    }

    [Fact]
    public void An_unknown_pack_gives_null()
    {
        PackSource[] catalog = [Source(Data, "mod.pack", PackOrigin.DataFolderMod)];

        Assert.Null(ReportStaleness.PackFile("gone.pack", Data, ["schmiede.pack"], NoOrder, catalog));
    }

    [Fact]
    public void An_own_pack_wins_over_a_catalog_pack_of_the_same_name()
    {
        PackSource[] catalog = [Source(Workshop, "schmiede.pack", PackOrigin.Workshop)];

        var order = TestSources.Order(TestSources.Mod(Path.Combine(Workshop, "schmiede.pack")));

        var path = ReportStaleness.PackFile("schmiede.pack", Data, ["schmiede.pack"], order, catalog);

        Assert.Equal(Path.Combine(Data, "schmiede.pack"), path);
    }
}
