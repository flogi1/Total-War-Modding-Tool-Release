using TotalWarModTool.GameCrash;
using TotalWarModTool.Objects;
using TotalWarModTool.Settings;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public sealed class GameCrashCheckTests : IDisposable
{
    private static readonly DateTime ReportTime = new(2026, 5, 4, 12, 0, 0, DateTimeKind.Utc);

    private readonly TempDir _root = new();
    private readonly string _data;
    private readonly string _report;

    // What the capture of a test offers.
    private readonly List<TableSource> _sources = [];
    private readonly List<PackSource> _catalog = [];
    private readonly List<string> _own = [];
    private int _ordersBuilt;

    public GameCrashCheckTests()
    {
        _data = _root.File("data");
        Directory.CreateDirectory(_data);
        _report = _root.File("bad_mods_report.txt");
    }

    public void Dispose() => _root.Dispose();

    private OrderCapture Capture() => new(
        () =>
        {
            _ordersBuilt++;
            return new LoadOrder(_sources, null, []);
        },
        _ => null, _own, _data, _catalog);

    private void WriteReport(string? packFile, params string[] badMods)
    {
        var lines = new List<string> { "first_invalid_database_record: k1", "first_invalid_database_table: x_tables" };
        if (packFile is not null)
        {
            lines.Add("first_invalid_packfile: " + packFile);
        }

        if (badMods.Length > 0)
        {
            lines.Add("BadMods");
            lines.AddRange(badMods);
        }

        File.WriteAllText(_report, string.Join("\r\n", lines));
        File.SetLastWriteTimeUtc(_report, ReportTime);
    }

    private static string WritePack(string folder, string name, DateTime writeTime)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "pack");
        File.SetLastWriteTimeUtc(path, writeTime);
        return path;
    }

    // A mod of the load order whose file has the given write time.
    private string AddOrderPack(string name, DateTime writeTime)
    {
        var path = WritePack(_root.File("mods"), name, writeTime);
        _sources.Add(new TableSource(SourceKind.Mod, name, path));
        return path;
    }

    private GameCrashStatus Run(ReportStamp? seen = null) => GameCrashCheck.Run(_report, Capture(), stamp => stamp != seen);

    [Fact]
    public void A_missing_report_has_no_badge()
    {
        var status = Run();

        Assert.Equal(ReportReadStatus.Missing, status.Read.Status);
        Assert.Null(status.Stamp);
        Assert.False(status.Outdated);
        Assert.Equal(0, GameCrashCheck.BadgeOf(status, null));
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(0, 1)]
    [InlineData(99, 99)]
    [InlineData(300, 99)]
    public void A_new_report_has_the_number_of_bad_mods_as_badge(int packs, int badge)
    {
        WriteReport("a.pack", [.. Enumerable.Range(0, packs).Select(i => $"mod{i}.pack")]);

        var status = Run();

        Assert.Equal(new ReportStamp(new FileInfo(_report).Length, ReportTime), status.Stamp);
        Assert.Equal(badge, GameCrashCheck.BadgeOf(status, null));
    }

    [Fact]
    public void A_seen_report_has_no_badge()
    {
        WriteReport("a.pack", "a.pack", "b.pack");
        var stamp = Run().Stamp!;

        Assert.Equal(0, GameCrashCheck.BadgeOf(Run(stamp), stamp));

        // Seen is the stamp: an older report that was seen does not hide this one.
        var other = stamp with { LastWriteTimeUtc = ReportTime.AddMinutes(-1) };
        Assert.Equal(2, GameCrashCheck.BadgeOf(Run(other), other));
    }

    [Fact]
    public void An_outdated_report_has_no_badge()
    {
        var pack = AddOrderPack("a.pack", ReportTime.AddSeconds(1));
        WriteReport("a.pack", "a.pack", "b.pack");

        var newer = Run();
        Assert.True(newer.Outdated);
        Assert.Equal(0, GameCrashCheck.BadgeOf(newer, null));

        File.SetLastWriteTimeUtc(pack, ReportTime);
        var equal = Run();
        Assert.False(equal.Outdated);
        Assert.Equal(2, GameCrashCheck.BadgeOf(equal, null));

        File.Delete(pack);
        var gone = Run();
        Assert.True(gone.Outdated);
        Assert.Equal(0, GameCrashCheck.BadgeOf(gone, null));
    }

    [Fact]
    public void A_report_about_an_unknown_pack_is_never_outdated()
    {
        AddOrderPack("other.pack", ReportTime.AddDays(1));
        WriteReport("unknown.pack", "unknown.pack");

        var status = Run();

        Assert.False(status.Outdated);
        Assert.Equal(1, GameCrashCheck.BadgeOf(status, null));
    }

    [Fact]
    public void A_report_that_names_no_pack_is_never_outdated()
    {
        AddOrderPack("a.pack", ReportTime.AddDays(1));
        WriteReport(null, "a.pack");

        var status = Run();

        Assert.False(status.Outdated);
        Assert.False(GameCrashCheck.IsOutdated(status.Read, new LoadOrder(_sources, null, []), Capture()));
        Assert.Equal(0, _ordersBuilt);
        Assert.Equal(1, GameCrashCheck.BadgeOf(status, null));
    }

    [Fact]
    public void The_own_pack_is_checked_in_the_data_folder_under_its_installed_name()
    {
        // The project builds flo.pack and is installed as Flo_Old.pack. A pack of that name elsewhere is old and must not be looked at.
        _own.AddRange(["flo.pack", "Flo_Old.pack"]);
        var installed = WritePack(_data, "Flo_Old.pack", ReportTime.AddHours(1));
        AddOrderPack("flo_old.pack", ReportTime.AddHours(-1));
        WriteReport("flo_old.pack", "flo_old.pack");

        Assert.True(Run().Outdated);

        File.SetLastWriteTimeUtc(installed, ReportTime.AddHours(-1));
        File.SetLastWriteTimeUtc(_sources[0].Path, ReportTime.AddHours(1));
        Assert.False(Run().Outdated);
    }

    [Fact]
    public void Staleness_is_not_computed_when_not_asked()
    {
        WriteReport("a.pack", "a.pack");
        var capture = new OrderCapture(() => throw new InvalidOperationException("The order must not be built."), _ => null, _own, _data, _catalog);
        ReportStamp? asked = null;

        var status = GameCrashCheck.Run(_report, capture, stamp =>
        {
            asked = stamp;
            return false;
        });

        Assert.False(status.Outdated);
        Assert.NotNull(asked);
        Assert.Equal(status.Stamp, asked);
    }

    [Fact]
    public void A_locked_report_is_unreadable_without_badge()
    {
        WriteReport("a.pack", "a.pack");
        using var locked = new FileStream(_report, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var status = Run();

        Assert.Equal(ReportReadStatus.Unreadable, status.Read.Status);
        Assert.Equal(0, GameCrashCheck.BadgeOf(status, null));
    }
}
