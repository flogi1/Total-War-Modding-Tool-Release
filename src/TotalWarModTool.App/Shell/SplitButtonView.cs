using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace TotalWarModTool.App.Shell;

/// <summary>
/// A toolbar entry with a menu: the main button runs the command, the arrow beside it opens the menu, and a label after both shows a state
/// (the selected playset). The menu comes from the factory on every opening, from the arrow and from a right click on the main button. The
/// caller sets the tool tip on <see cref="Main"/>.
/// </summary>
public sealed class SplitButtonView : StackPanel
{
    private readonly Func<ContextMenu> _menu;

    public SplitButtonView(FrameworkElement content, ICommand command, Func<ContextMenu> menu)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(menu);

        _menu = menu;
        Orientation = Orientation.Horizontal;

        // Not focusable: the grid keeps its selection and its keys after a click.
        Main = new Button { Content = content, Command = command, Focusable = false };

        AttachFreshContextMenu(Main, menu);

        // No command: the arrow stays enabled while the main button is disabled.
        Arrow = new Button { Content = "▾", Padding = new Thickness(2, 0, 2, 0), Focusable = false };
        Arrow.Click += (_, _) => OpenMenu();

        Label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        Label.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");

        Children.Add(Main);
        Children.Add(Arrow);
        Children.Add(Label);
    }

    public Button Main { get; }

    public Button Arrow { get; }

    public TextBlock Label { get; }

    /// <summary>Shows or collapses <see cref="Label"/> (the vertical toolbar has no room for it).</summary>
    public bool LabelVisible
    {
        get => Label.Visibility == Visibility.Visible;
        set => Label.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Stacks the arrow under the main button instead of beside it: the vertical toolbar (<see cref="ToolbarBuilder.VerticalWidth"/>) is too
    /// narrow for both side by side, and the arrow would be cut off. The arrow then spans the width of the button.
    /// </summary>
    public bool Vertical
    {
        get => Orientation == Orientation.Vertical;
        set => Orientation = value ? Orientation.Vertical : Orientation.Horizontal;
    }

    /// <summary>
    /// Gives <paramref name="target"/> a right-click menu that <paramref name="menu"/> builds fresh on every opening, also while the target is
    /// disabled: the menu is where a playset is chosen when the start is disabled for lack of one.
    /// </summary>
    public static void AttachFreshContextMenu(FrameworkElement target, Func<ContextMenu> menu)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(menu);

        // WPF opens a context menu only for an element that has one, so the target starts with an empty one that the opening replaces.
        target.ContextMenu = new ContextMenu();
        ContextMenuService.SetShowOnDisabled(target, true);
        target.ContextMenuOpening += (_, _) => target.ContextMenu = menu();
    }

    private void OpenMenu()
    {
        var menu = _menu();
        menu.PlacementTarget = Arrow;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
