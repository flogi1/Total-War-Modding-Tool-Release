namespace TotalWarModTool.Release;

/// <summary>How far the run in the window has come.</summary>
public enum ReleasePhase
{
    Editing,
    Built,
    Signed,
    PushIncomplete,
    PageMissing,
    Finished,
}

/// <summary>Which inputs and buttons are usable. The window reads nothing else.</summary>
public sealed record ReleaseState(ReleasePhase Phase, bool Busy, bool LocalFeed, bool InputsValid)
{
    /// <summary>Version, changelog and test feed can be changed.</summary>
    public bool CanEdit => Phase == ReleasePhase.Editing && !Busy;

    /// <summary>"Bauen und testen".</summary>
    public bool CanBuild => CanEdit && InputsValid;

    /// <summary>Password and "Signieren und prüfen".</summary>
    public bool CanSign => Phase == ReleasePhase.Built && !Busy;

    /// <summary>"Veröffentlichen"; never for a test feed.</summary>
    public bool CanPublish => Phase == ReleasePhase.Signed && !Busy && !LocalFeed;

    /// <summary>Stops what runs, or discards a built run.</summary>
    public bool CanCancel => Busy || Phase is ReleasePhase.Built or ReleasePhase.Signed;

    /// <summary>"Release-Seite nachholen".</summary>
    public bool CanRetryPage => Phase == ReleasePhase.PageMissing && !Busy;

    /// <summary>The phase after publishing ended with this result.</summary>
    public static ReleasePhase After(PublishResult result) => result switch
    {
        PublishResult.Published => ReleasePhase.Finished,
        PublishResult.NotReady => ReleasePhase.Signed,
        PublishResult.StartOver => ReleasePhase.Editing,
        PublishResult.PushIncomplete => ReleasePhase.PushIncomplete,
        PublishResult.PageMissing => ReleasePhase.PageMissing,
        _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
    };
}
