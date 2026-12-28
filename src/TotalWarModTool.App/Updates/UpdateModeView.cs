using System.Windows;

namespace TotalWarModTool.App;

/// <summary>Shows it all in a <see cref="ProgressWindow"/>; question and errors are <see cref="ChoiceWindow"/>s owned by it.</summary>
internal sealed class UpdateModeView(AppTexts texts) : IUpdateModeView
{
    private readonly LatestProgress _progress = new();
    private ProgressWindow? _window;

    /// <summary>Before the first call of the other members. <paramref name="requestCancel"/> is called by Cancel and by the close box.</summary>
    public void Open(Action requestCancel)
    {
        _window = new ProgressWindow(texts.UpdateApplyTitle, texts, _progress, requestCancel)
        {
            ShowInTaskbar = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
        _window.Show();
    }

    public void Close() => _window?.CloseByRunner();

    public void ShowText(string text) => _progress.Report(new(0, null, text));

    public void DisableCancel() => _window?.DisableCancel();

    // Only a click on the button cancels: Enter, Esc and the close box keep waiting.
    public bool AskKeepWaiting(string message) => Ask(message, texts.UpdateApplyWait, texts.UpdateApplyCancel) == 0;

    public void ShowError(string message) => Ask(message, texts.UpdateClose);

    private int Ask(string message, params string[] buttons)
    {
        var window = new ChoiceWindow(texts.UpdateApplyTitle, message, [], buttons, defaultIndex: 0, cancelIndex: 0) { Owner = _window };
        window.ShowDialog();
        return window.Result;
    }
}
