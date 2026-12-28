namespace TotalWarModTool.Release;

/// <summary>Everything in the release tool that belongs to this product and not to the mechanism.</summary>
public static class ReleaseProduct
{
    /// <summary>The solution file that marks the root of the repository.</summary>
    public const string SolutionName = "TotalWarModTool.slnx";

    /// <summary>File in the root that holds the version.</summary>
    public const string VersionFile = "Directory.Build.props";

    /// <summary>Folder of the app project, relative to the root.</summary>
    public const string AppProjectFolder = "src/TotalWarModTool.App";

    /// <summary>The branch a release is made from.</summary>
    public const string MainBranch = "main";

    /// <summary>Name of the git remote of the public repository.</summary>
    public const string PublicRemote = "public";

    /// <summary>
    /// What <c>remote.public.push</c> has to hold: without it a short <c>git push public</c> sends the private main branch.
    /// </summary>
    public const string PublicPushRefspec = $"refs/heads/{PublicRemote}:refs/heads/{MainBranch}";

    /// <summary>Author and committer name of the public commits.</summary>
    public const string PublicName = "Florian";

    /// <summary>Author and committer address of the public commits.</summary>
    public const string PublicEmail = "152910095+flogi1@users.noreply.github.com";

    /// <summary>The password protected release key, outside of the repository.</summary>
    public static string KeyFile { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TotalWarModTool-Release", "release-key.p8");
}
