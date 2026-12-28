namespace TotalWarModTool.App;

/// <summary>
/// One playset in the list of the playsets window. The row lives as long as its playset: <see cref="PlaysetsViewModel"/> updates the name
/// and the mark in place, so the list keeps its selection and a row in rename mode stays in it.
/// </summary>
public sealed class PlaysetRowViewModel : ObservableObject
{
    private string _name;
    private bool _isChosen;
    private bool _isRenaming;
    private string _renameText = string.Empty;

    public PlaysetRowViewModel(Guid id, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        Id = id;
        _name = name;
    }

    public Guid Id { get; }

    public string Name
    {
        get => _name;
        internal set => SetProperty(ref _name, value);
    }

    /// <summary>True for the playset the game start uses (the check mark).</summary>
    public bool IsChosen
    {
        get => _isChosen;
        internal set => SetProperty(ref _isChosen, value);
    }

    /// <summary>True while the name is edited inline.</summary>
    public bool IsRenaming
    {
        get => _isRenaming;
        internal set => SetProperty(ref _isRenaming, value);
    }

    /// <summary>The name being typed while <see cref="IsRenaming"/>.</summary>
    public string RenameText
    {
        get => _renameText;
        set => SetProperty(ref _renameText, value ?? string.Empty);
    }
}
