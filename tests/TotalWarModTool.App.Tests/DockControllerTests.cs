using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using TotalWarModTool.App.Shell;
using TotalWarModTool.Localization;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class DockControllerTests
{
    // Two dummy contents in place of the catalog and the search view; the pane lives in a shown host window, so its tab control applies its
    // template and the selected content is really laid out (a content still held by a presenter would throw when it is added elsewhere).
    private sealed class Setup
    {
        public Setup(bool catalogDocked = false, bool searchDocked = false)
        {
            Ui = new UiText(Path.Combine(RepoRoot.Find(), "locales"));
            Texts = new AppTexts(Ui);
            Settings = new GlobalSettings { CatalogDocked = catalogDocked, SearchDocked = searchDocked };
            Pane = new DockPane(Texts);
            Host = new Window { ShowActivated = false, Width = 600, Height = 400, Content = Pane };
            Host.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
                File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
            Host.Show();
            Catalog = new DockableTool(ToolId.Catalog, CatalogContent, () => CatalogTitle, () => Settings.CatalogWindow, p => Settings.CatalogWindow = p,
                () => Settings.CatalogDocked, d => Settings.CatalogDocked = d);
            Search = new DockableTool(ToolId.Search, SearchContent, () => "Search title", () => Settings.SearchWindow, p => Settings.SearchWindow = p,
                () => Settings.SearchDocked, d => Settings.SearchDocked = d);
            Dock = new DockController(Pane, tool =>
            {
                var window = new DockableToolWindow(tool, Texts) { ShowActivated = false };
                Windows.Add(window);
                return window;
            }, visible => PaneVisible = visible);
        }

        public UiText Ui { get; }

        public AppTexts Texts { get; }

        // The title of the catalog as its delegate reads it; a test changes it to see the title follow the language.
        public string CatalogTitle { get; set; } = "Catalog title";

        public GlobalSettings Settings { get; }

        public DockPane Pane { get; }

        public Window Host { get; }

        public UserControl CatalogContent { get; } = new() { Content = new TextBlock { Text = "catalog" } };

        public UserControl SearchContent { get; } = new() { Content = new TextBlock { Text = "search" } };

        public DockableTool Catalog { get; }

        public DockableTool Search { get; }

        public DockController Dock { get; }

        public List<DockableToolWindow> Windows { get; } = [];

        public bool? PaneVisible { get; private set; }

        public void Register()
        {
            Dock.Register(Catalog);
            Dock.Register(Search);
            Pump();
        }

        // Bindings, template parts and the selected tab arrive through the dispatcher.
        public void Pump()
        {
            Host.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Host.UpdateLayout();
            foreach (var window in Windows.Where(w => w.IsVisible))
            {
                window.UpdateLayout();
            }
        }
    }

    // The owner of a content: the pane or a tool window, found by walking up the logical tree. The holder that keeps the content is both its
    // logical and its visual parent, so a content never sits in two places.
    private static DependencyObject? OwnerOf(FrameworkElement content)
    {
        Assert.Same(LogicalTreeHelper.GetParent(content), VisualTreeHelper.GetParent(content));
        for (var node = LogicalTreeHelper.GetParent(content); node is not null; node = LogicalTreeHelper.GetParent(node))
        {
            if (node is DockPane or DockableToolWindow)
            {
                return node;
            }
        }

        return null;
    }

    private static ToolHeader HeaderIn(DockPane pane, ToolId id) =>
        Assert.IsType<ToolHeader>(pane.Tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, id)).Header);

    private static void Click(ToolHeader header, Setup s)
    {
        header.ToggleButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        s.Pump();
    }

    [Fact] public void Show_opens_the_window_when_undocked() => Sta.Run(() =>
    {
        var s = new Setup();
        s.Register();

        s.Dock.Show(ToolId.Catalog);
        s.Dock.Show(ToolId.Catalog);
        s.Pump();

        var window = Assert.Single(s.Windows);
        Assert.True(window.IsVisible);
        Assert.False(window.ShowInTaskbar);
        Assert.Equal("Catalog title", window.Title);
        Assert.Same(window, OwnerOf(s.CatalogContent));
        Assert.True(s.CatalogContent.IsVisible);
        Assert.Equal((false, s.Texts.DockDock), (window.Header.IsDocked, window.Header.ToggleButton.Content));
        Assert.Equal(0, s.Pane.Count);
        Assert.Null(s.PaneVisible);
        Assert.False(s.Dock.IsDocked(ToolId.Catalog));
        s.Host.Close();
    });

    [Fact] public void Dock_moves_the_content_into_the_pane_and_closes_the_window() => Sta.Run(() =>
    {
        var s = new Setup();
        s.Register();
        s.Dock.Show(ToolId.Catalog);
        s.Pump();
        var window = Assert.Single(s.Windows);

        // The button in the head of the window docks.
        Click(window.Header, s);

        Assert.False(window.IsVisible);
        Assert.Same(s.Pane, OwnerOf(s.CatalogContent));
        Assert.True(s.CatalogContent.IsVisible);
        Assert.Equal(1, s.Pane.Count);
        Assert.Equal(true, s.PaneVisible);
        Assert.True(s.Dock.IsDocked(ToolId.Catalog));
        var header = HeaderIn(s.Pane, ToolId.Catalog);
        Assert.Equal((true, s.Texts.DockUndock, "Catalog title"), (header.IsDocked, header.ToggleButton.Content, header.TitleText.Text));

        // Docking a docked tool changes nothing.
        s.Dock.Dock(ToolId.Catalog);
        Assert.Equal((1, 1), (s.Pane.Count, s.Windows.Count));
        s.Host.Close();
    });

    [Fact] public void A_cancelled_close_keeps_the_tool_in_its_window() => Sta.Run(() =>
    {
        var s = new Setup();
        s.Register();
        s.Dock.Show(ToolId.Catalog);
        s.Pump();
        var window = Assert.Single(s.Windows);
        var cancel = true;
        window.Closing += (_, e) => e.Cancel = cancel;

        s.Dock.Dock(ToolId.Catalog);
        s.Pump();

        Assert.True(window.IsVisible);
        Assert.Same(window, OwnerOf(s.CatalogContent));
        Assert.True(s.CatalogContent.IsVisible);
        Assert.Equal((false, false, 0), (s.Dock.IsDocked(ToolId.Catalog), s.Settings.CatalogDocked, s.Pane.Count));
        Assert.Null(s.PaneVisible);

        cancel = false;
        s.Dock.Dock(ToolId.Catalog);
        s.Pump();
        Assert.Same(s.Pane, OwnerOf(s.CatalogContent));
        Assert.False(window.IsVisible);
        s.Host.Close();
    });

    [Fact] public void Undock_moves_it_back_and_hides_the_pane_when_empty() => Sta.Run(() =>
    {
        var s = new Setup(catalogDocked: true, searchDocked: true);
        s.Register();
        Assert.Equal(2, s.Pane.Count);

        // The button in the tab header undocks.
        Click(HeaderIn(s.Pane, ToolId.Catalog), s);

        Assert.Equal(1, s.Pane.Count);
        Assert.Equal(true, s.PaneVisible);
        var window = Assert.Single(s.Windows);
        Assert.True(window.IsVisible);
        Assert.Same(window, OwnerOf(s.CatalogContent));
        Assert.Same(s.Pane, OwnerOf(s.SearchContent));
        Assert.False(s.Dock.IsDocked(ToolId.Catalog));

        s.Dock.Undock(ToolId.Search);
        s.Pump();

        Assert.Equal(0, s.Pane.Count);
        Assert.Equal(false, s.PaneVisible);
        Assert.Equal(2, s.Windows.Count);
        Assert.Same(s.Windows[1], OwnerOf(s.SearchContent));

        // Undocking an undocked tool changes nothing.
        s.Dock.Undock(ToolId.Search);
        Assert.Equal(2, s.Windows.Count);
        s.Host.Close();
    });

    [Fact] public void Dock_undock_dock_three_times_keeps_one_parent() => Sta.Run(() =>
    {
        var s = new Setup();
        s.Register();
        s.Dock.Show(ToolId.Catalog);
        s.Pump();

        for (var i = 0; i < 3; i++)
        {
            s.Dock.Dock(ToolId.Catalog);
            s.Dock.Show(ToolId.Catalog);
            s.Pump();
            Assert.Same(s.Pane, OwnerOf(s.CatalogContent));
            Assert.True(s.CatalogContent.IsVisible);

            s.Dock.Undock(ToolId.Catalog);
            s.Pump();
            Assert.Same(s.Windows[^1], OwnerOf(s.CatalogContent));
            Assert.True(s.CatalogContent.IsVisible);
        }

        Assert.Equal(4, s.Windows.Count);
        Assert.All(s.Windows.SkipLast(1), window => Assert.False(window.IsVisible));

        // The user closes the window with X: the content is free, and the next Show puts it into a new window.
        s.Windows[^1].Close();
        Assert.Null(LogicalTreeHelper.GetParent(s.CatalogContent));
        Assert.Null(VisualTreeHelper.GetParent(s.CatalogContent));

        s.Dock.Show(ToolId.Catalog);
        s.Pump();
        Assert.Equal(5, s.Windows.Count);
        Assert.Same(s.Windows[^1], OwnerOf(s.CatalogContent));

        // Docking straight after the X: no window is open, the content goes into the pane.
        s.Windows[^1].Close();
        s.Dock.Dock(ToolId.Catalog);
        s.Pump();
        Assert.Same(s.Pane, OwnerOf(s.CatalogContent));
        Assert.Equal(5, s.Windows.Count);

        // Closing the open windows (the main window does it when it closes) frees their contents.
        s.Dock.Show(ToolId.Search);
        s.Pump();
        s.Dock.CloseWindows();
        Assert.False(s.Windows[^1].IsVisible);
        Assert.Null(LogicalTreeHelper.GetParent(s.SearchContent));
        Assert.Same(s.Pane, OwnerOf(s.CatalogContent));
        s.Host.Close();
    });

    [Fact] public void Docked_tools_are_restored_into_the_pane_at_start() => Sta.Run(() =>
    {
        var s = new Setup(catalogDocked: true);
        s.Register();

        Assert.Empty(s.Windows);
        Assert.Equal(1, s.Pane.Count);
        Assert.Equal(true, s.PaneVisible);
        Assert.True(s.Dock.IsDocked(ToolId.Catalog));
        Assert.False(s.Dock.IsDocked(ToolId.Search));
        Assert.Same(s.Pane, OwnerOf(s.CatalogContent));
        Assert.Null(LogicalTreeHelper.GetParent(s.SearchContent));

        s.Dock.Show(ToolId.Catalog);
        s.Pump();

        Assert.Empty(s.Windows);
        Assert.Same(s.CatalogContent, ((Border)((TabItem)s.Pane.Tabs.SelectedItem).Content).Child);
        Assert.True(s.CatalogContent.IsVisible);
        s.Host.Close();
    });

    [Fact] public void Titles_and_buttons_follow_the_language() => Sta.Run(() =>
    {
        var s = new Setup(searchDocked: true);
        s.Register();
        s.Dock.Show(ToolId.Catalog);
        s.Pump();
        var window = Assert.Single(s.Windows);

        s.CatalogTitle = "Katalog";
        s.Ui.Load("de");
        s.Pump();

        Assert.Equal(("Katalog", "Katalog", "Andocken"), (window.Title, window.Header.TitleText.Text, window.Header.ToggleButton.Content));
        Assert.Equal("Abdocken", HeaderIn(s.Pane, ToolId.Search).ToggleButton.Content);
        s.Host.Close();
    });

    [Fact] public void Settings_follow_dock_and_undock() => Sta.Run(() =>
    {
        var s = new Setup();
        s.Register();
        s.Dock.Show(ToolId.Catalog);
        s.Pump();

        s.Dock.Dock(ToolId.Catalog);

        Assert.Equal((true, false), (s.Settings.CatalogDocked, s.Settings.SearchDocked));
        // The window stored its placement when it closed for the docking.
        Assert.NotNull(s.Settings.CatalogWindow);
        Assert.Null(s.Settings.SearchWindow);

        s.Dock.Dock(ToolId.Search);
        Assert.Equal((true, true), (s.Settings.CatalogDocked, s.Settings.SearchDocked));

        s.Dock.Undock(ToolId.Catalog);
        Assert.Equal((false, true), (s.Settings.CatalogDocked, s.Settings.SearchDocked));
        s.Host.Close();
    });
}
