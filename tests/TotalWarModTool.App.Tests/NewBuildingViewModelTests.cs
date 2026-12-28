using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App.Tests;

public class NewBuildingViewModelTests
{
    private static readonly AppTexts Texts = new(new TotalWarModTool.Localization.UiText(Path.Combine(Path.GetTempPath(), "no-such-locales-folder")));

    private static readonly BuildingCatalog Catalog = ObjectsTestSchema.NewBuildingCatalog();

    private static NewBuildingViewModel Create(string? preselected = null, Func<string, string?>? validate = null) =>
        new(Texts, new NewBuildingInput(Catalog, preselected, validate ?? (_ => null)));

    private static string[] Keys(IEnumerable<WizardChoice> choices) => choices.Select(c => c.Key).ToArray();

    [Fact] public void The_preselected_subculture_lists_its_templates()
    {
        var preselected = Create("sc3");

        Assert.Equal(["sc1", "sc2", "sc3"], Keys(preselected.Subcultures));
        Assert.Equal("sc3", preselected.SelectedSubculture!.Key);
        Assert.Equal(["o_1"], Keys(preselected.FilteredTemplates));
        Assert.Equal("o_1", preselected.SelectedTemplate!.Key);

        // Without a preselection the first subculture is chosen; another subculture lists its own templates.
        var viewModel = Create();
        Assert.Equal("sc1", viewModel.SelectedSubculture!.Key);
        Assert.Equal(["b_1", "b_2", "solo"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("b_1", viewModel.SelectedTemplate!.Key);

        viewModel.SelectedSubculture = viewModel.Subcultures.Single(s => s.Key == "sc2");
        Assert.Equal(["b_2"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("b_2", viewModel.SelectedTemplate!.Key);

        // The filter matches key and name anywhere, ignoring case; the selection stays while it is listed.
        viewModel.SelectedSubculture = viewModel.Subcultures[0];
        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "solo");
        viewModel.Filter = "SHR";
        Assert.Equal(["solo"], Keys(viewModel.FilteredTemplates));
        viewModel.Filter = "b_";
        Assert.Equal(["b_1", "b_2"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("b_1", viewModel.SelectedTemplate!.Key);
        viewModel.Filter = "BIG";
        Assert.Equal("b_2", viewModel.SelectedTemplate!.Key);

        // A filter that lets nothing through leaves no template, and OK is blocked.
        viewModel.Filter = "nothing";
        Assert.Empty(viewModel.FilteredTemplates);
        Assert.Null(viewModel.SelectedTemplate);
        Assert.Equal(Texts.ObjectsWizardNoTemplate, viewModel.Error);
        Assert.False(viewModel.CanAccept);
        Assert.Null(viewModel.Result);
    }

    [Fact] public void The_key_follows_the_template_until_the_user_types()
    {
        var viewModel = Create();
        Assert.Equal("b_1_copy", viewModel.Key);

        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "b_2");
        Assert.Equal("b_2_copy", viewModel.Key);

        // The box giving back the value it shows is no typing.
        viewModel.Key = "b_2_copy";
        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "solo");
        Assert.Equal("solo_copy", viewModel.Key);

        viewModel.Key = "flo_shrine";
        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "b_1");
        Assert.Equal("flo_shrine", viewModel.Key);
    }

    [Fact] public void The_stage_list_preselects_the_last_stage()
    {
        var viewModel = Create();

        Assert.Equal(["b_1", "b_2"], viewModel.Stages.Select(s => s.LevelKey));
        Assert.Equal("b_2", viewModel.SelectedStage!.LevelKey);
        Assert.True(viewModel.CanChooseExistingChain);
        Assert.True(viewModel.NewChain);
    }

    [Fact] public void A_template_without_chain_allows_only_a_new_chain()
    {
        var viewModel = Create();
        viewModel.NewChain = false;
        Assert.False(viewModel.NewChain);

        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "solo");

        Assert.Empty(viewModel.Stages);
        Assert.Null(viewModel.SelectedStage);
        Assert.False(viewModel.CanChooseExistingChain);
        Assert.True(viewModel.NewChain);
        viewModel.NewChain = false;
        Assert.True(viewModel.NewChain);
        Assert.Equal(new NewBuildingAnswer("solo", "solo_copy", null, "sc1"), viewModel.Result);
    }

    [Fact] public void An_existing_level_key_is_refused()
    {
        var viewModel = Create(validate: key => Catalog.HasLevel(key) ? "exists" : null);
        Assert.Null(viewModel.Error);
        Assert.True(viewModel.CanAccept);

        viewModel.Key = "b_2";

        Assert.Equal("exists", viewModel.Error);
        Assert.False(viewModel.CanAccept);
        Assert.Null(viewModel.Result);

        viewModel.Key = "flo_b";
        Assert.Null(viewModel.Error);
        Assert.True(viewModel.CanAccept);
    }

    [Fact] public void The_result_names_template_key_and_stage()
    {
        var viewModel = Create();
        viewModel.Key = "flo_b";

        Assert.Equal(new NewBuildingAnswer("b_1", "flo_b", null, "sc1"), viewModel.Result);

        viewModel.NewChain = false;
        Assert.Equal(new NewBuildingAnswer("b_1", "flo_b", viewModel.Stages[1], "sc1"), viewModel.Result);

        viewModel.SelectedStage = viewModel.Stages[0];
        Assert.Equal(new NewBuildingAnswer("b_1", "flo_b", new BuildingStage("b_1", 0, "Barracks"), "sc1"), viewModel.Result);
    }

    [Fact] public void The_result_names_the_chosen_subculture()
    {
        var viewModel = Create();
        viewModel.SelectedSubculture = viewModel.Subcultures.Single(s => s.Key == "sc2");

        Assert.Equal("sc2", viewModel.Result!.Subculture);
    }

    [Fact] public void Previous_preselects_race_template_key_and_stage()
    {
        var previous = new NewBuildingAnswer("b_2", "flo_b", new BuildingStage("b_1", 0, "Barracks"), "sc1");
        var viewModel = new NewBuildingViewModel(Texts, new NewBuildingInput(Catalog, "sc1", _ => null, previous));

        Assert.Equal("sc1", viewModel.SelectedSubculture!.Key);
        Assert.Equal("b_2", viewModel.SelectedTemplate!.Key);
        Assert.Equal("flo_b", viewModel.Key);
        Assert.False(viewModel.NewChain);
        Assert.Equal("b_1", viewModel.SelectedStage!.LevelKey);                     // not the last stage that a fresh dialog would choose
        Assert.Equal(previous, viewModel.Result);

        // The key counts as typed: it does not follow another template any more.
        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "b_1");
        Assert.Equal("flo_b", viewModel.Key);

        // The race comes from the answer, also when the dialog would have preselected another one.
        var other = new NewBuildingViewModel(Texts, new NewBuildingInput(Catalog, "sc3", _ => null, previous));
        Assert.Equal("sc1", other.SelectedSubculture!.Key);

        // A new chain stays one; a template or stage that is not listed any more falls back to the usual start.
        var chain = new NewBuildingViewModel(Texts, new NewBuildingInput(Catalog, "sc1", _ => null, new NewBuildingAnswer("b_2", "flo_b", null, "sc1")));
        Assert.True(chain.NewChain);
        var gone = new NewBuildingViewModel(Texts, new NewBuildingInput(Catalog, null, _ => null,
            new NewBuildingAnswer("no_such_template", "flo_b", new BuildingStage("no_such_stage", 0, null), "sc1")));
        Assert.Equal("b_1", gone.SelectedTemplate!.Key);
        Assert.Equal("flo_b", gone.Key);
        Assert.True(gone.NewChain);
    }

    private static string[] Labels(NewBuildingViewModel viewModel) => viewModel.Categories.Select(c => c.Text).ToArray();

    private static WizardCategoryChoice Category(NewBuildingViewModel viewModel, string text) => viewModel.Categories.Single(c => c.Text == text);

    [Fact] public void The_category_list_names_all_the_categories_of_the_race_and_none()
    {
        var viewModel = Create("sc1");

        Assert.True(viewModel.ShowCategories);
        Assert.Equal([Texts.ObjectsWizardCategoryAll, "Infrastructure", "Military", Texts.ObjectsWizardCategoryNone], Labels(viewModel));
        Assert.Equal(WizardCategoryKind.All, viewModel.SelectedCategory.Kind);
        Assert.Equal(["b_1", "b_2", "solo"], Keys(viewModel.FilteredTemplates));
    }

    [Fact] public void A_category_keeps_its_templates_and_none_keeps_those_without()
    {
        var viewModel = Create("sc1");

        viewModel.SelectedCategory = Category(viewModel, "Military");
        Assert.Equal(["b_1", "b_2"], Keys(viewModel.FilteredTemplates));

        viewModel.SelectedCategory = Category(viewModel, "Infrastructure");
        Assert.Equal(["b_2"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("b_2", viewModel.SelectedTemplate!.Key);
        Assert.Equal("b_2_copy", viewModel.Key);

        viewModel.SelectedCategory = Category(viewModel, Texts.ObjectsWizardCategoryNone);
        Assert.Equal(["solo"], Keys(viewModel.FilteredTemplates));

        // Setting null (the combo box while its list changes) is no choice.
        viewModel.SelectedCategory = null!;
        Assert.Equal(WizardCategoryKind.None, viewModel.SelectedCategory.Kind);
    }

    [Fact] public void Category_and_filter_text_work_together()
    {
        var viewModel = Create("sc1");

        viewModel.SelectedCategory = Category(viewModel, "Military");
        viewModel.Filter = "b_1";
        Assert.Equal(["b_1"], Keys(viewModel.FilteredTemplates));

        viewModel.Filter = string.Empty;
        Assert.Equal(["b_1", "b_2"], Keys(viewModel.FilteredTemplates));
    }

    [Fact] public void Another_race_without_the_chosen_category_goes_back_to_all()
    {
        var viewModel = Create("sc1");
        viewModel.SelectedCategory = Category(viewModel, "Military");
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        viewModel.SelectedSubculture = viewModel.Subcultures.Single(s => s.Key == "sc3");

        Assert.Equal(WizardCategoryKind.All, viewModel.SelectedCategory.Kind);
        Assert.Equal(["o_1"], Keys(viewModel.FilteredTemplates));
        Assert.Equal([Texts.ObjectsWizardCategoryAll, Texts.ObjectsWizardCategoryNone], Labels(viewModel));
        Assert.Contains(nameof(NewBuildingViewModel.Categories), changed);
        Assert.Contains(nameof(NewBuildingViewModel.SelectedCategory), changed);
    }

    [Fact] public void Another_race_with_the_chosen_category_keeps_it()
    {
        var viewModel = Create("sc1");
        viewModel.SelectedCategory = Category(viewModel, "Infrastructure");

        viewModel.SelectedSubculture = viewModel.Subcultures.Single(s => s.Key == "sc2");

        Assert.Equal("Infrastructure", viewModel.SelectedCategory.Text);
        Assert.Contains(viewModel.SelectedCategory, viewModel.Categories);
        Assert.Equal(["b_2"], Keys(viewModel.FilteredTemplates));
    }

    [Fact] public void A_category_that_leaves_no_template_blocks_ok()
    {
        var viewModel = Create("sc3");
        viewModel.SelectedCategory = Category(viewModel, Texts.ObjectsWizardCategoryNone);
        Assert.Equal(["o_1"], Keys(viewModel.FilteredTemplates));

        viewModel.Filter = "nothing";

        Assert.Equal(Texts.ObjectsWizardNoTemplate, viewModel.Error);
        Assert.False(viewModel.CanAccept);
    }

    [Fact] public void Previous_starts_with_all_categories()
    {
        var viewModel = new NewBuildingViewModel(Texts, new NewBuildingInput(Catalog, "sc1", _ => null, new NewBuildingAnswer("solo", "flo_b", null, "sc1")));

        Assert.Equal(WizardCategoryKind.All, viewModel.SelectedCategory.Kind);
        Assert.Equal("solo", viewModel.SelectedTemplate!.Key);
    }

    [Fact] public void Without_sets_in_the_profile_there_is_no_category_box()
    {
        var catalog = ObjectsTestSchema.NewBuildingCatalog(ObjectsTestSchema.BuildingDefinition with { Sets = null });

        var viewModel = new NewBuildingViewModel(Texts, new NewBuildingInput(catalog, "sc1", _ => null));

        Assert.False(viewModel.ShowCategories);
        Assert.Equal([Texts.ObjectsWizardCategoryAll], Labels(viewModel));
        Assert.Equal(["b_1", "b_2", "solo"], Keys(viewModel.FilteredTemplates));
    }

    [Fact] public void The_window_shows_the_lists_and_answers_with_the_choice() => Sta.Run(() =>
    {
        var window = new NewBuildingWindow(Create());
        window.Show();
        try
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            var templates = (ListBox)window.FindName("TemplateList");
            var subcultures = (ComboBox)window.FindName("SubcultureBox");
            var stages = (ComboBox)window.FindName("StageBox");
            var label = new WizardLabelConverter();

            Assert.Equal(Texts.ObjectsWizardBuildingTitle, window.Title);
            Assert.Equal(3, templates.Items.Count);
            Assert.Equal("Barracks — b_1", label.Convert(templates.SelectedItem, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("Empire", label.Convert(subcultures.SelectedItem, typeof(string), WizardLabelConverter.NameOnly, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("1: Big barracks", label.Convert(stages.SelectedItem, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
            Assert.False(stages.IsEnabled);
            Assert.Equal("b_1_copy", ((TextBox)window.FindName("KeyBox")).Text);
            var categories = (ComboBox)window.FindName("CategoryBox");
            Assert.Equal(Visibility.Visible, categories.Visibility);
            Assert.Equal(4, categories.Items.Count);
            var withoutSets = new NewBuildingWindow(new NewBuildingViewModel(Texts, new NewBuildingInput(
                ObjectsTestSchema.NewBuildingCatalog(ObjectsTestSchema.BuildingDefinition with { Sets = null }), null, _ => null)));
            withoutSets.Show();
            try
            {
                withoutSets.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, ((ComboBox)withoutSets.FindName("CategoryBox")).Visibility);
                Assert.Equal(Visibility.Collapsed, ((TextBlock)withoutSets.FindName("CategoryLabel")).Visibility);
            }
            finally
            {
                withoutSets.Close();
            }

            ((RadioButton)window.FindName("ExistingChainButton")).IsChecked = true;
            window.UpdateLayout();
            Assert.True(stages.IsEnabled);
            ((IInvokeProvider)new ButtonAutomationPeer((Button)window.FindName("OkButton")).GetPattern(PatternInterface.Invoke)!).Invoke();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

            Assert.False(window.IsVisible);
            Assert.Equal(new NewBuildingAnswer("b_1", "b_1_copy", new BuildingStage("b_2", 1, "Big barracks"), "sc1"), window.Result);
        }
        finally
        {
            window.Close();
        }
    });
}
