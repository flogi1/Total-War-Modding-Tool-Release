using System.Windows.Controls;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Shell;

/// <summary>The tools that live either in a window of their own or in a tab of the dock pane.</summary>
public enum ToolId
{
    Catalog,
    Search,
}

/// <summary>
/// A tool for the <see cref="DockController"/>: its one content, created once and moved between its window and the pane, and where its
/// placement and its dock state are kept.
/// </summary>
/// <param name="Title">The title of the window and the tab; read again when the language changes.</param>
/// <param name="ReadPlacement">The saved placement of the window, read when a window is created.</param>
/// <param name="WritePlacement">Takes the placement of the window when it closes.</param>
/// <param name="ReadDocked">Whether the tool was docked, read when it is registered.</param>
/// <param name="WriteDocked">Takes the dock state after every dock and undock.</param>
public sealed record DockableTool(
    ToolId Id,
    UserControl Content,
    Func<string> Title,
    Func<WindowPlacement?> ReadPlacement,
    Action<WindowPlacement> WritePlacement,
    Func<bool> ReadDocked,
    Action<bool> WriteDocked);
