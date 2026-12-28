using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using TotalWarModTool.Catalog;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class SearchViewTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));

    // One object hit with a name (mod), one row hit (vanilla) in a capped group, one game text longer than the list shows.
    private static SearchResult Result() => new(
        [new IndexEntry("building_levels_tables", "b_barracks", SourceKind.Mod, "mod.pack", "Barracks")], 1,
        [new IndexEntry("effects_tables", "e_gold", SourceKind.Vanilla, "data.pack", null)], 4,
        [new LocIndexEntry("loc_barracks", new string('x', 150), SourceKind.Project)], 1, false);

    // The view in a shown window with the styles of Controls.xaml (the test host has no Application).
    private static (Window Window, SearchView View) Show(SearchViewModel vm)
    {
        var view = new SearchView(vm);
        view.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        view.ApplyThemedItemStyle();
        var window = new Window { Width = 420, Height = 600, Content = view, ShowActivated = false };
        window.Show();
        Pump(window);
        return (window, view);
    }

    private static void Pump(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static T Find<T>(SearchView view, string name) where T : class => Assert.IsAssignableFrom<T>(view.FindName(name));

    private static ListBoxItem Container(ListBox list, int index) => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(index));

    private static T Part<T>(ListBox list, int index, string name) where T : FrameworkElement =>
        Tree.VisualDescendants<T>(Container(list, index)).Single(part => part.Name == name);

    private static void DoubleClick(ListBoxItem item) =>
        item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });

    [Fact] public void Every_row_kind_renders_with_its_texts() => Sta.Run(() =>
    {
        var vm = new SearchViewModel(Texts, new GlobalSettings());
        vm.ShowResult(Result());
        var (window, view) = Show(vm);
        try
        {
            var list = Find<ListBox>(view, "HitList");
            Assert.Equal(7, list.Items.Count);

            Assert.Equal(Texts.SearchHeader(Texts.SearchGroupObjects, 1), Part<TextBlock>(list, 0, "HeaderText").Text);
            Assert.Equal(("b_barracks", "Barracks", "building_levels", "mod.pack"),
                (Part<TextBlock>(list, 1, "KeyText").Text, Part<TextBlock>(list, 1, "NameText").Text, Part<TextBlock>(list, 1, "TableText").Text,
                    Part<TextBlock>(list, 1, "SourceBadge").Text));
            Assert.Equal(Visibility.Visible, Part<TextBlock>(list, 1, "NameText").Visibility);
            Assert.Equal("e_gold", Part<TextBlock>(list, 3, "KeyText").Text);
            Assert.Equal(Visibility.Collapsed, Part<TextBlock>(list, 3, "NameText").Visibility);
            Assert.Equal(Texts.SearchMore(3), Part<TextBlock>(list, 4, "MoreText").Text);
            Assert.Equal("loc_barracks", Part<TextBlock>(list, 6, "KeyText").Text);
            Assert.Equal(new string('x', 120) + "…", Part<TextBlock>(list, 6, "TextText").Text);

            // Headers and "more" lines cannot be selected or focused.
            Assert.False(Container(list, 0).Focusable);
            Assert.False(Container(list, 4).IsHitTestVisible);
            Assert.True(Container(list, 1).Focusable);

            Assert.Equal(Visibility.Collapsed, Find<TextBlock>(view, "StatusTextBlock").Visibility);
            Assert.Equal(Visibility.Collapsed, Find<TextBlock>(view, "HintText").Visibility);
            Assert.Equal(Visibility.Visible, Find<TextBlock>(view, "PlaceholderText").Visibility);

            vm.ScopeProject = false;
            vm.ScopeMods = false;
            vm.ScopeVanilla = false;
            vm.Query = "ba";
            vm.ShowResult(SearchResult.Empty);
            Pump(window);
            Assert.Equal(Visibility.Visible, Find<TextBlock>(view, "HintText").Visibility);
            Assert.Equal(Texts.SearchScopeTextsHint, Find<TextBlock>(view, "HintText").Text);
            Assert.Equal((Visibility.Visible, Texts.SearchNone), (Find<TextBlock>(view, "StatusTextBlock").Visibility, Find<TextBlock>(view, "StatusTextBlock").Text));
            Assert.Equal(Visibility.Collapsed, Find<TextBlock>(view, "PlaceholderText").Visibility);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_controls_are_bound_to_the_view_model() => Sta.Run(() =>
    {
        var settings = new GlobalSettings();
        var vm = new SearchViewModel(Texts, settings);
        var (window, view) = Show(vm);
        try
        {
            Find<TextBox>(view, "QueryBox").Text = "barr";
            Assert.Equal("barr", vm.Query);

            Find<CheckBox>(view, "ModsBox").IsChecked = false;
            Assert.False(settings.SearchScopeMods);
            Assert.Equal(Texts.SearchScopeTexts, Find<CheckBox>(view, "TextsBox").Content);

            var rebuilds = 0;
            vm.RebuildRequested += (_, _) => rebuilds++;
            var rebuild = Find<Button>(view, "RebuildButton");
            Assert.Equal(Texts.SearchRebuild, rebuild.Content);
            rebuild.Command.Execute(null);
            Assert.Equal(1, rebuilds);

            Assert.Same(Find<TextBox>(view, "QueryBox"), FocusManager.GetFocusedElement(window));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Double_click_and_Enter_open_a_hit() => Sta.Run(() =>
    {
        var vm = new SearchViewModel(Texts, new GlobalSettings());
        vm.ShowResult(Result());
        var opened = new List<SearchRow>();
        vm.OpenRequested += (_, row) => opened.Add(row);
        var (window, view) = Show(vm);
        try
        {
            var list = Find<ListBox>(view, "HitList");

            DoubleClick(Container(list, 3));
            DoubleClick(Container(list, 0));                                            // a header opens nothing
            Assert.Equal([vm.Rows[3]], opened);

            list.SelectedItem = vm.Rows[6];
            list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(list)!, 0, Key.Enter)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            });
            Assert.Equal([vm.Rows[3], vm.Rows[6]], opened);
        }
        finally
        {
            window.Close();
        }
    });
}
