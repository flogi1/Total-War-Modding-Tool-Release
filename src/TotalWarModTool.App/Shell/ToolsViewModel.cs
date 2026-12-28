using System.Windows.Input;

namespace TotalWarModTool.App.Shell;

/// <summary>
/// The commands of the catalog and search windows, for the tiles, the toolbar, the menu "Tools" and the keyboard shortcuts of the main window.
/// The composition root creates it with the actions that open the windows.
/// </summary>
public sealed class ToolsViewModel(Action openCatalog, Action openSearch)
{
    /// <summary>Opens the catalog window.</summary>
    public ICommand OpenCatalogCommand { get; } = new RelayCommand(openCatalog);

    /// <summary>Opens the search window.</summary>
    public ICommand OpenSearchCommand { get; } = new RelayCommand(openSearch);
}
