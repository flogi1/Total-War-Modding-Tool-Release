using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>The playsets window: the playsets on the left, the mods of the marked playset on the right. Pure view wiring.</summary>
public sealed partial class PlaysetsWindow : Window
{
    private readonly PlaysetsViewModel _viewModel;

    public PlaysetsWindow(PlaysetsViewModel viewModel, GlobalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(settings);

        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _ = new WindowPlacementTracker(this, () => settings.PlaysetsWindow, placement => settings.PlaysetsWindow = placement);

        // The view model listens to controllers that outlive the window.
        Closed += (_, _) => viewModel.Detach();
    }

    private static PlaysetRowViewModel RowOf(object sender) => (PlaysetRowViewModel)((FrameworkElement)sender).DataContext;

    // Enter takes the name, Escape keeps the old one; the view model decides whether the name can be used.
    private void OnRenameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.CommitRename(RowOf(sender));
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _viewModel.CancelRename(RowOf(sender));
            e.Handled = true;
        }
    }

    private void OnRenameLostFocus(object sender, RoutedEventArgs e) => _viewModel.CommitRename(RowOf(sender));

    // The box appears when a rename starts: it takes the focus with the name selected, after the layout has shown it.
    private void OnRenameVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is TextBox box)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                box.Focus();
                box.SelectAll();
            });
        }
    }

    // A double click on a playset chooses it for the start; one in the rename box only selects a word there.
    private void OnPlaysetDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left
            && e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(PlaysetList, source) is ListBoxItem { DataContext: PlaysetRowViewModel row }
            && !row.IsRenaming)
        {
            _viewModel.Choose(row.Id);
            e.Handled = true;
        }
    }
}
