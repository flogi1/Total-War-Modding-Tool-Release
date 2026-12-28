using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TotalWarModTool.Categories;
using TotalWarModTool.Localization;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class CategorySettingsPageTests
{
    // The page over a category store in a temp folder, shown in a window of its own (Enter needs a presentation source). Runs on the STA thread of the test.
    // A given file content is written and loaded before the page exists, as the app loads the list before any window opens.
    private sealed class Setup : IDisposable
    {
        public Setup(string? categoriesFile = null)
        {
            Texts = new AppTexts(new UiText(Path.Combine(RepoRoot.Find(), "locales")));
            Store = new TabCategoryStore(Dir.Path);
            if (categoriesFile is not null)
            {
                File.WriteAllText(Store.FilePath, categoriesFile);
                Store.Load();
            }

            ViewModel = SettingsViewModelTests.NewViewModel(new GlobalSettings(), Texts);
            ViewModel.Categories = Store;
            ViewModel.CategoryColorHex = c => CategoryColors.HexOf(c, false);
            ViewModel.Log = Log;
            Page = new CategorySettingsPage(ViewModel);
            Window = new Window { Content = Page, Width = 640, Height = 640 };
            Window.Show();
            Pump();
        }

        public TempDir Dir { get; } = new();

        public FakeAppLog Log { get; } = new();

        public AppTexts Texts { get; }

        public TabCategoryStore Store { get; }

        public SettingsViewModel ViewModel { get; }

        public CategorySettingsPage Page { get; }

        public Window Window { get; }

        public ReorderListBox List => Tree.Descendants<ReorderListBox>(Page).Single();

        /// <summary>What the file holds, read by a store of its own.</summary>
        public IReadOnlyList<TabCategory> Stored
        {
            get
            {
                var store = new TabCategoryStore(Dir.Path);
                store.Load();
                return store.Categories;
            }
        }

        public T Named<T>(string name) where T : FrameworkElement => Tree.Descendants<T>(Page).Single(element => element.Name == name);

        public void Pump() => Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

        public void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
        }

        public void Enter(TextBox box)
        {
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            Pump();
        }

        public void LoseFocus(TextBox box)
        {
            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            Pump();
        }

        public void Dispose()
        {
            Page.Detach();
            Window.Close();
            Dir.Dispose();
        }
    }

    private static readonly string[] DefaultIds =
        [TabCategoryIds.Tables, TabCategoryIds.Loc, TabCategoryIds.Objects, TabCategoryIds.Vanilla, TabCategoryIds.Other];

    // The remove button of a row (the arrows have other tool tips).
    private static Button? RemoveButton(ReorderListBox list, string id) =>
        Tree.Descendants<Button>(list.Row(id)).SingleOrDefault(button => Equals(button.ToolTip, "Remove"));

    [Fact] public void The_page_lists_the_categories_with_other_muted_and_adds_a_new_one_before_other() => Sta.Run(() =>
    {
        using var setup = new Setup();
        var list = setup.List;

        Assert.Equal(DefaultIds, list.CurrentIds);
        Assert.Contains(Tree.Descendants<TextBlock>(setup.Page), text => text.Text == setup.Texts.SettingsCategoriesHint);
        Assert.Contains(Tree.Descendants<TextBlock>(list.Row(TabCategoryIds.Loc)), text => text.Text == "Loc texts");

        // Every row shows the colour of its category in the theme; every category but "other" can be removed.
        var tables = setup.Store.Find(TabCategoryIds.Tables)!;
        var icon = Tree.Descendants<Border>(list.Row(TabCategoryIds.Tables)).Single(border => border.Width == 12 && border.Height == 12);
        Assert.Equal(HexToBrushConverter.ToBrush(CategoryColors.HexOf(tables, false)).ToString(), icon.Background.ToString());
        Assert.NotNull(RemoveButton(list, TabCategoryIds.Vanilla));
        Assert.Null(RemoveButton(list, TabCategoryIds.Other));
        Assert.Contains(Tree.Descendants<TextBlock>(list.Row(TabCategoryIds.Other)),
            text => text.Text == "Other" && Equals(text.ToolTip, setup.Texts.SettingsCategoriesDeleteOther));

        // The first row is chosen; a built-in category shows its theme colour, which cannot be changed here.
        Assert.Equal(TabCategoryIds.Tables, setup.Page.SelectedId);
        Assert.Equal("Tables", setup.Named<TextBox>("NameBox").Text);
        var colorBox = setup.Named<TextBox>("ColorBox");
        Assert.Equal((CategoryColors.HexOf(tables, false), false), (colorBox.Text, colorBox.IsEnabled));
        Assert.Equal(12, Tree.Descendants<Button>(setup.Named<Panel>("SwatchPanel")).Count());
        Assert.All(Tree.Descendants<Button>(setup.Named<Panel>("SwatchPanel")), swatch => Assert.False(swatch.IsEnabled));

        // A new category goes before "other", with the next swatch colour, and is chosen with its name ready to type over.
        setup.Click(setup.Named<Button>("AddButton"));
        var stored = setup.Stored;
        Assert.Equal(6, stored.Count);
        var added = stored[4];
        Assert.StartsWith("c-", added.Id);
        Assert.Equal(("New category", CategoryColors.Swatches[5], 0), (added.Name, added.ColorHex, added.Rules.Count));
        Assert.Equal(TabCategoryIds.Other, stored[5].Id);
        Assert.Equal(stored.Select(c => c.Id), setup.List.CurrentIds);
        Assert.Equal(added.Id, setup.Page.SelectedId);
        var nameBox = setup.Named<TextBox>("NameBox");
        Assert.Equal("New category", nameBox.Text);
        Assert.Same(nameBox, FocusManager.GetFocusedElement(setup.Window));
        Assert.Equal((added.ColorHex, true), (colorBox.Text, colorBox.IsEnabled));
        Assert.All(Tree.Descendants<Button>(setup.Named<Panel>("SwatchPanel")), swatch => Assert.True(swatch.IsEnabled));

        // "other" takes no rules and cannot be deleted; the button says why.
        setup.Page.Select(TabCategoryIds.Other);
        setup.Pump();
        var deleteButton = setup.Named<Button>("DeleteButton");
        Assert.Equal((false, false), (setup.Named<TextBox>("RulesBox").IsEnabled, deleteButton.IsEnabled));
        Assert.Equal(setup.Texts.SettingsCategoriesDeleteOther, deleteButton.ToolTip);
    });

    [Fact] public void Editing_name_colour_and_rules_saves_the_store_and_an_invalid_colour_is_refused_with_a_message() => Sta.Run(() =>
    {
        using var setup = new Setup();
        setup.Click(setup.Named<Button>("AddButton"));
        var id = setup.Page.SelectedId!;
        TabCategory Saved() => setup.Stored.Single(c => c.Id == id);

        var nameBox = setup.Named<TextBox>("NameBox");
        nameBox.Text = "Units";
        Assert.Equal("New category", Saved().Name);                                     // typing alone saves nothing
        setup.Enter(nameBox);
        Assert.Equal("Units", Saved().Name);
        Assert.Contains(Tree.Descendants<TextBlock>(setup.List.Row(id)), text => text.Text == "Units");

        // An invalid colour is refused with a message under the box, and nothing is saved.
        var colorBox = setup.Named<TextBox>("ColorBox");
        var colorError = setup.Named<TextBlock>("ColorErrorText");
        colorBox.Text = "nope";
        setup.LoseFocus(colorBox);
        Assert.Equal((setup.Texts.SettingsCategoriesInvalidColor, CategoryColors.Swatches[5]), (colorError.Text, Saved().ColorHex));
        Assert.Equal("nope", colorBox.Text);

        // Choosing another row does not drop the refused colour silently: the page keeps saying so until the next commit that saves.
        var error = setup.Named<TextBlock>("ErrorText");
        setup.Page.Select(TabCategoryIds.Tables);
        setup.Pump();
        Assert.Equal((setup.Texts.SettingsCategoriesInvalidColor, Visibility.Visible), (error.Text, error.Visibility));
        Assert.Equal(string.Empty, colorError.Text);
        setup.Page.Select(id);
        setup.Pump();
        Assert.Equal((CategoryColors.Swatches[5], setup.Texts.SettingsCategoriesInvalidColor), (colorBox.Text, error.Text));

        colorBox.Text = "#123456";
        setup.Enter(colorBox);
        Assert.Equal(("#123456", string.Empty), (Saved().ColorHex, colorError.Text));
        Assert.Equal((string.Empty, Visibility.Collapsed), (error.Text, error.Visibility));

        // A swatch takes its colour at once.
        setup.Click(Tree.Descendants<Button>(setup.Named<Panel>("SwatchPanel")).ElementAt(2));
        Assert.Equal((CategoryColors.Swatches[2], CategoryColors.Swatches[2]), (Saved().ColorHex, colorBox.Text));

        // The rules are cleaned like the library does it: blank lines go, backslashes become slashes. Enter makes a new line.
        var rulesBox = setup.Named<TextBox>("RulesBox");
        Assert.True(rulesBox.AcceptsReturn);
        rulesBox.Text = "db/units_tables/**\r\n  \r\ndb\\x/**";
        setup.LoseFocus(rulesBox);
        Assert.Equal(["db/units_tables/**", "db/x/**"], Saved().Rules);

        // A built-in category can be renamed and keeps its id; its colour box stays off.
        setup.Page.Select(TabCategoryIds.Tables);
        setup.Pump();
        Assert.Equal(("Tables", false), (nameBox.Text, colorBox.IsEnabled));
        nameBox.Text = "My tables";
        setup.LoseFocus(nameBox);
        Assert.Equal("My tables", setup.Stored.Single(c => c.Id == TabCategoryIds.Tables).Name);
        Assert.Equal(TabCategoryIds.Tables, setup.Page.SelectedId);
    });

    [Fact] public void Deleting_a_category_asks_first_saves_without_it_and_other_cannot_be_deleted() => Sta.Run(() =>
    {
        using var setup = new Setup();
        var asked = new List<string>();
        var answer = false;
        setup.ViewModel.ConfirmDelete = name =>
        {
            asked.Add(name);
            return answer;
        };

        // The button asks with the name the page shows; "no" deletes nothing.
        setup.Page.Select(TabCategoryIds.Loc);
        setup.Pump();
        setup.Click(setup.Named<Button>("DeleteButton"));
        Assert.Equal(["Loc texts"], asked);
        Assert.Equal(DefaultIds, setup.Stored.Select(c => c.Id));
        Assert.Equal(TabCategoryIds.Loc, setup.Page.SelectedId);

        // "Yes": the chosen category is deleted; the next one is chosen then.
        answer = true;
        setup.Click(setup.Named<Button>("DeleteButton"));
        Assert.Equal([TabCategoryIds.Tables, TabCategoryIds.Objects, TabCategoryIds.Vanilla, TabCategoryIds.Other], setup.Stored.Select(c => c.Id));
        Assert.Equal(TabCategoryIds.Objects, setup.Page.SelectedId);

        // The remove button of a row asks for that row and deletes it.
        setup.Click(RemoveButton(setup.List, TabCategoryIds.Vanilla)!);
        Assert.Equal(["Loc texts", "Loc texts", "Vanilla"], asked);
        Assert.Equal([TabCategoryIds.Tables, TabCategoryIds.Objects, TabCategoryIds.Other], setup.Stored.Select(c => c.Id));
        Assert.Equal(setup.Store.Categories.Select(c => c.Id), setup.List.CurrentIds);

        setup.Page.Select(TabCategoryIds.Other);
        setup.Pump();
        Assert.False(setup.Named<Button>("DeleteButton").IsEnabled);
        Assert.Null(RemoveButton(setup.List, TabCategoryIds.Other));

        // A list that became protected while the page is open (written by a newer version): the page shows what the store holds, turns
        // editing off and says why. A delete that gets through anyway is refused by the store with the same text, and logged.
        File.WriteAllText(setup.Store.FilePath, """{"schemaVersion":99,"categories":[]}""");
        setup.Store.Load();
        setup.Pump();
        var error = setup.Named<TextBlock>("ErrorText");
        Assert.Equal(DefaultIds, setup.List.CurrentIds);
        Assert.Equal((setup.Texts.SettingsCategoriesProtected, Visibility.Visible), (error.Text, error.Visibility));
        Assert.False(setup.Named<Button>("DeleteButton").IsEnabled);
        setup.Page.Select(TabCategoryIds.Loc);
        setup.Pump();
        Assert.False(setup.Named<Button>("DeleteButton").IsEnabled);
        setup.Click(setup.Named<Button>("DeleteButton"));
        Assert.Equal(setup.Texts.SettingsCategoriesProtected, error.Text);
        Assert.Contains(setup.Log.Warnings, line => line.Contains("newer version"));
        Assert.Equal(DefaultIds, setup.List.CurrentIds);
    });

    [Fact] public void A_protected_list_turns_the_page_off_and_says_why() => Sta.Run(() =>
    {
        using var setup = new Setup("""{"schemaVersion":99,"categories":[]}""");
        Assert.NotNull(setup.Store.ProtectedReason);

        var error = setup.Named<TextBlock>("ErrorText");
        Assert.Equal((setup.Texts.SettingsCategoriesProtected, Visibility.Visible), (error.Text, error.Visibility));
        Assert.Equal(DefaultIds, setup.List.CurrentIds);
        Assert.False(setup.List.IsEnabled);
        foreach (var name in new[] { "NameBox", "ColorBox", "RulesBox" })
        {
            Assert.False(setup.Named<TextBox>(name).IsEnabled, name);
        }

        foreach (var name in new[] { "AddButton", "DeleteButton" })
        {
            var button = setup.Named<Button>(name);
            Assert.False(button.IsEnabled, name);
            Assert.Equal(setup.Texts.SettingsCategoriesProtected, button.ToolTip);
            Assert.True(ToolTipService.GetShowOnDisabled(button), name);
        }

        Assert.All(Tree.Descendants<Button>(setup.Named<Panel>("SwatchPanel")), swatch => Assert.False(swatch.IsEnabled));

        // Choosing another row keeps everything off.
        setup.Page.Select(TabCategoryIds.Other);
        setup.Pump();
        Assert.False(setup.Named<TextBox>("NameBox").IsEnabled);
        Assert.Equal(setup.Texts.SettingsCategoriesProtected, error.Text);
    });

    // Closing the settings window raises no LostFocus: what was typed is committed when the window lets go of the page.
    [Fact] public void Detach_saves_what_was_typed_but_not_committed() => Sta.Run(() =>
    {
        using var setup = new Setup();
        setup.Click(setup.Named<Button>("AddButton"));
        var id = setup.Page.SelectedId!;
        setup.Named<TextBox>("NameBox").Text = "Units";
        setup.Named<TextBox>("ColorBox").Text = "#123456";
        setup.Named<TextBox>("RulesBox").Text = "db/units_tables/**";
        Assert.Empty(setup.Stored.Single(c => c.Id == id).Rules);                          // typing alone saves nothing

        setup.Page.Detach();

        var saved = setup.Stored.Single(c => c.Id == id);
        Assert.Equal(("Units", "#123456"), (saved.Name, saved.ColorHex));
        Assert.Equal(["db/units_tables/**"], saved.Rules);
    });

    // The edits of a row are saved together: the save of one box must not replace what was typed into the others.
    [Fact] public void Changing_the_row_saves_name_and_rules_together_and_keeps_saying_that_the_colour_was_refused() => Sta.Run(() =>
    {
        using var setup = new Setup();
        setup.Click(setup.Named<Button>("AddButton"));
        var id = setup.Page.SelectedId!;
        setup.Named<TextBox>("NameBox").Text = "Units";
        setup.Named<TextBox>("ColorBox").Text = "nope";
        setup.Named<TextBox>("RulesBox").Text = "db/units_tables/**";

        setup.Page.Select(TabCategoryIds.Tables);
        setup.Pump();

        var saved = setup.Stored.Single(c => c.Id == id);
        Assert.Equal(("Units", CategoryColors.Swatches[5]), (saved.Name, saved.ColorHex));
        Assert.Equal(["db/units_tables/**"], saved.Rules);
        Assert.Equal(setup.Texts.SettingsCategoriesInvalidColor, setup.Named<TextBlock>("ErrorText").Text);
    });

    // A refused colour that is typed back to the stored one before the row changes is no error any more.
    [Fact] public void A_refused_colour_corrected_before_the_row_changes_leaves_no_message() => Sta.Run(() =>
    {
        using var setup = new Setup();
        setup.Click(setup.Named<Button>("AddButton"));
        var colorBox = setup.Named<TextBox>("ColorBox");
        colorBox.Text = "nope";
        setup.LoseFocus(colorBox);
        colorBox.Text = CategoryColors.Swatches[5];

        setup.Page.Select(TabCategoryIds.Tables);
        setup.Pump();

        var error = setup.Named<TextBlock>("ErrorText");
        Assert.Equal((string.Empty, Visibility.Collapsed), (error.Text, error.Visibility));
    });

    [Fact] public void A_list_that_cannot_be_written_says_so_and_is_logged() => Sta.Run(() =>
    {
        using var setup = new Setup();

        // A folder where the file belongs: the store keeps the list for this run, but writing it fails.
        Directory.CreateDirectory(setup.Store.FilePath);
        setup.Click(setup.Named<Button>("AddButton"));

        var error = setup.Named<TextBlock>("ErrorText");
        Assert.StartsWith(setup.Texts.SettingsCategoriesNotSaved(string.Empty), error.Text);
        Assert.Equal(Visibility.Visible, error.Visibility);
        Assert.Single(setup.Log.Warnings, line => line.Contains(setup.Store.FilePath) || line.Contains(TabCategoryStore.FileName));
    });

    [Fact] public void Disabled_editor_controls_say_why() => Sta.Run(() =>
    {
        using var setup = new Setup();
        var colorBox = setup.Named<TextBox>("ColorBox");
        var rulesBox = setup.Named<TextBox>("RulesBox");
        var swatches = Tree.Descendants<Button>(setup.Named<Panel>("SwatchPanel")).ToList();

        // A built-in category: the colour comes from the theme.
        setup.Page.Select(TabCategoryIds.Loc);
        setup.Page.Select(TabCategoryIds.Tables);
        setup.Pump();
        Assert.Equal(setup.Texts.SettingsCategoriesThemeColor, colorBox.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(colorBox));
        Assert.All(swatches, swatch =>
        {
            Assert.Equal(setup.Texts.SettingsCategoriesThemeColor, swatch.ToolTip);
            Assert.True(ToolTipService.GetShowOnDisabled(swatch));
        });
        Assert.Null(rulesBox.ToolTip);

        // "other": no rules.
        setup.Page.Select(TabCategoryIds.Other);
        setup.Pump();
        Assert.Equal(setup.Texts.SettingsCategoriesOtherNoRules, rulesBox.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(rulesBox));

        // A category of the user: everything is enabled, and nothing needs explaining.
        setup.Click(setup.Named<Button>("AddButton"));
        Assert.Equal((true, true), (colorBox.IsEnabled, rulesBox.IsEnabled));
        Assert.Null(colorBox.ToolTip);
        Assert.Null(rulesBox.ToolTip);
        Assert.Equal(CategoryColors.Swatches, swatches.Select(swatch => swatch.ToolTip as string));
    });

    // The click that ends an edit must reach its button: the save of the edit must not replace the row the button sits in.
    [Fact] public void A_click_on_a_row_button_after_an_edit_saves_the_edit_and_still_clicks() => Sta.Run(() =>
    {
        using var setup = new Setup();
        var nameBox = setup.Named<TextBox>("NameBox");

        // The arrow of the chosen row: the button takes the focus, so the name box commits; the button must still be the one in the list.
        nameBox.Focus();
        nameBox.Text = "My tables";
        var down = setup.List.DownButton(TabCategoryIds.Tables);
        down.Focus();
        setup.Pump();
        Assert.Equal("My tables", setup.Stored.Single(c => c.Id == TabCategoryIds.Tables).Name);
        Assert.Same(down, setup.List.DownButton(TabCategoryIds.Tables));
        Assert.Contains(Tree.Descendants<TextBlock>(setup.List.Row(TabCategoryIds.Tables)), text => text.Text == "My tables");
        setup.Click(down);
        Assert.Equal([TabCategoryIds.Loc, TabCategoryIds.Tables, TabCategoryIds.Objects, TabCategoryIds.Vanilla, TabCategoryIds.Other],
            setup.Stored.Select(c => c.Id));
        Assert.Equal("My tables", setup.Stored.Single(c => c.Id == TabCategoryIds.Tables).Name);

        // Another row: the mouse press chooses that row and commits the edit of the one before first; its arrow still clicks afterwards.
        setup.Page.Select(TabCategoryIds.Objects);
        setup.Pump();
        nameBox.Text = "Things";
        var vanillaUp = setup.List.UpButton(TabCategoryIds.Vanilla);
        // (A press raised on the button itself does not route through its row in a test, so the press is raised on the row, as a real one passes it.)
        setup.List.Row(TabCategoryIds.Vanilla).RaiseEvent(
            new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
        setup.Pump();
        Assert.Equal(TabCategoryIds.Vanilla, setup.Page.SelectedId);
        Assert.Equal("Things", setup.Stored.Single(c => c.Id == TabCategoryIds.Objects).Name);
        Assert.Same(vanillaUp, setup.List.UpButton(TabCategoryIds.Vanilla));
        setup.Click(vanillaUp);
        Assert.Equal([TabCategoryIds.Loc, TabCategoryIds.Tables, TabCategoryIds.Vanilla, TabCategoryIds.Objects, TabCategoryIds.Other],
            setup.Stored.Select(c => c.Id));
        Assert.Equal(setup.Stored.Select(c => c.Id), setup.List.CurrentIds);
    });

    [Fact] public void Moving_a_row_down_changes_the_stored_order() => Sta.Run(() =>
    {
        using var setup = new Setup();

        Assert.True(setup.List.MoveDown(TabCategoryIds.Tables));
        setup.Pump();

        string[] expected = [TabCategoryIds.Loc, TabCategoryIds.Tables, TabCategoryIds.Objects, TabCategoryIds.Vanilla, TabCategoryIds.Other];
        Assert.Equal(expected, setup.Stored.Select(c => c.Id));
        Assert.Equal(expected, setup.List.CurrentIds);
        Assert.Equal(TabCategoryIds.Tables, setup.Page.SelectedId);

        // A click on a row chooses it.
        var row = setup.List.Row(TabCategoryIds.Vanilla);
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
        setup.Pump();
        Assert.Equal(TabCategoryIds.Vanilla, setup.Page.SelectedId);
        Assert.Equal("Vanilla", setup.Named<TextBox>("NameBox").Text);
    });
}
