using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>The wish "update after this close". It holds for one attempt to close, never for a later one. UI thread only.</summary>
internal sealed class UpdateOnClose
{
    private PreparedUpdate? _update;
    private bool _windowClosed;

    /// <summary>Owns the update from here on. A former one is disposed.</summary>
    public void Want(PreparedUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (!ReferenceEquals(_update, update))
        {
            _update?.Dispose();
        }

        _update = update;
        _windowClosed = false;
    }

    /// <summary>The close was refused or cancelled, or Windows ends the session: disposes the update. Without a wish nothing happens.</summary>
    public void Withdraw()
    {
        _update?.Dispose();
        _update = null;
    }

    /// <summary>The main window is really closed.</summary>
    public void WindowClosed() => _windowClosed = true;

    /// <summary>The update to start now; null without a wish or while the window was not closed. Hands over the ownership.</summary>
    public PreparedUpdate? Take()
    {
        if (!_windowClosed)
        {
            return null;
        }

        var update = _update;
        _update = null;
        return update;
    }
}
