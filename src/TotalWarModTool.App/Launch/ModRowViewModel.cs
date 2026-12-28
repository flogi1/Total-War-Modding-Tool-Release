using System.Windows.Input;
using TotalWarModTool.Launch;

namespace TotalWarModTool.App;

/// <summary>Where a mod of the playsets window comes from; the origin filters work on it.</summary>
public enum ModRowOrigin { Workshop, Data, Project }

/// <summary>
/// One mod in the mod list of the playsets window: a candidate (a pack of the catalog or a project) or an entry of the playset whose pack or
/// project is missing. The row is rebuilt on every change, so its values never change; the commands edit the playset through the controller.
/// </summary>
public sealed class ModRowViewModel : ObservableObject
{
    public ModRowViewModel(Action toggle, Action moveUp, Action moveDown)
    {
        ArgumentNullException.ThrowIfNull(toggle);
        ArgumentNullException.ThrowIfNull(moveUp);
        ArgumentNullException.ThrowIfNull(moveDown);

        ToggleCommand = new RelayCommand(toggle);
        MoveUpCommand = new RelayCommand(moveUp, () => CanMoveUp);
        MoveDownCommand = new RelayCommand(moveDown, () => CanMoveDown);
    }

    /// <summary>The entry the commands pass to the controller: the playset's own entry for an active row, one in the catalog spelling otherwise.</summary>
    public required PlaysetEntry Entry { get; init; }

    public required string Name { get; init; }

    /// <summary>The pack name as the mod list of the game would name it.</summary>
    public required string PackName { get; init; }

    public required ModRowOrigin Origin { get; init; }

    /// <summary>The origin as the tag of the row shows it; for a missing entry the text that it was not found.</summary>
    public required string OriginText { get; init; }

    public string? WorkshopId { get; init; }

    public bool IsActive { get; init; }

    /// <summary>The place in the load order of the playset; -1 for an inactive row.</summary>
    public int Position { get; init; } = -1;

    /// <summary>True for an entry of the playset whose pack or project is missing or whose pack name cannot be used.</summary>
    public bool IsMissing { get; init; }

    public bool CanMoveUp { get; init; }

    public bool CanMoveDown { get; init; }

    /// <summary>Adds the entry at the end of the playset, or removes it when it is active.</summary>
    public ICommand ToggleCommand { get; }

    public ICommand MoveUpCommand { get; }

    public ICommand MoveDownCommand { get; }
}
