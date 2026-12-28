using System.IO.Compression;

namespace TotalWarModTool.Updates.Tests;

public class ReleasePackagingTests
{
    [Fact]
    public void The_zip_has_its_files_at_the_root_and_lists_the_top_entries()
    {
        using var temp = new TempDir();
        var folder = temp.File("publish");
        Directory.CreateDirectory(Path.Combine(folder, "locales"));
        File.WriteAllText(Path.Combine(folder, "locales", "en.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "TotalWarModTool.exe"), "exe");
        File.WriteAllText(Path.Combine(folder, "a.dll"), "dll");
        File.WriteAllText(Path.Combine(folder, "twmt-install-files.txt"), "stale");
        var zipPath = temp.File("package.zip");
        File.WriteAllText(zipPath, "old package");

        ReleasePackaging.CreateZip(folder, zipPath);

        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Equal(
            ["TotalWarModTool.exe", "a.dll", "locales/en.json", "twmt-install-files.txt"],
            zip.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));
        string[] installed = ["a.dll", "locales", "TotalWarModTool.exe"];
        Assert.Equal(installed, File.ReadAllLines(Path.Combine(folder, "twmt-install-files.txt")));
        using var list = new StreamReader(zip.GetEntry("twmt-install-files.txt")!.Open());
        Assert.Equal(installed, list.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }
}
