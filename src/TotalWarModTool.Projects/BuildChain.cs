namespace TotalWarModTool.Projects;

/// <summary>The steps of the build chain, in the order the user goes through them.</summary>
public enum ChainStep { Apply, Save, Build, Install }

/// <summary>Open: the step still has to be done. Done: nothing to do. Stale: it was done but a later change made it outdated. Unknown: the disk could not tell.</summary>
public enum ChainStatus { Open, Done, Stale, Unknown }

public enum ChainReason
{
    None,
    UnappliedTabs,
    UnsavedTabs,
    NoBuiltPack,
    SourceNewer,
    PackFolderUnreadable,
    BuildFolderUnreadable,
    TimedOut,
    NotInstalled,
    DataFileMissing,
    DataFileChanged,
    InstalledFromUnknown,
    NoBuiltPackToCompare,
    BuildChanged,
}

/// <summary>An open editor tab as far as the chain cares: which project it belongs to and whether it has text not yet applied to the table or not yet saved to disk.</summary>
public sealed record ChainTab(Guid ProjectId, string Title, bool HasUnappliedText, bool IsUnsaved);

/// <summary>Everything <see cref="BuildChain.Compute"/> looks at. <paramref name="Installed"/> and <paramref name="InstalledFrom"/> are the records of the project list.</summary>
public sealed record BuildChainInput(
    Guid ProjectId, IReadOnlyList<ChainTab> Tabs, string PackName, InstalledPack? Installed, InstalledPack? InstalledFrom, ChainFiles Files);

/// <summary>
/// One step of the chain. <paramref name="Tabs"/> are the titles of all tabs that make the step Open (empty when none apply),
/// <paramref name="File"/> the file behind SourceNewer or BuildChanged, <paramref name="Detail"/> the technical text of an unreadable
/// or timed out folder. Both are null where they do not apply.
/// </summary>
public sealed record ChainStepState(ChainStep Step, ChainStatus Status, ChainReason Reason, IReadOnlyList<string> Tabs, string? File, string? Detail);

/// <summary>The four steps in chain order.</summary>
public sealed record BuildChainState(IReadOnlyList<ChainStepState> Steps)
{
    public ChainStepState this[ChainStep step] => Steps.First(s => s.Step == step);

    /// <summary>The first step that is not Done, null when all are.</summary>
    public ChainStep? NextOpen => Steps.Where(s => s.Status != ChainStatus.Done).Select(s => (ChainStep?)s.Step).FirstOrDefault();

    public bool AllDone => Steps.All(s => s.Status == ChainStatus.Done);
}

/// <summary>The build chain (apply, save, build, install) of one project, computed from its tabs, its list record and what <see cref="ChainFiles.Read"/> found. Pure.</summary>
public static class BuildChain
{
    public static BuildChainState Compute(BuildChainInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new BuildChainState([Apply(input), Save(input), Build(input.Files), Install(input)]);
    }

    private static ChainStepState Apply(BuildChainInput input)
    {
        var tabs = input.Tabs.Where(t => t.ProjectId == input.ProjectId && t.HasUnappliedText).Select(t => t.Title).ToList();
        return tabs.Count > 0
            ? new ChainStepState(ChainStep.Apply, ChainStatus.Open, ChainReason.UnappliedTabs, tabs, null, null)
            : Done(ChainStep.Apply);
    }

    private static ChainStepState Save(BuildChainInput input)
    {
        var tabs = input.Tabs.Where(t => t.ProjectId == input.ProjectId && t.IsUnsaved).Select(t => t.Title).ToList();
        return tabs.Count > 0
            ? new ChainStepState(ChainStep.Save, ChainStatus.Open, ChainReason.UnsavedTabs, tabs, null, null)
            : Done(ChainStep.Save);
    }

    private static ChainStepState Build(ChainFiles files)
    {
        if (files.PackFolder.Status == FolderReadStatus.TimedOut || files.BuildFolder.Status == FolderReadStatus.TimedOut)
        {
            var detail = files.PackFolder.Status == FolderReadStatus.TimedOut ? files.PackFolder.Detail : files.BuildFolder.Detail;
            return Make(ChainStep.Build, ChainStatus.Unknown, ChainReason.TimedOut, detail: detail);
        }

        if (files.PackFolder.Status == FolderReadStatus.Unreadable)
        {
            return Make(ChainStep.Build, ChainStatus.Unknown, ChainReason.PackFolderUnreadable, detail: files.PackFolder.Detail);
        }

        if (files.BuildFolder.Status == FolderReadStatus.Unreadable)
        {
            return Make(ChainStep.Build, ChainStatus.Unknown, ChainReason.BuildFolderUnreadable, detail: files.BuildFolder.Detail);
        }

        if (files.BuiltPack is null)
        {
            return Make(ChainStep.Build, ChainStatus.Open, ChainReason.NoBuiltPack);
        }

        return files.NewerSource is { } newer
            ? Make(ChainStep.Build, ChainStatus.Stale, ChainReason.SourceNewer, file: newer.RelativeFile)
            : Done(ChainStep.Build);
    }

    private static ChainStepState Install(BuildChainInput input)
    {
        var files = input.Files;
        if (input.Installed is null)
        {
            return Make(ChainStep.Install, ChainStatus.Open, ChainReason.NotInstalled);
        }

        // A read that was stopped did not look at the data folder either: "missing" would be false.
        if (files.PackFolder.Status == FolderReadStatus.TimedOut || files.BuildFolder.Status == FolderReadStatus.TimedOut)
        {
            var detail = files.BuildFolder.Status == FolderReadStatus.TimedOut ? files.BuildFolder.Detail : files.PackFolder.Detail;
            return Make(ChainStep.Install, ChainStatus.Unknown, ChainReason.TimedOut, detail: detail);
        }

        if (files.DataFile is null)
        {
            return Make(ChainStep.Install, ChainStatus.Unknown, ChainReason.DataFileMissing);
        }

        if (!SameFingerprint(files.DataFile, input.Installed))
        {
            return Make(ChainStep.Install, ChainStatus.Unknown, ChainReason.DataFileChanged);
        }

        if (input.InstalledFrom is null)
        {
            return Make(ChainStep.Install, ChainStatus.Unknown, ChainReason.InstalledFromUnknown);
        }

        // A timed out build folder was handled above, so only an unreadable one is left.
        if (files.BuildFolder.Status != FolderReadStatus.Ok)
        {
            return Make(ChainStep.Install, ChainStatus.Unknown, ChainReason.BuildFolderUnreadable, detail: files.BuildFolder.Detail);
        }

        if (files.BuiltPack is null)
        {
            return Make(ChainStep.Install, ChainStatus.Unknown, ChainReason.NoBuiltPackToCompare);
        }

        // The name is part of the fingerprint: a renamed pack is a different build than the installed one.
        return SameFingerprint(files.BuiltPack, input.InstalledFrom)
            ? Done(ChainStep.Install)
            : Make(ChainStep.Install, ChainStatus.Stale, ChainReason.BuildChanged, file: input.PackName);
    }

    // The name ignores case (Windows file names), length and write time must match exactly.
    private static bool SameFingerprint(InstalledPack a, InstalledPack b) =>
        string.Equals(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase)
        && a.Length == b.Length
        && a.LastWriteTimeUtc == b.LastWriteTimeUtc;

    private static ChainStepState Done(ChainStep step) => Make(step, ChainStatus.Done, ChainReason.None);

    private static ChainStepState Make(ChainStep step, ChainStatus status, ChainReason reason, string? file = null, string? detail = null) =>
        new(step, status, reason, [], file, detail);
}
