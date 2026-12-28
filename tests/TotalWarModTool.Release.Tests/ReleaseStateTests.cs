namespace TotalWarModTool.Release.Tests;

public sealed class ReleaseStateTests
{
    [Theory]
    //          phase                       busy   edit   build  sign   publish cancel retry
    [InlineData(ReleasePhase.Editing,        false, true,  true,  false, false,  false, false)]
    [InlineData(ReleasePhase.Editing,        true,  false, false, false, false,  true,  false)]
    [InlineData(ReleasePhase.Built,          false, false, false, true,  false,  true,  false)]
    [InlineData(ReleasePhase.Built,          true,  false, false, false, false,  true,  false)]
    [InlineData(ReleasePhase.Signed,         false, false, false, false, true,   true,  false)]
    [InlineData(ReleasePhase.Signed,         true,  false, false, false, false,  true,  false)]
    [InlineData(ReleasePhase.PushIncomplete, false, false, false, false, false,  false, false)]
    [InlineData(ReleasePhase.PushIncomplete, true,  false, false, false, false,  true,  false)]
    [InlineData(ReleasePhase.PageMissing,    false, false, false, false, false,  false, true)]
    [InlineData(ReleasePhase.PageMissing,    true,  false, false, false, false,  true,  false)]
    [InlineData(ReleasePhase.Finished,       false, false, false, false, false,  false, false)]
    [InlineData(ReleasePhase.Finished,       true,  false, false, false, false,  true,  false)]
    public void Buttons_follow_phase_and_busy(
        ReleasePhase phase, bool busy, bool edit, bool build, bool sign, bool publish, bool cancel, bool retry)
    {
        var state = new ReleaseState(phase, busy, LocalFeed: false, InputsValid: true);

        Assert.Equal(edit, state.CanEdit);
        Assert.Equal(build, state.CanBuild);
        Assert.Equal(sign, state.CanSign);
        Assert.Equal(publish, state.CanPublish);
        Assert.Equal(cancel, state.CanCancel);
        Assert.Equal(retry, state.CanRetryPage);
    }

    [Fact]
    public void Invalid_inputs_lock_building_only()
    {
        var state = new ReleaseState(ReleasePhase.Editing, Busy: false, LocalFeed: false, InputsValid: false);

        Assert.True(state.CanEdit);
        Assert.False(state.CanBuild);
    }

    [Fact]
    public void A_local_feed_is_never_published()
    {
        foreach (var phase in Enum.GetValues<ReleasePhase>())
        {
            foreach (var busy in new[] { false, true })
            {
                Assert.False(new ReleaseState(phase, busy, LocalFeed: true, InputsValid: true).CanPublish);
            }
        }
    }

    [Theory]
    [InlineData(PublishResult.Published, ReleasePhase.Finished)]
    [InlineData(PublishResult.NotReady, ReleasePhase.Signed)]
    [InlineData(PublishResult.StartOver, ReleasePhase.Editing)]
    [InlineData(PublishResult.PushIncomplete, ReleasePhase.PushIncomplete)]
    [InlineData(PublishResult.PageMissing, ReleasePhase.PageMissing)]
    public void After_a_publish_result(PublishResult result, ReleasePhase phase) => Assert.Equal(phase, ReleaseState.After(result));
}
