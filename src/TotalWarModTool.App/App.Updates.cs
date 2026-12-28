using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using TotalWarModTool.Logging;
using TotalWarModTool.Operations;
using TotalWarModTool.Settings;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

// The self-update in the normal app: its composition, what a start does about the update before it, and the hand-over at the exit.
public partial class App
{
    private const string UpdateLogFileName = "update.log";

    // Always there, so that closing the window needs no other part of the self-update.
    private readonly UpdateOnClose _updateOnClose = new();

    // Null when the self-update could not be composed. The start-up is set first: the start signal must not depend on the other parts.
    private UpdateStartup? _updateStartup;
    private UpdateController? _updateController;
    private Action<PreparedUpdate>? _launchUpdate;
    private IAppLog? _updateLog;

    /// <summary>Never throws: without the self-update the app still starts, only the bar and the menu entry are missing.</summary>
    private void ComposeUpdates(AppPaths paths, UpdateStartInfo info, GlobalSettings settings, IOperationRunner runner, MainViewModel viewModel,
        Func<Window?> mainWindow, IAppLog log, AppTexts texts)
    {
        try
        {
            // Two files, because around the hand-over the app and the update mode write at the same time.
            var updateLog = new FileLog(paths.UpdatesDirectory, TimeProvider.System, _redactor,
                UpdateMode.MaxLogBytes, UpdateMode.MaxLogFiles, UpdateLogFileName);
            _updateLog = updateLog;

            var version = typeof(App).Assembly.GetName().Version!;
            var installed = new AppVersion(version.Major, version.Minor, version.Build);
            var updatePaths = new UpdatePaths(paths.UpdatesDirectory, paths.ProgramRoot);
            var processes = new WindowsProcessControl();
            _updateStartup = new UpdateStartup(updatePaths, installed, info, processes, updateLog, SkipStartMarker());

            // Never disposed: a silent search may still run when the app ends, and the process ends with it.
            var clients = UpdateClients.Create(UpdateFeed());
            var checker = new UpdateChecker(clients.Search, UpdateProduct.PublicRepository);
            var preparer = new UpdatePreparer(new UpdateDownloader(clients.Download, installed), updatePaths, UpdateProduct.PublicKeys,
                clients.AllowTestPackages, updateLog);
            var services = new UpdateServices(
                cancellation => checker.CheckAsync(installed, cancellation),
                () => UpdateInstallation.Check(updatePaths),
                (release, progress, cancellation) => preparer.PrepareAsync(release, installed, progress, cancellation),
                address => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose());
            var controller = new UpdateController(services, updatePaths, installed, settings, runner, new UpdateDialogs(texts, mainWindow),
                _updateOnClose, () => mainWindow()?.Close(), paths.UpdatesDirectory, updateLog, texts, TimeProvider.System);

            var launcher = new UpdateLauncher(updatePaths, installed, processes, updateLog);
            _launchUpdate = update => launcher.Start(update, settings.Language,
                reason => MessageBox.Show(texts.UpdateLaunchFailed(reason), texts.UpdateTitle, MessageBoxButton.OK, MessageBoxImage.Error));

            // async void on purpose, as for every command that starts an operation: a surprise reaches the global handler.
            viewModel.CheckForUpdatesCommand = new RelayCommand(async () => await controller.CheckByHandAsync());
            viewModel.UpdateBar = controller.Bar;
            _updateController = controller;
        }
        catch (Exception ex)
        {
            log.Error("The self-update is not available in this session.", ex);
            if (info.IsUpdateStart)
            {
                // Nothing can show it any more, and no later start knows the reason.
                log.Error($"The result of the update before this start is not shown: {info}");
            }
        }
    }

    // After the window is loaded, on the UI thread: the search changes the settings and the bar. Never throws, one failure does not stop the rest.
    private async Task FinishUpdateStartAsync()
    {
        if (_updateStartup is not { } startup || _updateController is not { } controller || _updateLog is not { } log)
        {
            return;
        }

        try
        {
            controller.ReportStart(startup.Info, startup.Unfinished);

            // Only now: the report of an unfinished attempt that could not be shown comes again at the next start. The result of an update
            // start does not, so the log below is the only place that has it.
            startup.UnfinishedReported();
        }
        catch (Exception ex)
        {
            log.Error($"The result of the update before this start could not be shown: {startup.Info}", ex);
        }

        try
        {
            await startup.CleanUpAsync();
        }
        catch (Exception ex)
        {
            log.Error("The clean-up after an update failed.", ex);
        }

        // Handles its failures itself.
        await controller.CheckAtStartAsync();
    }

    // The last work of the process: the updater waits for its end. Without a wish, or when the main window was not really closed, nothing starts.
    private void StartWantedUpdate()
    {
        if (_updateOnClose.Take() is { } update)
        {
            _launchUpdate?.Invoke(update);
        }
    }

    private void OpenChangelog(AppPaths paths, AppTexts texts, IAppLog log)
    {
        var file = ReadmeFiles.ChangelogIn(paths.ProgramRoot);
        try
        {
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            log.Warn($"The changelog '{file}' could not be opened: {ex.Message}");
            MessageBox.Show(MainWindow, texts.ChangelogFailed(ex.Message), texts.MenuHelpChangelog, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // The two variables for trying out updates by hand exist only in a debug build.
    private static string? UpdateFeed()
    {
#if DEBUG
        return Environment.GetEnvironmentVariable("TWMT_UPDATE_FEED");
#else
        return null;
#endif
    }

    private static bool SkipStartMarker()
    {
#if DEBUG
        return Environment.GetEnvironmentVariable("TWMT_UPDATE_SKIP_MARKER") == "1";
#else
        return false;
#endif
    }
}
