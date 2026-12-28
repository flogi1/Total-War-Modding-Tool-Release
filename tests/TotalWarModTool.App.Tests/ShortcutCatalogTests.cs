using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using TotalWarModTool.Localization;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

/// <summary>
/// The catalog of the fixed shortcuts against the real bindings: the menu, the toolbar tooltips, the key bindings of the main window, the tabs
/// and the object view, and the keys of the table grid. A shortcut that is added without a catalog entry fails here.
/// </summary>
public class ShortcutCatalogTests
{
    private static AppTexts NewTexts() => new(new UiText(Path.Combine(RepoRoot.Find(), "locales")));

    private static HashSet<string> CatalogGestures(AppTexts texts) => ShortcutCatalog.All.Select(e => e.Gesture(texts)).ToHashSet();

    private static HashSet<ShortcutKey> CatalogKeys(params ShortcutGroup[] groups) =>
        ShortcutCatalog.All.Where(e => groups.Length == 0 || groups.Contains(e.Group)).SelectMany(e => e.Keys).ToHashSet();

    private static IEnumerable<ShortcutKey> KeysOf(InputBindingCollection bindings) =>
        bindings.OfType<KeyBinding>().Select(b => new ShortcutKey(b.Key, b.Modifiers));

    // A MainWindow over a loaded TestGame, shown, with the styles of Controls.xaml (as in MainWindowTests).
    private static async Task<(TestGame Game, MainWindow Window)> CreateWindow()
    {
        var game = new TestGame();
        var controller = game.NewController();
        var viewModel = new MainViewModel(game.Texts, game.Paths, _ => { }, () => { }, controller);
        await controller.LoadAsync();
        var window = new MainWindow(viewModel, game.Settings);
        window.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        window.Show();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        return (game, window);
    }

    private static IEnumerable<MenuItem> AllMenuItems(ItemsControl parent) =>
        parent.Items.OfType<MenuItem>().SelectMany(item => AllMenuItems(item).Prepend(item));

    // Every key binding of the four places that bind keys, each source with the number of bindings it has at least, so that a source that
    // yields nothing fails instead of passing an empty set.
    private static async Task<HashSet<ShortcutKey>> BoundKeys()
    {
        var (game, window) = await CreateWindow();
        try
        {
            var main = KeysOf(window.InputBindings).ToList();
            var tabsView = Tree.VisualDescendants<TabsView>(window).Single();
            var tabs = KeysOf(tabsView.InputBindings).ToList();
            var template = (DataTemplate)tabsView.TryFindResource(new DataTemplateKey(typeof(ObjectTabViewModel)));
            var objectTab = KeysOf(((DockPanel)template.LoadContent()).InputBindings).ToList();
            var editor = KeysOf(new ObjectEditorView().Editor.InputBindings).ToList();

            Assert.True(main.Count >= 10, $"main window: {main.Count}");
            Assert.True(tabs.Count >= 1, $"tabs view: {tabs.Count}");
            Assert.True(objectTab.Count >= 3, $"object tab: {objectTab.Count}");
            Assert.True(editor.Count >= 1, $"object editor: {editor.Count}");
            return [.. main, .. tabs, .. objectTab, .. editor];
        }
        finally
        {
            window.Close();
            game.Dispose();
        }
    }

    [Fact] public void Every_entry_has_a_gesture_and_an_action_and_the_groups_come_in_page_order()
    {
        var texts = NewTexts();
        Assert.All(ShortcutCatalog.All, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Gesture(texts)));
            Assert.False(string.IsNullOrWhiteSpace(e.Action(texts)));
        });
        var groups = ShortcutCatalog.All.Select(e => e.Group).ToList();
        Assert.Equal(groups.OrderBy(g => g), groups);
        Assert.Equal(Enum.GetValues<ShortcutGroup>(), groups.Distinct());
        Assert.All(Enum.GetValues<ShortcutGroup>(), g => Assert.False(string.IsNullOrWhiteSpace(ShortcutCatalog.GroupTitle(texts, g))));
    }

    [Fact] public void Every_menu_gesture_is_listed() => Sta.RunAsync(async () =>
    {
        var (game, window) = await CreateWindow();
        try
        {
            var gestures = AllMenuItems(Tree.VisualDescendants<Menu>(window).Single())
                .Select(item => item.InputGestureText).Where(g => !string.IsNullOrEmpty(g)).ToList();
            Assert.NotEmpty(gestures);
            Assert.All(gestures, g => Assert.Contains(g, CatalogGestures(game.Texts)));
        }
        finally
        {
            window.Close();
            game.Dispose();
        }
    });

    // The WPF tab control switches tabs with Ctrl+Tab and Ctrl+Shift+Tab only; Ctrl+Page Up/Down is not bound anywhere.
    [Fact] public void The_tab_switch_gestures_name_only_keys_that_switch_tabs()
    {
        var texts = NewTexts();
        Assert.Equal(("Ctrl+Tab", "Ctrl+Shift+Tab"), (texts.ShortcutsNextTabGesture, texts.ShortcutsPreviousTabGesture));
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales")); ui.Load("de");
        var german = new AppTexts(ui);
        Assert.Equal(("Strg+Tab", "Strg+Umschalt+Tab"), (german.ShortcutsNextTabGesture, german.ShortcutsPreviousTabGesture));
    }

    // Several prompts put Enter on the safe button (cancel), so Enter does not always confirm.
    [Fact] public void Enter_in_a_dialog_is_described_as_the_default_button() =>
        Assert.Equal("Press the default button (usually OK)", NewTexts().ShortcutsDialogOk);

    // The explorer of the app, not the Windows Explorer the path bar opens.
    [Fact] public void Opening_a_file_from_the_explorer_says_it_opens_a_tab() =>
        Assert.Equal("In the explorer: open the selected file in a tab", NewTexts().ShortcutsOpenFile);

    [Fact] public void Ctrl_space_for_the_suggestions_of_the_object_editor_is_listed()
    {
        var texts = NewTexts();
        var entry = Assert.Single(ShortcutCatalog.All, e => e.Keys.Contains(new ShortcutKey(Key.Space, ModifierKeys.Control)));
        Assert.Equal(ShortcutGroup.Object, entry.Group);
        Assert.Equal(("Ctrl+Space", "Show suggestions"), (entry.Gesture(texts), entry.Action(texts)));
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales")); ui.Load("de");
        var german = new AppTexts(ui);
        Assert.Equal(("Strg+Leertaste", "Vorschläge zeigen"), (entry.Gesture(german), entry.Action(german)));
    }

    [Fact] public void Every_toolbar_gesture_is_listed()
    {
        var texts = NewTexts();
        var gestures = ToolbarCatalog.All.Select(texts.ToolbarGesture).OfType<string>().ToList();
        Assert.NotEmpty(gestures);
        Assert.All(gestures, g => Assert.Contains(g, CatalogGestures(texts)));
    }

    [Fact] public void Every_key_binding_of_the_main_window_the_tabs_and_the_object_view_is_listed() => Sta.RunAsync(async () =>
        Assert.Subset(CatalogKeys(), await BoundKeys()));

    [Fact] public void Every_catalog_key_of_the_main_window_and_object_groups_is_bound() => Sta.RunAsync(async () =>
        Assert.Subset(await BoundKeys(), CatalogKeys(ShortcutGroup.MainWindow, ShortcutGroup.Object)));

    [Fact] public void The_grid_handles_every_listed_grid_key() => Sta.RunAsync(() =>
    {
        var setup = EditableGridTests.Create();
        try
        {
            var keys = CatalogKeys(ShortcutGroup.Grid);
            Assert.NotEmpty(keys);
            Assert.All(keys, k => Assert.True(
                setup.Grid.HandleKey(k.Key, k.Modifiers, false) || setup.Grid.HandleKey(k.Key, k.Modifiers, true), k.ToString()));
        }
        finally
        {
            setup.Window.Close();
        }

        return Task.CompletedTask;
    });

    [Fact] public void Every_key_the_grid_handles_is_listed() => Sta.RunAsync(() =>
    {
        // HandleKey runs the command when it is enabled (Insert adds a row, Paste reads the empty fake clipboard); only the result counts.
        var setup = EditableGridTests.Create();
        try
        {
            var listed = CatalogKeys(ShortcutGroup.Grid);
            ModifierKeys[] modifiers = [ModifierKeys.None, ModifierKeys.Control, ModifierKeys.Shift, ModifierKeys.Alt, ModifierKeys.Control | ModifierKeys.Shift];
            var handled = Enum.GetValues<Key>().Distinct()
                .SelectMany(key => modifiers.Select(m => new ShortcutKey(key, m)))
                .Where(k => setup.Grid.HandleKey(k.Key, k.Modifiers, false))
                .ToList();
            Assert.NotEmpty(handled);
            Assert.All(handled, k => Assert.Contains(k, listed));
        }
        finally
        {
            setup.Window.Close();
        }

        return Task.CompletedTask;
    });
}
