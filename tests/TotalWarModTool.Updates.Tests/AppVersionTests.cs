namespace TotalWarModTool.Updates.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("v0.1.0", 0, 1, 0)]
    [InlineData("V2.0", 2, 0, 0)]
    [InlineData("1.4.2-beta.1", 1, 4, 2)]
    [InlineData("1.4.2+abc123", 1, 4, 2)]
    [InlineData("1.2.3.4", 1, 2, 3)]
    public void TryParse_reads_valid_versions(string text, int major, int minor, int patch)
    {
        Assert.True(AppVersion.TryParse(text, out var version));
        Assert.Equal(new AppVersion(major, minor, patch), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("release")]
    [InlineData("1.x.3")]
    [InlineData("1.2.3.4.5")]
    [InlineData("-1.2.3")]
    public void TryParse_rejects_invalid_versions(string? text)
    {
        Assert.False(AppVersion.TryParse(text, out _));
    }

    [Fact]
    public void Comparison_is_numeric_not_textual()
    {
        Assert.True(new AppVersion(0, 10, 0) > new AppVersion(0, 9, 0));
        Assert.True(new AppVersion(1, 0, 0) > new AppVersion(0, 99, 99));
        Assert.True(new AppVersion(1, 2, 3) == new AppVersion(1, 2, 3));
        Assert.True(new AppVersion(1, 2, 3) >= new AppVersion(1, 2, 3));
        Assert.True(new AppVersion(1, 2, 3) <= new AppVersion(1, 2, 4));
        Assert.True(new AppVersion(1, 2, 3) < new AppVersion(1, 3, 0));
        Assert.Equal("1.2.3", new AppVersion(1, 2, 3).ToString());
    }
}
