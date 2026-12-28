namespace TotalWarModTool.Updates.Tests;

public class ReadmeFilesTests
{
    [Fact]
    public void The_changelog_lives_in_the_readme_folder()
    {
        Assert.Equal(@"C:\app\Readme\Changelog.txt", ReadmeFiles.ChangelogIn(@"C:\app"));
    }
}
