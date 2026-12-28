using System.Windows;

namespace TotalWarModTool.App;

/// <summary>The WPF side of <see cref="IUpdateDialogs"/>: <see cref="ChoiceWindow"/> questions owned by the main window. Wiring only.</summary>
internal sealed class UpdateDialogs : IUpdateDialogs
{
    private readonly AppTexts _texts;
    private readonly Func<Window?> _owner;

    /// <param name="owner">Returns the window that owns the dialogs (the main window); null when there is none.</param>
    public UpdateDialogs(AppTexts texts, Func<Window?> owner)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(owner);
        _texts = texts;
        _owner = owner;
    }

    public void ShowMessage(string message) => Ask(message, _texts.UpdateClose);

    // The last button is the harmless one: Enter and Esc never start anything.
    public UpdateOffer AskAvailable(string message) => Ask(message, _texts.UpdateInstall, _texts.UpdateReleasePage, _texts.UpdateLater) switch
    {
        0 => UpdateOffer.Install,
        1 => UpdateOffer.ReleasePage,
        _ => UpdateOffer.Later,
    };

    public bool OfferReleasePage(string message) => Ask(message, _texts.UpdateReleasePage, _texts.UpdateClose) == 0;

    public bool AskRestart(string message) => Ask(message, _texts.UpdateReadyRestart, _texts.DialogCancel) == 0;

    private int Ask(string message, params string[] buttons)
    {
        var safe = buttons.Length - 1;
        var window = new ChoiceWindow(_texts.UpdateTitle, message, [], buttons, defaultIndex: safe, cancelIndex: safe);
        if (_owner() is { IsLoaded: true } owner)
        {
            window.Owner = owner;
        }

        window.ShowDialog();
        return window.Result;
    }
}
