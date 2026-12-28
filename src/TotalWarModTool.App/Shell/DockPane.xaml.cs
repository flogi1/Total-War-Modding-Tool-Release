using System.Windows.Controls;

namespace TotalWarModTool.App.Shell;

/// <summary>
/// The dock pane: a tab per docked tool with the title and the button "Undock" in its header. Which tools are in it decides the
/// <see cref="DockController"/>; the pane only holds them.
/// </summary>
public sealed partial class DockPane : UserControl
{
    private readonly AppTexts _texts;

    public DockPane(AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(texts);

        InitializeComponent();
        _texts = texts;
    }

    /// <summary>The user pressed "Undock" in the header of the tab of this tool.</summary>
    public event EventHandler<ToolId>? UndockRequested;

    /// <summary>The number of docked tools.</summary>
    public int Count => Tabs.Items.Count;

    /// <summary>Whether the tool has a tab here.</summary>
    public bool Contains(ToolId id) => ItemOf(id) is not null;

    /// <summary>Adds a tab for the tool at the end, without selecting it. Throws when the content still has a parent or the tool is here already.</summary>
    public void Add(DockableTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (Contains(tool.Id))
        {
            throw new InvalidOperationException($"The tool {tool.Id} is docked already.");
        }

        var header = new ToolHeader(_texts, tool.Title) { IsDocked = true };
        header.ToggleRequested += (_, _) => UndockRequested?.Invoke(this, tool.Id);
        Tabs.Items.Add(new TabItem { Header = header, Content = new Border { Child = tool.Content }, Tag = tool.Id });
    }

    /// <summary>Removes the tab of the tool and lets its content go; nothing when the tool has no tab.</summary>
    public void Remove(ToolId id)
    {
        if (ItemOf(id) is not { } item)
        {
            return;
        }

        ((Border)item.Content).Child = null;
        Tabs.Items.Remove(item);
    }

    /// <summary>Selects the tab of the tool; nothing when the tool has no tab.</summary>
    public void Select(ToolId id)
    {
        if (ItemOf(id) is { } item)
        {
            Tabs.SelectedItem = item;
        }
    }

    private TabItem? ItemOf(ToolId id) => Tabs.Items.OfType<TabItem>().FirstOrDefault(item => item.Tag is ToolId tag && tag == id);
}
