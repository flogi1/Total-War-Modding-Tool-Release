namespace TotalWarModTool.App.Tests;

public class ProgramTests
{
    [Fact] public void The_program_starts_in_its_own_main() =>
        Assert.Equal(typeof(Program), typeof(App).Assembly.EntryPoint!.DeclaringType);

    [Theory]
    [InlineData(true, "--apply-update")]
    [InlineData(true, "--apply-update", "--protocol", "1")]
    [InlineData(false)]
    [InlineData(false, "--update-applied", "--apply-update")]
    [InlineData(false, "--update-applied", "0.2.0")]
    public void Only_the_first_argument_asks_for_the_update_mode(bool expected, params string[] args) =>
        Assert.Equal(expected, UpdateMode.IsRequested(args));
}
