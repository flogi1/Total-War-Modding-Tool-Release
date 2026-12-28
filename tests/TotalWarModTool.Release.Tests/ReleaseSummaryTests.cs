using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

public sealed class ReleaseSummaryTests
{
    [Fact]
    public void The_summary_names_everything_that_goes_out_and_what_stays()
    {
        var folder = Path.Combine("C:", "somewhere", "release-output", "0.2.0");
        (string, long)[] files =
        [
            (Path.Combine(folder, "TotalWarModTool-0.2.0-win-x64.zip"), 64_172_851),
            (Path.Combine(folder, "update-manifest.json"), 2_048),
            (Path.Combine(folder, "update-manifest.json.sig"), 88),
        ];

        var text = ReleaseSummary.Text(new AppVersion(0, 2, 0), "alice/public-tool", files, "New\r\n- A first thing\r\n");

        Assert.Contains("v0.2.0", text);
        Assert.Contains("alice/public-tool", text);
        Assert.Contains("TotalWarModTool-0.2.0-win-x64.zip (61,2 MB)", text);
        Assert.Contains("update-manifest.json (2,0 KB)", text);
        Assert.Contains("update-manifest.json.sig (88 Bytes)", text);
        Assert.Contains($"{ReleaseProduct.PublicName} <{ReleaseProduct.PublicEmail}>", text);
        Assert.Contains(string.Join(", ", RootEntries.Private), text);
        Assert.Contains("- A first thing", text);
        Assert.Contains("kein Zurück", text);
        Assert.DoesNotContain("somewhere", text);
    }
}
