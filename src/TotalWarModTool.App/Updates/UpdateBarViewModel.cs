using System.Windows.Input;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>The bar about updates: an available version with its actions, or a note about the update before this start.</summary>
public sealed class UpdateBarViewModel : ObservableObject
{
    private readonly AppTexts _texts;
    private Func<string>? _text;
    private ReleaseInfo? _release;

    internal UpdateBarViewModel(AppTexts texts, Func<ReleaseInfo, Task> install, Action<ReleaseInfo> releasePage, Action<ReleaseInfo> skip)
    {
        _texts = texts;
        InstallCommand = new RelayCommand(async () =>
        {
            if (_release is { } release)
            {
                await install(release);
            }
        });
        ReleasePageCommand = new RelayCommand(() => Act(releasePage));
        SkipCommand = new RelayCommand(() =>
        {
            Act(skip);
            Show(null, null);
        });
        HideCommand = new RelayCommand(() => Show(null, null));
        texts.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Text));
    }

    public bool IsVisible => _text is not null;

    /// <summary>Follows a change of language.</summary>
    public string Text => _text?.Invoke() ?? "";

    /// <summary>Only for an available version.</summary>
    public bool HasActions => _release is not null;

    public ICommand InstallCommand { get; }

    public ICommand ReleasePageCommand { get; }

    public ICommand SkipCommand { get; }

    public ICommand HideCommand { get; }

    internal void ShowAvailable(ReleaseInfo release, AppVersion installed) =>
        Show(() => _texts.UpdateBarAvailable(release.Version.ToString(), installed.ToString()), release);

    internal void ShowNote(Func<string> text) => Show(text, null);

    private void Show(Func<string>? text, ReleaseInfo? release)
    {
        _text = text;
        _release = release;
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(HasActions));
    }

    private void Act(Action<ReleaseInfo> action)
    {
        if (_release is { } release)
        {
            action(release);
        }
    }
}
