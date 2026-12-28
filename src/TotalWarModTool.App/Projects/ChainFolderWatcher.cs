using System.IO;
using System.Windows.Threading;
using TotalWarModTool.Logging;

namespace TotalWarModTool.App;

/// <summary>
/// Watches the folder of the active project and says when something below it changed, so the build chain reads the disk again. Only a signal:
/// the chain reads the folders itself. Must be created on the UI thread; <see cref="Changed"/> comes on it, after <see cref="DebounceDelay"/>
/// without a new signal. A watcher that fails is logged and given up; the refresh when the window is activated still catches the changes.
/// </summary>
public sealed class ChainFolderWatcher : IDisposable
{
    public static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(300);

    private readonly IAppLog _log;
    private readonly DispatcherTimer _timer;
    private FileSystemWatcher? _watcher;

    // The folder of the last Watch call, also when it could not be watched: the same folder again is no new attempt (and no new warning).
    private string? _folder;

    public ChainFolderWatcher(IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _timer = new DispatcherTimer { Interval = DebounceDelay };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Something below the watched folder changed; raised on the UI thread after the pause.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Watches <paramref name="projectFolder"/> and its sub folders instead of the folder watched so far. Null stops watching. A folder that
    /// cannot be watched (it is missing, the system refuses) is logged and not watched.
    /// </summary>
    public void Watch(string? projectFolder)
    {
        if (projectFolder is not null && string.Equals(projectFolder, _folder, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Stop();
        _folder = projectFolder;
        if (projectFolder is null)
        {
            return;
        }

        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(projectFolder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
            };
            watcher.Created += OnSignal;
            watcher.Changed += OnSignal;
            watcher.Deleted += OnSignal;
            watcher.Renamed += OnSignal;
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            watcher?.Dispose();
            _log.Warn($"The project folder \"{MessageText.EscapeControlCharacters(projectFolder)}\" cannot be watched for changes: {ex.Message}");
        }
    }

    public void Dispose()
    {
        Stop();
        _folder = null;
    }

    private void Stop()
    {
        _timer.Stop();
        if (_watcher is { } watcher)
        {
            _watcher = null;
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
    }

    // Comes from a pool thread: the timer is restarted on its own thread, so the pause starts again with every signal.
    private void OnSignal(object sender, FileSystemEventArgs e) => _timer.Dispatcher.BeginInvoke(() =>
    {
        if (ReferenceEquals(sender, _watcher))
        {
            _timer.Stop();
            _timer.Start();
        }
    });

    // The watcher lost track (its buffer overflowed, the folder went away). It is given up: one warning, no new attempts.
    private void OnError(object sender, ErrorEventArgs e) => _timer.Dispatcher.BeginInvoke(() =>
    {
        if (ReferenceEquals(sender, _watcher))
        {
            _log.Warn($"Watching the project folder \"{MessageText.EscapeControlCharacters(_folder ?? string.Empty)}\" stopped: {e.GetException().Message}");
            Stop();
        }
    });
}
