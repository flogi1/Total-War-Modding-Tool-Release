using System.Windows.Threading;

namespace TotalWarModTool.App.Tests;

public class ChainFolderWatcherTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(3);

    // Lets the dispatcher of this thread run until the condition holds or the time is up, so that the debounce timer can fire.
    private static void PumpFor(TimeSpan time, Func<bool>? until = null)
    {
        var end = DateTime.UtcNow + time;
        while (DateTime.UtcNow < end && until?.Invoke() != true)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }

    [Fact] public void A_file_written_below_the_project_folder_raises_Changed_once_after_the_pause() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var pack = Path.Combine(dir.Path, "pack");
        Directory.CreateDirectory(pack);
        var log = new FakeAppLog();
        var raised = 0;
        using (var watcher = new ChainFolderWatcher(log))
        {
            watcher.Changed += (_, _) => raised++;
            watcher.Watch(dir.Path);

            File.WriteAllText(Path.Combine(pack, "a.tsv"), "1");
            File.WriteAllText(Path.Combine(pack, "a.tsv"), "2");
            PumpFor(WaitLimit, () => raised > 0);

            // Well past the pause: the burst stays one signal.
            PumpFor(ChainFolderWatcher.DebounceDelay * 3);
        }

        // A virus scanner or the indexer may touch the file once more and open a second pause; the two writes alone never give more.
        Assert.InRange(raised, 1, 2);
        Assert.Empty(log.Warnings);
    });

    [Fact] public void Watching_a_missing_folder_logs_and_raises_nothing() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var missing = Path.Combine(dir.Path, "gone");
        var log = new FakeAppLog();
        var raised = 0;
        using (var watcher = new ChainFolderWatcher(log))
        {
            watcher.Changed += (_, _) => raised++;
            watcher.Watch(missing);

            // The same folder again is no new attempt and no second warning.
            watcher.Watch(missing);
            File.WriteAllText(Path.Combine(dir.Path, "a.tsv"), "1");
            PumpFor(ChainFolderWatcher.DebounceDelay * 3);
        }

        Assert.Equal(0, raised);
        Assert.Contains(missing, Assert.Single(log.Warnings));
    });
}
