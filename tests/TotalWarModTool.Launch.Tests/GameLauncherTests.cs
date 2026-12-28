using System.Text;
using TotalWarModTool.GameProfiles;

namespace TotalWarModTool.Launch.Tests;

public sealed class GameLauncherTests
{
    private static readonly LaunchProfile Wh3Launch = new(
        "Warhammer3.exe",
        ";",
        "script/enable_console_logging",
        ["movies/epilepsy_warning/epilepsy_warning_en.ca_vp8", "movies/gam_int.ca_vp8"]);

    private static readonly UsedMods Mods = new([@"D:\ws\1"], ["a.pack"]);

    private static string CreateExe(TempDir dir)
    {
        File.WriteAllBytes(dir.File("Warhammer3.exe"), []);
        return dir.File("Warhammer3.exe");
    }

    [Fact]
    public void PreCheck_reports_steam_first_then_game()
    {
        Assert.Equal(LaunchPreCheck.SteamNotRunning, GameLauncher.PreCheck(new FakeProcessRunner(), Wh3Launch));
        Assert.Equal(LaunchPreCheck.SteamNotRunning, GameLauncher.PreCheck(new FakeProcessRunner { Running = { "Warhammer3" } }, Wh3Launch));
        Assert.Equal(LaunchPreCheck.GameRunning, GameLauncher.PreCheck(new FakeProcessRunner { Running = { "steam", "Warhammer3" } }, Wh3Launch));
        Assert.Equal(LaunchPreCheck.Ok, GameLauncher.PreCheck(new FakeProcessRunner { Running = { "steam" } }, Wh3Launch));
    }

    [Fact]
    public void WriteModList_writes_used_mods_utf8_without_bom_and_no_temp_file()
    {
        using var dir = new TempDir();

        Assert.Equal("used_mods.txt", GameLauncher.WriteModList(dir.Path, new UsedMods([@"D:\ws\1"], ["a.pack"])));

        var bytes = File.ReadAllBytes(dir.File("used_mods.txt"));
        Assert.Equal(Encoding.UTF8.GetBytes("add_working_directory \"D:\\ws\\1\";\nmod \"a.pack\";\n"), bytes);
        Assert.Empty(Directory.GetFiles(dir.Path, "*.twmt-tmp"));
    }

    [Fact]
    public void WriteModList_falls_back_to_my_mods_when_used_mods_is_locked()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("used_mods.txt"), "old");
        using var held = new FileStream(dir.File("used_mods.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Equal("my_mods.txt", GameLauncher.WriteModList(dir.Path, Mods));

        Assert.Equal("add_working_directory \"D:\\ws\\1\";\nmod \"a.pack\";\n", File.ReadAllText(dir.File("my_mods.txt")));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.twmt-tmp"));
    }

    [Fact]
    public void WriteModList_throws_when_both_files_are_locked()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("used_mods.txt"), "old");
        File.WriteAllText(dir.File("my_mods.txt"), "old");
        using var first = new FileStream(dir.File("used_mods.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var second = new FileStream(dir.File("my_mods.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var error = Record.Exception(() => GameLauncher.WriteModList(dir.Path, Mods));

        Assert.True(error is IOException or UnauthorizedAccessException, "Expected IOException or UnauthorizedAccessException but got " + error);
        Assert.Empty(Directory.GetFiles(dir.Path, "*.twmt-tmp"));
    }

    [Fact]
    public void Launch_writes_the_list_and_starts_the_exe_with_one_argument()
    {
        using var dir = new TempDir();
        var exe = CreateExe(dir);
        var runner = new FakeProcessRunner { NextStart = new ProcessStart(true, null, null) };

        var result = GameLauncher.Launch(dir.Path, Wh3Launch, Mods, runner);

        Assert.Equal((LaunchOutcome.Started, "used_mods.txt"), (result.Outcome, result.ModListFileName));
        Assert.Equal((exe, "used_mods.txt;", dir.Path, TimeSpan.FromSeconds(1.5)), runner.Calls.Single());
        Assert.True(File.Exists(dir.File("used_mods.txt")));
    }

    [Fact]
    public void Launch_without_exe_writes_nothing()
    {
        using var dir = new TempDir();
        var runner = new FakeProcessRunner();

        var result = GameLauncher.Launch(dir.Path, Wh3Launch, Mods, runner);

        Assert.Equal(LaunchOutcome.ExecutableMissing, result.Outcome);
        Assert.Empty(runner.Calls);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void Launch_reports_an_early_exit_with_its_code_and_keeps_the_list()
    {
        using var dir = new TempDir();
        CreateExe(dir);
        var runner = new FakeProcessRunner { NextStart = new ProcessStart(false, 1, null) };

        var result = GameLauncher.Launch(dir.Path, Wh3Launch, Mods, runner);

        Assert.Equal((LaunchOutcome.ExitedEarly, 1, "used_mods.txt"), (result.Outcome, result.ExitCode, result.ModListFileName));
        Assert.True(File.Exists(dir.File("used_mods.txt")));
    }

    [Fact]
    public void Launch_reports_a_start_failure_with_its_error()
    {
        using var dir = new TempDir();
        CreateExe(dir);
        var runner = new FakeProcessRunner { NextStart = new ProcessStart(false, null, "access denied") };

        var result = GameLauncher.Launch(dir.Path, Wh3Launch, Mods, runner);

        Assert.Equal((LaunchOutcome.StartFailed, "access denied"), (result.Outcome, result.Detail));
    }

    [Fact]
    public void Launch_treats_an_early_exit_with_code_zero_as_started()
    {
        using var dir = new TempDir();
        CreateExe(dir);
        var runner = new FakeProcessRunner { NextStart = new ProcessStart(false, 0, null) };

        var result = GameLauncher.Launch(dir.Path, Wh3Launch, Mods, runner);

        Assert.Equal((LaunchOutcome.Started, "used_mods.txt"), (result.Outcome, result.ModListFileName));
    }

    [Fact]
    public void Launch_maps_an_unusable_name_to_ModListUnwritable()
    {
        using var dir = new TempDir();
        CreateExe(dir);
        var runner = new FakeProcessRunner();

        var result = GameLauncher.Launch(dir.Path, Wh3Launch, new UsedMods([], ["a..b.pack"]), runner);

        Assert.Equal(LaunchOutcome.ModListUnwritable, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.Detail));
        Assert.Empty(runner.Calls);
        Assert.False(File.Exists(dir.File("used_mods.txt")));
        Assert.False(File.Exists(dir.File("my_mods.txt")));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.twmt-tmp"));
    }
}
