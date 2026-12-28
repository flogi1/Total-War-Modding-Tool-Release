using System.Windows;

namespace TotalWarModTool.App;

/// <summary>Opens a tool window (settings, playsets) non-modal and only once: another request activates the window that is open.</summary>
/// <param name="create">Creates a new window (owner and view model are set by the composition root). Called only when none is open.</param>
public sealed class ToolWindowService(Func<Window> create)
{
    private Window? _window;

    /// <summary>Whether the window is open (shown and not closed since).</summary>
    public bool IsOpen => _window is not null;

    /// <summary>
    /// Closes the open window; nothing when none is open. A closed window lets its content go, so a content that moves elsewhere (a dockable
    /// tool) is released. When a handler of <see cref="Window.Closing"/> cancels, the window stays open with its content.
    /// </summary>
    /// <returns>True when no window is open afterwards.</returns>
    public bool Close()
    {
        if (_window is not { } window)
        {
            return true;
        }

        window.Close();
        if (IsOpen)
        {
            return false;
        }

        window.Content = null;
        return true;
    }

    public void ShowOrActivate()
    {
        if (_window is { } open)
        {
            // A minimized window would be activated without coming back on screen.
            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        var window = create();
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }
        };
        _window = window;
        window.Show();
    }
}
