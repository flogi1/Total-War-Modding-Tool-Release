using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace TotalWarModTool.App.Shell;

/// <summary>
/// The head of a dockable tool, in its window and in its tab of the dock pane: the title and one button, "Dock" while the tool has its own
/// window, "Undock" while it is docked. The host decides what the button does (<see cref="ToggleRequested"/>). Title and button text follow
/// a change of the language.
/// </summary>
public sealed partial class ToolHeader : UserControl
{
    public static readonly DependencyProperty IsDockedProperty = DependencyProperty.Register(
        nameof(IsDocked), typeof(bool), typeof(ToolHeader), new PropertyMetadata(false, (d, _) => ((ToolHeader)d).UpdateTexts()));

    private static readonly DependencyPropertyKey TitlePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Title), typeof(string), typeof(ToolHeader), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty TitleProperty = TitlePropertyKey.DependencyProperty;

    private readonly AppTexts _texts;
    private readonly Func<string> _title;

    /// <param name="title">The title of the tool, read again when the language changes.</param>
    public ToolHeader(AppTexts texts, Func<string> title)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(title);

        InitializeComponent();
        _texts = texts;
        _title = title;
        UpdateTexts();

        // Weak: a header of a closed window must not stay alive through the texts, which live as long as the app.
        PropertyChangedEventManager.AddHandler(texts, OnTextsChanged, string.Empty);
    }

    /// <summary>The user wants the tool moved: docked from its window, or undocked from the pane.</summary>
    public event EventHandler? ToggleRequested;

    /// <summary>Whether the tool is docked: the button says "Undock" then, "Dock" otherwise.</summary>
    public bool IsDocked
    {
        get => (bool)GetValue(IsDockedProperty);
        set => SetValue(IsDockedProperty, value);
    }

    /// <summary>The title as shown; a window binds its own title to it.</summary>
    public string Title => (string)GetValue(TitleProperty);

    private void OnTextsChanged(object? sender, PropertyChangedEventArgs e) => UpdateTexts();

    private void UpdateTexts()
    {
        var title = _title();
        SetValue(TitlePropertyKey, title);
        TitleText.Text = title;
        ToggleButton.Content = IsDocked ? _texts.DockUndock : _texts.DockDock;
    }

    private void OnToggleClick(object sender, RoutedEventArgs e) => ToggleRequested?.Invoke(this, EventArgs.Empty);
}
