namespace TotalWarModTool.App.Tests;

public class ToolEntryViewModelTests
{
    [Fact] public void The_command_is_disabled_while_a_reason_is_given()
    {
        string? reason = "no game";
        var entry = new ToolEntryViewModel(() => { }, () => reason, () => 0);
        Assert.Equal("no game", entry.DisabledReason);
        Assert.False(entry.OpenCommand.CanExecute(null));

        reason = null;
        Assert.Null(entry.DisabledReason);
        Assert.True(entry.OpenCommand.CanExecute(null));
    }

    [Fact] public void Refresh_reports_reason_and_badge_and_the_command_state()
    {
        var badge = 0;
        var entry = new ToolEntryViewModel(() => { }, () => null, () => badge);
        var changed = new List<string?>();
        var commandChanges = 0;
        entry.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        entry.OpenCommand.CanExecuteChanged += (_, _) => commandChanges++;

        badge = 3;
        entry.Refresh();

        Assert.Equal(3, entry.Badge);
        Assert.Equal([nameof(ToolEntryViewModel.DisabledReason), nameof(ToolEntryViewModel.Badge)], changed);
        Assert.Equal(1, commandChanges);
    }

    [Fact] public void Without_a_badge_the_count_is_zero() =>
        Assert.Equal(0, new ToolEntryViewModel(() => { }, () => null).Badge);

    [Fact] public void The_command_calls_open()
    {
        var opened = 0;
        var entry = new ToolEntryViewModel(() => opened++, () => null, () => 0);
        entry.OpenCommand.Execute(null);
        Assert.Equal(1, opened);
    }
}
