using System.Text;
using TotalWarModTool.PackFiles;

namespace TotalWarModTool.GameCrash.Tests;

public class BadModsReportFileTests : IDisposable
{
    private const string Content =
        "first_invalid_database_record:2141874119\n" +
        "first_invalid_database_table:building_units_allowed_tables\n" +
        "first_invalid_packfile:schmiede.pack\n" +
        "BadMods\n" +
        "schmiede.pack\n";

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Written(string content)
    {
        var path = _dir.File("bad_mods_report.txt");
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(content));
        return path;
    }

    private static void AssertNoReport(ReportReadStatus status, ReportReadResult result)
    {
        Assert.Equal(status, result.Status);
        Assert.Null(result.Report);
    }

    private static void AssertValues(ReportReadResult result)
    {
        Assert.Equal(ReportReadStatus.Ok, result.Status);
        Assert.Null(result.Detail);
        var report = result.Report;
        Assert.NotNull(report);
        Assert.Equal("2141874119", report.Record);
        Assert.Equal("building_units_allowed_tables", report.Table);
        Assert.Equal("schmiede.pack", report.PackFile);
        Assert.Equal(["schmiede.pack"], report.BadMods);
    }

    [Fact]
    public void A_missing_file_is_missing()
    {
        var result = BadModsReportFile.Read(_dir.File("bad_mods_report.txt"));

        AssertNoReport(ReportReadStatus.Missing, result);
        Assert.Null(result.Fingerprint);
        Assert.Null(result.Detail);
    }

    [Fact]
    public void A_missing_folder_is_missing()
    {
        var result = BadModsReportFile.Read(Path.Combine(_dir.Path, "crash_report", "bad_mods_report.txt"));

        AssertNoReport(ReportReadStatus.Missing, result);
        Assert.Null(result.Fingerprint);
        Assert.Null(result.Detail);
    }

    [Fact]
    public void The_report_is_read_with_its_fingerprint()
    {
        var path = Written(Content);

        var result = BadModsReportFile.Read(path);

        AssertValues(result);
        var info = new FileInfo(path);
        Assert.Equal(new FileFingerprint(path, info.Length, info.LastWriteTimeUtc), result.Fingerprint);
        Assert.Null(result.Fingerprint!.ContentHash);
    }

    [Fact]
    public void A_file_with_a_byte_order_mark_is_read()
    {
        var path = _dir.File("bad_mods_report.txt");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Content)]);

        var result = BadModsReportFile.Read(path);

        AssertValues(result);
        Assert.Equal(Content, result.Report!.RawText);
    }

    [Fact]
    public void A_file_of_exactly_the_limit_is_read()
    {
        var path = Written(Content + new string('\n', BadModsReportFile.MaxBytes - Content.Length));

        var result = BadModsReportFile.Read(path);

        AssertValues(result);
        Assert.Equal(BadModsReportFile.MaxBytes, result.Fingerprint!.Length);
    }

    [Fact]
    public void A_file_over_the_limit_is_too_large()
    {
        var path = Written(Content + new string('x', BadModsReportFile.MaxBytes + 1 - Content.Length));

        var result = BadModsReportFile.Read(path);

        AssertNoReport(ReportReadStatus.TooLarge, result);
        Assert.Equal(BadModsReportFile.MaxBytes + 1, result.Fingerprint!.Length);
        Assert.False(string.IsNullOrEmpty(result.Detail));
    }

    [Fact]
    public void A_file_without_report_lines_is_no_report()
    {
        var path = Written("hello\n");

        var result = BadModsReportFile.Read(path);

        AssertNoReport(ReportReadStatus.NotAReport, result);
        Assert.Equal(6, result.Fingerprint!.Length);
        Assert.False(string.IsNullOrEmpty(result.Detail));
    }

    [Fact]
    public void A_file_locked_by_another_program_is_unreadable()
    {
        var path = Written(Content);
        using var other = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = BadModsReportFile.Read(path);

        AssertNoReport(ReportReadStatus.Unreadable, result);
        Assert.Null(result.Fingerprint);
        Assert.False(string.IsNullOrEmpty(result.Detail));
    }

    [Fact]
    public void A_folder_instead_of_a_file_is_unreadable_or_missing()
    {
        var path = _dir.File("bad_mods_report.txt");
        Directory.CreateDirectory(path);

        var result = BadModsReportFile.Read(path);

        Assert.True(result.Status is ReportReadStatus.Unreadable or ReportReadStatus.Missing);
        Assert.Null(result.Report);
    }

    [Fact]
    public void The_fingerprint_changes_with_size_and_time()
    {
        var path = Written(Content);
        var time = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, time);
        var first = BadModsReportFile.Read(path).Fingerprint;

        Written(Content + "other.pack\n");
        File.SetLastWriteTimeUtc(path, time);
        var longer = BadModsReportFile.Read(path).Fingerprint;

        File.SetLastWriteTimeUtc(path, time.AddSeconds(5));
        var later = BadModsReportFile.Read(path).Fingerprint;

        Assert.NotNull(first);
        Assert.NotEqual(first, longer);
        Assert.NotEqual(longer, later);
    }

    [Fact]
    public void Reading_leaves_the_file_untouched()
    {
        var path = Written(Content);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        var bytes = File.ReadAllBytes(path);
        var time = File.GetLastWriteTimeUtc(path);

        BadModsReportFile.Read(path);

        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(time, File.GetLastWriteTimeUtc(path));
    }
}
