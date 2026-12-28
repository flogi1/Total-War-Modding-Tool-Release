using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>The new public commit, or the reason why there is none; then nothing may be pushed.</summary>
public sealed record PublicCommitResult(string? Commit, string? Error);

/// <summary>The parent for the next public commit, or the reason why there must be none. Both null: first release into an empty repository.</summary>
public sealed record PublicParent(string? Commit, string? Error);

/// <summary>
/// The commit that goes to the public repository: built in an index of its own, so that working tree, index and branches stay as they are,
/// and checked before anybody can push it. The tree is exported and searched by <see cref="PackageScan"/> (content as UTF-8 and UTF-16, link
/// targets, path names, PDB document names). The commits of <c>public</c> that the public repository does not have yet go out with the new one
/// and are checked too. What it has is handed in by the caller: a tracking ref may be stale. A git call that fails is always an error, never a
/// passed check.
/// </summary>
public static class PublicCommit
{
    /// <summary>The checks alone, for HEAD: null when it may be published, else the reason.</summary>
    public static async Task<string?> CheckHeadAsync(
        ICommandRunner runner,
        string root,
        PrivateMarks marks,
        Action<string> log,
        CancellationToken cancellation)
    {
        var git = new Git(runner, root, log, cancellation);
        return (await BuildTreeAsync(git, [], marks).ConfigureAwait(false)).Error;
    }

    /// <summary>
    /// Which commit the next public one goes on: the branch <c>public</c>, else <paramref name="published"/>. Checks that nothing private and
    /// nothing unchecked would be pushed along.
    /// </summary>
    /// <param name="runner">Starts git.</param>
    /// <param name="root">The private repository.</param>
    /// <param name="published">The commit the public repository has on main right now, already fetched; null when it is empty.</param>
    /// <param name="marks">What must not be public.</param>
    /// <param name="log">The protocol.</param>
    /// <param name="cancellation">Cancels the check.</param>
    public static async Task<PublicParent> CheckParentAsync(
        ICommandRunner runner,
        string root,
        string? published,
        PrivateMarks marks,
        Action<string> log,
        CancellationToken cancellation)
    {
        var git = new Git(runner, root, log, cancellation);
        string? remote = null;
        if (published is not null)
        {
            var found = await git.RunAsync(["rev-parse", "--verify", "--quiet", $"{published}^{{commit}}"]).ConfigureAwait(false);
            if (found.ExitCode != 0 || found.Output.Count == 0)
            {
                return Stop(Unchecked($"Der Stand von GitHub ({published}) ist nicht im Repository (git rev-parse)."));
            }

            remote = found.Output[0].Trim();
        }

        // Full ref name: the branch and the remote are both called "public". Resolved once, so that every step judges the same commit.
        var branch = $"refs/heads/{ReleaseProduct.PublicRemote}";
        var resolved = await git.RunAsync(["rev-parse", "--verify", "--quiet", branch]).ConfigureAwait(false);
        var local = resolved.ExitCode == 0 && resolved.Output.Count > 0 ? resolved.Output[0].Trim() : null;
        if (local is null && resolved.ExitCode != 1)
        {
            return Stop(Unchecked($"git rev-parse {branch} ist fehlgeschlagen."));
        }

        // Exit code 1 means no common ancestor: only then a push cannot take private history along.
        if (remote is not null)
        {
            var common = await git.RunAsync(["merge-base", "HEAD", remote]).ConfigureAwait(false);
            if (common.ExitCode != 1)
            {
                return Stop(common.ExitCode == 0
                    ? "Der Stand von GitHub (main) teilt Geschichte mit dem privaten Repo: Möglicherweise liegt schon private Geschichte auf GitHub, "
                        + "oder das Remote public zeigt auf das falsche Repository. Sieh dir das an, bevor du irgendetwas anderes tust."
                    : Unchecked("git merge-base mit dem Stand von GitHub ist fehlgeschlagen."));
            }
        }

        if (local is null)
        {
            return new PublicParent(remote, null);
        }

        var shared = await git.RunAsync(["merge-base", "HEAD", local]).ConfigureAwait(false);
        if (shared.ExitCode != 1)
        {
            return Stop(shared.ExitCode == 0
                ? Foreign($"{branch} teilt Geschichte mit dem privaten Repo.")
                : Unchecked($"git merge-base mit {branch} ist fehlgeschlagen."));
        }

        if (remote is not null)
        {
            var contained = await git.RunAsync(["merge-base", "--is-ancestor", remote, local]).ConfigureAwait(false);
            if (contained.ExitCode != 0)
            {
                return Stop(contained.ExitCode == 1
                    ? "GitHub main hat Commits, die der lokale Branch public nicht enthält. "
                        + $"Zuerst die Änderung ins private Repo übernehmen (git show {remote}), sonst macht das nächste Release sie rückgängig. "
                        + $"Erst dann: git branch -f public {remote}. "
                        + $"Lokale Commits, die GitHub nicht hat, fallen dabei weg: git log {remote}..public"
                    : Unchecked("git merge-base --is-ancestor ist fehlgeschlagen."));
            }
        }

        var problem = await CheckUnpublishedAsync(git, local, remote, marks).ConfigureAwait(false);
        return problem is null ? new PublicParent(local, null) : Stop(problem);

        static PublicParent Stop(string error) => new(null, error);
    }

    /// <summary>A loose commit object: HEAD plus the two files as they are on disk, minus the private entries. No branch points to it.</summary>
    public static async Task<PublicCommitResult> CreateAsync(
        ICommandRunner runner,
        string root,
        AppVersion version,
        IReadOnlyList<string> changedFiles,
        string? published,
        PrivateMarks marks,
        Action<string> log,
        CancellationToken cancellation)
    {
        var git = new Git(runner, root, log, cancellation);
        var (tree, error) = await BuildTreeAsync(git, changedFiles, marks).ConfigureAwait(false);
        if (error is not null)
        {
            return new PublicCommitResult(null, error);
        }

        var parent = await CheckParentAsync(runner, root, published, marks, log, cancellation).ConfigureAwait(false);
        if (parent.Error is not null)
        {
            return new PublicCommitResult(null, parent.Error);
        }

        var identity = new Dictionary<string, string?>
        {
            ["GIT_AUTHOR_NAME"] = ReleaseProduct.PublicName,
            ["GIT_AUTHOR_EMAIL"] = ReleaseProduct.PublicEmail,
            ["GIT_COMMITTER_NAME"] = ReleaseProduct.PublicName,
            ["GIT_COMMITTER_EMAIL"] = ReleaseProduct.PublicEmail,
        };
        List<string> arguments = ["commit-tree", tree!];
        if (parent.Commit is not null)
        {
            arguments.AddRange(["-p", parent.Commit]);
        }

        arguments.AddRange(["-m", $"Release v{version}"]);
        var commit = await git.RunAsync(arguments, identity).ConfigureAwait(false);
        if (commit.ExitCode != 0 || commit.Output.Count == 0)
        {
            return new PublicCommitResult(null, "git commit-tree ist fehlgeschlagen.");
        }

        var hash = commit.Output[0].Trim();
        return await HasPublicIdentityAsync(git, hash).ConfigureAwait(false) == true
            ? new PublicCommitResult(hash, null)
            : new PublicCommitResult(null, "Der öffentliche Commit hat nicht die öffentliche Identität als Autor und Committer.");
    }

    // Null when git could not be asked.
    private static async Task<bool?> HasPublicIdentityAsync(Git git, string commit)
    {
        var expected = $"{ReleaseProduct.PublicName} <{ReleaseProduct.PublicEmail}>";
        var people = await git.QuietAsync(["log", "-1", "--no-show-signature", "--format=%an <%ae>|%cn <%ce>", commit]).ConfigureAwait(false);
        return people.ExitCode != 0 ? null : people.Output.Count == 1 && people.Output[0].Trim() == $"{expected}|{expected}";
    }

    // Everything on the branch that the public repository does not have yet is pushed together with the new commit.
    private static async Task<string?> CheckUnpublishedAsync(Git git, string tip, string? published, PrivateMarks marks)
    {
        string[] range = published is null ? [tip] : [tip, "--not", published];
        var commits = await git.RunAsync(["rev-list", .. range]).ConfigureAwait(false);
        if (commits.ExitCode != 0)
        {
            return Unchecked("git rev-list ist fehlgeschlagen.");
        }

        // Who made the commits comes first, for all of them: the trees offer to drop the whole range, which must not cover a commit that
        // nobody has looked at.
        var releases = new List<(string Commit, AppVersion Version)>();
        foreach (var commit in commits.Output.Select(line => line.Trim()))
        {
            var identity = await HasPublicIdentityAsync(git, commit).ConfigureAwait(false);
            var message = await git.QuietAsync(["log", "-1", "--no-show-signature", "--format=%B", commit]).ConfigureAwait(false);
            if (identity is null || message.ExitCode != 0)
            {
                return Unchecked($"git log für den Commit {commit} ist fehlgeschlagen.");
            }

            if (identity == false)
            {
                return Foreign($"Der Commit {commit} hat nicht die öffentliche Identität.");
            }

            if (ReleaseVersionOf(message.Output) is not { } version)
            {
                return Foreign($"Der Commit {commit} ist kein Release-Commit.");
            }

            releases.Add((commit, version));
        }

        foreach (var (commit, _) in releases)
        {
            var index = TempPath("index");
            var withIndex = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index };
            try
            {
                if ((await git.RunAsync(["read-tree", commit], withIndex).ConfigureAwait(false)).ExitCode != 0)
                {
                    return Unchecked($"git read-tree für den Commit {commit} ist fehlgeschlagen.");
                }

                if (await CheckTreeAsync(git, commit, withIndex, marks).ConfigureAwait(false) is { } finding)
                {
                    if (finding.Technical)
                    {
                        return Unchecked($"Commit {commit}: {finding.Text}");
                    }

                    var drop = published is null ? "git branch -D public" : $"git branch -f public {published}";
                    var tags = string.Join(' ', releases.Select(release => $"v{release.Version}").Distinct());
                    return $"Der noch nicht veröffentlichte Release-Commit {commit} besteht die heutigen Prüfungen nicht: {finding.Text} "
                        + $"Pushe den Branch public nicht. Mit \"{drop}\" verwirfst du alle noch nicht veröffentlichten Commits von public; "
                        + $"lösche dann ihre Tags mit \"git tag -d {tags}\".";
                }
            }
            finally
            {
                DeleteIndex(index);
            }
        }

        return null;
    }

    // Exactly "Release v<x.y.z>": the version parser alone would accept suffixes.
    private static AppVersion? ReleaseVersionOf(IReadOnlyList<string> message) =>
        message.Count > 0
        && message.Skip(1).All(line => line.Length == 0)
        && message[0].StartsWith("Release v", StringComparison.Ordinal)
        && AppVersion.TryParse(message[0]["Release v".Length..], out var version)
        && message[0] == $"Release v{version}"
            ? version
            : null;

    private static string Unchecked(string step) => $"Der Branch public ließ sich nicht prüfen: {step}";

    private static string Foreign(string reason) =>
        $"Der Branch public enthält etwas, das nicht von diesem Tool stammt: {reason} Sieh ihn dir an (git log public) und pushe ihn nicht.";

    // The tree of HEAD is judged here for the preflight check and for the release. The commits already on public: CheckParentAsync.
    private static async Task<(string? Tree, string? Error)> BuildTreeAsync(Git git, IReadOnlyList<string> changedFiles, PrivateMarks marks)
    {
        var index = TempPath("index");
        var withIndex = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index };
        try
        {
            if ((await git.RunAsync(["read-tree", "HEAD"], withIndex).ConfigureAwait(false)).ExitCode != 0)
            {
                return (null, "git read-tree ist fehlgeschlagen.");
            }

            if (changedFiles.Count > 0 && (await git.RunAsync(["add", "--", .. changedFiles], withIndex).ConfigureAwait(false)).ExitCode != 0)
            {
                return (null, "git add ist fehlgeschlagen.");
            }

            string[] remove = ["rm", "-r", "--cached", "--quiet", "--ignore-unmatch", "--", .. RootEntries.Private];
            if ((await git.RunAsync(remove, withIndex).ConfigureAwait(false)).ExitCode != 0)
            {
                return (null, "Die privaten Einträge ließen sich nicht ausschließen.");
            }

            var written = await git.RunAsync(["write-tree"], withIndex).ConfigureAwait(false);
            if (written.ExitCode != 0 || written.Output.Count == 0)
            {
                return (null, "git write-tree ist fehlgeschlagen.");
            }

            var tree = written.Output[0].Trim();
            var finding = await CheckTreeAsync(git, tree, withIndex, marks).ConfigureAwait(false);
            return finding is { } found ? (null, found.Text) : (tree, null);
        }
        finally
        {
            DeleteIndex(index);
        }
    }

    // The index in the environment has to hold exactly the given tree.
    private static async Task<Finding?> CheckTreeAsync(Git git, string tree, IReadOnlyDictionary<string, string?> withIndex, PrivateMarks marks)
    {
        // -z everywhere names are listed: without it git quotes umlauts and a comparison misses them.
        var listed = await git.RunAsync(["ls-tree", "-z", "--name-only", tree]).ConfigureAwait(false);
        var entries = Names(listed);
        if (listed.ExitCode != 0 || entries.Count == 0)
        {
            return new Finding("git ls-tree ist fehlgeschlagen.", Technical: true);
        }

        var leaked = entries.Where(entry => RootEntries.Private.Contains(entry, StringComparer.OrdinalIgnoreCase)).ToList();
        if (leaked.Count > 0)
        {
            return new Finding($"Der öffentliche Stand enthält private Einträge: {string.Join(", ", leaked)}", Technical: false);
        }

        var unknown = RootEntries.Unknown(entries);
        if (unknown.Count > 0)
        {
            return new Finding(
                $"Unbekannte Einträge im Hauptordner: {string.Join(", ", unknown)} – öffentlich oder privat? "
                    + "In tools/TotalWarModTool.Release.Core/RootEntries.cs eintragen." + ReleaseChecks.CommitAndRebuild,
                Technical: false);
        }

        return await SearchAsync(git, tree, withIndex, marks).ConfigureAwait(false);
    }

    // Searches the files themselves: git grep calls an unreadable object "no hit", skips links and does not see UTF-16.
    private static async Task<Finding?> SearchAsync(Git git, string tree, IReadOnlyDictionary<string, string?> withIndex, PrivateMarks marks)
    {
        var folder = TempPath("tree");
        try
        {
            Directory.CreateDirectory(folder);
            // Without symlinks a link becomes a file that holds its target.
            var export = await git.RunAsync(
                ["-c", "core.symlinks=false", "-c", "core.longpaths=true", "checkout-index", "-a", $"--prefix={folder.Replace('\\', '/')}/"],
                withIndex).ConfigureAwait(false);
            if (export.ExitCode != 0)
            {
                return new Finding($"Die Suche nach privaten Angaben ist fehlgeschlagen (git checkout-index, Exitcode {export.ExitCode}).", Technical: true);
            }

            var listed = await git.QuietAsync(["ls-tree", "-r", "-z", "--name-only", tree]).ConfigureAwait(false);
            var expected = Names(listed).Count;
            var exported = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count();
            if (listed.ExitCode != 0 || exported != expected)
            {
                return new Finding($"Die Suche nach privaten Angaben ist fehlgeschlagen: {exported} von {expected} Dateien exportiert.", Technical: true);
            }

            var hits = PackageScan.Find(folder, marks.Source, git.Cancellation);
            return hits.Count == 0
                ? null
                : new Finding($"Der öffentliche Stand enthält private Angaben. {string.Join("; ", hits)}", Technical: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // InvalidDataException is a file that cannot be searched, the others are the export itself.
            return new Finding($"Die Suche nach privaten Angaben ist fehlgeschlagen: {exception.Message}", Technical: exception is not InvalidDataException);
        }
        finally
        {
            await DeleteFolderAsync(folder, git.Log).ConfigureAwait(false);
        }
    }

    private static string TempPath(string kind) => Path.Combine(Path.GetTempPath(), $"twmt-public-{kind}-{Guid.NewGuid():N}");

    private static void DeleteIndex(string index)
    {
        // A cancelled git may leave its lock file behind.
        foreach (var file in new[] { index, index + ".lock" })
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A temp file that stays is harmless and must not replace the result.
            }
        }
    }

    // A virus scanner may hold a fresh file for a moment. A folder that stays does not change the result of the check, but the user
    // should know about it.
    private static async Task DeleteFolderAsync(string folder, Action<string> log)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }

                    Directory.Delete(folder, recursive: true);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == 4)
                {
                    log($"Der temporäre Ordner wurde nicht gelöscht, bitte von Hand löschen: {folder}");
                    return;
                }
            }

            // Also after a cancelled check.
            await Task.Delay(100 * attempt, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static List<string> Names(CommandResult result) =>
        result.Output.SelectMany(line => line.Split('\0', StringSplitOptions.RemoveEmptyEntries)).ToList();

    // Technical: the check did not happen. Otherwise it happened and found something.
    private readonly record struct Finding(string Text, bool Technical);

    private sealed class Git(ICommandRunner runner, string root, Action<string> log, CancellationToken cancellation)
    {
        public CancellationToken Cancellation => cancellation;

        public Action<string> Log => log;

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?>? environment = null) =>
            runner.RunAsync("git", arguments, root, environment, line => log(line.Replace('\0', ' ')), cancellation);

        // For answers that are long or may name a private address.
        public Task<CommandResult> QuietAsync(IReadOnlyList<string> arguments) =>
            runner.RunAsync("git", arguments, root, null, _ => { }, cancellation);
    }
}
