namespace TotalWarModTool.App;

/// <summary>One question at a time, and only when the app is ready for it. UI thread.</summary>
internal sealed class RecoveryGate
{
    private readonly Func<bool> _ready;
    private readonly Func<Task> _pause;
    private bool _asking;

    /// <param name="ready">True when the app itself has nothing in the way of a question or a restore.</param>
    /// <param name="pause">What a wait does before it looks again.</param>
    public RecoveryGate(Func<bool> ready, Func<Task> pause)
    {
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(pause);
        _ready = ready;
        _pause = pause;
    }

    public bool IsClosed { get; private set; }

    /// <summary>The app is ready, no question is open and the gate is not closed.</summary>
    public bool IsReady => !IsClosed && !_asking && _ready();

    /// <summary>
    /// Waits until <see cref="IsReady"/>, and <paramref name="also"/> when it is given; false: closed. Either can be false again when the caller
    /// goes on.
    /// </summary>
    public async Task<bool> WaitAsync(Func<bool>? also = null)
    {
        while (!IsClosed && !(IsReady && also?.Invoke() != false))
        {
            await _pause();
        }

        return !IsClosed;
    }

    /// <summary>
    /// Waits, then checks <see cref="IsReady"/> and <paramref name="stillWanted"/>, and asks, in one synchronous stretch. Null: closed, or not
    /// wanted any more. The dialog pumps messages: the caller looks again at everything it knew before.
    /// </summary>
    public async Task<T?> AskAsync<T>(Func<bool> stillWanted, Func<T> question)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(stillWanted);
        ArgumentNullException.ThrowIfNull(question);
        while (await WaitAsync())
        {
            if (!IsReady)
            {
                continue;                       // somebody else was faster
            }

            if (!stillWanted())
            {
                return null;
            }

            _asking = true;
            try
            {
                return question();
            }
            finally
            {
                _asking = false;
            }
        }

        return null;
    }

    /// <summary>Ends every wait; nothing is asked any more.</summary>
    public void Close() => IsClosed = true;
}
