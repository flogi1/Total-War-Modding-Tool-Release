namespace TotalWarModTool.App.Shell;

/// <summary>
/// Moves each tool between its own window and a tab of the dock pane; the content and its view model stay the same. A content has one
/// parent at a time: the window lets it go before the pane takes it (the window closes first), the pane before a window takes it.
/// Default is the own window; the dock state of each tool is kept through its <see cref="DockableTool.WriteDocked"/>.
/// </summary>
public sealed class DockController
{
    private readonly DockPane _pane;
    private readonly Func<DockableTool, DockableToolWindow> _createWindow;
    private readonly Action<bool> _setPaneVisible;
    private readonly Dictionary<ToolId, (DockableTool Tool, ToolWindowService Windows)> _tools = [];

    /// <param name="createWindow">Creates the window of a tool with its owner set; called when the tool is shown undocked and has no window open.</param>
    /// <param name="setPaneVisible">Shows or hides the pane in the main window.</param>
    public DockController(DockPane pane, Func<DockableTool, DockableToolWindow> createWindow, Action<bool> setPaneVisible)
    {
        ArgumentNullException.ThrowIfNull(pane);
        ArgumentNullException.ThrowIfNull(createWindow);
        ArgumentNullException.ThrowIfNull(setPaneVisible);

        _pane = pane;
        _createWindow = createWindow;
        _setPaneVisible = setPaneVisible;
        pane.UndockRequested += (_, id) => Undock(id);
    }

    /// <summary>Adds a tool. A tool that was docked goes into the pane at once (the pane shows, no tab is selected); others wait for <see cref="Show"/>.</summary>
    public void Register(DockableTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (_tools.ContainsKey(tool.Id))
        {
            throw new InvalidOperationException($"The tool {tool.Id} is registered already.");
        }

        _tools.Add(tool.Id, (tool, new ToolWindowService(() => CreateWindow(tool))));
        if (tool.ReadDocked())
        {
            _pane.Add(tool);
            _setPaneVisible(true);
        }
    }

    /// <summary>Shows the tool where it lives: the tab in the pane when docked, otherwise its window (opened or activated).</summary>
    public void Show(ToolId id)
    {
        var (_, windows) = _tools[id];
        if (IsDocked(id))
        {
            _setPaneVisible(true);
            _pane.Select(id);
            return;
        }

        windows.ShowOrActivate();
    }

    /// <summary>Closes the window of the tool and puts the content into the pane, selected. Nothing when the tool is docked already or its window refuses to close.</summary>
    public void Dock(ToolId id)
    {
        var (tool, windows) = _tools[id];
        if (IsDocked(id))
        {
            return;
        }

        // The window lets the content go when it closes. A window that stays open keeps it: the tool is not docked then.
        if (!windows.Close())
        {
            return;
        }

        _pane.Add(tool);
        tool.WriteDocked(true);
        _setPaneVisible(true);
        _pane.Select(id);
    }

    /// <summary>Takes the content out of the pane and opens the window with it; the pane hides when it is empty. Nothing when the tool is not docked.</summary>
    public void Undock(ToolId id)
    {
        var (tool, windows) = _tools[id];
        if (!IsDocked(id))
        {
            return;
        }

        _pane.Remove(id);
        tool.WriteDocked(false);
        if (_pane.Count == 0)
        {
            _setPaneVisible(false);
        }

        windows.ShowOrActivate();
    }

    public bool IsDocked(ToolId id) => _pane.Contains(id);

    /// <summary>Closes the open tool windows, so they store their placement; for the main window when it closes. The dock states stay.</summary>
    public void CloseWindows()
    {
        foreach (var (_, windows) in _tools.Values)
        {
            windows.Close();
        }
    }

    private DockableToolWindow CreateWindow(DockableTool tool)
    {
        var window = _createWindow(tool);
        window.DockRequested += (_, _) => Dock(tool.Id);
        return window;
    }
}
