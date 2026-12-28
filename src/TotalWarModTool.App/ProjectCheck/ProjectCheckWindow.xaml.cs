using System.Windows;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>The window of the check of the projects. Pure view wiring.</summary>
public sealed partial class ProjectCheckWindow : Window
{
    public ProjectCheckWindow(ProjectCheckViewModel viewModel, GlobalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(settings);

        InitializeComponent();
        DataContext = viewModel;
        _ = new WindowPlacementTracker(this, () => settings.ProjectCheckWindow, placement => settings.ProjectCheckWindow = placement);

        // The files may have changed while the user was elsewhere.
        Activated += (_, _) => viewModel.RequestStaleCheck();

        // The view model listens to objects that outlive the window.
        Closed += (_, _) => viewModel.Detach();
    }
}
