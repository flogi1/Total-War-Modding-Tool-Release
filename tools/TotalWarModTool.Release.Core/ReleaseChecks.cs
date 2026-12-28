using System.ComponentModel;

namespace TotalWarModTool.Release;

/// <summary>
/// What has to be true before a release: for building, and on top of that for publishing. Only reads, apart from fetching the public state.
/// A git call that fails is a problem, never a passed check.
/// </summary>
internal sealed class ReleaseChecks(ReleaseOptions options, ICommandRunner runner, Action<string> log)
{
    private const int NamesShown = 10;

    // For every remedy that changes a source of the tool: the running exe holds the old one.
    internal const string CommitAndRebuild = " Dann committen, das Werkzeug schließen, build-release-tool.bat ausführen und neu starten.";

    // Without it git would wait for a name and password that nobody sees.
    internal static readonly IReadOnlyDictionary<string, string?> NoPrompt = new Dictionary<string, string?> { ["GIT_TERMINAL_PROMPT"] = "0" };

    // -z: without it git quotes paths with spaces or umlauts, and a private folder would not be recognised.
    internal static readonly string[] StatusArguments = ["status", "--porcelain", "-z", "--no-renames", "--untracked-files=all"];

    private string Root => options.Paths.Root;

    /// <summary>All the test feed needs: a current tool, the key, a version and the folder.</summary>
    public IReadOnlyList<string> LocalFeedProblems()
    {
        var problems = new List<string>();
        AddStaleToolProblem(problems);
        AddKeyProblems(problems);
        AddVersionProblem(problems);
        var releaseOutput = Path.GetDirectoryName(Path.GetFullPath(options.Paths.OutputFor(options.Version, localFeed: true)))!;
        if (options.LocalFeedFolder is { } feed && FeedFolderProblem(feed, releaseOutput) is { } problem)
        {
            problems.Add(problem);
        }

        return problems;
    }

    /// <summary>The feed replaces files of its own names: in or around the release output these would be real packages.</summary>
    public static string? FeedFolderProblem(string feed, string releaseOutput)
    {
        if (string.IsNullOrWhiteSpace(feed))
        {
            return "Kein Feed-Ordner angegeben. Einen Ordner eintragen oder wählen.";
        }

        // Whole folder names, ignoring case as Windows does.
        static string WithSeparator(string value)
        {
            var full = Path.GetFullPath(value);
            return Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
        }

        var (inner, outer) = (WithSeparator(feed), WithSeparator(releaseOutput));
        return inner.StartsWith(outer, StringComparison.OrdinalIgnoreCase) || outer.StartsWith(inner, StringComparison.OrdinalIgnoreCase)
            ? $"Der Feed-Ordner darf weder in {releaseOutput} liegen noch ihn enthalten. Einen anderen Ordner wählen."
            : null;
    }

    /// <summary>The problems that lock building. The marks are null when they could not be read; that is one of the problems then.</summary>
    public async Task<(IReadOnlyList<string> Problems, PrivateMarks? Marks)> BuildProblemsAsync(CancellationToken cancellation)
    {
        var problems = new List<string>();
        PrivateMarks? marks = null;
        AddStaleToolProblem(problems);
        AddKeyProblems(problems);
        AddVersionProblem(problems);
        AddChangelogProblems(problems);
        try
        {
            var branch = await RunAsync("git", ["branch", "--show-current"], cancellation).ConfigureAwait(false);
            if (branch.ExitCode != 0)
            {
                problems.Add(GitFailed("branch"));
            }
            else if (branch.Output.FirstOrDefault()?.Trim() != ReleaseProduct.MainBranch)
            {
                problems.Add($"Releases nur von {ReleaseProduct.MainBranch}. Erst: git switch {ReleaseProduct.MainBranch}");
            }

            await AddWorkingTreeProblemsAsync(problems, cancellation).ConfigureAwait(false);

            marks = await PrivateMarks.ReadAsync(runner, Root, options.UserProfile, log, cancellation).ConfigureAwait(false);
            if (await PublicCommit.CheckHeadAsync(runner, Root, marks, log, cancellation).ConfigureAwait(false) is { } finding)
            {
                problems.Add(finding);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception)
        {
            problems.Add($"Die Prüfung des Repositorys ist nicht möglich: {exception.Message}");
        }

        return (problems, marks);
    }

    /// <summary>
    /// The problems that lock publishing only, and the commit the public repository has on main right now. That is null for an empty
    /// repository, and whenever a problem kept it from being asked: only without problems it means anything.
    /// </summary>
    public async Task<(IReadOnlyList<string> Problems, string? Published)> PublishProblemsAsync(
        PrivateMarks? marks,
        CancellationToken cancellation)
    {
        var problems = new List<string>();
        string? published = null;
        AddSpareKeyProblem(problems);
        try
        {
            var remoteIsRight = await CheckRemoteAsync(problems, cancellation).ConfigureAwait(false);
            await CheckTagAsync(problems, cancellation).ConfigureAwait(false);
            await CheckGhAsync(problems, cancellation).ConfigureAwait(false);
            if (remoteIsRight)
            {
                published = await CheckPublishedStateAsync(problems, marks, cancellation).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception)
        {
            problems.Add($"Die Prüfung für das Veröffentlichen ist nicht möglich: {exception.Message}");
        }

        return (problems, published);
    }

    // The exe holds the private list, the search rules, the public key and the repository name.
    private void AddStaleToolProblem(List<string> problems)
    {
        try
        {
            if (options.Paths.NewerToolSource(options.ToolBuiltUtc) is { } file)
            {
                problems.Add($"Das Werkzeug ist älter als seine Quellen ({file} ist neuer). "
                    + "Werkzeug schließen, build-release-tool.bat ausführen und neu starten.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problems.Add($"Ob das Werkzeug zu seinen Quellen passt, ließ sich nicht prüfen: {exception.Message}");
        }
    }

    private void AddKeyProblems(List<string> problems)
    {
        if (!File.Exists(options.KeyFile))
        {
            problems.Add($"Schlüsseldatei {options.KeyFile} fehlt. Erst: dotnet run --project tools/TotalWarModTool.ReleaseSigner -- keygen");
        }

        if (string.IsNullOrWhiteSpace(options.PublicKey))
        {
            problems.Add("Kein öffentlicher Schlüssel hinterlegt. Schlüssel erzeugen und in UpdateProduct.cs eintragen." + CommitAndRebuild);
        }
    }

    // Publishing only: without a spare, losing the key ends the updates of everything that was published.
    private void AddSpareKeyProblem(List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(options.SparePublicKey))
        {
            problems.Add("Kein Ersatzschlüssel hinterlegt. Mit dotnet run --project tools/TotalWarModTool.ReleaseSigner -- keygen "
                + "--key <Datei auf einem anderen Datenträger> erzeugen und als SparePublicKey in UpdateProduct.cs eintragen." + CommitAndRebuild);
        }
        else if (options.SparePublicKey == options.PublicKey)
        {
            problems.Add("Der Ersatzschlüssel ist derselbe wie der erste." + CommitAndRebuild);
        }
    }

    private void AddVersionProblem(List<string> problems)
    {
        try
        {
            var current = ReleaseVersion.Current(File.ReadAllText(options.Paths.VersionFile));
            if (ReleaseVersion.Problem(options.Version.ToString(), current, options.LocalFeedFolder is not null, out _) is { } problem)
            {
                problems.Add(problem);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problems.Add($"Version nicht lesbar: {exception.Message}");
        }
    }

    private void AddChangelogProblems(List<string> problems)
    {
        try
        {
            var text = File.ReadAllText(options.Paths.Changelog);
            problems.AddRange(Changelog.Problems(options.UnreleasedBlock, text, options.Version));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problems.Add($"Changelog nicht lesbar: {exception.Message}");
        }
    }

    private async Task AddWorkingTreeProblemsAsync(List<string> problems, CancellationToken cancellation)
    {
        var status = await RunAsync("git", StatusArguments, cancellation).ConfigureAwait(false);
        if (status.ExitCode != 0)
        {
            problems.Add(GitFailed("status"));
            return;
        }

        var changed = new List<string>();
        var untracked = new List<string>();
        foreach (var (isUntracked, path) in StatusEntries(status.Output))
        {
            if (isUntracked)
            {
                untracked.Add(path);
            }
            else if (path != ReleasePaths.ChangelogRelative)
            {
                changed.Add(path);
            }
        }

        if (changed.Remove(ReleaseProduct.VersionFile))
        {
            problems.Add($"{ReleaseProduct.VersionFile} ist geändert, wahrscheinlich durch einen abgebrochenen Lauf. Zurücksetzen: "
                + $"git restore {ReleaseProduct.VersionFile} {ReleasePaths.ChangelogRelative} "
                + "(dabei gehen auch eigene Änderungen am Changelog verloren).");
        }

        if (changed.Count > 0)
        {
            problems.Add($"Geänderte Dateien: {Names(changed)}. Erst committen oder verwerfen.");
        }

        if (untracked.Count > 0)
        {
            problems.Add($"Nicht in Git: {Names(untracked)}. Erst committen oder löschen, sonst passt das Paket nicht zum Quellcode.");
        }
    }

    /// <summary>Whether the path, as git names it, is a private entry of the root folder or lies below one.</summary>
    internal static bool IsPrivate(string path) => RootEntries.Private.Contains(path.Split('/')[0], StringComparer.Ordinal);

    /// <summary>
    /// The entries of <c>git status</c> with <see cref="StatusArguments"/>. Private files are left out, tracked or not: what is on disk
    /// reaches neither the package nor a commit.
    /// </summary>
    internal static IEnumerable<(bool Untracked, string Path)> StatusEntries(IEnumerable<string> output) =>
        output.SelectMany(line => line.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            // "XY path"; X may be a space, so nothing is trimmed.
            .Select(entry => (Untracked: entry.StartsWith("??", StringComparison.Ordinal), Path: entry[3..]))
            .Where(entry => !IsPrivate(entry.Path));

    private static string GitFailed(string command) =>
        $"git {command} ist fehlgeschlagen. Im Projektordner von Hand ausführen und die Meldung beheben.";

    private static string Names(List<string> paths) =>
        string.Join(", ", paths.Take(NamesShown)) + (paths.Count > NamesShown ? $" und {paths.Count - NamesShown} weitere" : string.Empty);

    // True when the public state may be asked for.
    private async Task<bool> CheckRemoteAsync(List<string> problems, CancellationToken cancellation)
    {
        var repository = options.PublicRepository;
        if (string.IsNullOrWhiteSpace(repository))
        {
            problems.Add("Kein öffentliches Repository hinterlegt. In UpdateProduct.cs eintragen (PublicRepository)." + CommitAndRebuild);
            return false;
        }

        var address = $"https://github.com/{repository}.git";

        // Both addresses stay out of the log: they can name the private repository.
        var remote = await RunAsync("git", ["remote", "get-url", ReleaseProduct.PublicRemote], cancellation, quiet: true).ConfigureAwait(false);
        if (remote.ExitCode != 0)
        {
            problems.Add(remote.ExitCode == 2
                ? $"Remote {ReleaseProduct.PublicRemote} fehlt. Einrichten mit zwei Befehlen: git remote add {ReleaseProduct.PublicRemote} {address} "
                    + $"und dann git config {PushSetting} {ReleaseProduct.PublicPushRefspec}"
                : GitFailed($"remote get-url {ReleaseProduct.PublicRemote}"));
            return false;
        }

        var target = PrivateMarks.RepositoryOf(remote.Output.FirstOrDefault() ?? string.Empty);
        if (!string.Equals(target, repository, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"Remote {ReleaseProduct.PublicRemote} zeigt nicht auf {repository}. Ändern: "
                + $"git remote set-url {ReleaseProduct.PublicRemote} {address}");
            return false;
        }

        var origin = await RunAsync("git", ["remote", "get-url", "origin"], cancellation, quiet: true).ConfigureAwait(false);
        if (origin.ExitCode == 0
            && string.Equals(target, PrivateMarks.RepositoryOf(origin.Output.FirstOrDefault() ?? string.Empty), StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"Remote {ReleaseProduct.PublicRemote} zeigt auf dasselbe Repository wie origin. Das private Repo darf nie das Ziel sein.");
            return false;
        }

        // 2 is "no such remote".
        if (origin.ExitCode is not (0 or 2))
        {
            problems.Add(GitFailed("remote get-url origin"));
            return false;
        }

        return await CheckPushAddressesAsync(problems, address, cancellation).ConfigureAwait(false)
            && await CheckPushSettingAsync(problems, cancellation).ConfigureAwait(false);
    }

    private static string PushSetting => $"remote.{ReleaseProduct.PublicRemote}.push";

    // Without the setting a "git push public" by hand sends the private main branch, above all into an empty public repository.
    private async Task<bool> CheckPushSettingAsync(List<string> problems, CancellationToken cancellation)
    {
        string[] arguments = ["config", "--get-all", PushSetting];
        var result = await RunAsync("git", arguments, cancellation).ConfigureAwait(false);

        // 1 is "not set".
        if (result.ExitCode is not (0 or 1))
        {
            problems.Add(GitFailed(string.Join(' ', arguments)));
            return false;
        }

        IReadOnlyList<string> values = result.ExitCode == 0 ? result.Output : [];
        if (values.Count == 1 && values[0] == ReleaseProduct.PublicPushRefspec)
        {
            return true;
        }

        // A plain "git config" refuses to replace several values.
        var command = values.Count > 1 ? "git config --replace-all" : "git config";
        problems.Add($"{PushSetting} muss genau {ReleaseProduct.PublicPushRefspec} sein, sonst kann \"git push {ReleaseProduct.PublicRemote}\" "
            + $"die private Geschichte veröffentlichen. Ändern: {command} {PushSetting} {ReleaseProduct.PublicPushRefspec}");
        return false;
    }

    // The push goes to the push addresses, which can differ from the address above.
    private async Task<bool> CheckPushAddressesAsync(List<string> problems, string address, CancellationToken cancellation)
    {
        string[] arguments = ["remote", "get-url", "--push", "--all", ReleaseProduct.PublicRemote];
        var push = await RunAsync("git", arguments, cancellation, quiet: true).ConfigureAwait(false);
        if (push.ExitCode != 0)
        {
            problems.Add(GitFailed(string.Join(' ', arguments)));
            return false;
        }

        var addresses = push.Output.Where(line => line.Trim().Length > 0).ToList();
        if (addresses.Count > 0
            && addresses.All(line => string.Equals(PrivateMarks.RepositoryOf(line), options.PublicRepository, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // set-url refuses to replace several addresses.
        var remedy = addresses.Count > 1
            ? $"git config --replace-all remote.{ReleaseProduct.PublicRemote}.pushurl {address}"
            : $"git remote set-url --push {ReleaseProduct.PublicRemote} {address}";
        problems.Add($"Remote {ReleaseProduct.PublicRemote} pusht nicht nur nach {options.PublicRepository}. Ändern: {remedy}");
        return false;
    }

    private async Task CheckTagAsync(List<string> problems, CancellationToken cancellation)
    {
        var tag = $"v{options.Version}";
        var found = await RunAsync("git", ["rev-parse", "--verify", "--quiet", $"refs/tags/{tag}"], cancellation).ConfigureAwait(false);
        if (found.ExitCode == 0)
        {
            problems.Add($"Den Tag {tag} gibt es schon. Eine höhere Version wählen oder, wenn er nie veröffentlicht wurde: git tag -d {tag}");
        }
        else if (found.ExitCode != 1)
        {
            problems.Add($"Der Tag {tag} ließ sich nicht prüfen (git rev-parse).");
        }
    }

    private async Task CheckGhAsync(List<string> problems, CancellationToken cancellation)
    {
        if (options.GhPath is not { } gh)
        {
            problems.Add("GitHub CLI (gh.exe) nicht gefunden: weder im PATH noch unter Programme\\GitHub CLI noch im PMT-Werkzeugordner.");
        }
        else if ((await RunAsync(gh, ["auth", "status"], cancellation, quiet: true).ConfigureAwait(false)).ExitCode != 0)
        {
            // Quiet: the status names the account.
            problems.Add($"gh ist nicht angemeldet. Erst: \"{gh}\" auth login");
        }
    }

    private async Task<string?> CheckPublishedStateAsync(List<string> problems, PrivateMarks? marks, CancellationToken cancellation)
    {
        var listed = await RunAsync("git", ["ls-remote", "--heads", "--tags", ReleaseProduct.PublicRemote], cancellation, NoPrompt)
            .ConfigureAwait(false);
        if (listed.ExitCode != 0)
        {
            problems.Add("Das öffentliche Repository ist nicht erreichbar (git ls-remote). Netz, Adresse und Anmeldung prüfen.");
            return null;
        }

        // "<hash>\t<ref>"; nothing at all is a new repository.
        var refs = listed.Output.Select(line => line.Trim().Split('\t')).ToList();
        if (refs.Any(parts => parts.Length != 2
                || !parts[0].All(char.IsAsciiHexDigit)
                || !(parts[1].StartsWith("refs/heads/", StringComparison.Ordinal) || parts[1].StartsWith("refs/tags/", StringComparison.Ordinal))))
        {
            // Never "no branch": that would pass for a new repository.
            problems.Add("Die Antwort von git ls-remote ist nicht lesbar. Im Projektordner git ls-remote --heads "
                + $"--tags {ReleaseProduct.PublicRemote} ausführen und die Ausgabe prüfen.");
            return null;
        }

        // "^{}" is the line for what an annotated tag points to.
        var tag = $"refs/tags/v{options.Version}";
        if (refs.Any(parts => parts[1] == tag || parts[1] == tag + "^{}"))
        {
            problems.Add($"GitHub hat den Tag v{options.Version} schon. Eine höhere Version wählen.");
        }

        var heads = refs.Where(parts => parts[1].StartsWith("refs/heads/", StringComparison.Ordinal)).ToList();
        if (heads.Count == 0 && refs.Count > 0)
        {
            problems.Add("Das öffentliche Repository hat Tags, aber keinen Branch. "
                + $"Auf GitHub {ReleaseProduct.MainBranch} anlegen oder die Tags löschen.");
            return null;
        }

        string? published = null;
        if (heads.Count > 0)
        {
            var main = $"refs/heads/{ReleaseProduct.MainBranch}";
            published = heads.FirstOrDefault(parts => parts[1] == main)?[0];
            if (published is null)
            {
                problems.Add($"Das öffentliche Repository hat Branches, aber kein {ReleaseProduct.MainBranch}. "
                    + $"Auf GitHub {ReleaseProduct.MainBranch} anlegen oder die Branches löschen.");
                return null;
            }

            var fetched = await RunAsync(
                "git",
                ["fetch", "--quiet", "--no-tags", ReleaseProduct.PublicRemote, $"+{main}:refs/remotes/{ReleaseProduct.PublicRemote}/{ReleaseProduct.MainBranch}"],
                cancellation,
                NoPrompt).ConfigureAwait(false);
            if (fetched.ExitCode != 0)
            {
                problems.Add("Der Stand des öffentlichen Repositorys ließ sich nicht holen (git fetch).");
                return null;
            }
        }

        if (marks is null)
        {
            problems.Add("Der Branch public wurde nicht geprüft: Die privaten Angaben ließen sich nicht lesen.");
            return null;
        }

        var parent = await PublicCommit.CheckParentAsync(runner, Root, published, marks, log, cancellation).ConfigureAwait(false);
        if (parent.Error is not null)
        {
            problems.Add(parent.Error);
        }

        return published;
    }

    private Task<CommandResult> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        CancellationToken cancellation,
        IReadOnlyDictionary<string, string?>? environment = null,
        bool quiet = false)
    {
        log($"> {program} {string.Join(' ', arguments)}");
        Action<string> output = quiet ? _ => { } : line => log(line.Replace('\0', ' '));
        return runner.RunAsync(program, arguments, Root, environment, output, cancellation);
    }
}
