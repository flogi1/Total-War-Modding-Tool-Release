using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TotalWarModTool.App;

/// <summary>
/// The content of the search window. Wires double clicks and Enter on a hit to the open command of the view model and puts the cursor into
/// the query box when the view is shown.
/// </summary>
public partial class SearchView : UserControl
{
    private readonly SearchViewModel _viewModel;

    public SearchView(SearchViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        ApplyThemedItemStyle();
        Loaded += (_, _) => QueryBox.Focus();
    }

    /// <summary>
    /// Bases the hit container style on the ListBoxItem style in scope (the themed one of the app): a style set by key would replace it. Done
    /// in code because a resource reference in XAML cannot be resolved where the app resources are missing.
    /// </summary>
    public void ApplyThemedItemStyle()
    {
        if (TryFindResource(typeof(ListBoxItem)) is Style themed && Resources["HitContainerStyle"] is Style container && !container.IsSealed)
        {
            container.BasedOn = themed;
        }
    }

    private void OnHitDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && sender is ListBoxItem { DataContext: SearchRow row })
        {
            _viewModel.OpenCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void OnHitKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && HitList.SelectedItem is SearchRow row)
        {
            _viewModel.OpenCommand.Execute(row);
            e.Handled = true;
        }
    }
}
