namespace TotalWarModTool.Settings;

/// <summary>
/// Settings of one game (stored per game, next to its session). Every setting is changed through its property, which raises
/// <see cref="Changed"/> only when the value really changes.
/// </summary>
public sealed class GameSettings
{
    private string? _installPath;
    private Guid? _selectedPlaysetId;
    private ReportStamp? _seenCrashReport;

    /// <summary>Argument: the name of the changed property.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>Manually chosen install folder. The setter trims; a blank value becomes null (detect the game through Steam).</summary>
    public string? InstallPath
    {
        get => _installPath;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (normalized == _installPath)
            {
                return;
            }

            _installPath = normalized;
            Changed?.Invoke(this, nameof(InstallPath));
        }
    }

    /// <summary>Id of the playset chosen for this game; null when none is chosen.</summary>
    public Guid? SelectedPlaysetId
    {
        get => _selectedPlaysetId;
        set
        {
            if (value == _selectedPlaysetId)
            {
                return;
            }

            _selectedPlaysetId = value;
            Changed?.Invoke(this, nameof(SelectedPlaysetId));
        }
    }

    /// <summary>Stamp of the last crash report the user has seen; null when none has been seen.</summary>
    public ReportStamp? SeenCrashReport
    {
        get => _seenCrashReport;
        set
        {
            if (value == _seenCrashReport)
            {
                return;
            }

            _seenCrashReport = value;
            Changed?.Invoke(this, nameof(SeenCrashReport));
        }
    }
}
