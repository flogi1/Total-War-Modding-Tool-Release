using TotalWarModTool.Localization;

namespace TotalWarModTool.App.Tests;

public class CrashDialogViewModelTests
{
    private readonly UiText _ui = new(Path.Combine(RepoRoot.Find(), "locales"));
    private readonly FakeAppLog _log = new();
    private readonly AppTexts _texts;
    private readonly List<string> _done = [];
    private bool _running;
    private Exception? _failure;
    private bool _backup;
    private Exception? _backupFailure;

    public CrashDialogViewModelTests() => _texts = new AppTexts(_ui);

    private CrashActions Actions() => new(
        () => Act("log"),
        text => Act("copy " + text),
        address => Act("open " + address),
        () => Act("end"),
        () => _running,
        () => _backupFailure is null ? _backup : throw _backupFailure);

    private void Act(string what)
    {
        if (_failure is not null)
        {
            throw _failure;
        }

        _done.Add(what);
    }

    private CrashDialogViewModel Create(bool fatal = false) =>
        new(_texts, new CrashInfo("the details", "https://github.com/owner/name/issues/new?title=old", fatal), Actions(), _log);

    [Fact] public void The_buttons_act_on_this_error()
    {
        var viewModel = Create();

        viewModel.OpenLogCommand.Execute(null);
        viewModel.CopyDetailsCommand.Execute(null);
        viewModel.ReportCommand.Execute(null);
        viewModel.ExitCommand.Execute(null);

        Assert.Equal(["log", "copy the details", "open https://github.com/owner/name/issues/new?title=old", "end"], _done);
        Assert.Equal((null, 0), (viewModel.Problem, _log.Errors.Count));
    }

    [Fact] public void Exit_is_only_there_when_the_error_is_not_fatal()
    {
        Assert.True(Create().CanSeeExit);

        var fatal = Create(fatal: true);
        fatal.ExitCommand.Execute(null);

        Assert.Equal((false, false), (fatal.CanSeeExit, fatal.CanExit));
        Assert.Empty(_done);
    }

    [Fact] public void Exit_is_locked_while_an_operation_runs_and_says_why()
    {
        _running = true;
        var viewModel = Create();
        Assert.Equal((false, false, _texts.CrashExitBusy), (viewModel.CanExit, viewModel.ExitCommand.CanExecute(null), viewModel.ExitToolTip));

        var changed = new List<string?>();
        var commandChanges = 0;
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        viewModel.ExitCommand.CanExecuteChanged += (_, _) => commandChanges++;
        _running = false;
        viewModel.Refresh();

        Assert.Equal((true, true, _texts.CrashExitToolTip), (viewModel.CanExit, viewModel.ExitCommand.CanExecute(null), viewModel.ExitToolTip));
        Assert.Contains(nameof(CrashDialogViewModel.CanExit), changed);
        Assert.Contains(nameof(CrashDialogViewModel.ExitToolTip), changed);
        Assert.Equal(1, commandChanges);

        viewModel.Refresh();                                                // nothing changed: nothing is raised
        Assert.Equal(1, commandChanges);
    }

    [Fact] public void Exit_checks_the_operation_again_when_it_is_clicked()
    {
        var viewModel = Create();

        _running = true;                                                    // started after the last refresh
        viewModel.ExitCommand.Execute(null);

        Assert.Empty(_done);
        Assert.False(viewModel.CanExit);
    }

    [Fact] public void After_the_switch_everything_is_about_the_new_error()
    {
        var viewModel = Create();
        _failure = new InvalidOperationException("locked");
        viewModel.CopyDetailsCommand.Execute(null);
        _failure = null;

        viewModel.SwitchToFatal(new CrashInfo("new details", "https://github.com/owner/name/issues/new?title=new", true));
        viewModel.ReportCommand.Execute(null);

        Assert.Equal((_texts.CrashFatalMessage, "new details", false, false), (viewModel.Message, viewModel.Details, viewModel.CanSeeExit, viewModel.CanExit));
        Assert.Equal(["open https://github.com/owner/name/issues/new?title=new"], _done);
        Assert.Null(viewModel.Problem);
    }

    [Fact] public void A_clipboard_that_is_held_is_said_in_the_dialog() =>
        AssertProblem(viewModel => viewModel.CopyDetailsCommand, () => _texts.CrashCopyFailed);

    [Fact] public void A_log_folder_that_does_not_open_is_said_in_the_dialog() =>
        AssertProblem(viewModel => viewModel.OpenLogCommand, () => _texts.CrashOpenLogFailed);

    [Fact] public void A_browser_that_does_not_start_names_the_short_address() =>
        AssertProblem(viewModel => viewModel.ReportCommand, () => _texts.CrashReportFailed("https://github.com/owner/name/issues/new"));

    private void AssertProblem(Func<CrashDialogViewModel, System.Windows.Input.ICommand> command, Func<string> expected)
    {
        var viewModel = Create();
        _failure = new InvalidOperationException("no");

        command(viewModel).Execute(null);

        Assert.Equal(expected(), viewModel.Problem);
        Assert.Single(_log.Errors);
    }

    [Fact] public void A_later_success_clears_the_problem()
    {
        var viewModel = Create();
        _failure = new InvalidOperationException("no");
        viewModel.CopyDetailsCommand.Execute(null);
        _failure = null;

        viewModel.CopyDetailsCommand.Execute(null);

        Assert.Null(viewModel.Problem);
    }

    [Fact] public void The_backup_line_names_the_interval_of_the_backup()
    {
        var seconds = " " + (int)RecoveryController.Interval.TotalSeconds;
        var inline = new AppTexts(new UiText(@"X:\none"));

        Assert.Contains(seconds + " seconds", inline.CrashBackup, StringComparison.Ordinal);
        _ui.Load("en");
        Assert.Contains(seconds + " seconds", _texts.CrashBackup, StringComparison.Ordinal);
        _ui.Load("de");
        Assert.Contains(seconds + " Sekunden", _texts.CrashBackup, StringComparison.Ordinal);
    }

    private static string WithBackupLine(string message) =>
        message + Environment.NewLine + "Unsaved changes are backed up every 30 seconds.";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_message_names_the_backup_in_both_dialogs(bool fatal)
    {
        _backup = true;
        var viewModel = Create(fatal);

        Assert.Equal(WithBackupLine(fatal ? _texts.CrashFatalMessage : _texts.CrashMessage), viewModel.Message);

        viewModel.SwitchToFatal(new CrashInfo("new", "https://example.invalid", true));
        Assert.Equal(WithBackupLine(_texts.CrashFatalMessage), viewModel.Message);
    }

    [Fact] public void The_backup_is_looked_at_again_at_the_switch()
    {
        _backup = true;
        var viewModel = Create();
        _backup = false;

        viewModel.SwitchToFatal(new CrashInfo("new", "https://example.invalid", true));

        Assert.Equal(_texts.CrashFatalMessage, viewModel.Message);
    }

    [Fact] public void Without_a_working_backup_the_old_texts_stay()
    {
        var viewModel = Create();

        Assert.Equal((_texts.CrashMessage, _texts.CrashExitToolTip), (viewModel.Message, viewModel.ExitToolTip));
        Assert.Equal("Ends the app at once. Unsaved changes are lost.", viewModel.ExitToolTip);
    }

    [Fact] public void The_tool_tip_of_exit_names_the_last_backup()
    {
        _backup = true;

        Assert.Equal("Ends the app at once. Changes since the last backup are lost.", Create().ExitToolTip);
    }

    [Fact] public void A_running_operation_still_wins_the_tool_tip()
    {
        _backup = true;
        _running = true;

        Assert.Equal(_texts.CrashExitBusy, Create().ExitToolTip);
    }

    [Fact] public void A_backup_state_that_cannot_be_read_counts_as_none()
    {
        _backupFailure = new InvalidOperationException("gone");

        var viewModel = Create();

        Assert.Equal((_texts.CrashMessage, _texts.CrashExitToolTip), (viewModel.Message, viewModel.ExitToolTip));
        Assert.Single(_log.Errors);

        viewModel.SwitchToFatal(new CrashInfo("new", "https://example.invalid", true));
        Assert.Equal(_texts.CrashFatalMessage, viewModel.Message);
        Assert.Equal(2, _log.Errors.Count);
    }

    [Fact] public void The_problem_follows_a_language_change()
    {
        var viewModel = Create();
        _failure = new InvalidOperationException("no");
        viewModel.OpenLogCommand.Execute(null);
        var changed = 0;
        viewModel.PropertyChanged += (_, _) => changed++;

        _ui.Load("de");

        Assert.Equal("Der Log-Ordner ließ sich nicht öffnen.", viewModel.Problem);
        Assert.StartsWith("Total War Modding Tool ist auf", viewModel.Message);
        Assert.True(changed > 0);

        viewModel.Detach();
        changed = 0;
        _ui.Load("en");
        Assert.Equal(0, changed);
    }
}
