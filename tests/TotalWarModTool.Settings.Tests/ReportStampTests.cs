namespace TotalWarModTool.Settings.Tests;

public class ReportStampTests
{
    [Fact] public void File_text_round_trips()
    {
        var time = new DateTime(2026, 12, 22, 17, 41, 3, DateTimeKind.Utc).AddTicks(1234567);
        var stamp = new ReportStamp(142, time);
        Assert.Equal("142|2026-12-22T17:41:03.1234567Z", stamp.ToFileText());
        var parsed = ReportStamp.TryParse(stamp.ToFileText());
        Assert.Equal(stamp, parsed);
        // DateTime equality ignores the kind.
        Assert.Equal(DateTimeKind.Utc, parsed!.LastWriteTimeUtc.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("142")]
    [InlineData("x|2026-12-22T17:41:03Z")]
    [InlineData("-1|2026-12-22T17:41:03Z")]
    [InlineData("142|gestern")]
    [InlineData("142|2026-12-22T17:41:03")]
    public void Other_text_is_no_stamp(string? text) => Assert.Null(ReportStamp.TryParse(text));
}
