using TotalWarModTool.Localization;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App.Tests;

public sealed class UpdateModeSessionTests : IDisposable
{
    private const string LogDirectory = @"X:\updates";

    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));

    private readonly TempDir _temp = new();
    private readonly FakeView _view = new();
    private readonly FakeAppLog _log = new();
    private readonly UpdatePaths _paths;

    public UpdateModeSessionTests() => _paths = new UpdatePaths(_temp.File("updates"), _temp.File("program"));

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(UpdateRunnerPhase.Waiting, 2, "Waiting for open windows of the program: 2. Please close them.")]
    [InlineData(UpdateRunnerPhase.Waiting, 0, "Waiting for another update to finish")]
    [InlineData(UpdateRunnerPhase.Swapping, 0, "Replacing the files")]
    [InlineData(UpdateRunnerPhase.Starting, 0, "Starting the new version")]
    [InlineData(UpdateRunnerPhase.Checking, 0, "Waiting until the new version is ready")]
    [InlineData(UpdateRunnerPhase.RollingBack, 0, "The update failed, the old version is being restored")]
    public async Task Every_phase_shows_its_text(UpdateRunnerPhase phase, int waitingFor, string expected)
    {
        await Session((ui, _) =>
        {
            ui.Status(phase, waitingFor);
            return Task.FromResult(ApplyOutcome.Applied);
        }).RunAsync();

        Assert.Equal([expected], _view.Texts);
    }

    [Theory]
    [InlineData(UpdateRunnerPhase.Swapping)]
    [InlineData(UpdateRunnerPhase.Starting)]
    [InlineData(UpdateRunnerPhase.Checking)]
    [InlineData(UpdateRunnerPhase.RollingBack)]
    public async Task From_the_swap_on_cancel_is_off_and_the_session_is_held(UpdateRunnerPhase phase)
    {
        var run = new ControlledRun();
        var session = Session(run.RunAsync);
        Assert.False(session.MustNotEnd);

        var course = session.RunAsync();
        run.Ui.Status(UpdateRunnerPhase.Waiting, 1);
        Assert.False(session.MustNotEnd);
        Assert.False(_view.CancelDisabled);

        run.Ui.Status(phase, 0);
        Assert.True(session.MustNotEnd);
        Assert.True(_view.CancelDisabled);

        run.End.SetResult(ApplyOutcome.Applied);
        await course;
        Assert.False(session.MustNotEnd);
    }

    [Fact] public async Task The_session_is_held_even_if_the_window_fails_at_the_swap()
    {
        var run = new ControlledRun();
        var session = Session(run.RunAsync);
        var course = session.RunAsync();
        _view.OnDisableCancel = () => throw new InvalidOperationException("window");

        Assert.Throws<InvalidOperationException>(() => run.Ui.Status(UpdateRunnerPhase.Swapping, 0));

        Assert.True(session.MustNotEnd);
        run.End.SetResult(ApplyOutcome.Applied);
        await course;
    }

    // Up to 10 s can pass without a new phase, so the window itself has to say that the cancel was accepted.
    [Fact] public async Task A_cancel_reaches_the_run_while_it_waits()
    {
        var run = new ControlledRun();
        var session = Session(run.RunAsync);
        var course = session.RunAsync();
        run.Ui.Status(UpdateRunnerPhase.Waiting, 1);

        session.RequestCancel();
        session.RequestCancel();
        run.Ui.Status(UpdateRunnerPhase.Waiting, 1);

        Assert.True(run.Cancellation.IsCancellationRequested);
        Assert.True(_view.CancelDisabled);
        Assert.Equal(["Waiting for open windows of the program: 1. Please close them.", "Cancelling"], _view.Texts);
        Assert.False(session.MustNotEnd);
        run.End.SetResult(ApplyOutcome.Cancelled);
        Assert.Equal(1, await course);
    }

    [Fact] public async Task After_the_swap_has_begun_a_cancel_does_nothing()
    {
        var run = new ControlledRun();
        var session = Session(run.RunAsync);
        var course = session.RunAsync();
        run.Ui.Status(UpdateRunnerPhase.Swapping, 0);

        session.RequestCancel();

        Assert.False(run.Cancellation.IsCancellationRequested);
        Assert.Equal(["Replacing the files"], _view.Texts);
        run.End.SetResult(ApplyOutcome.Applied);
        Assert.Equal(0, await course);
    }

    [Theory]
    [InlineData(3, "Windows of the program are still open: 3. The update waits until they are closed.")]
    [InlineData(0, "Another update of this program is still running.")]
    public async Task The_question_names_the_open_windows_or_the_other_update(int count, string expected)
    {
        var run = new ControlledRun();
        var course = Session(run.RunAsync).RunAsync();

        _view.KeepWaiting = true;
        Assert.True(await run.Ui.KeepWaitingAsync(count));

        Assert.Equal([expected], _view.Questions);
        Assert.False(run.Cancellation.IsCancellationRequested);
        run.End.SetResult(ApplyOutcome.Applied);
        await course;
    }

    [Fact] public async Task A_cancel_as_the_answer_is_shown_as_accepted()
    {
        var run = new ControlledRun();
        var course = Session(run.RunAsync).RunAsync();

        _view.KeepWaiting = false;
        Assert.False(await run.Ui.KeepWaitingAsync(1));

        Assert.Equal(["Cancelling"], _view.Texts);
        Assert.True(_view.CancelDisabled);
        run.End.SetResult(ApplyOutcome.Cancelled);
        await course;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_rollback_tells_where_the_old_version_is(bool incompleteBackup)
    {
        if (incompleteBackup)
        {
            Directory.CreateDirectory(_paths.BackupFolder);
            File.WriteAllText(_paths.IncompleteMarker, "");
            File.WriteAllText(Path.Combine(_paths.BackupFolder, "old.dll"), "");
        }

        var code = await Session((_, _) => Task.FromResult(ApplyOutcome.RollbackFailed)).RunAsync();

        Assert.Equal(3, code);
        Assert.Equal(
            [incompleteBackup ? Texts.UpdateApplyOldInBackup(_paths.BackupFolder, LogDirectory) : Texts.UpdateApplyNewInPlace(_paths.InstallFolder, LogDirectory)],
            _view.Errors);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_unexpected_error_says_that_nothing_was_changed(bool beforeTheFirstAwait)
    {
        var error = new IOException("disk");

        var code = await Session((_, _) => beforeTheFirstAwait ? throw error : Task.FromException<ApplyOutcome>(error)).RunAsync();

        Assert.Equal(4, code);
        Assert.Equal([Texts.UpdateApplyUnexpected(LogDirectory)], _view.Errors);
        Assert.Same(error, Assert.Single(_log.Exceptions));
    }

    [Theory]
    [InlineData(ApplyOutcome.Applied, 0)]
    [InlineData(ApplyOutcome.Cancelled, 1)]
    [InlineData(ApplyOutcome.RolledBack, 2)]
    public async Task The_other_outcomes_say_nothing(ApplyOutcome outcome, int expected)
    {
        Assert.Equal(expected, await Session((_, _) => Task.FromResult(outcome)).RunAsync());
        Assert.Empty(_view.Errors);
    }

    // The error stays on the screen until somebody reads it; the computer may be shut down meanwhile, because the run is over.
    [Fact] public async Task While_an_error_is_shown_the_session_is_free()
    {
        var run = new ControlledRun();
        var session = Session(run.RunAsync);
        bool? heldDuringError = null;
        bool? endedDuringError = null;
        _view.OnShowError = () => (heldDuringError, endedDuringError) = (session.MustNotEnd, session.RunHasEnded);
        var course = session.RunAsync();
        run.Ui.Status(UpdateRunnerPhase.RollingBack, 0);
        Assert.False(session.RunHasEnded);

        run.End.SetResult(ApplyOutcome.RollbackFailed);
        await course;

        Assert.False(heldDuringError);
        Assert.True(endedDuringError);
    }

    [Fact] public async Task An_error_that_cannot_be_shown_keeps_the_exit_code()
    {
        _view.OnShowError = () => throw new InvalidOperationException("window");

        Assert.Equal(3, await Session((_, _) => Task.FromResult(ApplyOutcome.RollbackFailed)).RunAsync());

        Assert.Single(_log.Errors);
    }

    private UpdateModeSession Session(Func<IUpdateRunnerUi, CancellationToken, Task<ApplyOutcome>> run) =>
        new(run, _view, _paths, LogDirectory, _log, Texts);

    /// <summary>A run that a test moves on step by step.</summary>
    private sealed class ControlledRun
    {
        public TaskCompletionSource<ApplyOutcome> End { get; } = new();

        public IUpdateRunnerUi Ui { get; private set; } = null!;

        public CancellationToken Cancellation { get; private set; }

        public Task<ApplyOutcome> RunAsync(IUpdateRunnerUi ui, CancellationToken cancellation)
        {
            Ui = ui;
            Cancellation = cancellation;
            return End.Task;
        }
    }

    private sealed class FakeView : IUpdateModeView
    {
        public List<string> Texts { get; } = [];

        public List<string> Questions { get; } = [];

        public List<string> Errors { get; } = [];

        public bool CancelDisabled { get; private set; }

        public bool KeepWaiting { get; set; }

        public Action? OnDisableCancel { get; set; }

        public Action? OnShowError { get; set; }

        public void ShowText(string text) => Texts.Add(text);

        public void DisableCancel()
        {
            OnDisableCancel?.Invoke();
            CancelDisabled = true;
        }

        public bool AskKeepWaiting(string message)
        {
            Questions.Add(message);
            return KeepWaiting;
        }

        public void ShowError(string message)
        {
            OnShowError?.Invoke();
            Errors.Add(message);
        }
    }
}
