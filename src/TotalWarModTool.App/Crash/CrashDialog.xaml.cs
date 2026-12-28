using System.Windows;
using System.Windows.Threading;

namespace TotalWarModTool.App;

/// <summary>
/// The dialog of <see cref="CrashHandler"/>: what happened, the details to copy into a bug report, and the buttons Open log, Copy details,
/// Report error, Exit and Close. What they do is in <see cref="CrashDialogViewModel"/>.
/// </summary>
public sealed partial class CrashDialog : Window, ICrashDialog
{
    private static readonly TimeSpan WatchInterval = TimeSpan.FromMilliseconds(250);

    private readonly CrashDialogViewModel _viewModel;
    private readonly DispatcherTimer _watch;
    private bool _closed;

    public CrashDialog(CrashDialogViewModel viewModel)
    {
        _viewModel = viewModel;

        InitializeComponent();
        DataContext = viewModel;

        // The end of an operation is not announced: looked at while the dialog is open, so that Exit becomes usable by itself.
        _watch = new DispatcherTimer { Interval = WatchInterval };
        _watch.Tick += (_, _) => _viewModel.Refresh();
        _watch.Start();
    }

    internal bool IsWatching => _watch.IsEnabled;

    public void ShowModal() => ShowDialog();

    public void SwitchToFatal(CrashInfo info) => _viewModel.SwitchToFatal(info);

    public void WaitUntilClosed()
    {
        if (_closed)
        {
            return;
        }

        var frame = new DispatcherFrame();
        Closed += (_, _) => frame.Continue = false;
        Dispatcher.PushFrame(frame);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _watch.Stop();
        _viewModel.Detach();
        base.OnClosed(e);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
