using System.Windows.Input;
using TotalWarModTool.Launch;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>
/// The game start for the shell: the command of the toolbar, the tile and the menu "Tools", the playset label beside the button, the playsets
/// and the launch options of its menu, and the result of the last start for the status bar. It asks the user only through
/// <see cref="IProjectDialogs"/>. A start first clears <see cref="StatusMessage"/>; a started game sets it, a failure opens a message or the
/// problem report of the build that stopped it.
/// </summary>
public sealed class LaunchViewModel : ObservableObject
{
    // A playset name in the label or the menu shows at most this many characters, as in the launch controller.
    private const int MaxNameChars = 100;

    private readonly LaunchController _launch;
    private readonly PlaysetsController _playsets;
    private readonly GlobalSettings _settings;
    private readonly IProjectDialogs _dialogs;
    private readonly Func<BuildReport, Report> _buildReport;
    private readonly RelayCommand _start;
    private string? _statusMessage;
    private bool _starting;

    /// <param name="openPlaysets">Opens the playsets window (or activates it if it is open). Passed in so the view model knows no windows.</param>
    /// <param name="buildReport">Turns the report of a failed build into the problem report (<see cref="ProjectsViewModel.BuildProblemReport"/>).</param>
    public LaunchViewModel(LaunchController launch, PlaysetsController playsets, GlobalSettings settings, IProjectDialogs dialogs, Action openPlaysets,
        Func<BuildReport, Report> buildReport, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(playsets);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(openPlaysets);
        ArgumentNullException.ThrowIfNull(buildReport);
        ArgumentNullException.ThrowIfNull(texts);

        _launch = launch;
        _playsets = playsets;
        _settings = settings;
        _dialogs = dialogs;
        _buildReport = buildReport;
        Texts = texts;

        // async void on purpose, as for every command that starts an operation: StartAsync handles the outcome, the runner reports its failures.
        _start = new RelayCommand(async () => await StartAsync(), () => StartDisabledReason is null);
        OpenPlaysetsCommand = new RelayCommand(openPlaysets);

        launch.Changed += (_, _) => RaiseLaunchChanged();
        settings.Changed += (_, name) =>
        {
            if (name is nameof(GlobalSettings.ScriptLogging) or nameof(GlobalSettings.SkipIntroMovies))
            {
                OnPropertyChanged(name);
            }
        };

        // The reason, the label and the tool tip are texts: a language switch changes them.
        texts.PropertyChanged += (_, _) => RaiseLaunchChanged();
    }

    /// <summary>The texts of the menu built for this view model (<see cref="Shell.LaunchMenuBuilder"/>).</summary>
    public AppTexts Texts { get; }

    /// <summary>Starts the game with the selected playset. Disabled with <see cref="StartDisabledReason"/>.</summary>
    public ICommand StartCommand => _start;

    /// <summary>Why the game cannot be started now (no game, no launch profile, no playset, another operation runs); null when it can.</summary>
    public string? StartDisabledReason => _launch.DisabledReason;

    /// <summary>The tool tip of the start: what it does, the playset it uses, and the reason while it is disabled, one per line.</summary>
    public string ToolTip => string.Join("\n", new[] { Texts.TileStartGameTip, PlaysetLabelText, StartDisabledReason }.Where(line => !string.IsNullOrEmpty(line)));

    /// <summary>The label beside the start button: the name of the selected playset, or that there is none.</summary>
    public string PlaysetLabelText => _playsets.Selected is { } selected ? Texts.LaunchPlaysetLabel(DisplayName(selected)) : Texts.LaunchNoPlayset;

    /// <summary>The playsets of the game in file order.</summary>
    public IReadOnlyList<Playset> Playsets => _playsets.Playsets;

    /// <summary>The playset the start uses; an unknown id or null selects none.</summary>
    public Guid? SelectedPlaysetId
    {
        get => _playsets.SelectedId;
        set => _playsets.Select(value);
    }

    /// <summary>The launch option "Script logging" of the settings.</summary>
    public bool ScriptLogging
    {
        get => _settings.ScriptLogging;
        set => _settings.ScriptLogging = value;
    }

    /// <summary>The launch option "Skip intro movies" of the settings.</summary>
    public bool SkipIntroMovies
    {
        get => _settings.SkipIntroMovies;
        set => _settings.SkipIntroMovies = value;
    }

    /// <summary>Opens the playsets window.</summary>
    public ICommand OpenPlaysetsCommand { get; }

    /// <summary>The result of the last start, for the status bar; null when it had nothing to say. It can have several lines.</summary>
    public string? StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>The name of a playset as the label and the menu show it: escaped and cut with the marker of the current language.</summary>
    public string DisplayName(Playset playset)
    {
        ArgumentNullException.ThrowIfNull(playset);
        return DisplayText.Safe(playset.Name, MaxNameChars, " (" + Texts.TextShortened + ")");
    }

    /// <summary>
    /// Starts the game. A started game puts the message into the status bar; a build with problems opens their report, any other failure a
    /// message, and a warning (the project list could not be saved) a second message. A call while a start runs does nothing.
    /// </summary>
    public async Task StartAsync()
    {
        if (_starting)
        {
            return;
        }

        _starting = true;
        try
        {
            StatusMessage = null;
            var report = await _launch.StartAsync();
            if (report is null)
            {
                return;
            }

            if (report.Started)
            {
                StatusMessage = report.Message;
            }
            else if (report.FailedBuild is { Problems.Count: > 0 } failed)
            {
                _dialogs.ShowReport(_buildReport(failed));
            }
            else
            {
                _dialogs.ShowMessage(Texts.LaunchMessageTitle, report.Message ?? string.Empty);
            }

            if (!string.IsNullOrEmpty(report.Warning))
            {
                _dialogs.ShowMessage(Texts.LaunchMessageTitle, report.Warning);
            }
        }
        finally
        {
            _starting = false;
        }
    }

    private void RaiseLaunchChanged()
    {
        OnPropertyChanged(nameof(StartDisabledReason));
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(PlaysetLabelText));
        OnPropertyChanged(nameof(Playsets));
        OnPropertyChanged(nameof(SelectedPlaysetId));
        _start.RaiseCanExecuteChanged();
    }
}
