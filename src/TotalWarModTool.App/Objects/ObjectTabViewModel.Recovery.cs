using System.Windows.Input;
using TotalWarModTool.Editing;

namespace TotalWarModTool.App;

/// <summary>Where a restored text comes from; stays with it until the text met a built object and every question is answered.</summary>
internal sealed record RestoredBase(string BaselineText, Guid? ProjectId, string? ProjectName, DateTimeOffset SavedAt);

// The waiting text: text restored from a backup (or typed before the first result), and where it comes from.
public sealed partial class ObjectTabViewModel
{
    private RestoredBase? _restoredBase;
    private bool _hasRestoredText;
    private Action<ObjectTabViewModel>? _discardRestoredHandler;

    /// <summary>The provenance of a restored text; null when nothing is open.</summary>
    internal RestoredBase? RestoredBase => _restoredBase;

    /// <summary>From <see cref="RestoreText"/> until the text is applied, discarded, moved on or accepted without a difference.</summary>
    public bool HasRestoredText => _hasRestoredText;

    /// <summary>"Discard restored text" of the hint line: HasRestoredText and no build running.</summary>
    public ICommand DiscardRestoredCommand => _discardRestoredCommand;

    /// <summary>Set by the controller: asks, then discards the restored text. Without it the command is disabled.</summary>
    internal Action<ObjectTabViewModel>? DiscardRestoredHandler
    {
        get => _discardRestoredHandler;
        set
        {
            _discardRestoredHandler = value;
            _discardRestoredCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>There is no result yet and unapplied text: the next result keeps it.</summary>
    internal bool IsTextWaiting => _result is null && _hasUnappliedText;

    /// <summary>
    /// Applied, discarded, moved on to another object or closed: what was restored or typed is not waiting any more. Never raised by the outcome
    /// of a build, and never to be derived from changes of <see cref="Text"/>: a kept text passes through "equals the baseline" on its way back.
    /// </summary>
    internal event EventHandler? TextSettled;

    /// <summary>
    /// Puts a text from a backup into the tab. Without a result it waits for the first one (the tab is Idle then, so that selecting it builds);
    /// with a result it is unapplied text over the baseline.
    /// </summary>
    /// <exception cref="InvalidOperationException">A build runs, or the tab has unapplied text.</exception>
    internal void RestoreText(string text, RestoredBase source)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(source);
        if (IsBuilding || _hasUnappliedText)
        {
            throw new InvalidOperationException("A text can only be restored into a tab that neither builds nor has unapplied text.");
        }

        _restoredBase = source;
        _hasRestoredText = true;
        Text = text;
        if (_result is null)
        {
            _failedReason = null;
            SetState(ObjectTabState.Idle);
        }

        OnPropertyChanged(nameof(HasRestoredText));
        RefreshApplyState();
    }

    /// <summary>Every question about the restored text is answered: the provenance goes, and without a difference to the baseline the mark too.</summary>
    internal void AcceptRestoredText()
    {
        _restoredBase = null;
        if (!_hasUnappliedText)
        {
            SetHasRestoredText(false);
        }

        RefreshApplyState();
    }

    /// <summary>The text was written into the project.</summary>
    internal void TextApplied() => SettleText();

    private void SettleText()
    {
        ClearRestored();
        TextSettled?.Invoke(this, EventArgs.Empty);
    }

    private void ClearRestored()
    {
        _restoredBase = null;
        SetHasRestoredText(false);
        RefreshApplyState();
    }

    private void SetHasRestoredText(bool value) => SetProperty(ref _hasRestoredText, value, nameof(HasRestoredText));
}
