namespace TotalWarModTool.App.Tests;

/// <summary>Stand-in for the recovery dialogs: records every call and returns the prepared answers.</summary>
internal sealed class FakeRecoveryDialogs : IRecoveryDialogs
{
    /// <summary>The answers of <see cref="Ask"/> and <see cref="AskProject"/>, one per call; an empty queue gives <see cref="RecoveryAnswer.Later"/>.</summary>
    public Queue<RecoveryAnswer> Answers { get; } = new();

    /// <summary>The answer of every <see cref="AskDropUnusable"/> call. False (keep them) by default.</summary>
    public bool DropUnusableAnswer { get; set; }

    /// <summary>Runs inside a question before the answer is returned: lets a test change the world while the dialog is open.</summary>
    public Action? WhileAsking { get; set; }

    public List<(RecoveryQuestion Question, string File, DateTimeOffset SavedAt)> Asks { get; } = [];

    public List<(string Object, DateTimeOffset SavedAt, string SavedProject, string? ActiveProject)> ProjectAsks { get; } = [];

    public List<IReadOnlyList<string>> UnusableAsks { get; } = [];

    public List<IReadOnlyList<string>> BrokenShown { get; } = [];

    public RecoveryAnswer Ask(RecoveryQuestion question, string file, DateTimeOffset savedAt)
    {
        Asks.Add((question, file, savedAt));
        return Answer();
    }

    public RecoveryAnswer AskProject(string objectName, DateTimeOffset savedAt, string savedProject, string? activeProject)
    {
        ProjectAsks.Add((objectName, savedAt, savedProject, activeProject));
        return Answer();
    }

    private RecoveryAnswer Answer()
    {
        WhileAsking?.Invoke();
        return Answers.TryDequeue(out var answer) ? answer : RecoveryAnswer.Later;
    }

    public bool AskDropUnusable(IReadOnlyList<string> lines)
    {
        UnusableAsks.Add(lines);
        WhileAsking?.Invoke();
        return DropUnusableAnswer;
    }

    public void ShowBroken(IReadOnlyList<string> lines) => BrokenShown.Add(lines);
}
