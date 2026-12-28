namespace TotalWarModTool.Release;

/// <summary>What leaving the tool does with a step that may still be running.</summary>
/// <param name="Cancel">Whether the step is cancelled first.</param>
/// <param name="WaitLimit">How long to wait for its end.</param>
public sealed record ExitPlan(bool Cancel, TimeSpan WaitLimit);

/// <summary>The rules for logging off and for leaving the tool, next to <see cref="ReleaseState"/>.</summary>
public static class ReleaseExit
{
    /// <summary>How long a cancelled step gets to end and to restore its files.</summary>
    public static readonly TimeSpan CancelledWait = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Whether Windows may end the session: nothing runs, no built run would be lost, and no release is left with something still to do.
    /// </summary>
    public static bool MaySessionEnd(ReleasePhase phase, bool busy) =>
        !busy && phase is ReleasePhase.Editing or ReleasePhase.Finished;

    /// <summary>
    /// <paramref name="committing"/> is true from the start of the commit step on. From there a step is never cancelled, only waited for.
    /// </summary>
    public static ExitPlan At(ReleasePhase phase, bool committing) =>
        committing || phase is ReleasePhase.PushIncomplete or ReleasePhase.PageMissing or ReleasePhase.Finished
            ? new ExitPlan(Cancel: false, Timeout.InfiniteTimeSpan)
            : new ExitPlan(Cancel: true, CancelledWait);
}
