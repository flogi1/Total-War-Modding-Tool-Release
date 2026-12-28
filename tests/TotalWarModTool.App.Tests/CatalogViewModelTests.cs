using TotalWarModTool.Catalog;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;
using TotalWarModTool.Tables;

namespace TotalWarModTool.App.Tests;

public class CatalogViewModelTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));

    private static readonly SectionKey Effects = new("building_effects_junction_tables", "building");

    private static FactionAssignment Chain(string culture) => new(culture, FactionOrigin.Chain, [culture]);

    private static FactionAssignment Prefix(string culture) => new(culture, FactionOrigin.Prefix, [culture]);

    // Five candidates: an Empire effect (chain), a Skaven effect (prefix guess), one that both could use (ambiguous), a generic one (no culture)
    // and one without name. Categories "gold" and "food".
    private static CandidateSet Set(IReadOnlySet<string>? present = null) => new("effects_tables",
        [
            new Candidate("e_emp_gold", "Empire gold", SourceKind.Vanilla, "data.pack", "gold", Chain("emp")),
            new Candidate("e_skv_food", "Skaven food", SourceKind.Mod, "mod.pack", "food", Prefix("skv")),
            new Candidate("e_both_gold", "Shared gold", SourceKind.Vanilla, "data.pack", "gold",
                new FactionAssignment("emp", FactionOrigin.Ambiguous, ["emp", "skv"])),
            new Candidate("e_any_food", "Generic food", SourceKind.Project, "Flo", "food", FactionAssignment.Unknown),
            new Candidate("e_nameless", null, SourceKind.Vanilla, "data.pack", "", FactionAssignment.Unknown),
        ],
        ["food", "gold"], [("emp", "Empire"), ("skv", "Skaven")], present ?? new HashSet<string>(), [], "sig");

    private static CatalogViewModel Candidates(IReadOnlySet<string>? present = null, IReadOnlySet<string>? typed = null)
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowCandidates("Effects", Set(present), typed ?? new HashSet<string>());
        return vm;
    }

    private static string[] Keys(CatalogViewModel vm) => [.. vm.Rows.Select(row => row.Key)];

    private static CultureChoice Culture(CatalogViewModel vm, string key) => vm.Cultures.Single(choice => choice.Key == key);

    [Fact] public void A_new_view_model_shows_no_object_tab()
    {
        var vm = new CatalogViewModel(Texts);

        Assert.Equal(CatalogState.NoObjectTab, vm.State);
        Assert.Equal(Texts.CatalogNoObjectTab, vm.StatusText);
        Assert.Empty(vm.Rows);
        Assert.Empty(vm.Overview);
    }

    [Fact] public void Each_show_method_sets_its_state_and_texts()
    {
        var vm = new CatalogViewModel(Texts);
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        vm.ShowNotBuilt("not built because");
        Assert.Equal((CatalogState.NotBuilt, Texts.CatalogNotBuilt, "not built because"), (vm.State, vm.StatusText, vm.NotBuiltReason));
        Assert.Contains(nameof(CatalogViewModel.State), changes);

        vm.ShowOverview("building_levels b1", []);
        Assert.Equal((CatalogState.Overview, Texts.CatalogOverview, "building_levels b1"), (vm.State, vm.StatusText, vm.ObjectTitle));
        Assert.True(vm.IsOverviewVisible);
        Assert.False(vm.IsCandidatesVisible);

        vm.ShowLoading("Effects");
        Assert.Equal((CatalogState.Loading, Texts.CatalogLoading("Effects"), "Effects"), (vm.State, vm.LoadingText, vm.SectionTitle));
        Assert.True(vm.IsLoadingVisible);

        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        Assert.Equal((CatalogState.Candidates, Texts.CatalogSectionCandidates("Effects")), (vm.State, vm.StatusText));
        Assert.True(vm.IsCandidatesVisible);
        Assert.False(vm.IsLoadingVisible);

        vm.ShowNoCatalog("Names", "no rule");
        Assert.Equal((CatalogState.NoCatalogForSection, Texts.CatalogNoCatalog, "no rule", "Names"), (vm.State, vm.StatusText, vm.Problems, vm.SectionTitle));
        Assert.Empty(vm.Rows);

        vm.ShowNoObjectTab();
        Assert.Equal((CatalogState.NoObjectTab, ""), (vm.State, vm.ObjectTitle));
    }

    [Fact] public void Overview_rows_keep_their_order_and_count_their_rows()
    {
        var vm = new CatalogViewModel(Texts);
        var rows = new[]
        {
            new OverviewRow(Effects, "Effects", "building_effects_junction", 1, true),
            new OverviewRow(new SectionKey("names_tables", null), "Names", "names", 0, false),
            new OverviewRow(new SectionKey("x_tables", "b"), "x", "x", 3, false),
        };

        vm.ShowOverview("building_levels b1", rows);

        Assert.Equal(["Effects", "Names", "x"], vm.Overview.Select(row => row.Title));
        Assert.Equal([Texts.CatalogRowsOne, Texts.CatalogRowsMany(0), Texts.CatalogRowsMany(3)], vm.Overview.Select(row => row.CountText));
    }

    private static OverviewRow[] TwoSections(int effects) =>
    [
        new OverviewRow(new SectionKey(Effects.Table, Effects.FieldName), "Effects", "building_effects_junction", effects, true),
        new OverviewRow(new SectionKey("names_tables", null), "Names", "names", 0, false),
    ];

    // The list box keeps its scroll position as long as its items are the same list.
    [Fact] public void The_same_overview_again_keeps_the_list()
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowOverview("building_levels b1", TwoSections(1));
        var before = vm.Overview;
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        vm.ShowOverview("building_levels b1", TwoSections(1));
        vm.ShowLoading("Effects");
        vm.ShowOverview("building_levels b1", TwoSections(1));

        Assert.Same(before, vm.Overview);
        Assert.DoesNotContain(nameof(CatalogViewModel.Overview), changes);
        Assert.Equal(CatalogState.Overview, vm.State);
    }

    // The other object has the same sections with the same counts; the controller sets its title before it shows the overview.
    [Fact] public void Another_count_or_another_object_replaces_the_overview()
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowOverview("building_levels b1", TwoSections(1));
        var first = vm.Overview;

        vm.ShowOverview("building_levels b1", TwoSections(2));
        var second = vm.Overview;
        Assert.NotSame(first, second);
        Assert.Equal(Texts.CatalogRowsMany(2), second[0].CountText);

        vm.ObjectTitle = "building_levels b2";
        vm.ShowOverview("building_levels b2", TwoSections(2));
        Assert.NotSame(second, vm.Overview);
    }

    [Fact] public void Overview_lists_the_visible_rules_in_file_order_then_the_sections_without_rule_alphabetically()
    {
        var category = new CategoryDefinition("levels_tables", "cat",
        [
            new SectionRule("names_tables", null, "title.names", SectionMode.List, null, false),
            new SectionRule("hidden_tables", null, null, SectionMode.List, null, true),
            new SectionRule("upgrades_tables", "from", "title.to", SectionMode.List, null, false, Candidates: new CandidateRule("to", null, null, null, null, [])),
            new SectionRule("effects_tables", null, null, SectionMode.List, null, false, Candidates: new CandidateRule("effect", null, null, null, null, [])),
        ], []);
        ObjectRow Row() => new([], new RowProvenance(new TableSource(SourceKind.Vanilla, "a", "a"), [], false, false), null, null);
        var view = new ObjectView(new ObjectId("levels_tables", ["b1"]), null, [],
            [
                new ObjectSection("zeta_tables", "level", false, [Row()]),
                new ObjectSection("effects_tables", "level", false, [Row(), Row()]),
                new ObjectSection("hidden_tables", "level", false, [Row()]),
                new ObjectSection("alpha_tables", "level", false, [Row()]),
                new ObjectSection("upgrades_tables", "to", true, [Row()]),
            ], [], new LoadOrder([], null, []), ["levels_tables"]);

        var rows = CatalogViewModel.OverviewRows(category, view, key => "<" + key + ">");

        Assert.Equal(
            [
                (new SectionKey("names_tables", null), "<title.names>", "names", 0, false),
                (new SectionKey("upgrades_tables", "from"), "<title.to>", "upgrades.from", 0, true),
                (new SectionKey("effects_tables", null), "effects", "effects", 2, true),
                (new SectionKey("alpha_tables", "level"), "alpha", "alpha", 1, false),
                (new SectionKey("upgrades_tables", "to"), "upgrades", "upgrades", 1, false),
                (new SectionKey("zeta_tables", "level"), "zeta", "zeta", 1, false),
            ],
            rows.Select(row => (row.Section, row.Title, row.TableName, row.Count, row.HasCatalog)));
    }

    [Fact] public void Rows_keep_the_order_of_the_set_and_show_name_or_key()
    {
        var vm = Candidates();

        Assert.Equal(["e_emp_gold", "e_skv_food", "e_both_gold", "e_any_food", "e_nameless"], Keys(vm));
        Assert.Equal(["Empire gold", "Skaven food", "Shared gold", "Generic food", "e_nameless"], vm.Rows.Select(row => row.DisplayName));
        Assert.Equal((SourceKind.Mod, "mod.pack", "food"), (vm.Rows[1].Source, vm.Rows[1].PackName, vm.Rows[1].Category));
        Assert.Equal(["food", "gold"], vm.Categories);
    }

    [Fact] public void Faction_text_and_uncertainty_follow_the_origin()
    {
        var vm = Candidates();

        Assert.Equal(
            [
                ("Empire", false),
                (Texts.CatalogFactionUncertain("Skaven"), true),
                (Texts.CatalogFactionAmbiguous, true),
                (Texts.CatalogFactionNone, false),
                (Texts.CatalogFactionNone, false),
            ],
            vm.Rows.Select(row => (row.FactionText, row.IsUncertain)));
    }

    [Fact] public void Candidate_row_tool_tip_names_key_source_pack_and_culture()
    {
        var vm = Candidates();

        Assert.Equal(
            string.Join("\n", "Empire gold", "e_emp_gold", Texts.AssistValueSource(Texts.AssistSourceVanilla, "data.pack"), "Empire"),
            vm.Rows[0].ToolTip);
        Assert.Equal(
            string.Join("\n", "Skaven food", "e_skv_food", Texts.AssistValueSource(Texts.AssistSourceMod, "mod.pack"), Texts.CatalogFactionUncertain("Skaven")),
            vm.Rows[1].ToolTip);
        // Without a name the key is the only first line.
        Assert.Equal(
            string.Join("\n", "e_nameless", Texts.AssistValueSource(Texts.AssistSourceVanilla, "data.pack"), Texts.CatalogFactionNone),
            vm.Rows[4].ToolTip);
    }

    [Fact] public void Search_text_matches_key_or_name_ignoring_case()
    {
        var vm = Candidates();

        vm.SearchText = "GOLD";
        Assert.Equal(["e_emp_gold", "e_both_gold"], Keys(vm));

        vm.SearchText = "generic";
        Assert.Equal(["e_any_food"], Keys(vm));

        vm.SearchText = "NAMELESS";
        Assert.Equal(["e_nameless"], Keys(vm));

        vm.SearchText = "";
        Assert.Equal(5, vm.Rows.Count);
    }

    [Fact] public void Category_filter_is_exact()
    {
        var vm = Candidates();

        vm.SelectedCategory = "food";
        Assert.Equal(["e_skv_food", "e_any_food"], Keys(vm));
        Assert.Equal("food", vm.SelectedCategoryChoice.Value);

        vm.SelectedCategoryChoice = vm.CategoryChoices[0];
        Assert.Null(vm.SelectedCategory);
        Assert.Equal(5, vm.Rows.Count);
        Assert.Equal([Texts.CatalogCategoryAll, "food", "gold"], vm.CategoryChoices.Select(choice => choice.Text));
    }

    [Fact] public void Culture_filter_shows_the_culture_with_the_candidates_without_culture()
    {
        var vm = Candidates();
        Assert.Equal([Texts.CatalogCultureAll, Texts.CatalogCultureNone, "Empire", "Skaven"], vm.Cultures.Select(choice => choice.Text));
        Assert.Equal(CultureFilter.All, vm.SelectedCulture.Kind);

        vm.SelectedCulture = Culture(vm, "skv");
        Assert.Equal(["e_skv_food", "e_both_gold", "e_any_food", "e_nameless"], Keys(vm));

        vm.SelectedCulture = Culture(vm, "emp");
        Assert.Equal(["e_emp_gold", "e_both_gold", "e_any_food", "e_nameless"], Keys(vm));

        vm.SelectedCulture = vm.Cultures.Single(choice => choice.Kind == CultureFilter.None);
        Assert.Equal(["e_any_food", "e_nameless"], Keys(vm));

        vm.SelectedCulture = vm.Cultures[0];
        Assert.Equal(5, vm.Rows.Count);
    }

    [Fact] public void Search_category_and_culture_combine_with_and()
    {
        var vm = Candidates();

        vm.SelectedCulture = Culture(vm, "skv");
        vm.SelectedCategory = "gold";
        Assert.Equal(["e_both_gold"], Keys(vm));

        vm.SearchText = "empire";
        Assert.Empty(vm.Rows);
    }

    [Fact] public void A_new_set_keeps_filters_that_still_apply_and_resets_the_others()
    {
        var vm = Candidates();
        vm.SelectedCategory = "food";
        vm.SelectedCulture = Culture(vm, "skv");
        vm.SearchText = "e_";

        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        Assert.Equal(("food", "skv", "e_"), (vm.SelectedCategory, vm.SelectedCulture.Key, vm.SearchText));

        vm.ShowCandidates("Other", new CandidateSet("t", [new Candidate("e_k", null, SourceKind.Vanilla, "p", "", FactionAssignment.Unknown)], [], [],
            new HashSet<string>(), [], "s"), new HashSet<string>());
        Assert.Equal((null, CultureFilter.All), (vm.SelectedCategory, vm.SelectedCulture.Kind));
        Assert.False(vm.HasCategories);
        Assert.False(vm.HasCultures);
        Assert.Equal(["e_k"], Keys(vm));
    }

    [Fact] public void Present_rows_come_from_the_set_and_from_the_typed_text()
    {
        var vm = Candidates(present: new HashSet<string> { "e_emp_gold" }, typed: new HashSet<string> { "e_any_food" });

        Assert.Equal(["e_emp_gold", "e_any_food"], vm.Rows.Where(row => row.IsPresent).Select(row => row.Key));
    }

    [Fact] public void Inserted_rows_are_present_until_the_next_set()
    {
        var vm = Candidates();
        vm.Rows[1].IsSelected = true;
        IReadOnlyList<CandidateRow>? deselected = null;
        vm.RowsDeselected += (_, rows) => deselected = rows;

        vm.MarkInserted(["e_skv_food", "e_nameless"]);
        Assert.Equal(["e_skv_food"], deselected!.Select(row => row.Key));

        Assert.Equal(["e_skv_food", "e_nameless"], vm.Rows.Where(row => row.IsPresent).Select(row => row.Key));
        Assert.False(vm.Rows[1].IsSelected);
        vm.SearchText = "skv";
        Assert.True(Assert.Single(vm.Rows).IsPresent);

        vm.ShowCandidates("Effects", Set(), new HashSet<string>());
        Assert.DoesNotContain(vm.Rows, row => row.IsPresent);
    }

    [Fact] public void Set_present_greys_other_rows_and_keeps_search_and_selection()
    {
        var vm = Candidates(typed: new HashSet<string> { "e_emp_gold" });
        vm.SearchText = "gold";
        vm.Rows[1].IsSelected = true;
        var rows = vm.Rows;
        var deselected = 0;
        vm.RowsDeselected += (_, _) => deselected++;

        vm.SetPresent(new HashSet<string> { "e_any_food" });

        Assert.Same(rows, vm.Rows);
        Assert.Equal((CatalogState.Candidates, "gold", Texts.CatalogSelectedOne), (vm.State, vm.SearchText, vm.SelectionText));
        Assert.True(vm.Rows[1].IsSelected);
        Assert.Equal(0, deselected);
        // Also the rows the search hides.
        vm.SearchText = string.Empty;
        Assert.Equal(["e_any_food"], vm.Rows.Where(row => row.IsPresent).Select(row => row.Key));
    }

    [Fact] public void Set_present_forgets_the_inserted_keys()
    {
        var vm = Candidates();
        vm.MarkInserted(["e_skv_food"]);

        vm.SetPresent(new HashSet<string>());
        Assert.DoesNotContain(vm.Rows, row => row.IsPresent);

        vm.MarkInserted(["e_nameless"]);
        Assert.Equal(["e_nameless"], vm.Rows.Where(row => row.IsPresent).Select(row => row.Key));
    }

    [Fact] public void Set_present_deselects_a_row_that_is_present_now()
    {
        var vm = Candidates();
        vm.Rows[0].IsSelected = true;
        vm.Rows[1].IsSelected = true;
        IReadOnlyList<CandidateRow>? deselected = null;
        vm.RowsDeselected += (_, rows) => deselected = rows;

        vm.SetPresent(new HashSet<string> { "e_skv_food", "e_nameless" });

        Assert.Equal(["e_skv_food"], deselected!.Select(row => row.Key));
        Assert.Equal(["e_emp_gold"], vm.Rows.Where(row => row.IsSelected).Select(row => row.Key));
        Assert.Equal(Texts.CatalogSelectedOne, vm.SelectionText);
    }

    [Fact] public void The_target_notice_is_empty_until_it_is_set_and_tells_when_it_changes()
    {
        var vm = Candidates();
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.Equal(string.Empty, vm.TargetNotice);

        vm.SetTargetNotice("no such row");
        vm.SetTargetNotice("no such row");
        vm.SetTargetNotice(null);

        Assert.Equal(string.Empty, vm.TargetNotice);
        Assert.Equal([nameof(CatalogViewModel.TargetNotice), nameof(CatalogViewModel.TargetNotice)], changes);
    }

    [Fact] public void Set_present_outside_the_candidates_does_nothing()
    {
        var vm = Candidates();
        vm.ShowLoading("Effects");
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        vm.SetPresent(new HashSet<string> { "e_emp_gold" });

        Assert.Equal(CatalogState.Loading, vm.State);
        Assert.Empty(vm.Rows);
        Assert.Empty(changes);
    }

    [Fact] public void Insert_needs_a_selection_and_no_reason()
    {
        var vm = Candidates();
        var requests = new List<IReadOnlyList<CandidateRow>>();
        vm.InsertRequested += (_, rows) => requests.Add(rows);
        Assert.False(vm.InsertCommand.CanExecute(null));
        Assert.Equal("", vm.SelectionText);

        vm.Rows[0].IsSelected = true;
        Assert.True(vm.InsertCommand.CanExecute(null));
        Assert.Equal(Texts.CatalogSelectedOne, vm.SelectionText);

        vm.Rows[3].IsSelected = true;
        Assert.Equal(Texts.CatalogSelectedMany(2), vm.SelectionText);

        vm.SetInsertDisabledReason("stale");
        Assert.False(vm.InsertCommand.CanExecute(null));
        Assert.Equal("stale", vm.InsertToolTip);
        vm.InsertCommand.Execute(null);
        vm.RowDoubleClickCommand.Execute(vm.Rows[2]);
        Assert.Empty(requests);

        vm.SetInsertDisabledReason(null);
        Assert.Equal(Texts.CatalogInsert, vm.InsertToolTip);
        vm.InsertCommand.Execute(null);
        Assert.Equal(["e_emp_gold", "e_any_food"], Assert.Single(requests).Select(row => row.Key));
    }

    [Fact] public void Insert_takes_only_the_selected_rows_the_filter_shows_and_the_selection_survives_filtering()
    {
        var vm = Candidates();
        IReadOnlyList<CandidateRow>? inserted = null;
        vm.InsertRequested += (_, rows) => inserted = rows;
        vm.Rows[0].IsSelected = true;
        vm.Rows[1].IsSelected = true;

        vm.SearchText = "gold";
        Assert.Equal(Texts.CatalogSelectedOne, vm.SelectionText);
        vm.InsertCommand.Execute(null);
        Assert.Equal(["e_emp_gold"], inserted!.Select(row => row.Key));

        vm.SearchText = "";
        Assert.Equal([true, true], vm.Rows.Take(2).Select(row => row.IsSelected));
    }

    [Fact] public void SetSelection_selects_and_deselects_rows_in_one_step()
    {
        var vm = Candidates();
        var selectionTexts = new List<string>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CatalogViewModel.SelectionText))
            {
                selectionTexts.Add(vm.SelectionText);
            }
        };
        vm.Rows[4].IsSelected = true;

        vm.SetSelection([vm.Rows[0], vm.Rows[1], vm.Rows[2]], [vm.Rows[4]]);

        Assert.Equal([true, true, true, false, false], vm.Rows.Select(row => row.IsSelected));
        Assert.Equal([Texts.CatalogSelectedOne, Texts.CatalogSelectedMany(3)], selectionTexts);
    }

    [Fact] public void Double_click_on_a_row_requests_that_row_and_a_click_on_the_overview_reports_the_row()
    {
        var vm = Candidates();
        IReadOnlyList<CandidateRow>? inserted = null;
        OverviewRow? clicked = null;
        vm.InsertRequested += (_, rows) => inserted = rows;
        vm.OverviewRowClicked += (_, row) => clicked = row;

        vm.RowDoubleClickCommand.Execute(vm.Rows[2]);
        var overview = new OverviewRow(Effects, "Effects", "effects", 0, true);
        vm.OverviewClickCommand.Execute(overview);

        Assert.Equal("e_both_gold", Assert.Single(inserted!).Key);
        Assert.Same(overview, clicked);
    }

    [Fact] public void Set_problems_are_shown_one_per_line()
    {
        var vm = new CatalogViewModel(Texts);

        vm.ShowCandidates("Effects", Set() with { Problems = ["first", "second"] }, new HashSet<string>());

        Assert.Equal("first" + Environment.NewLine + "second", vm.Problems);
    }

    private static Suggestions Values(params string[] texts) =>
        new(SuggestionKind.Reference, [.. texts.Select(text => new Suggestion(text, null, null))]);

    private static string[] ValueTexts(CatalogViewModel vm) => [.. vm.ValueRows.Select(row => row.Text)];

    [Fact] public void Values_are_listed_in_their_order_without_a_limit()
    {
        var vm = Candidates();
        var texts = Enumerable.Range(0, 300).Select(i => "v_" + (299 - i)).ToArray();

        vm.ShowValues("f1", "effect_scope", Values(texts));

        Assert.Equal(CatalogState.Values, vm.State);
        Assert.True(vm.IsValuesVisible);
        Assert.False(vm.IsCandidatesVisible);
        Assert.Equal(texts, ValueTexts(vm));
        Assert.Equal(Texts.CatalogValuesOf("effect_scope"), vm.StatusText);
        Assert.Empty(vm.Rows);
    }

    [Fact] public void The_value_search_matches_text_and_detail()
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowValues("f1", "effect", new Suggestions(SuggestionKind.Reference,
            [new Suggestion("e_a", "More gold", null), new Suggestion("e_b", "Less food", null), new Suggestion("e_c", null, null)]));

        vm.ValueSearchText = "FOOD";
        Assert.Equal(["e_b"], ValueTexts(vm));

        vm.ValueSearchText = "e_c";
        Assert.Equal(["e_c"], ValueTexts(vm));

        vm.ValueSearchText = "";
        Assert.Equal(["e_a", "e_b", "e_c"], ValueTexts(vm));
    }

    [Fact] public void The_value_search_stays_for_the_same_field_and_is_cleared_for_another()
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowValues("f1", "effect", Values("aa", "ab", "b"));
        vm.ValueSearchText = "a";
        vm.SelectedValue = vm.ValueRows[1];

        vm.ShowValues("f1", "effect", Values("ac", "ab", "b"));
        Assert.Equal(("a", "ab"), (vm.ValueSearchText, vm.SelectedValue?.Text));
        Assert.Equal(["ac", "ab"], ValueTexts(vm));

        // The selected value is gone from the list: nothing is selected.
        vm.ShowValues("f1", "effect", Values("ac", "b"));
        Assert.Null(vm.SelectedValue);

        vm.SelectedValue = vm.ValueRows[0];
        vm.ShowValues("f2", "scope", Values("ac", "b"));
        Assert.Equal("", vm.ValueSearchText);
        Assert.Null(vm.SelectedValue);
        Assert.Equal(["ac", "b"], ValueTexts(vm));
    }

    // A list box keeps its scroll position as long as its items are the same list.
    [Fact] public void The_same_values_again_keep_the_list()
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowValues("f1", "effect", Values("a", "b"));
        var before = vm.ValueRows;

        vm.ShowValues("f1", "effect", Values("a", "b"));

        Assert.Same(before, vm.ValueRows);
    }

    [Fact] public void Insert_value_requests_the_selected_row_and_is_disabled_with_a_reason()
    {
        var vm = new CatalogViewModel(Texts);
        var requests = new List<ValueRow>();
        vm.ValueInsertRequested += (_, row) => requests.Add(row);
        vm.ShowValues("f1", "effect", Values("a", "b"));
        Assert.False(vm.InsertValueCommand.CanExecute(null));
        Assert.Equal(Texts.CatalogValuesInsert, vm.InsertValueToolTip);

        vm.SelectedValue = vm.ValueRows[1];
        Assert.True(vm.InsertValueCommand.CanExecute(null));
        vm.InsertValueCommand.Execute(null);
        Assert.Equal("b", Assert.Single(requests).Text);

        vm.SetInsertDisabledReason("x");
        Assert.False(vm.InsertValueCommand.CanExecute(null));
        Assert.Equal("x", vm.InsertValueToolTip);
        vm.InsertValueCommand.Execute(null);
        vm.ValueDoubleClickCommand.Execute(vm.ValueRows[0]);
        Assert.Single(requests);

        vm.SetInsertDisabledReason(null);
        vm.ValueDoubleClickCommand.Execute(vm.ValueRows[0]);
        Assert.Equal(["b", "a"], requests.Select(row => row.Text));
    }

    [Fact] public void Another_state_clears_the_values()
    {
        Action<CatalogViewModel>[] others =
        [
            vm => vm.ShowNoObjectTab(),
            vm => vm.ShowNotBuilt("why"),
            vm => vm.ShowOverview("building_levels b1", []),
            vm => vm.ShowLoading("Effects"),
            vm => vm.ShowCandidates("Effects", Set(), new HashSet<string>()),
            vm => vm.ShowNoCatalog("Names", ""),
            vm => vm.ShowBuildFailed("Effects"),
        ];
        foreach (var other in others)
        {
            var vm = new CatalogViewModel(Texts);
            vm.ShowValues("f1", "effect", Values("a"));
            vm.SelectedValue = vm.ValueRows[0];

            other(vm);

            Assert.False(vm.IsValuesVisible);
            Assert.Empty(vm.ValueRows);
            Assert.Null(vm.SelectedValue);
            Assert.False(vm.InsertValueCommand.CanExecute(null));
        }
    }

    // The search hides every value, so there is no row to tell that there is something to clear.
    [Fact] public void Another_state_clears_the_values_the_search_hides()
    {
        var vm = new CatalogViewModel(Texts);
        vm.ShowValues("f1", "effect", Values("a"));
        vm.ValueSearchText = "zz";

        vm.ShowLoading("Effects");
        vm.ValueSearchText = "";

        Assert.Empty(vm.ValueRows);
    }

    [Fact] public void A_value_row_names_kind_and_pack_of_its_source()
    {
        var vm = new CatalogViewModel(Texts);

        vm.ShowValues("f1", "effect", new Suggestions(SuggestionKind.Reference,
            [new Suggestion("e_a", "More gold", SourceKind.Mod, "test_2.pack"), new Suggestion("true", null, null)]));

        Assert.Equal(("e_a", "More gold", SourceKind.Mod, Texts.AssistValueSource(Texts.AssistSourceMod, "test_2.pack")),
            (vm.ValueRows[0].Text, vm.ValueRows[0].Detail, vm.ValueRows[0].Source, vm.ValueRows[0].SourceText));
        Assert.Null(vm.ValueRows[1].Source);
        Assert.Null(vm.ValueRows[1].SourceText);
    }

    // The text stays as it is, because it is what gets inserted; only what the list shows is escaped.
    [Fact] public void A_value_row_shows_control_characters_escaped()
    {
        var vm = new CatalogViewModel(Texts);

        vm.ShowValues("f1", "effect", new Suggestions(SuggestionKind.Reference, [new Suggestion("a\u202Eb", "c\nd", null)]));

        var row = Assert.Single(vm.ValueRows);
        Assert.Equal(("a\u202Eb", "a\\u202Eb", "c\\u000Ad"), (row.Text, row.ShownText, row.Detail));
    }
}
