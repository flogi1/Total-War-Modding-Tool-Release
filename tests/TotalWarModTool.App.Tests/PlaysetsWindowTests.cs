using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using TotalWarModTool.Launch;

namespace TotalWarModTool.App.Tests;

public class PlaysetsWindowTests
{
    // The fixture builds and installs a project: more than the default 10 seconds on a slow machine.
    private const int Timeout = 40;

    // Adds the styles of Controls.xaml (the test host has no Application, as in MainWindowTests), shows the window and lets it lay out.
    // before runs ahead of the first layout, for resources the test replaces.
    private static PlaysetsWindow Show(PlaysetsViewModelTests.Setup s, Action<PlaysetsWindow>? before = null)
    {
        var window = new PlaysetsWindow(s.Vm, s.Game.Settings) { ShowActivated = false };
        window.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        before?.Invoke(window);
        window.Show();
        Pump(window);
        return window;
    }

    // Bindings and the rebuilt rows arrive through the dispatcher; afterwards the containers of the lists exist.
    private static void Pump(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static T Find<T>(Window window, string name) where T : class => Assert.IsAssignableFrom<T>(window.FindName(name));

    // A named part of the template of the row at index. Rows are rebuilt on every change: always look them up again.
    private static T Part<T>(ListBox list, int index, string name) where T : FrameworkElement
    {
        var container = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(index));
        return Tree.VisualDescendants<T>(container).Single(part => part.Name == name);
    }

    private static IEnumerable<string> Names(ListBox list) =>
        Enumerable.Range(0, list.Items.Count).Select(index => Part<TextBlock>(list, index, "NameText").Text);

    // A click as the mouse makes it: OnClick toggles a check box, raises Click and runs the command. Raising Click alone would skip the command.
    private static void Click(ButtonBase button, Window window)
    {
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, null);
        Pump(window);
    }

    private static void Press(TextBox box, Key key, Window window)
    {
        box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        Pump(window);
    }

    [Fact] public void Window_shows_playsets_left_and_rows_right_and_a_check_appends() => Sta.RunAsync(async () =>
    {
        using var s = await PlaysetsViewModelTests.CreateAsync();
        s.Vm.NewCommand.Execute(null);
        var window = Show(s);
        var playsets = Find<ListBox>(window, "PlaysetList");
        var mods = Find<ListBox>(window, "ModList");

        Assert.Equal(s.Texts.PlaysetsTitle, window.Title);
        Assert.Equal(["Playset 1"], Enumerable.Range(0, playsets.Items.Count).Select(index => Part<TextBlock>(playsets, index, "PlaysetName").Text));
        Assert.Same(s.Vm.EditedPlayset, playsets.SelectedItem);
        Assert.Equal(["Flo (flo.pack)", "m2.pack", "ws.pack"], Names(mods));
        Assert.False(Part<CheckBox>(mods, 1, "ActiveCheck").IsChecked);

        Click(Part<CheckBox>(mods, 1, "ActiveCheck"), window);

        Assert.Equal((PlaysetEntry.Pack("m2.pack", null), 0), (s.Vm.Rows[0].Entry, s.Vm.Rows[0].Position));
        Assert.Equal(["m2.pack", "Flo (flo.pack)", "ws.pack"], Names(mods));
        Assert.True(Part<CheckBox>(mods, 0, "ActiveCheck").IsChecked);
        Assert.False(Part<CheckBox>(mods, 1, "ActiveCheck").IsChecked);
        window.Close();
    }, Timeout);

    [Fact] public void Arrows_move_and_are_hidden_on_inactive_rows() => Sta.RunAsync(async () =>
    {
        using var s = await PlaysetsViewModelTests.CreateAsync();
        s.Vm.NewCommand.Execute(null);
        s.Row("m2.pack").ToggleCommand.Execute(null);
        s.Row("ws.pack").ToggleCommand.Execute(null);
        var window = Show(s);
        var mods = Find<ListBox>(window, "ModList");

        Assert.Equal(["m2.pack", "ws.pack", "Flo (flo.pack)"], Names(mods));
        Assert.Equal((Visibility.Visible, Visibility.Visible), (Part<Button>(mods, 0, "UpButton").Visibility, Part<Button>(mods, 0, "DownButton").Visibility));
        Assert.Equal((false, true), (Part<Button>(mods, 0, "UpButton").IsEnabled, Part<Button>(mods, 0, "DownButton").IsEnabled));
        Assert.Equal((true, false), (Part<Button>(mods, 1, "UpButton").IsEnabled, Part<Button>(mods, 1, "DownButton").IsEnabled));
        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (Part<Button>(mods, 2, "UpButton").Visibility, Part<Button>(mods, 2, "DownButton").Visibility));
        Assert.Equal((s.Texts.ReorderMoveUp, s.Texts.ReorderMoveDown), (Part<Button>(mods, 0, "UpButton").ToolTip, Part<Button>(mods, 0, "DownButton").ToolTip));

        Click(Part<Button>(mods, 0, "DownButton"), window);

        Assert.Equal([PlaysetEntry.Pack("ws.pack", "123"), PlaysetEntry.Pack("m2.pack", null)], s.Entries);
        Assert.Equal(["ws.pack", "m2.pack", "Flo (flo.pack)"], Names(mods));

        Click(Part<Button>(mods, 1, "UpButton"), window);

        Assert.Equal(["m2.pack", "ws.pack", "Flo (flo.pack)"], Names(mods));
        window.Close();
    }, Timeout);

    [Fact] public void Delete_asks_and_rename_commits_on_enter() => Sta.Run(() =>
    {
        var asked = 0;
        using var s = PlaysetsViewModelTests.CreatePlain(_ => { asked++; return false; });
        s.Vm.NewCommand.Execute(null);
        var window = Show(s);
        var playsets = Find<ListBox>(window, "PlaysetList");
        var row = s.Vm.Playsets[0];

        Click(Find<Button>(window, "DeleteButton"), window);

        Assert.Equal(1, asked);
        Assert.Single(s.Vm.Playsets);

        Assert.False(Part<TextBox>(playsets, 0, "RenameBox").IsVisible);
        Click(Find<Button>(window, "RenameButton"), window);
        var box = Part<TextBox>(playsets, 0, "RenameBox");
        Assert.True(box.IsVisible);
        Assert.False(Part<TextBlock>(playsets, 0, "PlaysetName").IsVisible);
        box.Text = "Neu";
        Press(box, Key.Enter, window);

        Assert.Equal(("Neu", false), (row.Name, row.IsRenaming));
        Assert.Equal("Neu", s.Playsets.Playsets[0].Name);
        Assert.False(Part<TextBox>(playsets, 0, "RenameBox").IsVisible);
        Assert.Equal("Neu", Part<TextBlock>(playsets, 0, "PlaysetName").Text);

        // Escape leaves the name, losing the focus commits.
        Click(Find<Button>(window, "RenameButton"), window);
        box = Part<TextBox>(playsets, 0, "RenameBox");
        box.Text = "Other";
        Press(box, Key.Escape, window);
        Assert.Equal(("Neu", false), (row.Name, row.IsRenaming));

        Click(Find<Button>(window, "RenameButton"), window);
        box = Part<TextBox>(playsets, 0, "RenameBox");
        box.Text = "Third";
        box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Pump(window);
        Assert.Equal(("Third", false), (row.Name, row.IsRenaming));

        // A name that cannot be used keeps the box and shows why.
        Click(Find<Button>(window, "RenameButton"), window);
        box = Part<TextBox>(playsets, 0, "RenameBox");
        box.Text = "";
        Press(box, Key.Enter, window);
        Assert.True(row.IsRenaming);
        Assert.Equal(s.Texts.PlaysetsNameInvalid, Find<TextBlock>(window, "RenameErrorText").Text);
        Press(box, Key.Escape, window);

        // A double click on a playset chooses it for the start.
        Assert.False(row.IsChosen);
        var name = Part<TextBlock>(playsets, 0, "PlaysetName");
        playsets.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent, Source = name });
        Pump(window);
        Assert.True(row.IsChosen);
        Assert.Equal(row.Id, s.Playsets.SelectedId);
        Assert.True(Part<TextBlock>(playsets, 0, "ChosenMark").IsVisible);
        window.Close();
    });

    [Fact] public void A_missing_row_uses_the_error_brush() => Sta.Run(() =>
    {
        using var s = PlaysetsViewModelTests.CreatePlain(_ => true);
        s.Vm.NewCommand.Execute(null);
        s.Playsets.SetEntryActive(s.Vm.EditedPlayset!.Id, PlaysetEntry.Pack("gone.pack", null), true);
        var window = Show(s, w => w.Resources["Theme.Error"] = Brushes.Red);
        var mods = Find<ListBox>(window, "ModList");

        var name = Part<TextBlock>(mods, 0, "NameText");

        Assert.Equal("gone.pack", name.Text);
        Assert.Same(Brushes.Red, name.Foreground);
        Assert.Equal(s.Texts.PlaysetsMissing, name.ToolTip);
        window.Close();
    });

    [Fact] public void Placement_is_stored_in_PlaysetsWindow_on_close() => Sta.Run(() =>
    {
        using var s = PlaysetsViewModelTests.CreatePlain(_ => true);
        var settings = s.Game.Settings;
        var window = Show(s);

        window.Close();

        Assert.NotNull(settings.PlaysetsWindow);
        Assert.Null(settings.MainWindow);

        // The closed window no longer listens to the controllers.
        s.Playsets.Create();
        Assert.Empty(s.Vm.Playsets);
    });
}
