namespace TotalWarModTool.App.Tests;

public class StartupGuardTests
{
    private static CrashHandler Create(FakeAppLog log, FakeCrashUi ui) =>
        new(log, new FakeTimeProvider(DateTimeOffset.UnixEpoch), "0.1.0", null, "owner/name", ui);

    // A start-up that fails before the main window exists would leave a process without any window. The failure is shown as fatal and
    // the app is asked to shut down with exit code 1.
    [Fact] public void Failing_composition_is_handled_as_fatal_and_requests_shutdown_with_exit_code_1()
    {
        var log = new FakeAppLog(); var ui = new FakeCrashUi(); var exitCodes = new List<int>();

        StartupGuard.Run(() => throw new InvalidOperationException("window failed"), Create(log, ui), exitCodes.Add);

        var info = Assert.Single(ui.Dialogs).Info;
        Assert.True(info.Fatal);
        Assert.Contains("Source: startup", info.Details); Assert.Contains("window failed", info.Details);
        Assert.Equal("Unhandled exception (source: startup).", Assert.Single(log.Errors));
        Assert.Equal([1], exitCodes);
    }

    // The dialog is modal: the handler returns when the user closed it. Only then may the shutdown be requested, so the user can read
    // that the app closes, and the exit code is the one of the failed start-up.
    [Fact] public void Shutdown_is_requested_after_the_handler_has_returned_with_exit_code_1()
    {
        var events = new List<string>();
        var ui = new FakeCrashUi { WhileShown = dialog => { events.Add("dialog shown"); dialog.Closed += (_, _) => events.Add("dialog closed"); } };
        var handler = Create(new FakeAppLog(), ui);

        StartupGuard.Run(() => throw new InvalidOperationException("window failed"), handler, code => events.Add($"shutdown {code}"));

        Assert.Equal(["dialog shown", "dialog closed", "shutdown 1"], events);
    }

    [Fact] public void Successful_composition_neither_shows_a_dialog_nor_requests_shutdown()
    {
        var log = new FakeAppLog(); var ui = new FakeCrashUi(); var exitCodes = new List<int>();
        var ran = 0;

        StartupGuard.Run(() => ran++, Create(log, ui), exitCodes.Add);

        Assert.Equal(1, ran);
        Assert.Empty(ui.Dialogs); Assert.Empty(exitCodes); Assert.Empty(log.Errors);
    }
}
