using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using TotalWarModTool.App.Shell;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests.Shell;

public sealed class SplitButtonViewTests
{
    [Fact]
    public void Split_button_has_main_arrow_and_label_and_hides_the_label_on_request() => Sta.Run(() =>
    {
        var content = new TextBlock();
        var command = new RelayCommand(() => { });
        var view = new SplitButtonView(content, command, () => new ContextMenu());
        var muted = new SolidColorBrush(Colors.Gray);
        view.Resources["Theme.TextMuted"] = muted;

        Assert.Equal(Orientation.Horizontal, view.Orientation);
        Assert.Equal([view.Main, view.Arrow, view.Label], view.Children.Cast<UIElement>());
        Assert.Equal((content, command, false), (view.Main.Content, view.Main.Command, view.Main.Focusable));
        Assert.Equal(("▾", new Thickness(2, 0, 2, 0), false), (view.Arrow.Content, view.Arrow.Padding, view.Arrow.Focusable));
        Assert.Null(view.Arrow.Command);   // the menu stays reachable while the start is disabled
        Assert.Equal((VerticalAlignment.Center, new Thickness(4, 0, 0, 0)), (view.Label.VerticalAlignment, view.Label.Margin));
        Assert.Same(muted, view.Label.Foreground);
        Assert.True(ContextMenuService.GetShowOnDisabled(view.Main));
        Assert.NotNull(view.Main.ContextMenu);

        Assert.True(view.LabelVisible);
        Assert.Equal(Visibility.Visible, view.Label.Visibility);
        view.LabelVisible = false;
        Assert.False(view.LabelVisible);
        Assert.Equal(Visibility.Collapsed, view.Label.Visibility);
        view.LabelVisible = true;
        Assert.Equal(Visibility.Visible, view.Label.Visibility);
    });

    // With the real button style (Controls.xaml) the main button and the arrow side by side are wider than the vertical toolbar; stacked they fit.
    [Fact]
    public void Vertical_stacks_the_arrow_under_the_button_so_both_fit_the_vertical_toolbar() => Sta.Run(() =>
    {
        var view = new SplitButtonView(ToolbarItemView.Content(ToolbarItemIds.StartGame, "Start game", showLabel: false), new RelayCommand(() => { }),
            () => new ContextMenu())
        {
            Margin = new Thickness(2),   // as ToolbarBuilder places every entry
            LabelVisible = false,
        };
        view.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));

        // DesiredSize includes the margin.
        double Width()
        {
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return view.DesiredSize.Width;
        }

        Assert.False(view.Vertical);
        Assert.True(Width() > ToolbarBuilder.VerticalWidth);

        view.Vertical = true;

        Assert.Equal(Orientation.Vertical, view.Orientation);
        Assert.True(Width() <= ToolbarBuilder.VerticalWidth, $"{view.DesiredSize.Width} > {ToolbarBuilder.VerticalWidth}");

        view.Vertical = false;
        Assert.Equal(Orientation.Horizontal, view.Orientation);
    });

    [Fact]
    public void Arrow_click_asks_the_factory_and_targets_the_arrow() => Sta.Run(() =>
    {
        var calls = 0;
        var menu = new ContextMenu();
        var view = new SplitButtonView(new TextBlock(), new RelayCommand(() => { }), () =>
        {
            calls++;
            return menu;
        });
        Assert.Equal(0, calls);   // built on demand only

        view.Arrow.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Assert.Equal(1, calls);
        Assert.Same(view.Arrow, menu.PlacementTarget);
        Assert.Equal(PlacementMode.Bottom, menu.Placement);
        menu.IsOpen = false;
    });
}
