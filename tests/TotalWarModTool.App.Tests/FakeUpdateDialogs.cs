namespace TotalWarModTool.App.Tests;

/// <summary>Stand-in for the update dialogs: records every question and returns the prepared answers.</summary>
internal sealed class FakeUpdateDialogs : IUpdateDialogs
{
    public List<string> Messages { get; } = [];

    public List<string> AvailableAsks { get; } = [];

    public List<string> PageOffers { get; } = [];

    public List<string> RestartAsks { get; } = [];

    public UpdateOffer AvailableAnswer { get; set; } = UpdateOffer.Later;

    public bool PageAnswer { get; set; }

    public bool RestartAnswer { get; set; }

    /// <summary>Thrown by <see cref="AskRestart"/>: a window that cannot be shown.</summary>
    public Exception? RestartFailure { get; set; }

    /// <summary>Everything that was said or asked.</summary>
    public int Count => Messages.Count + AvailableAsks.Count + PageOffers.Count + RestartAsks.Count;

    public void ShowMessage(string message) => Messages.Add(message);

    public UpdateOffer AskAvailable(string message)
    {
        AvailableAsks.Add(message);
        return AvailableAnswer;
    }

    public bool OfferReleasePage(string message)
    {
        PageOffers.Add(message);
        return PageAnswer;
    }

    public bool AskRestart(string message)
    {
        RestartAsks.Add(message);
        return RestartFailure is { } failure ? throw failure : RestartAnswer;
    }
}
