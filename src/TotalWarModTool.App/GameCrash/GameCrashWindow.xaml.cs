using System.Windows;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>The window of the crash report of the game. Pure view wiring.</summary>
public sealed partial class GameCrashWindow : Window
{
    public GameCrashWindow(GameCrashViewModel viewModel, GlobalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(settings);

        InitializeComponent();
        DataContext = viewModel;
        _ = new WindowPlacementTracker(this, () => settings.GameCrashWindow, placement => settings.GameCrashWindow = placement);

        // The view model listens to objects that outlive the window.
        Closed += (_, _) => viewModel.Detach();
    }
}
