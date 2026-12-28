namespace TotalWarModTool.Updates.Tests;

/// <summary>Stands in for the pauses of the update mode: counts them and returns at once, so that no test waits real seconds.</summary>
internal sealed class FakeDelay
{
    /// <summary>More than any run needs. A runner that never stops waiting fails the test instead of hanging it.</summary>
    private const int Limit = 1000;

    public int Calls { get; private set; }

    /// <summary>Called in every pause with its number, starting at 1: what happens on the computer meanwhile.</summary>
    public Action<int>? During { get; set; }

    public Task Wait(TimeSpan time, CancellationToken cancellation)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), time);
        Assert.True(++Calls <= Limit, "The runner does not stop waiting.");
        During?.Invoke(Calls);
        return cancellation.IsCancellationRequested ? Task.FromCanceled(cancellation) : Task.CompletedTask;
    }
}
