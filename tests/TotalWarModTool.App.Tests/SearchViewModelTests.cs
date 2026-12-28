using System.Windows.Threading;
using TotalWarModTool.Catalog;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class SearchViewModelTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));

    private static IndexEntry Entry(string key, SourceKind source = SourceKind.Vanilla, string table = "x_tables") =>
        new(table, key, source, "data.pack", null);

    // Lets the dispatcher of the current (STA) thread run for the given time, so that timers fire.
    private static void PumpFor(TimeSpan time)
    {
        var end = DateTime.UtcNow + time;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(5);
        }
    }

    [Fact] public void Three_fast_query_changes_raise_one_search_after_the_debounce() => Sta.Run(() =>
    {
        var vm = new SearchViewModel(Texts, new GlobalSettings()) { Debounce = TimeSpan.FromMilliseconds(80) };
        var requests = 0;
        vm.SearchRequested += (_, _) => requests++;

        vm.Query = "b";
        vm.Query = "ba";
        vm.Query = "bar";
        Assert.Equal(0, requests);

        PumpFor(TimeSpan.FromMilliseconds(300));
        Assert.Equal(1, requests);
        Assert.Equal("bar", vm.Query);
    });

    [Fact] public void The_default_debounce_is_300_ms() => Sta.Run(() =>
        Assert.Equal(TimeSpan.FromMilliseconds(300), new SearchViewModel(Texts, new GlobalSettings()).Debounce));

    [Fact] public void Scope_checkboxes_write_the_settings_and_raise_one_search_at_once() => Sta.Run(() =>
    {
        var settings = new GlobalSettings();
        var vm = new SearchViewModel(Texts, settings) { Debounce = TimeSpan.FromMilliseconds(80) };
        var requests = 0;
        vm.SearchRequested += (_, _) => requests++;
        Assert.Equal((true, true, true, true), (vm.ScopeProject, vm.ScopeMods, vm.ScopeVanilla, vm.ScopeTexts));

        vm.ScopeMods = false;
        Assert.False(settings.SearchScopeMods);
        Assert.Equal(1, requests);
        Assert.Equal(new SearchScope(true, false, true, true), vm.Scope);

        // A pending debounce does not add a second search: the scope change searched already.
        vm.Query = "bar";
        vm.ScopeVanilla = false;
        Assert.Equal(2, requests);
        PumpFor(TimeSpan.FromMilliseconds(300));
        Assert.Equal(2, requests);

        // A change of the setting elsewhere reaches the view model too.
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        settings.SearchScopeProject = false;
        Assert.False(vm.ScopeProject);
        Assert.Contains(nameof(SearchViewModel.ScopeProject), changed);
        Assert.Equal(3, requests);

        // Setting the same value again is no change.
        vm.ScopeProject = false;
        Assert.Equal(3, requests);
    });

    [Fact] public void The_texts_hint_shows_when_texts_are_on_and_no_source_is() => Sta.Run(() =>
    {
        var vm = new SearchViewModel(Texts, new GlobalSettings());
        Assert.False(vm.TextsScopeHint);

        vm.ScopeProject = false;
        vm.ScopeMods = false;
        Assert.False(vm.TextsScopeHint);
        vm.ScopeVanilla = false;
        Assert.True(vm.TextsScopeHint);

        vm.ScopeTexts = false;
        Assert.False(vm.TextsScopeHint);
        vm.ScopeTexts = true;
        vm.ScopeMods = true;
        Assert.False(vm.TextsScopeHint);
    });

    [Fact] public void ShowResult_builds_the_groups_with_headers_counts_and_more() => Sta.Run(() =>
    {
        var vm = new SearchViewModel(Texts, new GlobalSettings());
        var objects = new[] { Entry("b1", table: "building_levels_tables") };
        var rows = new[] { Entry("r1", SourceKind.Mod), Entry("r2") };
        var texts = new[] { new LocIndexEntry("loc_a", "Alpha", SourceKind.Vanilla) };

        vm.ShowResult(new SearchResult(objects, 1, rows, 205, texts, 1, false));

        var expected = new SearchRow[]
        {
            new SearchRow.Header(Texts.SearchGroupObjects, 1, 1) { Text = Texts.SearchHeader(Texts.SearchGroupObjects, 1) },
            new SearchRow.ObjectHit(objects[0]),
            new SearchRow.Header(Texts.SearchGroupRows, 205, 2) { Text = Texts.SearchHeader(Texts.SearchGroupRows, 205) },
            new SearchRow.RowHit(rows[0]),
            new SearchRow.RowHit(rows[1]),
            new SearchRow.More(Texts.SearchGroupRows, 203) { Text = Texts.SearchMore(203) },
            new SearchRow.Header(Texts.SearchGroupTexts, 1, 1) { Text = Texts.SearchHeader(Texts.SearchGroupTexts, 1) },
            new SearchRow.TextHit(texts[0]),
        };
        Assert.Equal(expected, vm.Rows);
        Assert.Equal("Objects (1)", Assert.IsType<SearchRow.Header>(vm.Rows[0]).Text);
        Assert.Equal("… and 203 more", Assert.IsType<SearchRow.More>(vm.Rows[5]).Text);
        Assert.Equal(string.Empty, vm.StatusText);
    });

    [Fact] public void A_group_without_hits_has_no_header() => Sta.Run(() =>
    {
        var vm = new SearchViewModel(Texts, new GlobalSettings());

        vm.ShowResult(new SearchResult([], 0, [Entry("r1")], 1, [], 0, false));

        Assert.Equal([typeof(SearchRow.Header), typeof(SearchRow.RowHit)], vm.Rows.Select(row => row.GetType()));
    });

    [Fact] public void StatusText_says_too_short_no_hits_stale_and_no_index() => Sta.Run(() =>
    {
        var vm = new SearchViewModel(Texts, new GlobalSettings());
        Assert.Equal(string.Empty, vm.StatusText);

        vm.ShowResult(SearchResult.Empty with { TooShort = true });
        Assert.Equal(Texts.SearchTooShort, vm.StatusText);

        vm.ShowResult(SearchResult.Empty);
        Assert.Equal(Texts.SearchNone, vm.StatusText);

        vm.ShowResult(new SearchResult([], 0, [Entry("r1")], 1, [], 0, false));
        vm.ShowStale(true);
        Assert.True(vm.IndexStale);
        Assert.Equal(Texts.SearchStale, vm.StatusText);
        Assert.Single(vm.Rows, row => row is SearchRow.RowHit);                         // the old hits stay while the index is stale

        vm.ShowResult(SearchResult.Empty);
        Assert.Equal(Texts.SearchStale + Environment.NewLine + Texts.SearchNone, vm.StatusText);

        vm.ShowStale(false);
        vm.ShowNoIndex();
        Assert.Equal(Texts.SearchNoIndex, vm.StatusText);
        Assert.Empty(vm.Rows);

        vm.ShowMessage(Texts.SearchRowNotFound);
        Assert.Equal(Texts.SearchRowNotFound, vm.StatusText);
    });

    [Fact] public void Open_raises_for_hits_only_and_rebuild_raises_its_event() => Sta.Run(() =>
    {
        var vm = new SearchViewModel(Texts, new GlobalSettings());
        var opened = new List<SearchRow>();
        var rebuilds = 0;
        vm.OpenRequested += (_, row) => opened.Add(row);
        vm.RebuildRequested += (_, _) => rebuilds++;
        var hit = new SearchRow.RowHit(Entry("r1"));
        var text = new SearchRow.TextHit(new LocIndexEntry("loc_a", "Alpha", SourceKind.Vanilla));

        vm.OpenCommand.Execute(hit);
        vm.OpenCommand.Execute(new SearchRow.Header("Rows", 1, 1));
        vm.OpenCommand.Execute(new SearchRow.More("Rows", 3));
        vm.OpenCommand.Execute(text);
        vm.OpenCommand.Execute(null);
        vm.RebuildIndexCommand.Execute(null);

        Assert.Equal(new SearchRow[] { hit, text }, opened);
        Assert.Equal(1, rebuilds);
    });

    [Fact] public void Hit_rows_show_the_short_table_name_and_a_shortened_text() => Sta.Run(() =>
    {
        var hit = new SearchRow.ObjectHit(new IndexEntry("building_levels_tables", "b1", SourceKind.Mod, "mod.pack", "Barracks"));
        Assert.Equal(("b1", "Barracks", "building_levels", SourceKind.Mod, "mod.pack", true),
            (hit.Key, hit.Name, hit.TableName, hit.Source, hit.PackName, hit.HasName));

        var text = new SearchRow.TextHit(new LocIndexEntry("loc_a", new string('a', 130) + "\n", SourceKind.Vanilla));
        Assert.Equal(new string('a', 120) + "…", text.ShortText);
        Assert.True(text.IsHit);
        Assert.False(new SearchRow.Header("Rows", 1, 1).IsHit);
        Assert.False(new SearchRow.More("Rows", 1).IsHit);
    });
}
