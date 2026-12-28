namespace TotalWarModTool.Release.Tests;

public sealed class ReleaseExitTests
{
    [Theory]
    [InlineData(ReleasePhase.Editing, true)]
    [InlineData(ReleasePhase.Built, false)]
    [InlineData(ReleasePhase.Signed, false)]
    [InlineData(ReleasePhase.PushIncomplete, false)]
    [InlineData(ReleasePhase.PageMissing, false)]
    [InlineData(ReleasePhase.Finished, true)]
    public void The_session_may_end_only_when_no_run_is_open_or_unfinished(ReleasePhase phase, bool idle)
    {
        Assert.Equal(idle, ReleaseExit.MaySessionEnd(phase, busy: false));
        Assert.False(ReleaseExit.MaySessionEnd(phase, busy: true));
    }

    [Theory]
    [InlineData(ReleasePhase.Editing, true)]
    [InlineData(ReleasePhase.Built, true)]
    [InlineData(ReleasePhase.Signed, true)]
    [InlineData(ReleasePhase.PushIncomplete, false)]
    [InlineData(ReleasePhase.PageMissing, false)]
    [InlineData(ReleasePhase.Finished, false)]
    public void At_the_exit_a_run_is_cancelled_only_before_the_commit(ReleasePhase phase, bool beforeCommit)
    {
        var cancel = new ExitPlan(Cancel: true, ReleaseExit.CancelledWait);
        var wait = new ExitPlan(Cancel: false, Timeout.InfiniteTimeSpan);

        Assert.Equal(beforeCommit ? cancel : wait, ReleaseExit.At(phase, committing: false));
        Assert.Equal(wait, ReleaseExit.At(phase, committing: true));
    }

    [Fact]
    public void The_wait_for_a_cancelled_run_has_a_limit() => Assert.InRange(ReleaseExit.CancelledWait, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1));
}
