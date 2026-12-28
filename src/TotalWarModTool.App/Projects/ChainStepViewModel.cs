using System.Windows.Input;
using TotalWarModTool.Projects;

namespace TotalWarModTool.App;

/// <summary>
/// One button of the build chain in the status bar. <see cref="BuildChainViewModel"/> sets every value after each refresh; the button only shows
/// them and runs the step through its owner.
/// </summary>
public sealed class ChainStepViewModel : ObservableObject
{
    private readonly RelayCommand _command;
    private ChainStatus _status;
    private string _text;
    private string? _toolTip;
    private bool _isNext;
    private bool _isEnabled;

    internal ChainStepViewModel(BuildChainViewModel owner, ChainStep step, string text)
    {
        Step = step;
        _text = text;

        // async void on purpose, as for every command that starts an operation: the commands behind the steps handle their failures, a surprise
        // reaches the global handler.
        _command = new RelayCommand(async () => await owner.RunAsync(Step), () => IsEnabled);
    }

    public ChainStep Step { get; }

    public ChainStatus Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>The label of the button (<see cref="AppTexts.ChainStepText"/>).</summary>
    public string Text { get => _text; private set => SetProperty(ref _text, value); }

    /// <summary>Why the step has its state; a second line says why it is disabled. Null while the chain is hidden.</summary>
    public string? ToolTip { get => _toolTip; private set => SetProperty(ref _toolTip, value); }

    /// <summary>The first step that is not done; the view highlights it.</summary>
    public bool IsNext { get => _isNext; private set => SetProperty(ref _isNext, value); }

    /// <summary>The view shows a separator after the step: true for every step but the last.</summary>
    public bool HasNext => Step != ChainStep.Install;

    public bool IsEnabled => _isEnabled;

    public ICommand Command => _command;

    internal void Update(ChainStatus status, string text, string? toolTip, bool isNext, bool isEnabled)
    {
        Status = status;
        Text = text;
        ToolTip = toolTip;
        IsNext = isNext;
        if (SetProperty(ref _isEnabled, isEnabled, nameof(IsEnabled)))
        {
            _command.RaiseCanExecuteChanged();
        }
    }
}
