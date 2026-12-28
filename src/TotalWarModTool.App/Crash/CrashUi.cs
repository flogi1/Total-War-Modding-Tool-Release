using System.Windows;
using System.Windows.Threading;
using TotalWarModTool.Logging;

namespace TotalWarModTool.App;

/// <summary>The real windows of the crash handling.</summary>
internal sealed class CrashUi(Application app, AppTexts texts, CrashActions actions, IAppLog log) : ICrashUi
{
    public bool IsUiThread => app.Dispatcher.CheckAccess();

    public void Post(Action action) => app.Dispatcher.BeginInvoke(DispatcherPriority.Send, action);

    /// <summary>
    /// The dialog, owned by the active window or the main window (never by a progress window, see <see cref="CrashDialogOwner"/>, and never
    /// by another crash dialog, which may be on its way out).
    /// </summary>
    public ICrashDialog Create(CrashInfo info)
    {
        var active = app.Windows.Cast<Window>().FirstOrDefault(window => window.IsActive && window is not CrashDialog);
        var owner = CrashDialogOwner.Choose(active, app.MainWindow is CrashDialog ? null : app.MainWindow);
        return new CrashDialog(new CrashDialogViewModel(texts, info, actions, log))
        {
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        };
    }

    // Without the app's own window on purpose: it is shown when the UI thread does not answer.
    public void ShowFallback() =>
        MessageBox.Show(texts.CrashFatalMessage, texts.CrashTitle, MessageBoxButton.OK, MessageBoxImage.Error);
}
