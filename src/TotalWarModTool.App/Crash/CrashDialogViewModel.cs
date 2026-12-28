using System.ComponentModel;
using System.Windows.Input;
using TotalWarModTool.Logging;

namespace TotalWarModTool.App;

/// <summary>What the buttons do. Each may throw: the view model logs it and shows a line.</summary>
public sealed record CrashActions(Action OpenLog, Action<string> Copy, Action<string> OpenAddress, Action EndProcess, Func<bool> IsOperationRunning,
    Func<bool> IsBackupWorking);

/// <summary>What the crash dialog shows and does. Call <see cref="Detach"/> when the dialog closes: the texts outlive it.</summary>
public sealed class CrashDialogViewModel : ObservableObject
{
    private readonly CrashActions _actions;
    private readonly IAppLog _log;
    private readonly RelayCommand _exit;

    private CrashInfo _info;
    private bool _running;
    private bool _backup;                       // read when an error arrives, not while the dialog is open

    // Kept as a function, not as a text, so that the line follows a language change.
    private Func<AppTexts, string>? _problem;

    public CrashDialogViewModel(AppTexts texts, CrashInfo info, CrashActions actions, IAppLog log)
    {
        Texts = texts;
        _info = info;
        _actions = actions;
        _log = log;
        _running = actions.IsOperationRunning();
        _backup = ReadBackup();

        OpenLogCommand = new RelayCommand(() => Try(actions.OpenLog, "The log folder could not be opened.", t => t.CrashOpenLogFailed));
        CopyDetailsCommand = new RelayCommand(() => Try(() => actions.Copy(_info.Details), "The details could not be copied.", t => t.CrashCopyFailed));
        ReportCommand = new RelayCommand(Report);
        _exit = new RelayCommand(Exit, () => CanExit);
        ExitCommand = _exit;

        texts.PropertyChanged += OnLanguageChanged;
    }

    public AppTexts Texts { get; }

    public string Message
    {
        get
        {
            var message = _info.Fatal ? Texts.CrashFatalMessage : Texts.CrashMessage;
            return _backup ? message + Environment.NewLine + Texts.CrashBackup : message;
        }
    }

    public string Details => _info.Details;

    /// <summary>A fatal error ends the app when the dialog is closed, so there is nothing to exit.</summary>
    public bool CanSeeExit => !_info.Fatal;

    /// <summary>Not while an operation runs: ending the process in the middle of it can leave files half written.</summary>
    public bool CanExit => !_info.Fatal && !_running;

    public string ExitToolTip =>
        _running ? Texts.CrashExitBusy : _backup ? Texts.CrashExitBackupToolTip : Texts.CrashExitToolTip;

    public string? Problem => _problem?.Invoke(Texts);

    public ICommand OpenLogCommand { get; }

    public ICommand CopyDetailsCommand { get; }

    public ICommand ReportCommand { get; }

    public ICommand ExitCommand { get; }

    public void SwitchToFatal(CrashInfo info)
    {
        _info = info;
        _problem = null;
        _backup = ReadBackup();
        RaiseAll();
    }

    /// <summary>Reads <see cref="CrashActions.IsOperationRunning"/> again; the operation does not say when it ends.</summary>
    public void Refresh()
    {
        var running = _actions.IsOperationRunning();
        if (running == _running)
        {
            return;
        }

        _running = running;
        OnPropertyChanged(nameof(CanExit));
        OnPropertyChanged(nameof(ExitToolTip));
        _exit.RaiseCanExecuteChanged();
    }

    public void Detach() => Texts.PropertyChanged -= OnLanguageChanged;

    // Nothing is promised that cannot be read, and the dialog must not become the next crash.
    private bool ReadBackup()
    {
        try
        {
            return _actions.IsBackupWorking();
        }
        catch (Exception ex)
        {
            _log.Error("The state of the backup could not be read.", ex);
            return false;
        }
    }

    private void Report() =>
        Try(() => _actions.OpenAddress(_info.ReportAddress), "The browser could not be opened.",
            t => t.CrashReportFailed(_info.ReportAddress.Split('?')[0]));         // the long address is of no use to type

    private void Exit()
    {
        Refresh();                                                                // an operation may have started since the last look
        if (CanExit)
        {
            Try(_actions.EndProcess, "The app could not be ended.", null);
        }
    }

    private void Try(Action action, string logLine, Func<AppTexts, string>? problem)
    {
        try
        {
            action();
            _problem = null;
        }
        catch (Exception ex)
        {
            // A button of the crash dialog must not become the next crash.
            _log.Error(logLine, ex);
            _problem = problem;
        }

        OnPropertyChanged(nameof(Problem));
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => RaiseAll();

    private void RaiseAll()
    {
        OnPropertyChanged(string.Empty);
        _exit.RaiseCanExecuteChanged();
    }
}
