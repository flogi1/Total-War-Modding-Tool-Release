using System.Windows;
using System.Windows.Data;

namespace TotalWarModTool.App.Shell;

/// <summary>
/// The own window of a dockable tool: the head with the button "Dock" and the content of the tool. The owner is set by whoever creates it.
/// When the window closes (also with X) it lets the content go, so the content can be put into the pane or into the next window.
/// </summary>
public sealed partial class DockableToolWindow : Window
{
    public DockableToolWindow(DockableTool tool, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(texts);

        InitializeComponent();
        Header = new ToolHeader(texts, tool.Title) { IsDocked = false };
        Header.ToggleRequested += (_, _) => DockRequested?.Invoke(this, EventArgs.Empty);
        HeaderHost.Child = Header;
        SetBinding(TitleProperty, new Binding(nameof(ToolHeader.Title)) { Source = Header, Mode = BindingMode.OneWay });

        // Throws when the content still has a parent: the caller detaches it first (one parent at a time).
        ContentHolder.Child = tool.Content;
        _ = new WindowPlacementTracker(this, tool.ReadPlacement, tool.WritePlacement);
        Closed += (_, _) => ContentHolder.Child = null;
    }

    /// <summary>The user pressed "Dock" in the head of the window.</summary>
    public event EventHandler? DockRequested;

    internal ToolHeader Header { get; }
}
