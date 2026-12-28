using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using TotalWarModTool.Localization;

namespace TotalWarModTool.App.Tests;

public class CrashDialogTests
{
    private static CrashDialog Create(string details, Action? openLog = null, bool fatal = false, UiText? ui = null, Func<bool>? running = null,
        bool backup = false) =>
        new(new CrashDialogViewModel(
            new AppTexts(ui ?? new UiText(@"X:\none")),
            new CrashInfo(details, "https://github.com/owner/name/issues/new?title=x", fatal),
            new CrashActions(openLog ?? (() => { }), _ => { }, _ => { }, () => { }, running ?? (() => false), () => backup),
            new FakeAppLog()));

    private static T Find<T>(CrashDialog dialog, string name) where T : class =>
        Assert.IsType<T>(dialog.FindName(name));

    // Bindings to the DataContext are delivered by the dispatcher at DataBind priority; a window nobody pumps needs this nudge.
    private static CrashDialog Pumped(CrashDialog dialog)
    {
        dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        return dialog;
    }

    // Not with the mouse: the command or the click event is what the button raises.
    private static void Click(CrashDialog dialog, string buttonName)
    {
        var button = Find<Button>(Pumped(dialog), buttonName);
        if (button.Command is { } command)
        {
            command.Execute(button.CommandParameter);
        }
        else
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
    }

    private static string MessageOf(CrashDialog dialog) => Find<TextBlock>(Pumped(dialog), "MessageBlock").Text;

    [Fact] public void Shows_the_texts_and_the_details_read_only() => Sta.Run(() =>
    {
        var dialog = Pumped(Create("line one" + Environment.NewLine + "line two"));
        var details = Find<TextBox>(dialog, "DetailsBox");
        Assert.Equal(("line one" + Environment.NewLine + "line two", true), (details.Text, details.IsReadOnly));
        Assert.Equal("Unexpected error", dialog.Title);
        var buttons = (Panel)Find<Button>(dialog, "CloseButton").Parent;
        Assert.Equal(["Open log", "Copy details", "Report error", "Exit", "Close"], buttons.Children.Cast<Button>().Select(b => b.Content));
        Assert.Equal(Visibility.Collapsed, Find<TextBlock>(dialog, "ProblemBlock").Visibility);
    });

    [Fact] public void Shows_the_keep_working_message_by_default() => Sta.Run(() =>
        Assert.Equal("Total War Modding Tool ran into an unexpected error. You can keep working, but restarting the app is safer.",
            MessageOf(Create("x"))));

    [Fact] public void A_fatal_error_has_its_message_and_no_exit_button() => Sta.Run(() =>
    {
        var dialog = Create("x", fatal: true);
        Assert.Equal("Total War Modding Tool ran into an unexpected error and has to close. The log contains details.", MessageOf(dialog));
        Assert.Equal(Visibility.Collapsed, Find<Button>(dialog, "ExitButton").Visibility);
    });

    [Fact] public void The_backup_line_is_shown_under_the_message() => Sta.Run(() =>
        Assert.Equal("Total War Modding Tool ran into an unexpected error. You can keep working, but restarting the app is safer."
            + Environment.NewLine + "Unsaved changes are backed up every 30 seconds.",
            MessageOf(Create("x", backup: true))));

    // The fatal text follows a language change like the normal one, because it is a binding and not a copied string.
    [Fact] public void Fatal_message_follows_a_language_change() => Sta.Run(() =>
    {
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales"));
        var dialog = Create("x", fatal: true, ui: ui);
        MessageOf(dialog);
        ui.Load("de");
        Assert.Equal("Total War Modding Tool ist auf einen unerwarteten Fehler gestoßen und muss beendet werden. Details stehen im Log.", MessageOf(dialog));
    });

    [Fact] public void Open_log_calls_back_and_leaves_the_dialog_open() => Sta.Run(() =>
    {
        var opened = 0;
        var dialog = Create("x", () => opened++);
        dialog.Show();
        Click(dialog, "OpenLogButton");
        Assert.Equal((1, true), (opened, dialog.IsVisible));
    });

    [Fact] public void A_failing_button_shows_a_line() => Sta.Run(() =>
    {
        var dialog = Create("x", () => throw new InvalidOperationException("no explorer"));
        Click(dialog, "OpenLogButton");
        var problem = Find<TextBlock>(Pumped(dialog), "ProblemBlock");
        Assert.Equal(("The log folder could not be opened.", Visibility.Visible), (problem.Text, problem.Visibility));
    });

    [Fact] public void Switching_to_fatal_shows_the_new_details_and_the_fatal_message() => Sta.Run(() =>
    {
        var dialog = Create("old");
        dialog.SwitchToFatal(new CrashInfo("new", "https://example.invalid", true));
        Assert.Equal(("Total War Modding Tool ran into an unexpected error and has to close. The log contains details.", "new"),
            (MessageOf(dialog), Find<TextBox>(dialog, "DetailsBox").Text));
    });

    [Fact] public void The_exit_button_unlocks_while_the_dialog_is_open() => Sta.Run(() =>
    {
        var running = true;
        var dialog = Create("x", running: () => running);
        dialog.Show();
        var exit = Find<Button>(Pumped(dialog), "ExitButton");
        Assert.False(exit.IsEnabled);
        Assert.True(ToolTipService.GetShowOnDisabled(exit));

        running = false;
        ((CrashDialogViewModel)dialog.DataContext).Refresh();

        Assert.True(exit.IsEnabled);
    });

    [Fact] public void Closing_stops_the_timer() => Sta.Run(() =>
    {
        var dialog = Create("x");
        dialog.Show();
        Assert.True(dialog.IsWatching);
        Click(dialog, "CloseButton");
        Assert.Equal((false, false), (dialog.IsVisible, dialog.IsWatching));
    });
}
