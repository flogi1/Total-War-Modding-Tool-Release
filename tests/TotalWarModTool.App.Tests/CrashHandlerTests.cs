using System.Threading;
using ThreadState = System.Threading.ThreadState;

namespace TotalWarModTool.App.Tests;

public class CrashHandlerTests
{
    private readonly FakeAppLog _log = new();
    private readonly FakeCrashUi _ui = new();

    private CrashHandler Create(TimeSpan? takeOverLimit = null) =>
        new(_log, new FakeTimeProvider(DateTimeOffset.UnixEpoch), "0.1.0", null, "owner/name", _ui,
            takeOverLimit ?? Timeout.InfiniteTimeSpan);

    private static Thread OnOtherThread(Action action)
    {
        var thread = new Thread(() => action()) { IsBackground = true };
        thread.Start();
        return thread;
    }

    // Waits until the thread blocks or has ended, and says whether it blocks.
    private static bool IsWaiting(Thread thread)
    {
        SpinWait.SpinUntil(() => (thread.ThreadState & (ThreadState.WaitSleepJoin | ThreadState.Stopped)) != 0);
        return (thread.ThreadState & ThreadState.Stopped) == 0;
    }

    [Fact] public void Handle_logs_and_shows_dialog_with_details()
    {
        Create().Handle(new IOException("disk"), CrashHandler.SourceTask);

        Assert.Single(_log.Errors);
        var info = Assert.Single(_ui.Dialogs).Info;
        Assert.Contains("Source: task", info.Details);
        Assert.Contains("System.IO.IOException: disk", info.Details);
        Assert.StartsWith("https://github.com/owner/name/issues/new?title=", info.ReportAddress);
    }

    [Fact] public void Handle_while_dialog_open_only_logs()
    {
        var handler = Create();
        _ui.WhileShown = _ => handler.Handle(new Exception("second"), CrashHandler.SourceUi);
        handler.Handle(new Exception("first"), CrashHandler.SourceUi);

        var dialog = Assert.Single(_ui.Dialogs);
        Assert.Equal((2, 0, 0), (_log.Errors.Count, dialog.Switches.Count, dialog.Waits));

        _ui.WhileShown = null;
        handler.Handle(new Exception("third"), CrashHandler.SourceUi);      // dialog closed again -> shown again
        Assert.Equal(2, _ui.Dialogs.Count);
    }

    [Fact] public void Handle_survives_a_failing_dialog()
    {
        _ui.FailShow = true;
        Create().Handle(new Exception("x"), CrashHandler.SourceAppDomain);

        Assert.Equal(2, _log.Errors.Count);        // the crash itself and the dialog failure
        Assert.Equal(0, _ui.Fallbacks);
    }

    // A fatal error (start-up failure, terminating exception) must not tell the user that they can keep working.
    [Fact] public void Handle_tells_the_dialog_when_the_error_is_fatal()
    {
        Create().Handle(new Exception("x"), CrashHandler.SourceStartup, fatal: true);
        Assert.True(Assert.Single(_ui.Dialogs).Info.Fatal);
    }

    [Fact] public void Handle_is_not_fatal_by_default()
    {
        Create().Handle(new Exception("x"), CrashHandler.SourceUi);
        Assert.False(Assert.Single(_ui.Dialogs).Info.Fatal);
    }

    [Fact] public void A_fatal_error_switches_the_open_dialog_and_waits()
    {
        var handler = Create();
        Thread? reporter = null;
        _ui.WhileShown = dialog =>
        {
            reporter = OnOtherThread(() => handler.Handle(new IOException("second"), CrashHandler.SourceAppDomain, fatal: true));
            _ui.AwaitPost();
            _ui.RunPosted();
            Assert.Contains("second", Assert.Single(dialog.Switches).Details);
            Assert.True(IsWaiting(reporter));
        };

        handler.Handle(new Exception("first"), CrashHandler.SourceUi);

        reporter!.Join();
        Assert.Single(_ui.Dialogs);
        Assert.Equal(0, _ui.Fallbacks);
    }

    [Fact] public void A_fatal_error_on_the_ui_thread_switches_the_open_dialog_and_waits()
    {
        var handler = Create();
        _ui.WhileShown = dialog => handler.Handle(new Exception("second"), CrashHandler.SourceStartup, fatal: true);

        handler.Handle(new Exception("first"), CrashHandler.SourceUi);

        var shown = Assert.Single(_ui.Dialogs);
        Assert.Equal((1, 1), (shown.Switches.Count, shown.Waits));
    }

    [Fact] public void A_fatal_error_while_the_dialog_closes_gets_a_new_dialog()
    {
        var handler = Create();
        _ui.WhileShown = dialog =>
        {
            if (_ui.Dialogs.Count == 1)
            {
                dialog.Closed += (_, _) => handler.Handle(new Exception("late"), CrashHandler.SourceAppDomain, fatal: true);
            }
        };

        handler.Handle(new Exception("first"), CrashHandler.SourceUi);

        Assert.Equal(2, _ui.Dialogs.Count);
        Assert.True(_ui.Dialogs[1].Info.Fatal);
        Assert.Empty(_ui.Dialogs[0].Switches);
    }

    [Fact] public void A_non_fatal_error_that_was_not_shown_yet_is_only_logged_when_a_fatal_one_comes_first()
    {
        var handler = Create();
        OnOtherThread(() => handler.Handle(new Exception("waiting"), CrashHandler.SourceTask)).Join();
        _ui.WhileShown = _ => _ui.RunPosted();

        handler.Handle(new Exception("fatal"), CrashHandler.SourceStartup, fatal: true);

        var dialog = Assert.Single(_ui.Dialogs);
        Assert.Equal((true, 0, 0, 2), (dialog.Info.Fatal, dialog.Switches.Count, dialog.Waits, _log.Errors.Count));
    }

    [Fact] public void A_non_fatal_error_of_another_thread_does_not_wait()
    {
        var handler = Create();

        OnOtherThread(() => handler.Handle(new Exception("x"), CrashHandler.SourceTask)).Join();

        Assert.Empty(_ui.Dialogs);
        _ui.RunPosted();
        Assert.False(Assert.Single(_ui.Dialogs).Info.Fatal);
    }

    [Fact] public void A_hanging_ui_thread_leads_to_the_plain_box()
    {
        var handler = Create(TimeSpan.Zero);

        OnOtherThread(() => handler.Handle(new Exception("x"), CrashHandler.SourceAppDomain, fatal: true)).Join();
        Assert.Equal(1, _ui.Fallbacks);

        _ui.RunPosted();                                                    // the UI thread recovers
        Assert.Empty(_ui.Dialogs);
    }

    [Fact] public void Never_both_when_the_ui_thread_takes_over()
    {
        var handler = Create();
        var reporter = OnOtherThread(() => handler.Handle(new Exception("x"), CrashHandler.SourceAppDomain, fatal: true));
        _ui.AwaitPost();

        _ui.RunPosted();

        reporter.Join();
        Assert.Equal((1, 0), (_ui.Dialogs.Count, _ui.Fallbacks));
    }

    [Fact] public void A_fatal_dialog_that_cannot_be_shown_falls_back()
    {
        _ui.FailShow = true;

        Create().Handle(new Exception("x"), CrashHandler.SourceStartup, fatal: true);

        Assert.Equal((1, 2), (_ui.Fallbacks, _log.Errors.Count));
    }

    [Fact] public void A_fatal_dialog_of_another_thread_that_cannot_be_shown_falls_back()
    {
        _ui.FailShow = true;
        var handler = Create();
        var reporter = OnOtherThread(() => handler.Handle(new Exception("x"), CrashHandler.SourceAppDomain, fatal: true));
        _ui.AwaitPost();

        _ui.RunPosted();

        reporter.Join();                                                    // the reporter comes back
        Assert.Equal(1, _ui.Fallbacks);
    }

    [Fact] public void A_second_fatal_error_waits_as_well()
    {
        var handler = Create();
        var first = OnOtherThread(() => handler.Handle(new Exception("first"), CrashHandler.SourceAppDomain, fatal: true));
        _ui.AwaitPost();
        Thread? second = null;
        _ui.WhileShown = _ =>
        {
            second = OnOtherThread(() => handler.Handle(new Exception("second"), CrashHandler.SourceAppDomain, fatal: true));
            _ui.AwaitPost();
            _ui.RunPosted();
            Assert.True(IsWaiting(first));
            Assert.True(IsWaiting(second));
        };

        _ui.RunPosted();

        first.Join();
        second!.Join();
        Assert.Single(_ui.Dialogs);
    }

    private sealed class UnprintableException : Exception
    {
        public override string ToString() => throw new InvalidOperationException("no text");
    }

    [Fact] public void A_report_that_cannot_be_built_does_not_stop_the_dialog()
    {
        Create().Handle(new UnprintableException(), CrashHandler.SourceUi);

        var info = Assert.Single(_ui.Dialogs).Info;
        Assert.Contains(nameof(UnprintableException), info.Details);
        Assert.Equal(2, _log.Errors.Count);
    }

    // ---- IsReporting: the backup of unsaved work pauses while an error is shown -------------------------------------------------

    [Fact] public void An_error_is_reported_until_its_message_is_closed()
    {
        var handler = Create();
        var during = new List<bool>();
        _ui.WhileShown = _ => during.Add(handler.IsReporting);
        Assert.False(handler.IsReporting);

        handler.Handle(new Exception("x"), CrashHandler.SourceUi);

        Assert.Equal([true], during);
        Assert.False(handler.IsReporting);
    }

    [Fact] public void An_error_from_another_thread_is_reported_at_once()
    {
        var handler = Create();

        var thread = OnOtherThread(() => handler.Handle(new Exception("x"), CrashHandler.SourceTask));
        thread.Join();
        Assert.True(handler.IsReporting);

        _ui.RunPosted();

        Assert.False(handler.IsReporting);
    }

    [Fact] public void A_dialog_that_cannot_be_shown_ends_the_reporting()
    {
        var handler = Create();
        _ui.FailShow = true;

        handler.Handle(new Exception("x"), CrashHandler.SourceUi);

        Assert.False(handler.IsReporting);
    }

    [Fact] public void A_post_that_fails_ends_the_reporting()
    {
        var handler = Create();
        _ui.FailPost = true;

        var thread = OnOtherThread(() => handler.Handle(new Exception("x"), CrashHandler.SourceTask));
        thread.Join();

        Assert.False(handler.IsReporting);
    }

    [Fact] public void With_two_errors_the_reporting_ends_with_the_dialog()
    {
        var handler = Create();
        var after = new List<bool>();
        _ui.WhileShown = _ =>
        {
            handler.Handle(new Exception("second"), CrashHandler.SourceUi);
            after.Add(handler.IsReporting);
        };

        handler.Handle(new Exception("first"), CrashHandler.SourceUi);

        Assert.Equal([true], after);
        Assert.False(handler.IsReporting);
    }
}
