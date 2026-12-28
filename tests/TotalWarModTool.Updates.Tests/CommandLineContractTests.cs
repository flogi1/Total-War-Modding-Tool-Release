namespace TotalWarModTool.Updates.Tests;

public class CommandLineContractTests
{
    private static readonly AppVersion Old = new(0, 1, 0);
    private static readonly AppVersion New = new(0, 2, 0);

    [Fact]
    public void The_call_of_the_update_mode_never_loses_a_parameter() => Assert.Equal(
        ["--apply-update", "--protocol", "1", "--target", @"C:\My Tools\Ä", "--wait-pid", "4711",
         "--from-version", "0.1.0", "--to-version", "0.2.0", "--lang", "de"],
        new ApplyUpdateArguments(1, @"C:\My Tools\Ä", 4711, new(0, 1, 0), new(0, 2, 0), "de").ToArguments());

    [Fact]
    public void The_call_of_the_app_after_an_update_never_loses_a_parameter()
    {
        Assert.Equal(["--update-applied", "0.2.0", "--update-from", "0.1.0"], UpdateStartArguments.ForApplied(new(0, 2, 0), new(0, 1, 0)));
        Assert.Equal(["--update-failed", "0.2.0", "--update-reason", "no-start-signal"],
            UpdateStartArguments.ForFailed(new(0, 2, 0), UpdateStopReason.NoStartSignal));
        Assert.Equal(["--update-cancelled", "0.2.0", "--update-reason", "cancelled"],
            UpdateStartArguments.ForCancelled(new(0, 2, 0), UpdateStopReason.CancelledByUser));
    }

    [Theory]
    [InlineData(UpdateStopReason.CancelledByUser, "cancelled")]
    [InlineData(UpdateStopReason.Elevated, "elevated")]
    [InlineData(UpdateStopReason.NotWritable, "not-writable")]
    [InlineData(UpdateStopReason.NoInstallList, "no-install-list")]
    [InlineData(UpdateStopReason.ForeignEntries, "foreign-entries")]
    [InlineData(UpdateStopReason.IncompleteBackup, "incomplete-backup")]
    [InlineData(UpdateStopReason.FileError, "file-error")]
    [InlineData(UpdateStopReason.StartFailed, "start-failed")]
    [InlineData(UpdateStopReason.NoStartSignal, "no-start-signal")]
    public void Every_reason_keeps_its_code(UpdateStopReason reason, string code)
    {
        Assert.Equal(["--update-failed", "0.2.0", "--update-reason", code], UpdateStartArguments.ForFailed(New, reason));
        Assert.Equal(reason, UpdateStartArguments.Parse(["--update-cancelled", "0.2.0", "--update-reason", code]).Reason);
    }

    [Fact]
    public void Every_reason_but_unknown_survives_the_round_trip()
    {
        foreach (var reason in Enum.GetValues<UpdateStopReason>().Where(r => r != UpdateStopReason.Unknown))
        {
            Assert.Equal(new UpdateStartInfo(null, null, New, null, reason),
                UpdateStartArguments.Parse(UpdateStartArguments.ForFailed(New, reason)));
            Assert.Equal(new UpdateStartInfo(null, null, null, New, reason),
                UpdateStartArguments.Parse(UpdateStartArguments.ForCancelled(New, reason)));
        }
    }

    [Fact]
    public void An_unknown_reason_is_not_written()
    {
        var args = UpdateStartArguments.ForFailed(New, UpdateStopReason.Unknown);

        Assert.Equal(["--update-failed", "0.2.0"], args);
        Assert.Equal(new UpdateStartInfo(null, null, New, null, UpdateStopReason.Unknown), UpdateStartArguments.Parse(args));
    }

    [Theory]
    [InlineData("--update-reason", "from-the-future")]
    [InlineData("--update-reason")]
    [InlineData]
    [InlineData("--new-in-v7", "value")]
    public void An_unknown_or_missing_reason_is_unknown_and_the_failure_is_kept(params string[] rest)
    {
        var info = UpdateStartArguments.Parse(["--update-failed", "0.2.0", .. rest]);

        Assert.Equal(new UpdateStartInfo(null, null, New, null, UpdateStopReason.Unknown), info);
        Assert.True(info.IsUpdateStart);
    }

    [Fact]
    public void The_start_after_a_successful_update_is_read_back_and_a_normal_start_is_no_update_start()
    {
        var info = UpdateStartArguments.Parse(UpdateStartArguments.ForApplied(New, Old));

        Assert.Equal(new UpdateStartInfo(New, Old, null, null, UpdateStopReason.Unknown), info);
        Assert.True(info.IsUpdateStart);
        Assert.False(UpdateStartArguments.Parse(["--something-else", "1.0.0"]).IsUpdateStart);
    }

    [Theory]
    [InlineData("de")]
    [InlineData(null)]
    public void The_call_of_the_update_mode_survives_the_round_trip(string? language)
    {
        var original = new ApplyUpdateArguments(1, @"C:\Program Files\Tool Ä", 4711, Old, New, language);

        Assert.Equal(original, ApplyUpdateArguments.Parse(original.ToArguments()));
    }

    [Fact]
    public void The_update_mode_ignores_unknown_parameters_and_normalizes_the_target()
    {
        var parsed = ApplyUpdateArguments.Parse([
            "--apply-update", "--new-in-v7", "value", "--protocol", "2", "--flag", "--target", @"C:\Tool\",
            "--wait-pid", "12", "--from-version", "0.1.0", "--to-version", "0.2.0"]);

        Assert.Equal(new ApplyUpdateArguments(2, @"C:\Tool", 12, Old, New, null), parsed);
    }

    // The app writes the whole value to the log when it cannot show the result.
    [Fact]
    public void The_start_info_as_text_names_kind_version_and_reason()
    {
        var text = UpdateStartArguments.Parse(UpdateStartArguments.ForFailed(New, UpdateStopReason.FileError)).ToString();

        Assert.Contains($"Failed = {New},", text);
        Assert.Contains("Reason = FileError", text);
    }

    [Theory]
    [InlineData("--protocol", "0")]
    [InlineData("--target", "relative")]
    [InlineData("--wait-pid", "x")]
    [InlineData("--from-version", "old")]
    [InlineData("--to-version", "new")]
    public void The_update_mode_rejects_invalid_values(string name, string value)
    {
        var options = new Dictionary<string, string>
        {
            ["--protocol"] = "1", ["--target"] = @"C:\Tool", ["--wait-pid"] = "12", ["--from-version"] = "0.1.0", ["--to-version"] = "0.2.0",
        };
        Assert.NotNull(ApplyUpdateArguments.Parse(Call(options)));

        options[name] = value;

        Assert.Null(ApplyUpdateArguments.Parse(Call(options)));
    }

    [Fact]
    public void Another_command_line_is_no_call_of_the_update_mode()
    {
        Assert.Null(ApplyUpdateArguments.Parse([]));
        Assert.Null(ApplyUpdateArguments.Parse(["--other", "--protocol", "1"]));
    }

    private static List<string> Call(Dictionary<string, string> options) =>
        [ApplyUpdateArguments.Switch, .. options.SelectMany(o => new[] { o.Key, o.Value })];
}
