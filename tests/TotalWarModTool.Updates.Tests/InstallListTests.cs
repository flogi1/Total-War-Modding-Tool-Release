namespace TotalWarModTool.Updates.Tests;

public sealed class InstallListTests : IDisposable
{
    private const string ListName = "twmt-install-files.txt";

    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Without_a_list_there_is_nothing()
    {
        Assert.Null(InstallList.Read(_temp.Path));
        Assert.Null(InstallList.Read(_temp.File("missing")));
    }

    [Theory]
    [InlineData("locales\r\nTotalWarModTool.exe\r\n")]
    [InlineData("locales\r\nTotalWarModTool.exe\r\ntwmt-install-files.txt\r\n")]
    [InlineData("TWMT-Install-Files.txt\r\nlocales\r\n TotalWarModTool.exe \r\nLOCALES\r\n")]
    public void The_list_adds_itself_once(string content)
    {
        File.WriteAllText(_temp.File(ListName), content);

        Assert.Equal(["locales", "TotalWarModTool.exe", ListName], InstallList.Read(_temp.Path));
    }

    [Fact]
    public void Unsafe_names_are_left_out()
    {
        File.WriteAllLines(_temp.File(ListName),
            ["..", ".", @"a\b", "a/b", @"C:\x", "C:x", ".update-backup", ".UPDATE-FAILED", "", "   ",
                "...", ".update-backup.", ".update-failed. ", "good.dll.", "good.dll"]);

        Assert.Equal(["good.dll", ListName], InstallList.Read(_temp.Path));
    }
}
