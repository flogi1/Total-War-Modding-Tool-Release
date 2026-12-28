using System.Diagnostics;
using System.IO;
using System.Windows;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>Entry point of the release tool (code only, without App.xaml).</summary>
public static class App
{
    /// <summary>Title of every window of the tool.</summary>
    public const string Title = "Total War Modding Tool: Release";

    private static int _crashed;

    /// <summary>Starts the window.</summary>
    [STAThread]
    public static void Main()
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        ReleaseWindow? window = null;

        // Before the window: its constructor can fail too. An unexpected error must not leave a changed version or changelog behind.
        application.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;

            // Past the commit the window stays: its protocol says what is missing.
            if (!Crash(window, e.Exception))
            {
                application.Shutdown(1);
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(window, e.ExceptionObject);

        if (ReleasePaths.FindRoot(AppContext.BaseDirectory) is not { } root)
        {
            MessageBox.Show($"{ReleaseProduct.SolutionName} nicht gefunden. Das Werkzeug muss im Projektordner liegen (release-tool\\).", Title);
            return;
        }

        var paths = new ReleasePaths(root);

        // Once, at the start: a rebuild while the tool runs must not make this process look current.
        var toolBuiltUtc = ToolWrittenUtc();

        // The one place the input of a run comes from. gh is looked up for every new run; a run that is built keeps what was found, so after
        // installing gh only a new build sees it.
        window = new ReleaseWindow(paths, (version, unreleased, feedFolder) => new ReleaseOptions(
            paths,
            version,
            unreleased,
            feedFolder,
            DateOnly.FromDateTime(DateTime.Now),
            ReleaseProduct.KeyFile,
            UpdateProduct.ProductionPublicKey,
            UpdateProduct.SparePublicKey,
            UpdateProduct.PublicRepository,
            GhLocator.Find(),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            toolBuiltUtc));
        // Logging off closes the window without asking and ignores a cancelled Closing.
        application.SessionEnding += (_, e) => e.Cancel = !window.AllowSessionEnd();
        application.Run(window);

        // The window can be gone while a step still runs.
        window.RevertAtExit();
    }

    // The newest of the tool's own files: a change in a library rebuilds its DLL, not the exe.
    private static DateTime ToolWrittenUtc() =>
        Directory.EnumerateFiles(AppContext.BaseDirectory, "TotalWarModTool*")
            .Where(file => Path.GetExtension(file) is ".exe" or ".dll")
            .Select(File.GetLastWriteTimeUtc)
            .DefaultIfEmpty(DateTime.MaxValue)
            .Max();

    // True when the application has to stay open. Only the first crash is shown in a box, so that no later one hides it.
    private static bool Crash(ReleaseWindow? window, object error)
    {
        if (Interlocked.Exchange(ref _crashed, 1) == 1)
        {
            window?.Note("FEHLER: Weiterer unerwarteter Fehler: " + error);
            return true;
        }

        var keepOpen = false;
        var message = error.ToString() ?? "Unbekannter Fehler.";
        try
        {
            if (window is not null)
            {
                (keepOpen, var notes) = window.RevertAfterCrash();
                message = notes.Length == 0 ? message : notes + Environment.NewLine + Environment.NewLine + message;
            }
        }
        catch (Exception second)
        {
            message += Environment.NewLine + Environment.NewLine + "Zusätzlich beim Zurücknehmen: " + second.Message;
        }

        try
        {
            MessageBox.Show(message, Title + ": unerwarteter Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception second)
        {
            // Nothing left to show it with.
            Trace.WriteLine(second);
        }

        return keepOpen;
    }
}
