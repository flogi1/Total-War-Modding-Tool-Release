using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using TotalWarModTool.Catalog;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App.Tests;

public class CatalogViewTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));

    // Vanilla with a sure culture, mod with a guessed one (uncertain), project without culture and present.
    private static CandidateSet Set() => new("effects_tables",
        [
            new Candidate("e_gold", "More gold", SourceKind.Vanilla, "data.pack", "gold", new FactionAssignment("emp", FactionOrigin.Chain, ["emp"])),
            new Candidate("e_food", null, SourceKind.Mod, "mod.pack", "food", new FactionAssignment("skv", FactionOrigin.Prefix, ["skv"])),
            new Candidate("e_unit", "Units", SourceKind.Project, "Flo", "", FactionAssignment.Unknown),
        ],
        ["food", "gold"], [("emp", "Empire"), ("skv", "Skaven")], new HashSet<string> { "e_unit" }, ["a problem"], "sig");

    // The view in a shown window with the styles of Controls.xaml (the test host has no Application); before runs ahead of the first layout.
    private static (Window Window, CatalogView View) Show(CatalogViewModel vm, Action<Window>? before = null)
    {
        var view = new CatalogView(vm);
        view.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        view.ApplyThemedItemStyle();
        var window = new Window { Width = 420, Height = 500, Content = view, ShowActivated = false };
        before?.Invoke(window);
        window.Show();
        Pump(window);
        return (window, view);
    }

    private static void Pump(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static T Find<T>(CatalogView view, string name) where T : class => Assert.IsAssignableFrom<T>(view.FindName(name));

    private static ListBoxItem Container(ListBox list, int index) => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(index));

    private static T Part<T>(ListBox list, int index, string name) where T : FrameworkElement =>
        Tree.VisualDescendants<T>(Container(list, index)).Single(part => part.Name == name);

    private static void DoubleClick(ListBoxItem item) =>
        item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });

    [Fact] public void Every_state_renders_and_shows_its_part() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        var (window, view) = Show(vm);
        var overview = Find<ListBox>(view, "OverviewList");
        var candidates = Find<FrameworkElement>(view, "CandidatesPanel");
        var loading = Find<FrameworkElement>(view, "LoadingPanel");
        var reason = Find<TextBlock>(view, "ReasonText");
        Assert.Equal(Texts.CatalogNoObjectTab, Find<TextBlock>(view, "StatusTextBlock").Text);

        vm.ShowNotBuilt("why not");
        Pump(window);
        Assert.Equal(("why not", Visibility.Visible), (reason.Text, reason.Visibility));

        vm.ShowOverview("building_levels b1", [new OverviewRow(new SectionKey("effects_tables", null), "Effects", "effects", 2, true)]);
        Pump(window);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed), (overview.Visibility, candidates.Visibility, reason.Visibility));
        Assert.Equal(Texts.CatalogRowsMany(2), Part<TextBlock>(overview, 0, "CountText").Text);

        vm.ShowLoading("Effects");
        Pump(window);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (loading.Visibility, overview.Visibility));
        Assert.True(Find<ProgressBar>(view, "LoadingBar").IsIndeterminate);

        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        Pump(window);
        var list = Find<ListBox>(view, "CandidateList");
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (candidates.Visibility, loading.Visibility));
        Assert.Equal(["More gold", "e_food", "Units"], Enumerable.Range(0, list.Items.Count).Select(i => Part<TextBlock>(list, i, "NameText").Text));
        Assert.Equal(Visibility.Collapsed, Part<TextBlock>(list, 1, "KeyText").Visibility);
        Assert.Equal("a problem", Find<TextBlock>(view, "ProblemsText").Text);

        vm.ShowNoCatalog("Names", "");
        Pump(window);
        Assert.Equal((Visibility.Collapsed, Texts.CatalogNoCatalog), (candidates.Visibility, Find<TextBlock>(view, "StatusTextBlock").Text));
        Assert.Equal(Visibility.Collapsed, Find<TextBlock>(view, "ProblemsText").Visibility);
        window.Close();
    });

    [Fact] public void A_candidate_row_shows_its_tool_tip() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        var (window, view) = Show(vm);
        try
        {
            vm.ShowCandidates("Effects", Set(), new HashSet<string>());
            Pump(window);

            var list = Find<ListBox>(view, "CandidateList");
            Assert.Equal(vm.Rows[0].ToolTip, Container(list, 0).ToolTip);
            Assert.Contains("e_gold", vm.Rows[0].ToolTip);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Double_click_on_a_candidate_requests_its_insert_and_on_an_overview_row_opens_it() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        IReadOnlyList<CandidateRow>? inserted = null;
        OverviewRow? opened = null;
        vm.InsertRequested += (_, rows) => inserted = rows;
        vm.OverviewRowClicked += (_, row) => opened = row;
        var row = new OverviewRow(new SectionKey("effects_tables", null), "Effects", "effects", 0, true);
        vm.ShowOverview("building_levels b1", [row]);
        var (window, view) = Show(vm);

        DoubleClick(Container(Find<ListBox>(view, "OverviewList"), 0));
        Assert.Equal(row with { CountText = Texts.CatalogRowsMany(0) }, opened);

        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        Pump(window);
        DoubleClick(Container(Find<ListBox>(view, "CandidateList"), 1));
        Assert.Equal("e_food", Assert.Single(inserted!).Key);
        window.Close();
    });

    [Fact] public void The_list_selection_and_the_rows_follow_each_other() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        var (window, view) = Show(vm);
        var list = Find<ListBox>(view, "CandidateList");

        list.SelectedItems.Add(vm.Rows[0]);
        Pump(window);
        Assert.True(vm.Rows[0].IsSelected);
        Assert.Equal(Texts.CatalogSelectedOne, Find<TextBlock>(view, "SelectionTextBlock").Text);

        vm.Rows[2].IsSelected = true;
        Pump(window);
        Assert.True(Container(list, 2).IsSelected);
        Assert.True(Find<Button>(view, "InsertButton").IsEnabled);
        window.Close();
    });

    [Fact] public void The_selection_survives_a_filter_change_in_the_list() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        var (window, view) = Show(vm);
        var list = Find<ListBox>(view, "CandidateList");
        list.SelectedItems.Add(vm.Rows[0]);
        list.SelectedItems.Add(vm.Rows[1]);
        Pump(window);

        vm.SearchText = "gold";
        Pump(window);
        vm.SearchText = "";
        Pump(window);

        Assert.Equal([true, true, false], vm.Rows.Select(row => row.IsSelected));
        Assert.Equal(Texts.CatalogSelectedMany(2), vm.SelectionText);
        window.Close();
    });

    [Fact] public void Select_all_in_a_long_list_selects_every_row_not_only_the_realized_ones() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        var candidates = Enumerable.Range(0, 300)
            .Select(i => new Candidate("e_" + i, null, SourceKind.Vanilla, "data.pack", "", FactionAssignment.Unknown)).ToList();
        vm.ShowCandidates("Effects", new CandidateSet("effects_tables", candidates, [], [], new HashSet<string>(), [], "sig"), new HashSet<string>());
        var (window, view) = Show(vm);
        var list = Find<ListBox>(view, "CandidateList");

        list.SelectAll();
        Pump(window);

        Assert.Equal(Texts.CatalogSelectedMany(300), vm.SelectionText);
        Assert.All(vm.Rows, row => Assert.True(row.IsSelected));

        list.UnselectAll();
        Pump(window);
        Assert.Equal("", vm.SelectionText);
        window.Close();
    });

    [Fact] public void Mark_inserted_clears_the_list_selection_of_unrealized_rows() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        var candidates = Enumerable.Range(0, 300)
            .Select(i => new Candidate("e_" + i, null, SourceKind.Vanilla, "data.pack", "", FactionAssignment.Unknown)).ToList();
        vm.ShowCandidates("Effects", new CandidateSet("effects_tables", candidates, [], [], new HashSet<string>(), [], "sig"), new HashSet<string>());
        var (window, view) = Show(vm);
        var list = Find<ListBox>(view, "CandidateList");
        list.SelectAll();
        Pump(window);
        Assert.Equal(Texts.CatalogSelectedMany(300), vm.SelectionText);

        vm.MarkInserted(vm.Rows.Select(row => row.Key).ToList());
        Pump(window);
        list.ScrollIntoView(vm.Rows[^1]);
        Pump(window);

        Assert.Empty(list.SelectedItems);
        Assert.DoesNotContain(vm.Rows, row => row.IsSelected);
        Assert.Equal("", vm.SelectionText);
        window.Close();
    });

    [Fact] public void A_new_set_with_the_same_category_keeps_the_category_filter() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        var (window, _) = Show(vm);
        vm.SelectedCategory = "food";
        Pump(window);

        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        Pump(window);

        Assert.Equal("food", vm.SelectedCategory);
        Assert.Equal(["e_food"], vm.Rows.Select(row => row.Key));
        window.Close();
    });

    [Fact] public void Badge_colours_are_resource_references_to_the_theme() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        var brushes = new[] { "ObjectVanilla", "ObjectMod", "ObjectProject", "CatalogUncertain", "TextMuted", "ObjectTrailing" }
            .ToDictionary(key => key, _ => (Brush)new SolidColorBrush(Color.FromRgb(1, 2, 3)));
        var (window, view) = Show(vm, w =>
        {
            foreach (var (key, brush) in brushes)
            {
                w.Resources[ThemePalette.ResourcePrefix + key] = brush;
            }
        });
        var list = Find<ListBox>(view, "CandidateList");

        Assert.Same(brushes["ObjectVanilla"], Part<TextBlock>(list, 0, "SourceBadge").Foreground);
        Assert.Same(brushes["ObjectMod"], Part<TextBlock>(list, 1, "SourceBadge").Foreground);
        Assert.Same(brushes["ObjectProject"], Part<TextBlock>(list, 2, "SourceBadge").Foreground);
        Assert.Same(brushes["TextMuted"], Part<TextBlock>(list, 0, "FactionBadge").Foreground);
        Assert.Same(brushes["CatalogUncertain"], Part<TextBlock>(list, 1, "FactionBadge").Foreground);
        Assert.Same(brushes["TextMuted"], Part<TextBlock>(list, 2, "NameText").Foreground);
        Assert.Same(brushes["ObjectTrailing"], Part<TextBlock>(list, 0, "KeyText").Foreground);

        // A theme switch replaces the brushes; the badges follow, which a fixed brush would not.
        var amber = new SolidColorBrush(Color.FromRgb(4, 5, 6));
        window.Resources[ThemePalette.ResourcePrefix + "CatalogUncertain"] = amber;
        Pump(window);
        Assert.Same(amber, Part<TextBlock>(list, 1, "FactionBadge").Foreground);
        window.Close();
    });

    private static Suggestions Values() => new(SuggestionKind.Reference,
        [new Suggestion("e_gold", "More gold", SourceKind.Mod, "mod.pack"), new Suggestion("true", null, null)]);

    [Fact] public void The_values_panel_shows_only_in_the_values_state() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        var (window, view) = Show(vm);
        try
        {
            var values = Find<FrameworkElement>(view, "ValuesPanel");
            Assert.Equal(Visibility.Collapsed, values.Visibility);

            vm.ShowValues("f1", "effect", Values());
            Pump(window);
            var list = Find<ListBox>(view, "ValueList");
            Assert.Equal(Visibility.Visible, values.Visibility);
            Assert.Equal(Visibility.Collapsed, Find<FrameworkElement>(view, "CandidatesPanel").Visibility);
            Assert.Equal("e_gold", Part<TextBlock>(list, 0, "ValueText").Text);
            Assert.Equal("More gold", Part<TextBlock>(list, 0, "DetailText").Text);
            Assert.Equal(Texts.AssistValueSource(Texts.AssistSourceMod, "mod.pack"), Part<TextBlock>(list, 0, "ValueSourceText").Text);
            Assert.Equal(Visibility.Collapsed, Part<TextBlock>(list, 1, "DetailText").Visibility);
            Assert.False(Find<Button>(view, "InsertValueButton").IsEnabled);

            vm.ShowCandidates("Effects", Set(), new HashSet<string>());
            Pump(window);
            Assert.Equal(Visibility.Collapsed, values.Visibility);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Enter_and_a_double_click_on_a_value_request_the_insert() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        var requests = new List<string>();
        vm.ValueInsertRequested += (_, row) => requests.Add(row.Text);
        vm.ShowValues("f1", "effect", Values());
        var (window, view) = Show(vm);
        try
        {
            var list = Find<ListBox>(view, "ValueList");
            DoubleClick(Container(list, 1));
            Assert.Equal(["true"], requests);

            list.SelectedItem = vm.ValueRows[0];
            Pump(window);
            Assert.Equal(vm.ValueRows[0], vm.SelectedValue);
            Container(list, 0).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Enter)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            });
            Assert.Equal(["true", "e_gold"], requests);
        }
        finally
        {
            window.Close();
        }
    });

    // The notice about the target of an insert: one line above "Insert" and one above "Set value", each only while there is something to say.
    [Fact] public void The_target_notice_takes_room_only_while_there_is_one_above_the_candidates_and_above_the_values() => Sta.Run(() =>
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        var (window, view) = Show(vm);
        try
        {
            var aboveInsert = Find<TextBlock>(view, "TargetNoticeText");
            var aboveSetValue = Find<TextBlock>(view, "ValueTargetNoticeText");
            Assert.Equal(Visibility.Collapsed, aboveInsert.Visibility);
            Assert.Equal(Visibility.Collapsed, aboveSetValue.Visibility);

            vm.SetTargetNotice("no such row");
            Pump(window);
            Assert.Equal("no such row", aboveInsert.Text);
            Assert.True(aboveInsert.IsVisible);
            Assert.False(aboveSetValue.IsVisible);

            vm.ShowValues("f1", "effect", Values());
            Pump(window);
            Assert.Equal("no such row", aboveSetValue.Text);
            Assert.True(aboveSetValue.IsVisible);
            Assert.False(aboveInsert.IsVisible);

            vm.SetTargetNotice(null);
            Pump(window);
            Assert.Equal(Visibility.Collapsed, aboveInsert.Visibility);
            Assert.Equal(Visibility.Collapsed, aboveSetValue.Visibility);
        }
        finally
        {
            window.Close();
        }
    });
}
