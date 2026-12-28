namespace TotalWarModTool.App;

/// <summary>The answer to the question what to do about a new version.</summary>
internal enum UpdateOffer { Install, ReleasePage, Later }

/// <summary>Everything the self-update asks or tells the user. The fake in the tests records the calls.</summary>
internal interface IUpdateDialogs
{
    void ShowMessage(string message);

    /// <summary>"Update now", "Release page", "Later" (default and Esc).</summary>
    UpdateOffer AskAvailable(string message);

    /// <summary>"Release page" or "Close" (default and Esc). True: open the page.</summary>
    bool OfferReleasePage(string message);

    /// <summary>"Restart now" or "Cancel" (default and Esc).</summary>
    bool AskRestart(string message);
}
