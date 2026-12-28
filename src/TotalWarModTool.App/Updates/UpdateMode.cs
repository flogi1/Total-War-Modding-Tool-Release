using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TotalWarModTool.Localization;
using TotalWarModTool.Logging;
using TotalWarModTool.Settings;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>Composition of the update mode: no settings, no crash dialog of the app, own log.</summary>
internal static class UpdateMode
{
    /// <summary>Exit code when nothing was changed because of an invalid call or an unexpected error.</summary>
    public const int NothingChanged = 4;

    /// <summary>Limits of a log of the self-update, here and in the normal app.</summary>
    public const int MaxLogBytes = 512 * 1024;
    public const int MaxLogFiles = 2;

    private const string LogFileName = "update-mode.log";

    /// <summary>Only the first argument counts.</summary>
    public static bool IsRequested(IReadOnlyList<string> args) => args.Count > 0 && args[0] == ApplyUpdateArguments.Switch;

    public static int Run(IReadOnlyList<string> args)
    {
        // A failure in these lines has nothing to show it with. They touch no file.
        var folders = AppPaths.Default();
        var log = new FileLog(folders.UpdatesDirectory, TimeProvider.System, new PathRedactor(UserFolders.Find()),
            MaxLogBytes, MaxLogFiles, LogFileName);
        var ui = new UiText(folders.LocalesDirectory, folders.UserLocalesDirectory);
        var texts = new AppTexts(ui);
        try
        {
            if (ApplyUpdateArguments.Parse(args) is not { } arguments)
            {
                log.Error("Invalid call of the update mode: " + string.Join(' ', args));
                ShowMessage(texts, texts.UpdateApplyInvalidCall);
                return NothingChanged;
            }

            LanguageLoader.Load(ui, arguments.Language, log);
            var paths = new UpdatePaths(folders.UpdatesDirectory, arguments.Target);
            var staging = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            var runner = new UpdateRunner(arguments, staging, paths, log, new WindowsProcessControl(), new UpdateApplier(paths, log));
            return RunApplication(runner.RunAsync, paths, folders.UpdatesDirectory, log, texts);
        }
        catch (Exception ex)
        {
            return Fail(ex, folders.UpdatesDirectory, log, texts);
        }
    }

    /// <summary>
    /// Shows the window and runs <paramref name="run"/> to its end. Throws only if the run has not begun.
    /// </summary>
    internal static int RunApplication(Func<IUpdateRunnerUi, CancellationToken, Task<ApplyOutcome>> run, UpdatePaths paths, string logDirectory,
        IAppLog log, AppTexts texts)
    {
        Task<int>? course = null;

        // Only the Shutdown below ends the application, no window that closes.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        // An error in a handler must never end the process: the files may be half replaced. No dialog either, the run goes on.
        app.DispatcherUnhandledException += (_, e) =>
        {
            log.Error("Unhandled exception in the update mode.", e.Exception);
            e.Handled = true;
        };

        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/TotalWarModTool;component/Themes/Controls.xaml", UriKind.Relative),
        });
        new ThemeManager(app.Resources, new RegistrySystemThemeSource()).Apply(ThemeChoice.System);

        var view = new UpdateModeView(texts);
        var session = new UpdateModeSession(run, view, paths, logDirectory, log, texts);
        app.SessionEnding += (_, e) =>
        {
            if (session.MustNotEnd)
            {
                log.Warn("Windows wants to end the session while the files are being replaced; refused.");
                e.Cancel = true;
            }
            else
            {
                // Not after the run: the files may have been replaced then.
                if (!session.RunHasEnded)
                {
                    log.Info("Windows wants to end the session before the swap; the update is cancelled, nothing was changed.");
                }

                // WPF shuts down a moment after this handler. The cancel keeps the swap from beginning in that moment.
                session.RequestCancel();
            }
        };

        // Not before Startup: only from then on the awaits of the runner come back to this thread. Everything is caught here, because an
        // exception that reached the handler above would leave a process without a window.
        app.Startup += async (_, _) =>
        {
            try
            {
                view.Open(session.RequestCancel);
                course = session.RunAsync();
                await course;
            }
            catch (Exception ex)
            {
                // Only opening the window: RunAsync never throws. The code first, so that it holds even if the message cannot be shown.
                course = Task.FromResult(NothingChanged);
                Fail(ex, logDirectory, log, texts);
            }
            finally
            {
                Close(view, log);
                app.Shutdown(ExitCode(course));
            }
        };

        try
        {
            app.Run();
        }
        catch (Exception ex) when (course is not null)
        {
            // The caller would say that nothing was changed, and nobody knows that here.
            log.Error("The update mode ended with an error after its run had begun.", ex);
        }

        return ExitCode(course);
    }

    /// <summary>Without a result, Windows has ended the session before the swap: like a cancel, nothing was changed.</summary>
    private static int ExitCode(Task<int>? course) =>
        course is { IsCompletedSuccessfully: true } ? course.Result : (int)ApplyOutcome.Cancelled;

    private static void Close(UpdateModeView view, IAppLog log)
    {
        try
        {
            view.Close();
        }
        catch (Exception ex)
        {
            log.Error("The window of the update mode could not be closed.", ex);
        }
    }

    private static int Fail(Exception error, string logDirectory, IAppLog log, AppTexts texts)
    {
        log.Error("The update mode could not begin, nothing was changed.", error);
        ShowMessage(texts, texts.UpdateApplyUnexpected(logDirectory));
        return NothingChanged;
    }

    /// <summary>The plain box of Windows: it needs neither the theme nor an application.</summary>
    private static void ShowMessage(AppTexts texts, string message) =>
        MessageBox.Show(message, texts.UpdateApplyTitle, MessageBoxButton.OK, MessageBoxImage.Error);
}
