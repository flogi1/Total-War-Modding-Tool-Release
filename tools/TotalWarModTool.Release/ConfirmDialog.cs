using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TotalWarModTool.Release;

/// <summary>
/// Yes/no question for a long text (the last question before publishing holds the whole changelog block): the text scrolls, the buttons stay
/// visible. Enter and Escape mean "Nein", because nothing can be taken back after "Ja".
/// </summary>
public sealed class ConfirmDialog : Window
{
    private ConfirmDialog(string text, string title)
    {
        Title = title;
        Width = 760;
        Height = Math.Min(640, SystemParameters.WorkArea.Height - 40);
        MinWidth = 420;
        MinHeight = 240;
        MaxHeight = SystemParameters.WorkArea.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var yes = new Button { Content = "Ja", Width = 90, Margin = new Thickness(0, 0, 8, 0) };
        var no = new Button { Content = "Nein", Width = 90, IsDefault = true, IsCancel = true };
        yes.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        DockPanel.SetDock(buttons, Dock.Bottom);

        var body = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            BorderThickness = new Thickness(0),
            Background = SystemColors.WindowBrush,
        };

        var root = new DockPanel { Margin = new Thickness(12) };
        root.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;

        Loaded += (_, _) => Keyboard.Focus(no);
    }

    /// <summary>Shows <paramref name="text"/> modal above <paramref name="owner"/>; true only for "Ja".</summary>
    public static bool Ask(Window owner, string text, string title) =>
        new ConfirmDialog(text, title) { Owner = owner }.ShowDialog() == true;
}
