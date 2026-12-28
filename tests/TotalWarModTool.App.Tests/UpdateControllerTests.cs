using TotalWarModTool.Localization;
using TotalWarModTool.Operations;
using TotalWarModTool.Settings;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App.Tests;

public sealed class UpdateControllerTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly AppVersion Installed = new(0, 1, 0);
    private static readonly AppVersion Newer = new(0, 2, 0);
    private static readonly ReleaseInfo Release = new(Newer, "v0.2.0", "https://github.com/o/r/releases/tag/v0.2.0", []);
    private static readonly UpdateCheckResult Available = new(UpdateCheckStatus.UpdateAvailable, Release);

    private readonly TempDir _temp = new();
    private readonly UpdatePaths _paths;
    private readonly GlobalSettings _settings = new();
    private readonly FakeOperationRunner _runner = new();
    private readonly FakeUpdateDialogs _dialogs = new();
    private readonly UpdateOnClose _onClose = new();
    private readonly FakeAppLog _log = new();
    private readonly AppTexts _texts = new(new UiText(@"X:\none"));
    private readonly List<string> _opened = [];
    private readonly List<PreparedUpdate> _prepared = [];
    private int _checks;
    private int _prepares;
    private int _closes;

    private Func<Task<UpdateCheckResult>> _check = () => Task.FromResult(Available);
    private InstallProblem _installation = InstallProblem.None;
    private Func<PrepareResult>? _prepare;
    private Action<ReleaseInfo, IProgress<OperationProgress>, CancellationToken>? _onPrepare;
    private Action _closeWindow = () => { };
    private Action<string>? _openUrl;

    public UpdateControllerTests() => _paths = new UpdatePaths(_temp.File("updates"), _temp.File("program"));

    public void Dispose()
    {
        _onClose.Withdraw();
        _prepared.ForEach(update => update.Dispose());
        _temp.Dispose();
    }

    private UpdateController Controller(IOperationRunner? runner = null)
    {
        var services = new UpdateServices(
            _ =>
            {
                _checks++;
                return _check();
            },
            () => _installation,
            (release, progress, cancellation) =>
            {
                _prepares++;
                _onPrepare?.Invoke(release, progress, cancellation);
                return Task.FromResult(_prepare?.Invoke() ?? Prepared());
            },
            url =>
            {
                _openUrl?.Invoke(url);
                _opened.Add(url);
            });
        return new UpdateController(services, _paths, Installed, _settings, runner ?? _runner, _dialogs, _onClose,
            () =>
            {
                _closes++;
                _closeWindow();
            },
            @"X:\logs", _log, _texts, new FakeTimeProvider(Now));
    }

    // Holds the real lock, as the library does.
    private PrepareResult Prepared()
    {
        var updateLock = UpdateLock.TryAcquire(_paths);
        if (updateLock is null)
        {
            return new PrepareResult(null, UpdateProblem.AlreadyRunning);
        }

        var update = new PreparedUpdate(Newer, _temp.File("staging"), updateLock);
        _prepared.Add(update);
        return new PrepareResult(update, UpdateProblem.None);
    }

    private bool LockHeld => UpdateLock.IsHeld(_paths);

    // ---- search at start ----

    [Fact]
    public async Task Switched_off_nothing_is_asked()
    {
        _settings.CheckForUpdatesAtStart = false;
        var controller = Controller();

        await controller.CheckAtStartAsync();

        Assert.Equal(0, _checks);
        Assert.False(controller.Bar.IsVisible);
    }

    [Fact]
    public async Task Within_24_hours_nothing_is_asked()
    {
        _settings.LastUpdateCheck = Now.AddHours(-23);

        await Controller().CheckAtStartAsync();

        Assert.Equal(0, _checks);
    }

    [Fact]
    public async Task A_new_version_shows_the_bar()
    {
        var controller = Controller();

        await controller.CheckAtStartAsync();

        Assert.True(controller.Bar.IsVisible);
        Assert.True(controller.Bar.HasActions);
        Assert.Equal(_texts.UpdateBarAvailable("0.2.0", "0.1.0"), controller.Bar.Text);
        Assert.Equal(Now, _settings.LastUpdateCheck);
        Assert.Equal(0, _dialogs.Count);
        Assert.Empty(_runner.Titles);
    }

    [Fact]
    public async Task A_skipped_version_shows_no_bar_but_counts_as_a_search()
    {
        _settings.SkippedUpdateVersion = "0.2.0";
        var controller = Controller();

        await controller.CheckAtStartAsync();

        Assert.False(controller.Bar.IsVisible);
        Assert.Equal(Now, _settings.LastUpdateCheck);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_search_is_silent_and_is_repeated_at_the_next_start(bool throws)
    {
        _settings.LastUpdateCheck = Now.AddDays(-2);
        _check = throws
            ? () => throw new InvalidOperationException("broken")
            : () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.Failed, Problem: UpdateCheckProblem.Network, Detail: "offline"));
        var controller = Controller();

        await controller.CheckAtStartAsync();

        Assert.Equal(Now.AddDays(-2), _settings.LastUpdateCheck);
        Assert.Single(_log.Warnings);
        Assert.Equal(0, _dialogs.Count);
        Assert.False(controller.Bar.IsVisible);
    }

    [Theory]
    [InlineData("search still running")]
    [InlineData("search finished")]
    [InlineData("installation")]
    public async Task A_late_silent_result_does_not_replace_what_the_user_started(string started)
    {
        var silent = new TaskCompletionSource<UpdateCheckResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _check = () =>
        {
            asked.TrySetResult();
            return silent.Task;
        };
        var manual = new ManualOperationRunner();
        var stillRunning = started == "search still running";
        var controller = Controller(stillRunning ? manual : null);
        var atStart = controller.CheckAtStartAsync();
        await asked.Task;

        _check = () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate));
        var byHand = Task.CompletedTask;
        switch (started)
        {
            case "search still running":
                // The work of the manual runner ends only when the test says so.
                byHand = controller.CheckByHandAsync();
                break;
            case "search finished":
                await controller.CheckByHandAsync();
                break;
            default:
                await controller.InstallAsync(Release);
                break;
        }

        silent.SetResult(Available);
        await atStart;

        Assert.False(controller.Bar.IsVisible);
        Assert.Equal(Now, _settings.LastUpdateCheck);

        if (stillRunning)
        {
            manual.Complete();
        }

        await byHand;
        Assert.False(controller.Bar.IsVisible);
    }

    // ---- search by hand ----

    public static TheoryData<string> Outcomes => new() { "latest", "no release", "network", "status", "unreadable" };

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task Every_result_ends_with_a_message(string outcome)
    {
        var result = outcome switch
        {
            "latest" => new UpdateCheckResult(UpdateCheckStatus.UpToDate, Release),
            "no release" => new UpdateCheckResult(UpdateCheckStatus.UpToDate),
            "network" => new UpdateCheckResult(UpdateCheckStatus.Failed, Problem: UpdateCheckProblem.Network),
            "status" => new UpdateCheckResult(UpdateCheckStatus.Failed, Problem: UpdateCheckProblem.HttpStatus, Detail: "503"),
            _ => new UpdateCheckResult(UpdateCheckStatus.Failed, Problem: UpdateCheckProblem.Unreadable),
        };
        _check = () => Task.FromResult(result);
        _dialogs.PageAnswer = true;

        await Controller().CheckByHandAsync();

        var expected = outcome switch
        {
            "latest" => _texts.UpdateCheckUpToDate("0.1.0"),
            "no release" => _texts.UpdateCheckNoRelease,
            "network" => _texts.UpdateCheckNetwork,
            "status" => _texts.UpdateCheckStatus("503"),
            _ => _texts.UpdateCheckUnreadable,
        };
        Assert.Equal(expected, Assert.Single(outcome == "unreadable" ? _dialogs.PageOffers : _dialogs.Messages));
        Assert.Equal(1, _dialogs.Count);
        Assert.Equal(outcome == "unreadable" ? [UpdateProduct.ReleasesPage] : [], _opened);
        Assert.Equal(result.Status == UpdateCheckStatus.Failed ? null : Now, _settings.LastUpdateCheck);
        Assert.Equal(_texts.UpdateCheckRunning, Assert.Single(_runner.Titles));
    }

    [Fact]
    public async Task By_hand_a_skipped_version_is_shown()
    {
        _settings.SkippedUpdateVersion = "0.2.0";
        _settings.CheckForUpdatesAtStart = false;
        _settings.LastUpdateCheck = Now;
        var controller = Controller();

        await controller.CheckByHandAsync();

        Assert.True(controller.Bar.IsVisible);
        Assert.Equal(_texts.UpdateBarAvailable("0.2.0", "0.1.0"), Assert.Single(_dialogs.AvailableAsks));
        Assert.Equal(0, _prepares);
        Assert.Empty(_opened);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_answer_to_the_new_version_is_followed(bool install)
    {
        _dialogs.AvailableAnswer = install ? UpdateOffer.Install : UpdateOffer.ReleasePage;

        await Controller().CheckByHandAsync();

        Assert.Equal(install ? 1 : 0, _prepares);
        Assert.Equal(install ? [] : [Release.HtmlUrl], _opened);
    }

    [Fact]
    public async Task A_cancelled_search_says_nothing()
    {
        _runner.CancelAfterWork = true;
        var controller = Controller();

        await controller.CheckByHandAsync();

        Assert.Equal(0, _dialogs.Count);
        Assert.False(controller.Bar.IsVisible);
        Assert.Null(_settings.LastUpdateCheck);
    }

    // ---- bar ----

    [Fact]
    public async Task Skip_remembers_the_version_and_hides_the_bar()
    {
        var controller = Controller();
        await controller.CheckAtStartAsync();

        controller.Bar.SkipCommand.Execute(null);

        Assert.Equal("0.2.0", _settings.SkippedUpdateVersion);
        Assert.False(controller.Bar.IsVisible);
    }

    [Fact]
    public async Task Hide_remembers_nothing()
    {
        var controller = Controller();
        await controller.CheckAtStartAsync();

        controller.Bar.HideCommand.Execute(null);

        Assert.Null(_settings.SkippedUpdateVersion);
        Assert.False(controller.Bar.IsVisible);
    }

    [Fact]
    public async Task The_bar_offers_the_installation_and_the_page()
    {
        var controller = Controller();
        await controller.CheckAtStartAsync();

        controller.Bar.ReleasePageCommand.Execute(null);
        controller.Bar.InstallCommand.Execute(null);

        Assert.Equal([Release.HtmlUrl], _opened);
        Assert.Equal(1, _prepares);
    }

    [Fact]
    public void The_bar_text_follows_a_change_of_language()
    {
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales"));
        var texts = new AppTexts(ui);
        var bar = new UpdateBarViewModel(texts, _ => Task.CompletedTask, _ => { }, _ => { });
        bar.ShowAvailable(Release, Installed);
        var changed = new List<string?>();
        bar.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        ui.Load("de");

        Assert.Contains(nameof(bar.Text), changed);
        Assert.Equal(texts.UpdateBarAvailable("0.2.0", "0.1.0"), bar.Text);
        Assert.StartsWith("Version 0.2.0 ist", bar.Text);
    }

    // ---- installation ----

    public static TheoryData<InstallProblem> Problems =>
        new(Enum.GetValues<InstallProblem>().Where(problem => problem != InstallProblem.None).ToArray());

    [Theory]
    [MemberData(nameof(Problems))]
    public async Task An_installation_that_cannot_update_downloads_nothing(InstallProblem problem)
    {
        _installation = problem;
        _dialogs.PageAnswer = true;

        await Controller().InstallAsync(Release);

        Assert.Equal(0, _prepares);
        Assert.Empty(_runner.Titles);
        var reason = UpdateMessages.Of(_texts, problem, _paths);
        if (problem == InstallProblem.AlreadyRunning)
        {
            Assert.Equal(reason, Assert.Single(_dialogs.Messages));
            Assert.Empty(_opened);
        }
        else
        {
            Assert.Equal(_texts.UpdateOfferPage(reason), Assert.Single(_dialogs.PageOffers));
            Assert.Equal([Release.HtmlUrl], _opened);
        }
    }

    [Theory]
    [InlineData(UpdateProblem.BadSignature, false)]
    [InlineData(UpdateProblem.TestPackage, false)]
    [InlineData(UpdateProblem.FileError, false)]
    [InlineData(UpdateProblem.Network, true)]
    [InlineData(UpdateProblem.AlreadyRunning, true)]
    public async Task A_package_that_is_refused_gives_its_reason(UpdateProblem problem, bool plain)
    {
        _prepare = () => new PrepareResult(null, problem, "detail");

        await Controller().InstallAsync(Release);

        var reason = UpdateMessages.Of(_texts, problem, "detail");
        Assert.Equal(plain ? reason : _texts.UpdateOfferPage(reason), Assert.Single(plain ? _dialogs.Messages : _dialogs.PageOffers));
        Assert.Equal(1, _dialogs.Count);
    }

    [Fact]
    public async Task No_to_the_restart_releases_the_lock_and_keeps_the_bar()
    {
        var controller = Controller();
        await controller.CheckAtStartAsync();

        await controller.InstallAsync(Release);

        Assert.Equal(_texts.UpdateReadyMessage("0.2.0"), Assert.Single(_dialogs.RestartAsks));
        Assert.False(LockHeld);
        Assert.Equal(0, _closes);
        Assert.True(controller.Bar.IsVisible);
        Assert.Equal(_texts.UpdateDownloadTitle, Assert.Single(_runner.Titles));
    }

    [Fact]
    public async Task Yes_wishes_the_update_and_closes_the_window()
    {
        _dialogs.RestartAnswer = true;

        await Controller().InstallAsync(Release);

        Assert.Equal(1, _closes);
        Assert.True(LockHeld);
        _onClose.WindowClosed();
        var wanted = _onClose.Take();
        Assert.Same(Assert.Single(_prepared), wanted);
    }

    [Fact]
    public async Task A_cancel_that_comes_too_late_releases_the_lock()
    {
        var controller = Controller();
        _runner.CancelAfterWork = true;

        await controller.InstallAsync(Release);

        Assert.False(LockHeld);
        Assert.Equal(0, _dialogs.Count);

        await controller.InstallAsync(Release);

        Assert.Single(_dialogs.RestartAsks);
    }

    [Fact]
    public async Task The_download_gets_the_offered_release_shows_megabytes_and_can_be_cancelled()
    {
        var offered = Release with { TagName = "offered" };
        _check = () => Task.FromResult(Available with { Release = offered });
        _dialogs.AvailableAnswer = UpdateOffer.Install;
        ReleaseInfo? prepared = null;
        var cancelled = false;
        _onPrepare = (release, progress, cancellation) =>
        {
            prepared = release;
            Assert.False(cancellation.IsCancellationRequested);
            progress.Report(new OperationProgress(3 * 1024 * 1024, 10 * 1024 * 1024, "package.zip"));
            cancelled = cancellation.IsCancellationRequested;
            cancellation.ThrowIfCancellationRequested();
        };
        _runner.OnReport = (_, cancel) => cancel();

        await Controller().CheckByHandAsync();

        Assert.Same(offered, prepared);
        Assert.Equal([new OperationProgress(3, 10, _texts.UpdateDownloadMegabytes)], _runner.Reports);
        Assert.True(cancelled);
        Assert.Empty(_dialogs.RestartAsks);
        Assert.False(LockHeld);
    }

    [Fact]
    public async Task Every_click_prepares_again()
    {
        var controller = Controller();

        await controller.InstallAsync(Release);
        await controller.InstallAsync(Release);

        Assert.Equal(2, _prepares);
        Assert.Equal(2, _dialogs.RestartAsks.Count);
    }

    [Fact]
    public async Task While_an_operation_runs_nothing_starts()
    {
        _runner.IsRunning = true;
        var controller = Controller();

        await controller.InstallAsync(Release);
        await controller.CheckByHandAsync();

        Assert.Equal([_texts.ProjectBusy, _texts.ProjectBusy], _dialogs.Messages);
        Assert.Equal(0, _checks + _prepares);
        Assert.Empty(_runner.Titles);
    }

    [Fact]
    public async Task A_question_that_fails_releases_the_lock()
    {
        _dialogs.RestartFailure = new InvalidOperationException("no window");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Controller().InstallAsync(Release));

        Assert.False(LockHeld);
    }

    [Fact]
    public async Task A_runner_that_fails_after_the_work_releases_the_lock()
    {
        _runner.ThrowAfterWork = new InvalidOperationException("window");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Controller().InstallAsync(Release));

        Assert.Equal(1, _prepares);
        Assert.False(LockHeld);
    }

    [Fact]
    public async Task A_close_that_fails_withdraws_the_wish()
    {
        _dialogs.RestartAnswer = true;
        _closeWindow = () => throw new InvalidOperationException("cannot close");

        await Controller().InstallAsync(Release);

        Assert.False(LockHeld);
        _onClose.WindowClosed();
        Assert.Null(_onClose.Take());
        Assert.Single(_log.Errors);
        Assert.Equal(_texts.OperationFailedMessage(_texts.UpdateTitle, "cannot close"), Assert.Single(_dialogs.Messages));
    }

    // ---- release page ----

    [Fact]
    public async Task A_page_that_is_not_on_github_is_replaced_by_the_release_page_of_the_app()
    {
        _check = () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, Release with { HtmlUrl = "https://example.test/x" }));
        var controller = Controller();
        await controller.CheckAtStartAsync();

        controller.Bar.ReleasePageCommand.Execute(null);

        Assert.Equal([UpdateProduct.ReleasesPage], _opened);
    }

    [Fact]
    public async Task A_browser_that_does_not_start_leaves_the_address()
    {
        _openUrl = _ => throw new System.ComponentModel.Win32Exception("no browser");
        var controller = Controller();
        await controller.CheckAtStartAsync();

        controller.Bar.ReleasePageCommand.Execute(null);

        Assert.Equal(_texts.UpdatePageFailed(Release.HtmlUrl), Assert.Single(_dialogs.Messages));
        Assert.Single(_log.Warnings);
    }

    // ---- report at start ----

    [Fact]
    public void An_applied_and_a_cancelled_update_show_a_bar_without_actions()
    {
        var cases = new (UpdateStartInfo Info, string Text)[]
        {
            (new(Newer, Installed, null, null, UpdateStopReason.Unknown), _texts.UpdateBarApplied("0.2.0")),
            (new(null, null, null, Newer, UpdateStopReason.CancelledByUser), _texts.UpdateBarCancelled("0.2.0")),
        };

        foreach (var (info, text) in cases)
        {
            var controller = Controller();
            controller.ReportStart(info, null);

            Assert.True(controller.Bar.IsVisible);
            Assert.False(controller.Bar.HasActions);
            Assert.Equal(text, controller.Bar.Text);
        }

        Assert.Equal(0, _dialogs.Count);
    }

    // Cancelled without a known reason: a newer updater refused for a reason this version does not know. The user cancelled nothing.
    [Theory]
    [InlineData(true, UpdateStopReason.FileError)]
    [InlineData(true, UpdateStopReason.Unknown)]
    [InlineData(false, UpdateStopReason.FileError)]
    public void A_failed_update_names_the_reason_and_the_log(bool cancelled, UpdateStopReason reason)
    {
        var info = cancelled
            ? new UpdateStartInfo(null, null, null, Newer, reason)
            : new UpdateStartInfo(null, null, Newer, null, reason);
        var expected = reason == UpdateStopReason.Unknown ? _texts.UpdateReasonUnknown : _texts.UpdateReasonFileError;
        _dialogs.PageAnswer = true;
        var controller = Controller();

        controller.ReportStart(info, null);

        Assert.Equal(_texts.UpdateStartFailed("0.2.0", expected, @"X:\logs"), Assert.Single(_dialogs.PageOffers));
        Assert.Equal([UpdateProduct.ReleasesPage], _opened);
        Assert.False(controller.Bar.IsVisible);
    }

    [Fact]
    public void An_unfinished_update_does_not_claim_a_reason()
    {
        Controller().ReportStart(new UpdateStartInfo(null, null, null, null, UpdateStopReason.Unknown), Newer);

        Assert.Equal(_texts.UpdateStartUnfinished("0.2.0", "0.1.0", @"X:\logs"), Assert.Single(_dialogs.PageOffers));
        Assert.Empty(_opened);
    }

    [Fact]
    public void A_start_without_an_update_reports_nothing()
    {
        var controller = Controller();

        controller.ReportStart(new UpdateStartInfo(null, null, null, null, UpdateStopReason.Unknown), null);

        Assert.False(controller.Bar.IsVisible);
        Assert.Equal(0, _dialogs.Count);
    }
}
