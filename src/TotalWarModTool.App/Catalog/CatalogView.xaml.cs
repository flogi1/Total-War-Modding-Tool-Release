using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TotalWarModTool.App;

/// <summary>
/// The content of the catalog window and of its docked pane. Wires double clicks and Enter to the commands of the view model, and keeps the
/// selection of the candidate list and the rows in step.
/// </summary>
public partial class CatalogView : UserControl
{
    private readonly CatalogViewModel _viewModel;

    // True while the code-behind replaces the items of the candidate list: the list drops its selection then, which is not the user's.
    private bool _settingRows;

    public CatalogView(CatalogViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        ApplyThemedItemStyle();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CatalogViewModel.Rows))
            {
                ShowRows();
            }
        };
        viewModel.RowsDeselected += (_, rows) => Deselect(rows);
        ShowRows();
    }

    /// <summary>
    /// Bases the container styles of the lists on the ListBoxItem style in scope (the themed one of the app): a style set by key would replace
    /// it. Done in code because a resource reference in XAML cannot be resolved where the app resources are missing.
    /// </summary>
    public void ApplyThemedItemStyle()
    {
        if (TryFindResource(typeof(ListBoxItem)) is not Style themed)
        {
            return;
        }

        foreach (var key in new[] { "CandidateContainerStyle", "OverviewContainerStyle", "ValueContainerStyle" })
        {
            if (Resources[key] is Style container && !container.IsSealed)
            {
                container.BasedOn = themed;
            }
        }
    }

    // The rows the filter shows become the items; the selected ones among them are selected in the list again.
    private void ShowRows()
    {
        _settingRows = true;
        try
        {
            CandidateList.ItemsSource = _viewModel.Rows;
            foreach (var row in _viewModel.Rows.Where(row => row.IsSelected))
            {
                CandidateList.SelectedItems.Add(row);
            }
        }
        finally
        {
            _settingRows = false;
        }
    }

    // Rows the view model deselected leave the selection of the list too, also those without a container.
    private void Deselect(IReadOnlyList<CandidateRow> rows)
    {
        _settingRows = true;
        try
        {
            foreach (var row in rows)
            {
                CandidateList.SelectedItems.Remove(row);
            }
        }
        finally
        {
            _settingRows = false;
        }
    }

    private void OnCandidateSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_settingRows)
        {
            _viewModel.SetSelection(e.AddedItems.OfType<CandidateRow>(), e.RemovedItems.OfType<CandidateRow>());
        }
    }

    private void OnCandidateDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && sender is ListBoxItem { DataContext: CandidateRow row })
        {
            _viewModel.RowDoubleClickCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void OnCandidateKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel.InsertCommand.CanExecute(null))
        {
            _viewModel.InsertCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnValueDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && sender is ListBoxItem { DataContext: ValueRow row })
        {
            _viewModel.ValueDoubleClickCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void OnValueKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel.InsertValueCommand.CanExecute(null))
        {
            _viewModel.InsertValueCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnOverviewDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && sender is ListBoxItem { DataContext: OverviewRow row })
        {
            _viewModel.OverviewClickCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void OnOverviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && OverviewList.SelectedItem is OverviewRow row)
        {
            _viewModel.OverviewClickCommand.Execute(row);
            e.Handled = true;
        }
    }
}
