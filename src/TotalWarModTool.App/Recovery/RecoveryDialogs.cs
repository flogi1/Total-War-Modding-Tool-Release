using System.Windows;

namespace TotalWarModTool.App;

/// <summary>The WPF side of <see cref="IRecoveryDialogs"/>: <see cref="ChoiceWindow"/> questions owned by the main window. Wiring only.</summary>
public sealed class RecoveryDialogs : IRecoveryDialogs
{
    private readonly AppTexts _texts;
    private readonly Func<Window?> _owner;

    /// <param name="owner">Returns the window that owns the dialogs (the main window); null when there is none.</param>
    public RecoveryDialogs(AppTexts texts, Func<Window?> owner)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(owner);
        _texts = texts;
        _owner = owner;
    }

    // Putting rows in can be undone, so Enter takes the first button; not after an interrupted restore, where Enter must not try again.
    public RecoveryAnswer Ask(RecoveryQuestion question, string file, DateTimeOffset savedAt)
    {
        var time = savedAt.LocalDateTime;
        var (message, use, drop) = question switch
        {
            RecoveryQuestion.Interrupted => (_texts.RecoveryInterrupted(time), _texts.RecoveryRestore, _texts.RecoveryDiscard),
            RecoveryQuestion.BaseChanged => (_texts.RecoveryBaseChanged(time), _texts.RecoveryUse, _texts.RecoveryKeepCurrent),
            RecoveryQuestion.TabHasChanges => (_texts.RecoveryTabHasChanges(time), _texts.RecoveryUse, _texts.RecoveryKeepCurrent),
            RecoveryQuestion.ObjectChanged => (_texts.RecoveryObjectChanged(time), _texts.RecoveryKeepText, _texts.RecoveryDiscardText),
            _ => (_texts.RecoveryFileMissing(time), _texts.RecoveryOpen, _texts.RecoveryDiscard),
        };
        return ShowAnswers(message, file, use, drop, defaultIndex: question == RecoveryQuestion.Interrupted ? 2 : 0);
    }

    // Enter takes "Later": the text could go into the wrong mod.
    public RecoveryAnswer AskProject(string objectName, DateTimeOffset savedAt, string savedProject, string? activeProject)
    {
        var time = savedAt.LocalDateTime;
        var message = activeProject is null ? _texts.RecoveryNoProject(time, savedProject) : _texts.RecoveryOtherProject(time, savedProject, activeProject);
        return ShowAnswers(message, objectName, _texts.RecoveryKeepText, _texts.RecoveryDiscardText, defaultIndex: 2);
    }

    public bool AskDropUnusable(IReadOnlyList<string> lines) =>
        Show(_texts.RecoveryUnusable, lines, [_texts.RecoveryKeep, _texts.RecoveryDiscard], defaultIndex: 0, cancelIndex: 0) == 1;

    public void ShowBroken(IReadOnlyList<string> lines) =>
        Show(_texts.RecoveryBroken, lines, [_texts.DialogOk], defaultIndex: 0, cancelIndex: 0);

    // The third button is always "Later", and Esc takes it.
    private RecoveryAnswer ShowAnswers(string message, string name, string use, string drop, int defaultIndex) =>
        Show(message, [name], [use, drop, _texts.RecoveryLater], defaultIndex, cancelIndex: 2) switch
        {
            0 => RecoveryAnswer.Use,
            1 => RecoveryAnswer.Drop,
            _ => RecoveryAnswer.Later,
        };

    private int Show(string message, IReadOnlyList<string> lines, IReadOnlyList<string> buttons, int defaultIndex, int cancelIndex)
    {
        var window = new ChoiceWindow(_texts.RecoveryTitle, message, CappedLines.Of(lines, _texts.ReportMoreLines), buttons, defaultIndex,
            cancelIndex);
        if (_owner() is { IsLoaded: true } owner)
        {
            window.Owner = owner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.ShowDialog();
        return window.Result;
    }
}
