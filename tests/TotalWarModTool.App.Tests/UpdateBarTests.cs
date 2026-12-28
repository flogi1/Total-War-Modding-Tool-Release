using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using TotalWarModTool.Localization;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App.Tests;

public class UpdateBarTests
{
    private static readonly AppVersion Installed = new(10, 20, 29);
    private static readonly ReleaseInfo Release = new(new AppVersion(10, 20, 30), "v10.20.30", "https://github.com/o/r/releases/tag/v10.20.30", []);

    private sealed record Setup(TestGame Game, MainWindow Window, MainViewModel ViewModel, UpdateBarViewModel Bar, AppTexts Texts, List<string> Calls) : IDisposable
    {
        public UpdateBar View => Tree.VisualDescendants<UpdateBar>(Window).Single();

        public string Text => Tree.VisualDescendants<TextBlock>(View).First(block => block.Name == "MessageText").Text;

        public List<Button> VisibleButtons => Tree.VisualDescendants<Button>(View).Where(button => button.IsVisible).ToList();

        public void Dispose() => Game.Dispose();
    }

    // The bar in the real main window. Like in the app, it is there before it has something to say.
    private static Setup Create(string language = "en", double width = 1200)
    {
        var game = new TestGame();
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales"));
        LanguageLoader.Load(ui, language, game.Log);
        var texts = new AppTexts(ui);
        var calls = new List<string>();
        var bar = new UpdateBarViewModel(texts, release =>
        {
            calls.Add("install " + release.TagName);
            return Task.CompletedTask;
        }, release => calls.Add("page " + release.TagName), release => calls.Add("skip " + release.TagName));
        var viewModel = new MainViewModel(texts, game.Paths, _ => { }, () => { }, game.NewController()) { UpdateBar = bar };
        var window = new MainWindow(viewModel, game.Settings) { Width = width };
        window.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        window.Show();
        Pump(window);
        return new Setup(game, window, viewModel, bar, texts, calls);
    }

    private static void Pump(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    // IsVisible stays true for a control that is cut off, so the place in the window counts.
    private static void AssertInside(FrameworkElement element, FrameworkElement container)
    {
        var bounds = element.TransformToAncestor(container).TransformBounds(new Rect(element.RenderSize));
        Assert.True(bounds is { Width: > 0, Height: > 0 } && bounds.Left >= 0 && bounds.Top >= 0
            && bounds.Right <= container.ActualWidth + 0.5 && bounds.Bottom <= container.ActualHeight + 0.5,
            $"{element} lies at {bounds}, the container is {container.ActualWidth} x {container.ActualHeight}.");
    }

    [Fact] public void The_update_bar_is_hidden_until_there_is_something_to_say() => Sta.Run(() =>
    {
        using var setup = Create();
        Assert.Equal(0, setup.View.ActualHeight);
        Assert.Empty(setup.VisibleButtons);

        setup.Bar.ShowAvailable(Release, Installed);
        Pump(setup.Window);
        Assert.True(setup.View.ActualHeight > 0);
        Assert.Equal(setup.Texts.UpdateBarAvailable("10.20.30", "10.20.29"), setup.Text);

        // Directly below the menu.
        var menu = Tree.VisualDescendants<Menu>(setup.Window).Single();
        Assert.Equal(menu.TranslatePoint(new Point(0, menu.ActualHeight), setup.Window).Y, setup.View.TranslatePoint(default, setup.Window).Y, 1);

        setup.Bar.HideCommand.Execute(null);
        Pump(setup.Window);
        Assert.Equal(0, setup.View.ActualHeight);

        // Without the self-update there is no bar either.
        setup.ViewModel.UpdateBar = null;
        Pump(setup.Window);
        Assert.Equal(0, setup.View.ActualHeight);
    });

    [Fact] public void The_buttons_run_the_commands_of_the_bar_in_their_order() => Sta.Run(() =>
    {
        using var setup = Create();
        setup.Bar.ShowAvailable(Release, Installed);
        Pump(setup.Window);

        var buttons = setup.VisibleButtons.OrderBy(button => button.TranslatePoint(default, setup.View).X).ToList();
        Assert.Equal([setup.Texts.UpdateInstall, setup.Texts.UpdateReleasePage, setup.Texts.UpdateBarSkip],
            buttons.Take(3).Select(button => button.Content));
        Assert.Equal(4, buttons.Count);
        Assert.Equal((setup.Texts.UpdateBarHide, setup.Texts.UpdateBarHide), (buttons[3].ToolTip, AutomationProperties.GetName(buttons[3])));

        foreach (var button in buttons.Take(3))
        {
            button.Command.Execute(null);
        }

        Assert.Equal(["install v10.20.30", "page v10.20.30", "skip v10.20.30"], setup.Calls);
    });

    [Fact] public void A_message_without_actions_shows_only_the_close_button() => Sta.Run(() =>
    {
        using var setup = Create();
        setup.Bar.ShowNote(() => setup.Texts.UpdateBarApplied("10.20.30"));
        Pump(setup.Window);

        Assert.Equal(setup.Texts.UpdateBarApplied("10.20.30"), setup.Text);
        var close = Assert.Single(setup.VisibleButtons);
        close.Command.Execute(null);
        Pump(setup.Window);
        Assert.Equal(0, setup.View.ActualHeight);
    });

    [Fact] public void The_buttons_of_the_bar_stay_visible_in_a_narrow_window() => Sta.Run(() =>
    {
        using var setup = Create("de", width: 400);
        Assert.Equal("Jetzt aktualisieren", setup.Texts.UpdateInstall);
        Assert.Equal(400, setup.Window.ActualWidth);
        var content = (FrameworkElement)setup.Window.Content;

        setup.Bar.ShowAvailable(Release, Installed);
        Pump(setup.Window);
        Assert.Equal(4, setup.VisibleButtons.Count);
        Assert.All(setup.VisibleButtons, button => AssertInside(button, content));

        // The longest text of the bar has no actions. It wraps instead of being cut off.
        setup.Bar.ShowNote(() => setup.Texts.UpdateBarCancelled("10.20.30"));
        Pump(setup.Window);
        AssertInside(Assert.Single(setup.VisibleButtons), content);
        var message = Tree.VisualDescendants<TextBlock>(setup.View).First(block => block.Name == "MessageText");
        AssertInside(message, content);
        Assert.True(message.ActualHeight > 2 * message.FontSize, "The text does not wrap.");
    });
}
