namespace TotalWarModTool.Updates.Tests;

/// <summary>Collects what the update mode shows and answers its question, by default with "yes".</summary>
internal sealed class FakeRunnerUi : IUpdateRunnerUi
{
    /// <summary>Repetitions of the same phase count once.</summary>
    public List<UpdateRunnerPhase> Phases { get; } = [];

    /// <summary>The number of windows in each question.</summary>
    public List<int> Questions { get; } = [];

    public Func<bool> Answer { get; set; } = () => true;

    /// <summary>Called in every callback.</summary>
    public Action? OnCallback { get; set; }

    public void Status(UpdateRunnerPhase phase, int waitingFor)
    {
        if (Phases.Count == 0 || Phases[^1] != phase)
        {
            Phases.Add(phase);
        }

        OnCallback?.Invoke();
    }

    public Task<bool> KeepWaitingAsync(int count)
    {
        Questions.Add(count);
        OnCallback?.Invoke();
        return Task.FromResult(Answer());
    }
}
