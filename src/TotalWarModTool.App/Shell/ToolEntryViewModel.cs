using System.Windows.Input;

namespace TotalWarModTool.App;

/// <summary>
/// The entry of a tool window for the shell (crash report of the game, check of the projects): the tile, with a badge where the tool has one,
/// and the menu entry. The composition root creates it and calls <see cref="Refresh"/> when what the funcs read has changed.
/// </summary>
public sealed class ToolEntryViewModel : ObservableObject
{
    private readonly Func<string?> _disabledReason;
    private readonly Func<int> _badge;
    private readonly RelayCommand _open;

    /// <param name="open">Opens the window of the tool. Passed in so the view model knows no windows.</param>
    /// <param name="disabledReason">Why the tool cannot be opened now; null when it can.</param>
    /// <param name="badge">The number on the tile; 0 shows none, and so does leaving it out.</param>
    public ToolEntryViewModel(Action open, Func<string?> disabledReason, Func<int>? badge = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(disabledReason);
        _disabledReason = disabledReason;
        _badge = badge ?? (() => 0);
        _open = new RelayCommand(open, () => DisabledReason is null);
    }

    /// <summary>Opens the tool. Disabled with <see cref="DisabledReason"/>.</summary>
    public ICommand OpenCommand => _open;

    public string? DisabledReason => _disabledReason();

    public int Badge => _badge();

    /// <summary>Reads reason and badge again: PropertyChanged for both and CanExecuteChanged.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(DisabledReason));
        OnPropertyChanged(nameof(Badge));
        _open.RaiseCanExecuteChanged();
    }
}
