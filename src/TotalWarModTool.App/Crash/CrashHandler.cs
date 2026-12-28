using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TotalWarModTool.Logging;

namespace TotalWarModTool.App;

/// <summary>
/// The global handler for exceptions nobody caught. Every exception is logged; the crash dialog is shown for the first one and, while it
/// is open, later non-fatal ones only reach the log, so a failing dialog or a burst of errors cannot stack up windows. A fatal one turns
/// the open dialog into the fatal dialog, and a fatal error never ends without a message: a UI thread that does not answer is replaced by
/// a plain message box.
/// </summary>
public sealed class CrashHandler
{
    public const string SourceUi = "ui", SourceAppDomain = "appdomain", SourceTask = "task", SourceStartup = "startup";

    private static readonly TimeSpan DefaultTakeOverLimit = TimeSpan.FromSeconds(5);

    private readonly IAppLog _log;
    private readonly TimeProvider _time;
    private readonly string _appVersion;
    private readonly PathRedactor? _redactor;
    private readonly string _repository;
    private readonly ICrashUi _ui;
    private readonly TimeSpan _takeOverLimit;

    // Which dialog is open is known to the UI thread only, and everything about it happens there. So these three need no lock.
    private ICrashDialog? _open;
    private bool _openIsFatal;
    private readonly List<ManualResetEventSlim> _waiting = [];

    // The calls of Handle whose message is not closed yet.
    private int _reporting;

    /// <param name="redactor">Applied to the details of the dialog. Null disables the redaction.</param>
    /// <param name="repository">Where "Report error" goes, as <c>owner/name</c>.</param>
    /// <param name="takeOverLimit">How long a fatal error waits for the UI thread before the plain message box appears. Default 5 s.</param>
    public CrashHandler(IAppLog log, TimeProvider time, string appVersion, PathRedactor? redactor, string repository, ICrashUi ui,
        TimeSpan? takeOverLimit = null)
    {
        _log = log;
        _time = time;
        _appVersion = appVersion;
        _redactor = redactor;
        _repository = repository;
        _ui = ui;
        _takeOverLimit = takeOverLimit ?? DefaultTakeOverLimit;
    }

    /// <summary>
    /// Hooks the three global handlers. A UI exception is marked as handled, so the app keeps running after the dialog;
    /// an unobserved task exception is marked as observed. An exception of the app domain is fatal when the runtime is terminating
    /// because of it.
    /// </summary>
    public void Install(Application app)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            Handle(e.Exception, SourceUi);
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Handle(
                e.ExceptionObject as Exception ?? new InvalidOperationException($"A non-exception object was thrown: {e.ExceptionObject}"),
                SourceAppDomain,
                fatal: e.IsTerminating);

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Handle(e.Exception, SourceTask);
            e.SetObserved();
        };
    }

    /// <summary>
    /// Logs the exception and shows the crash dialog. Never throws. A non-fatal error from another thread is only handed to the UI thread;
    /// a fatal one returns when its message has been closed, because the process ends afterwards.
    /// <paramref name="fatal"/>: the app cannot go on and closes after this call, so the dialog must not say that the user can keep working.
    /// </summary>
    public void Handle(Exception exception, string source, bool fatal = false)
    {
        Interlocked.Increment(ref _reporting);
        var posted = false;                                 // then the posted action ends the report, not this call
        try
        {
            _log.Error($"Unhandled exception (source: {source}).", exception);
            var info = Describe(exception, source, fatal);

            if (_ui.IsUiThread)
            {
                var before = _open;
                Show(info, null);

                // The dialog that was open stays in charge, and the caller ends the app after this call. This thread must keep pumping.
                if (fatal && before is not null && ReferenceEquals(before, _open))
                {
                    before.WaitUntilClosed();
                }
            }
            else if (fatal)
            {
                HandOverAndWait(info);
            }
            else
            {
                _ui.Post(() =>
                {
                    try
                    {
                        Show(info, null);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _reporting);
                    }
                });
                posted = true;
            }
        }
        catch (Exception ex)
        {
            // The handler is the last line of defence: it must not become the next crash.
            _log.Error("The crash dialog could not be shown.", ex);
            if (fatal)
            {
                Fallback();
            }
        }
        finally
        {
            if (!posted)
            {
                Interlocked.Decrement(ref _reporting);
            }
        }
    }

    /// <summary>
    /// True from <see cref="Handle"/> until the message about that error is closed; any thread. The backup of unsaved work pauses then, so
    /// that the last good backup is not overwritten behind the dialog.
    /// </summary>
    public bool IsReporting => Volatile.Read(ref _reporting) > 0;

    private CrashInfo Describe(Exception exception, string source, bool fatal)
    {
        string details;
        try
        {
            details = CrashReport.Build(exception, source, _appVersion, _time.GetLocalNow(), _redactor);
        }
        catch (Exception ex)
        {
            _log.Error("The details of the error could not be built.", ex);
            details = exception.GetType().ToString();
        }

        string address;
        try
        {
            address = IssueReport.BuildAddress(_repository, exception, source, _appVersion,
                RuntimeInformation.OSDescription, RuntimeInformation.FrameworkDescription);
        }
        catch (Exception ex)
        {
            _log.Error("The address of the report could not be built.", ex);
            address = IssueReport.PlainAddress(_repository);
        }

        return new CrashInfo(details, address, fatal);
    }

    // Not on the UI thread. Events and not tasks: a process in trouble may have no free pool thread left.
    private void HandOverAndWait(CrashInfo info)
    {
        var claimed = 0;                                    // whoever sets it shows the message: never both
        var takenOver = new ManualResetEventSlim();
        var closed = new ManualResetEventSlim();
        _ui.Post(() =>
        {
            if (Interlocked.Exchange(ref claimed, 1) == 0)
            {
                takenOver.Set();
                Show(info, closed);
            }
        });

        // The limit holds until the dialog appears only, not for as long as it is open.
        if (!takenOver.Wait(_takeOverLimit) && Interlocked.Exchange(ref claimed, 1) == 0)
        {
            Fallback();
            return;
        }

        closed.Wait();
    }

    // UI thread only. Never throws. closed is set once the message about this error has been closed.
    private void Show(CrashInfo info, ManualResetEventSlim? closed)
    {
        if (_open is { } open)
        {
            if (!info.Fatal)
            {
                return;
            }

            _openIsFatal = true;
            if (closed is not null)
            {
                _waiting.Add(closed);
            }

            try
            {
                open.SwitchToFatal(info);
            }
            catch (Exception ex)
            {
                _log.Error("The crash dialog could not be switched to the fatal error.", ex);
                Fallback();
            }

            return;
        }

        if (closed is not null)
        {
            _waiting.Add(closed);
        }

        ICrashDialog? dialog = null;
        _openIsFatal = info.Fatal;
        try
        {
            dialog = _ui.Create(info);
            dialog.Closed += (_, _) => Release(dialog);       // before the dialog is gone, so a late error gets a new one
            _open = dialog;
            dialog.ShowModal();
        }
        catch (Exception ex)
        {
            _log.Error("The crash dialog could not be shown.", ex);
            if (_openIsFatal)
            {
                Fallback();
            }
        }
        finally
        {
            // Not when the dialog has closed already and a newer one is open meanwhile.
            if (ReferenceEquals(_open, dialog))
            {
                Release(dialog);
            }
        }
    }

    private void Release(ICrashDialog? dialog)
    {
        if (!ReferenceEquals(_open, dialog))
        {
            return;
        }

        _open = null;
        foreach (var closed in _waiting)
        {
            closed.Set();
        }

        _waiting.Clear();
    }

    private void Fallback()
    {
        try
        {
            _ui.ShowFallback();
        }
        catch (Exception ex)
        {
            _log.Error("The message box of the fatal error could not be shown.", ex);
        }
    }
}
