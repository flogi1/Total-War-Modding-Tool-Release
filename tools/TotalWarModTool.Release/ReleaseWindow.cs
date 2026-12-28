using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>
/// The release window: version, changelog and test feed on the left, steps, protocol and buttons on the right. The flow is in
/// <see cref="ReleaseRun"/> and the rules of the buttons in <see cref="ReleaseState"/>; here is only the wiring.
/// </summary>
public sealed class ReleaseWindow : Window
{
    private static readonly Dictionary<ReleaseStep, string> StepNames = new()
    {
        [ReleaseStep.Checks] = "Vorprüfungen",
        [ReleaseStep.Build] = "Bauen",
        [ReleaseStep.Tests] = "Tests",
        [ReleaseStep.Publish] = "Publish",
        [ReleaseStep.Package] = "Paket",
        [ReleaseStep.Sign] = "Signieren und prüfen",
        [ReleaseStep.LocalFeed] = "Lokaler Feed",
        [ReleaseStep.PublicCommit] = "Öffentlicher Commit",
        [ReleaseStep.Commit] = "Lokaler Commit",
        [ReleaseStep.Push] = "Tag und Push",
        [ReleaseStep.GitHubRelease] = "GitHub-Release",
    };

    private readonly ReleasePaths _paths;
    private readonly Func<AppVersion, string, string?, ReleaseOptions> _options;
    private readonly Dictionary<ReleaseStep, StepState> _steps = Enum.GetValues<ReleaseStep>().ToDictionary(step => step, _ => StepState.Waiting);

    private readonly TextBlock _versionLabel = new() { FontWeight = FontWeights.Bold };
    private readonly TextBox _version = new() { Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _versionError = Error();
    private readonly TextBox _changelog = new()
    {
        AcceptsReturn = true,
        AcceptsTab = true,
        FontFamily = new FontFamily("Consolas"),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private readonly TextBlock _changelogError = Error();
    private readonly CheckBox _localFeed = new() { Content = "Nur lokaler Test-Feed (Debug, ohne Git, Tests und Upload)", Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBox _feedFolder = new() { Width = 300 };
    private readonly Button _chooseFeed = NewButton("Ordner wählen");
    private readonly ListBox _stepList = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox _log = new()
    {
        IsReadOnly = true,
        FontFamily = new FontFamily("Consolas"),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private readonly Button _recheck = NewButton("Erneut prüfen");
    private readonly Button _build = NewButton("Bauen und testen");
    private readonly PasswordBox _password = new() { Width = 180, Margin = new Thickness(0, 0, 6, 4) };
    private readonly Button _sign = NewButton("Signieren und prüfen");
    private readonly Button _publish = NewButton("Veröffentlichen");
    private readonly Button _cancel = NewButton("Abbrechen");
    private readonly Button _retry = NewButton("Release-Seite nachholen");

    private AppVersion _current;
    private string _changelogFile = string.Empty;

    // The block as it was last put into the box: while the box still shows it, it may be read again from the file.
    private string _loadedBlock = string.Empty;

    private ReleasePhase _phase = ReleasePhase.Editing;
    private ReleaseRun? _run;

    // A dropped run whose files are not all back: it is asked to restore them again.
    private ReleaseRun? _leftover;

    // The input of the newest run, for the question before publishing.
    private ReleaseOptions? _runOptions;
    private CancellationTokenSource? _cancellation;
    private Task? _work;
    private bool _busy;
    private bool _inputsValid;
    private bool _closeRequested;
    private bool _closeConfirmed;
    private bool _askingToClose;

    // Both are set on the thread of the run, at the moment the event is raised.
    private volatile bool _committing;
    private volatile bool _feedFailed;

    /// <summary>The window of one repository; <paramref name="options"/> builds the input of a run from what the window shows.</summary>
    public ReleaseWindow(ReleasePaths paths, Func<AppVersion, string, string?, ReleaseOptions> options)
    {
        _paths = paths;
        _options = options;
        Title = App.Title;
        Width = 1200;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = BuildLayout();

        _feedFolder.Text = Path.Combine(Path.GetTempPath(), "twmt-feed");
        Reload();
        _version.Text = ReleaseVersion.SuggestNext(_current).ToString();
        _version.TextChanged += (_, _) => Validate();
        _changelog.TextChanged += (_, _) => Validate();
        _localFeed.Click += (_, _) => Start(CheckAsync);
        _chooseFeed.Click += (_, _) => ChooseFeed();
        _recheck.Click += (_, _) => Start(CheckAsync);
        _build.Click += (_, _) => Start(BuildAsync);
        _sign.Click += (_, _) => Start(SignAsync);
        _publish.Click += (_, _) => Start(PublishAsync);
        _retry.Click += (_, _) => Start(RetryAsync);
        _cancel.Click += (_, _) => Cancel();
        Closing += OnClosing;
        Loaded += (_, _) => Start(CheckAsync);
        ShowSteps();
        Validate();
    }

    private bool IsLocalFeed => _localFeed.IsChecked == true;

    private ReleaseState State => new(_phase, _busy, IsLocalFeed, _inputsValid);

    /// <summary>
    /// For the crash handlers, from any thread: cancels what runs and takes version and changelog back. KeepOpen is true once the commit has
    /// started: nothing is cancelled then. Notes name the files that were not restored.
    /// </summary>
    public (bool KeepOpen, string Notes) RevertAfterCrash()
    {
        if (_committing)
        {
            return (true, "Commit oder Push laufen oder sind gelaufen. Nichts wird zurückgenommen; das Protokoll im Fenster lesen.");
        }

        _closeConfirmed = true;
        RevertAtExit();
        return (false, Describe(_run, _leftover));
    }

    /// <summary>
    /// The last thing before the process ends, also when the window went away while a step ran. Needs no dispatcher: the step never waits
    /// for this window.
    /// </summary>
    public void RevertAtExit()
    {
        var plan = ReleaseExit.At(_phase, _committing);
        try
        {
            if (plan.Cancel)
            {
                _cancellation?.Cancel();
            }

            _work?.Wait(plan.WaitLimit);
        }
        catch (Exception exception) when (exception is AggregateException or ObjectDisposedException)
        {
            // The step ended with the cancellation or with an error it has reported.
        }

        // Harmless without anything to restore and after the release commit. It does not throw.
        _run?.Revert();
        _leftover?.Revert();
    }

    /// <summary>Whether Windows may log off or shut down now; the protocol says why not.</summary>
    public bool AllowSessionEnd()
    {
        if (ReleaseExit.MaySessionEnd(_phase, _busy))
        {
            return true;
        }

        var reason = _busy ? "Es läuft noch ein Schritt."
            : _phase is ReleasePhase.PushIncomplete or ReleasePhase.PageMissing
                ? "Am Release ist noch etwas zu tun, siehe oben. Erst das Fenster schließen."
                : "Ein gebauter Lauf ist noch nicht veröffentlicht. Erst das Fenster schließen.";
        Write("Abmelden oder Herunterfahren verhindert: " + reason);
        return false;
    }

    /// <summary>A line for the protocol, from any thread.</summary>
    public void Note(string line) => Dispatcher.BeginInvoke(() => Write(line));

    private UIElement BuildLayout()
    {
        var left = new DockPanel { Margin = new Thickness(10) };
        var top = new StackPanel();
        top.Children.Add(_versionLabel);
        top.Children.Add(_version);
        top.Children.Add(_versionError);
        top.Children.Add(new TextBlock
        {
            Text = $"Changelog ({ReleasePaths.ChangelogRelative}, Block \"{Changelog.Head}\")",
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 8, 0, 2),
        });
        DockPanel.SetDock(top, Dock.Top);
        left.Children.Add(top);
        var bottom = new StackPanel();
        bottom.Children.Add(_changelogError);
        bottom.Children.Add(_localFeed);
        var feed = new StackPanel { Orientation = Orientation.Horizontal };
        feed.Children.Add(_feedFolder);
        feed.Children.Add(_chooseFeed);
        bottom.Children.Add(feed);
        DockPanel.SetDock(bottom, Dock.Bottom);
        left.Children.Add(bottom);
        left.Children.Add(_changelog);

        var right = new DockPanel { Margin = new Thickness(10) };
        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(_recheck);
        buttons.Children.Add(_build);
        buttons.Children.Add(new TextBlock { Text = "Passwort:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 4) });
        buttons.Children.Add(_password);
        buttons.Children.Add(_sign);
        buttons.Children.Add(_publish);
        buttons.Children.Add(_cancel);
        buttons.Children.Add(_retry);
        DockPanel.SetDock(_stepList, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        right.Children.Add(_stepList);
        right.Children.Add(buttons);
        right.Children.Add(_log);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6, GridUnitType.Star) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    // Version and changelog as they are on disk now. Edits in the box stay.
    private void Reload()
    {
        try
        {
            _current = ReleaseVersion.Current(File.ReadAllText(_paths.VersionFile));
            _changelogFile = File.Exists(_paths.Changelog) ? File.ReadAllText(_paths.Changelog) : string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Write("FEHLER: " + exception.Message);
            return;
        }

        _versionLabel.Text = $"Version (aktuell {_current})";
        if (_changelog.Text == _loadedBlock)
        {
            _loadedBlock = _changelogFile.Length > 0 ? Changelog.UnreleasedBlock(_changelogFile) : Changelog.EmptyUnreleased;
            _changelog.Text = _loadedBlock;
        }

        Validate();
    }

    // Checks version and changelog and sets the error lines and the buttons.
    private void Validate()
    {
        var versionProblem = ReleaseVersion.Problem(_version.Text, _current, IsLocalFeed, out var version);
        var changelogProblems = IsLocalFeed || versionProblem is not null || _changelogFile.Length == 0
            ? []
            : Changelog.Problems(_changelog.Text, _changelogFile, version);

        // A built run has used its version: the file holds it already, which is no error of the input.
        var editing = _phase == ReleasePhase.Editing;
        _versionError.Text = editing ? versionProblem ?? string.Empty : string.Empty;
        _changelogError.Text = editing ? string.Join(Environment.NewLine, changelogProblems) : string.Empty;
        _inputsValid = versionProblem is null && changelogProblems.Count == 0;
        ShowButtons();
    }

    // Problems of the checks do not lock "Bauen und testen": it checks again itself.
    private void ShowButtons()
    {
        var state = State;
        _version.IsEnabled = _changelog.IsEnabled = _localFeed.IsEnabled = _feedFolder.IsEnabled = _chooseFeed.IsEnabled = state.CanEdit;
        _recheck.IsEnabled = state.CanEdit;
        _build.IsEnabled = state.CanBuild;
        _password.IsEnabled = _sign.IsEnabled = state.CanSign;
        _publish.IsEnabled = state.CanPublish;
        _cancel.IsEnabled = state.CanCancel;
        _retry.Visibility = state.CanRetryPage ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowSteps()
    {
        var local = IsLocalFeed;
        _stepList.ItemsSource = StepNames
            .Where(pair => local ? pair.Key <= ReleaseStep.LocalFeed : pair.Key != ReleaseStep.LocalFeed)
            .Select(pair => $"{Symbol(_steps[pair.Key])}  {pair.Value}")
            .ToList();
    }

    private static string Symbol(StepState state) => state switch
    {
        StepState.Running => "▶",
        StepState.Ok => "✓",
        StepState.Failed => "✗",
        StepState.Skipped => "–",
        _ => "·",
    };

    private void ResetSteps()
    {
        foreach (var step in _steps.Keys.ToList())
        {
            _steps[step] = StepState.Waiting;
        }

        ShowSteps();
    }

    private void Write(string line)
    {
        _log.AppendText(line + Environment.NewLine);
        _log.ScrollToEnd();
    }

    // A run is used for one build; its input is read from the window now.
    private ReleaseRun NewRun()
    {
        ReleaseVersion.Problem(_version.Text, _current, IsLocalFeed, out var version);
        var options = _options(version, _changelog.Text, IsLocalFeed ? _feedFolder.Text.Trim() : null);
        var run = new ReleaseRun(options, new ProcessCommandRunner());
        _runOptions = options;
        _committing = false;

        // Never Invoke: the runner waits for its readers, which would wait for this window.
        run.StepChanged += (step, state) =>
        {
            if (step == ReleaseStep.Commit && state == StepState.Running)
            {
                _committing = true;
            }
            else if (step == ReleaseStep.LocalFeed && state == StepState.Failed)
            {
                _feedFailed = true;
            }

            Dispatcher.BeginInvoke(() =>
            {
                _steps[step] = state;
                ShowSteps();
            });
        };
        run.Log += line => Dispatcher.BeginInvoke(() => Write(line));
        return run;
    }

    // Every click goes through here: an unexpected error is shown and the buttons come back.
    private async void Start(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            Write("FEHLER: " + exception);
            _busy = false;
            _closeRequested = false;
            ShowButtons();
        }
    }

    // Runs a step in the background with the inputs locked. True when a cancellation was requested while it ran.
    private async Task<bool> Busy(Func<CancellationToken, Task> work)
    {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _busy = true;
        ShowButtons();
        try
        {
            var task = Task.Run(() => work(cancellation.Token));
            _work = task;
            await task;
        }
        catch (OperationCanceledException)
        {
            Write("Abgebrochen.");
        }
        catch (Exception exception)
        {
            // The protocol is the log of this tool.
            Write("FEHLER: " + exception);
        }
        finally
        {
            _work = null;
            _cancellation = null;
            _busy = false;
        }

        return cancellation.IsCancellationRequested;
    }

    private async Task CheckAsync()
    {
        ShowSteps();
        if (!State.CanEdit)
        {
            return;
        }

        RestoreLeftover();
        Reload();
        ResetSteps();
        var run = NewRun();
        await Busy(token => run.CheckAsync(token));
        Finish();
    }

    private async Task BuildAsync()
    {
        if (!State.CanEdit)
        {
            return;
        }

        // A new build starts from files that are back; what somebody else changed is for the checks to judge.
        if (!RestoreLeftover())
        {
            Write("FEHLER: Erst müssen die Dateien des vorigen Laufs zurückgesetzt sein:" + Environment.NewLine + Describe(_leftover));
            return;
        }

        Reload();
        Validate();
        if (!_inputsValid)
        {
            return;
        }

        _leftover = null;

        ResetSteps();
        var run = _run = NewRun();
        var built = false;
        var cancelled = await Busy(async token =>
        {
            var checks = await run.CheckAsync(token);
            built = checks.Build.Count == 0 && await run.BuildAsync(token);
        });
        if (!built)
        {
            // A failed build has taken its files back already.
            Discard();
        }
        else
        {
            _phase = ReleasePhase.Built;
            if (cancelled)
            {
                DiscardCancelled();
            }
        }

        Finish();
    }

    private async Task SignAsync()
    {
        if (!State.CanSign || _run is not { } run)
        {
            return;
        }

        var password = _password.Password;
        _password.Clear();
        _feedFailed = false;
        var result = SignResult.VerifyFailed;
        var cancelled = await Busy(_ =>
        {
            result = run.Sign(password);
            return Task.CompletedTask;
        });

        // A test feed that could not be written leaves the run built: sign again after the cause is fixed.
        var signed = result == SignResult.Ok && !_feedFailed;
        if (signed)
        {
            _phase = ReleasePhase.Signed;
        }

        // Signing cannot be stopped; a cancellation during it discards the run afterwards.
        if (cancelled)
        {
            DiscardCancelled();
        }

        Finish();
        if (signed && !cancelled && IsLocalFeed && !_closeConfirmed && !_askingToClose)
        {
            MessageBox.Show(this, "Lokaler Feed fertig.", Title);
        }
        else if (State.CanSign)
        {
            _password.Focus();
        }
    }

    private async Task PublishAsync()
    {
        // Not while the question about closing is open: its answer decides about this run.
        if (!State.CanPublish || _askingToClose || _run is not { } run || _runOptions is not { } options)
        {
            return;
        }

        PublishResult? stop = PublishResult.NotReady;
        var cancelled = await Busy(async token => stop = await run.CheckPublishAsync(token));
        if (stop == PublishResult.StartOver)
        {
            Apply(PublishResult.StartOver);
        }
        else if (cancelled)
        {
            DiscardCancelled();
        }

        if (stop is not null || cancelled || _closeRequested || _askingToClose)
        {
            Finish();
            return;
        }

        ShowButtons();
        if (!ConfirmDialog.Ask(this, ReleaseSummary.Text(options.Version, options.PublicRepository, run.Files, run.Notes), Title))
        {
            return;
        }

        PublishResult? result = null;
        await Busy(async token => result = await run.PublishAsync(token));

        // Without a result something unexpected happened; after the commit nothing may be offered again.
        Apply(result ?? (_committing ? PublishResult.PushIncomplete : PublishResult.StartOver));
        Finish();
    }

    private void Apply(PublishResult result)
    {
        _phase = ReleaseState.After(result);
        if (result is PublishResult.StartOver or PublishResult.NotReady)
        {
            _committing = false;
        }

        if (result == PublishResult.StartOver)
        {
            Discard();
        }
    }

    private async Task RetryAsync()
    {
        if (!State.CanRetryPage || _run is not { } run)
        {
            return;
        }

        var published = false;
        await Busy(async token => published = await run.RetryReleasePageAsync(token));
        if (published)
        {
            _phase = ReleasePhase.Finished;
        }

        Finish();
    }

    private void Cancel()
    {
        if (_busy)
        {
            _cancellation?.Cancel();
        }
        else if (State.CanCancel)
        {
            DiscardCancelled();
            ShowButtons();
        }
    }

    private void DiscardCancelled()
    {
        Discard();
        ResetSteps();
        Write("Lauf verworfen.");
    }

    // Drops the run and takes back what it changed. Revert is harmless without anything to restore and after the release commit.
    private void Discard()
    {
        if (_run is { } run)
        {
            run.Revert();
            if (run.NotRestored.Count > 0)
            {
                _leftover = run;
            }
        }

        _run = null;
        _phase = ReleasePhase.Editing;
        _password.Clear();
        Reload();
    }

    // Tries the outstanding writes again; false while one still fails.
    private bool RestoreLeftover()
    {
        if (_leftover is not { } run)
        {
            return true;
        }

        run.Revert();
        if (run.NotRestored.Count == 0)
        {
            _leftover = null;
            return true;
        }

        return run.NotRestored.All(file => file.ChangedBySomeoneElse);
    }

    // One line for each file of these runs that is not back.
    private string Describe(params ReleaseRun?[] runs) =>
        string.Join(
            Environment.NewLine,
            runs.SelectMany(run => run?.NotRestored ?? []).Distinct().Select(file =>
            {
                var name = Path.GetRelativePath(_paths.Root, file.Path).Replace('\\', '/');
                if (file.ChangedBySomeoneElse)
                {
                    return $"{name} wurde seit dem Bauen geändert und bleibt stehen. Bitte selbst prüfen.";
                }

                var loss = name == ReleasePaths.ChangelogRelative ? " (eigene nicht committete Änderungen daran gehen dabei verloren)" : string.Empty;
                return $"{name} ließ sich nicht zurücksetzen. Von Hand: git restore {name}{loss}. "
                    + "Beim Beenden wird es noch einmal versucht. Erst mit git diff nachsehen, ob es noch nötig ist.";
            }));

    // After every step: show the new state, and close if that was waiting for the step.
    private void Finish()
    {
        Validate();
        if (!_closeRequested)
        {
            return;
        }

        _closeRequested = false;
        if (KeepOpenForProtocol())
        {
            return;
        }

        DiscardBeforeClose();
        _closeConfirmed = true;
        Close();
    }

    // The protocol says what is still missing: after a step the window stays, so that it is read.
    private bool KeepOpenForProtocol()
    {
        if (_phase is not (ReleasePhase.PushIncomplete or ReleasePhase.PageMissing))
        {
            return false;
        }

        Write("Das Fenster bleibt offen: Oben steht, wie es weitergeht. Danach erneut schließen.");
        return true;
    }

    private void DiscardBeforeClose()
    {
        Discard();
        RestoreLeftover();
        if (Describe(_leftover) is { Length: > 0 } problems)
        {
            // The protocol closes with the window.
            MessageBox.Show(this, problems, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool AskToClose(string question)
    {
        _askingToClose = true;
        try
        {
            return MessageBox.Show(this, question, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }
        finally
        {
            _askingToClose = false;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closeConfirmed)
        {
            return;
        }

        if (_askingToClose || _closeRequested)
        {
            e.Cancel = true;
            return;
        }

        // Only while editing: afterwards the box can differ although its text is released.
        var edited = _phase == ReleasePhase.Editing && _changelog.Text != _loadedBlock;
        if (_busy)
        {
            var question = _committing
                ? "Commit, Push oder Release-Seite laufen noch. Das Fenster schließt erst danach. Schließen?"
                : "Ein Schritt läuft noch. Abbrechen und schließen?";

            // The window closes after the step without asking again.
            if (edited)
            {
                question = "Die Änderungen im Changelog-Feld gehen dabei verloren. " + question;
            }

            if (!AskToClose(question))
            {
                e.Cancel = true;
                return;
            }

            // The step can have ended while the question was open.
            if (_busy)
            {
                e.Cancel = true;
                _closeRequested = true;
                if (_committing)
                {
                    Write("Schließen wartet auf das Ende des laufenden Schritts.");
                }
                else
                {
                    _cancellation?.Cancel();
                }

                return;
            }

            if (KeepOpenForProtocol())
            {
                e.Cancel = true;
                return;
            }
        }
        else if (_phase is ReleasePhase.Built or ReleasePhase.Signed)
        {
            var question = IsLocalFeed
                ? "Schließen verwirft den Lauf. Schließen?"
                : "Die Version ist noch nicht veröffentlicht. Schließen verwirft den Lauf und setzt Version und Changelog zurück. Schließen?";
            if (!AskToClose(question))
            {
                e.Cancel = true;
                return;
            }
        }
        else if (edited)
        {
            if (!AskToClose("Der Changelog im Feld ist geändert. Schließen verwirft die Änderung. Schließen?"))
            {
                e.Cancel = true;
                return;
            }
        }
        else if (_phase is ReleasePhase.PushIncomplete or ReleasePhase.PageMissing)
        {
            var where = _run?.LogFile is { } file
                ? $"Wie es weitergeht, steht auch in {file}"
                : "Wie es weitergeht, steht nur in diesem Fenster.";
            if (!AskToClose($"Am Release ist noch etwas zu tun. {where}{Environment.NewLine}{Environment.NewLine}Schließen?"))
            {
                e.Cancel = true;
                return;
            }
        }

        DiscardBeforeClose();
        _closeConfirmed = true;
    }

    private void ChooseFeed()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(_feedFolder.Text) ? _feedFolder.Text : null };
        if (dialog.ShowDialog(this) == true)
        {
            _feedFolder.Text = dialog.FolderName;
        }
    }

    private static TextBlock Error() => new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };

    private static Button NewButton(string text) => new() { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4) };
}
