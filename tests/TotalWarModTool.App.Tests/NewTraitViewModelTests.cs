using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App.Tests;

public class NewTraitViewModelTests
{
    private static readonly AppTexts Texts = new(new TotalWarModTool.Localization.UiText(Path.Combine(Path.GetTempPath(), "no-such-locales-folder")));

    private static readonly IReadOnlyList<TraitTemplate> Templates =
    [
        new("brave", "Brave", "personality", false), new("wise", "Wise one", "personality", true),
        new("plain", null, "", false), new("grim", "Grim", "dark_elves", false),
    ];

    private static NewTraitViewModel Create(Func<string, string?>? validate = null, IReadOnlyList<TraitTemplate>? templates = null) =>
        new(Texts, new NewTraitInput(templates ?? Templates, validate ?? (_ => null)));

    private static string[] Keys(IEnumerable<WizardChoice> choices) => choices.Select(c => c.Key).ToArray();

    private static WizardCategoryChoice Category(NewTraitViewModel viewModel, string text) => viewModel.Categories.Single(c => c.Text == text);

    [Fact] public void The_key_follows_the_template_until_the_user_types()
    {
        var viewModel = Create();
        Assert.Equal("brave", viewModel.SelectedTemplate!.Key);
        Assert.Equal("brave_copy", viewModel.Key);

        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "wise");
        Assert.Equal("wise_copy", viewModel.Key);

        // The box giving back the value it shows is no typing.
        viewModel.Key = "wise_copy";
        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "plain");
        Assert.Equal("plain_copy", viewModel.Key);

        viewModel.Key = "flo_trait";
        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "brave");
        Assert.Equal("flo_trait", viewModel.Key);
        Assert.Equal(new NewTraitAnswer("brave", "flo_trait"), viewModel.Result);
    }

    [Fact] public void Previous_preselects_template_and_key()
    {
        var previous = new NewTraitAnswer("wise", "flo_trait");
        var viewModel = new NewTraitViewModel(Texts, new NewTraitInput(Templates, _ => null, previous));

        Assert.Equal("wise", viewModel.SelectedTemplate!.Key);
        Assert.Equal("flo_trait", viewModel.Key);
        Assert.Equal(previous, viewModel.Result);

        // The key counts as typed: it does not follow another template any more.
        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "plain");
        Assert.Equal("flo_trait", viewModel.Key);

        // A template that is not listed any more falls back to the first one; the key stays.
        var gone = new NewTraitViewModel(Texts, new NewTraitInput(Templates, _ => null, new NewTraitAnswer("no_such_template", "flo_trait")));
        Assert.Equal("brave", gone.SelectedTemplate!.Key);
        Assert.Equal("flo_trait", gone.Key);
    }

    [Fact] public void An_existing_trait_key_is_refused()
    {
        var viewModel = Create(validate: key => Templates.Any(t => t.Key == key) ? "exists" : null);
        Assert.Null(viewModel.Error);
        Assert.True(viewModel.CanAccept);

        viewModel.Key = "wise";

        Assert.Equal("exists", viewModel.Error);
        Assert.False(viewModel.CanAccept);
        Assert.Null(viewModel.Result);

        viewModel.Key = "flo_trait";
        Assert.Null(viewModel.Error);
        Assert.True(viewModel.CanAccept);
    }

    [Fact] public void The_filter_matches_key_and_name_and_a_filter_without_match_blocks_ok()
    {
        var viewModel = Create();

        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "plain");
        viewModel.Filter = "PLA";
        Assert.Equal(["plain"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("plain", viewModel.SelectedTemplate!.Key);

        viewModel.Filter = "one";
        Assert.Equal(["wise"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("wise", viewModel.SelectedTemplate!.Key);
        Assert.Equal("wise_copy", viewModel.Key);

        viewModel.Filter = "nothing";
        Assert.Empty(viewModel.FilteredTemplates);
        Assert.Null(viewModel.SelectedTemplate);
        Assert.Equal(Texts.ObjectsWizardNoTemplate, viewModel.Error);
        Assert.False(viewModel.CanAccept);
        Assert.Null(viewModel.Result);

        viewModel.Filter = string.Empty;
        Assert.Equal(["brave", "wise", "plain", "grim"], Keys(viewModel.FilteredTemplates));
        Assert.True(viewModel.CanAccept);
    }

    [Fact] public void Without_templates_the_dialog_cannot_be_accepted()
    {
        var viewModel = Create(templates: []);

        Assert.Null(viewModel.SelectedTemplate);
        Assert.Equal(Texts.ObjectsWizardNoTemplate, viewModel.Error);
        Assert.False(viewModel.CanAccept);
    }

    [Fact] public void The_category_list_names_all_and_the_categories_sorted()
    {
        var viewModel = Create();

        Assert.True(viewModel.ShowCategories);
        Assert.Equal([Texts.ObjectsWizardCategoryAll, "dark_elves", "personality"], viewModel.Categories.Select(c => c.Text));
        Assert.Equal(WizardCategoryKind.All, viewModel.SelectedCategory.Kind);
    }

    [Fact] public void A_category_keeps_its_traits_and_a_trait_without_category_stands_under_all_only()
    {
        var viewModel = Create();

        viewModel.SelectedCategory = Category(viewModel, "personality");
        Assert.Equal(["brave", "wise"], Keys(viewModel.FilteredTemplates));

        // A cleared combo box selection is no choice.
        viewModel.SelectedCategory = null!;
        Assert.Equal("personality", viewModel.SelectedCategory.Text);

        viewModel.SelectedCategory = Category(viewModel, "dark_elves");
        Assert.Equal(["grim"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("grim", viewModel.SelectedTemplate!.Key);
        Assert.Equal("grim_copy", viewModel.Key);

        viewModel.SelectedCategory = Category(viewModel, Texts.ObjectsWizardCategoryAll);
        Assert.Equal(["brave", "wise", "plain", "grim"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("grim", viewModel.SelectedTemplate!.Key);
    }

    [Fact] public void Hidden_traits_are_listed_until_the_box_is_cleared()
    {
        var viewModel = Create();
        Assert.True(viewModel.ShowHidden);
        Assert.True(viewModel.CanToggleHidden);
        viewModel.SelectedTemplate = viewModel.FilteredTemplates.Single(t => t.Key == "wise");

        viewModel.ShowHidden = false;

        Assert.Equal(["brave", "plain", "grim"], Keys(viewModel.FilteredTemplates));
        Assert.Equal("brave", viewModel.SelectedTemplate!.Key);
        Assert.Equal("brave_copy", viewModel.Key);

        viewModel.ShowHidden = true;
        Assert.Equal(["brave", "wise", "plain", "grim"], Keys(viewModel.FilteredTemplates));
    }

    [Fact] public void Category_hidden_and_filter_text_work_together()
    {
        var viewModel = Create();

        viewModel.SelectedCategory = Category(viewModel, "personality");
        viewModel.Filter = "wise";
        Assert.Equal(["wise"], Keys(viewModel.FilteredTemplates));

        viewModel.ShowHidden = false;
        Assert.Empty(viewModel.FilteredTemplates);
        Assert.Equal(Texts.ObjectsWizardNoTemplate, viewModel.Error);

        viewModel.Filter = string.Empty;
        Assert.Equal(["brave"], Keys(viewModel.FilteredTemplates));
        Assert.True(viewModel.CanAccept);
    }

    [Fact] public void Without_categories_and_hidden_traits_the_controls_are_not_offered()
    {
        var viewModel = Create(templates: [new("a", null, null, false), new("b", null, "", false)]);

        Assert.False(viewModel.ShowCategories);
        Assert.False(viewModel.CanToggleHidden);
        Assert.Equal([Texts.ObjectsWizardCategoryAll], viewModel.Categories.Select(c => c.Text));
    }

    [Fact] public void The_window_shows_the_list_and_answers_with_the_choice() => Sta.Run(() =>
    {
        var window = new NewTraitWindow(Create());
        window.Show();
        try
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            var templates = (ListBox)window.FindName("TemplateList");
            var label = new WizardLabelConverter();

            Assert.Equal(Texts.ObjectsWizardTraitTitle, window.Title);
            Assert.Equal(4, templates.Items.Count);
            var categories = (ComboBox)window.FindName("CategoryBox");
            Assert.Equal(Visibility.Visible, categories.Visibility);
            Assert.Equal(3, categories.Items.Count);
            Assert.Equal(Visibility.Visible, ((CheckBox)window.FindName("ShowHiddenCheck")).Visibility);
            var plain = new NewTraitWindow(Create(templates: [new("a", null, null, false)]));
            plain.Show();
            try
            {
                plain.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, ((ComboBox)plain.FindName("CategoryBox")).Visibility);
                Assert.Equal(Visibility.Collapsed, ((TextBlock)plain.FindName("CategoryLabel")).Visibility);
                Assert.Equal(Visibility.Collapsed, ((CheckBox)plain.FindName("ShowHiddenCheck")).Visibility);
            }
            finally
            {
                plain.Close();
            }
            Assert.Equal("Brave — brave", label.Convert(templates.SelectedItem, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("brave_copy", ((TextBox)window.FindName("KeyBox")).Text);

            ((IInvokeProvider)new ButtonAutomationPeer((Button)window.FindName("OkButton")).GetPattern(PatternInterface.Invoke)!).Invoke();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

            Assert.False(window.IsVisible);
            Assert.Equal(new NewTraitAnswer("brave", "brave_copy"), window.Result);
        }
        finally
        {
            window.Close();
        }
    });
}
