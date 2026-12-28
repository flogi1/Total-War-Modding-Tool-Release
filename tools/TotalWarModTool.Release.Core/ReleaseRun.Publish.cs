using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>Where publishing ended.</summary>
public enum PublishResult
{
    Published,

    /// <summary>Nothing happened and nothing changed, the log says why. A signed package stays valid: fix and click again.</summary>
    NotReady,

    /// <summary>Stopped before the local commit: reverted, build again.</summary>
    StartOver,

    /// <summary>Stopped after the local commit: the log lists the missing commands, or says not to push.</summary>
    PushIncomplete,

    /// <summary>Pushed, only the release page is missing.</summary>
    PageMissing,
}

/// <summary>
/// Publishing: public commit, local commit, public branch and tag, push, release page. Up to the local commit a failure reverts the run; from
/// then on nothing is taken back.
/// </summary>
public sealed partial class ReleaseRun
{
    private const string NotesName = "release-notes.md";

    // Next to the notes, never an upload: the commands of an unfinished release must not exist in the window only.
    private const string LogName = "release.log";

    // Lines come from several threads.
    private readonly object _logLock = new();

    // Set from the start of publishing on; the second when a line did not reach the file.
    private bool _logging;

    private bool _logIncomplete;

    // What a command line of PowerShell takes as it is.
    private static readonly Regex PlainArgument = new(@"^[A-Za-z0-9_./\\:=-]+$", RegexOptions.CultureInvariant);

    // Set from the moment the local commit may exist: nothing is reverted or built any more, and no receiver of an event can stop a step.
    private bool _committed;

    // Set by both pushes: only then there is a tag for the release page.
    private bool _pushed;

    private string NotesFile => Path.Combine(Output, NotesName);

    private string Tag => $"v{options.Version}";

    private string LogPath => Path.Combine(Output, LogName);

    /// <summary>The file that holds the protocol since publishing started; null before that and when a line did not reach it.</summary>
    public string? LogFile => _logging && !_logIncomplete ? LogPath : null;

    /// <summary>
    /// Step 1 alone, for the window before it asks: null when ready, else <see cref="PublishResult.NotReady"/> or
    /// <see cref="PublishResult.StartOver"/> (then already reverted).
    /// </summary>
    public async Task<PublishResult?> CheckPublishAsync(CancellationToken cancellation) =>
        (await ReadyAsync(cancellation).ConfigureAwait(false)).Stop;

    /// <summary>Repeats the check itself, then publishes. Cancelling is a result, not an exception.</summary>
    public async Task<PublishResult> PublishAsync(CancellationToken cancellation)
    {
        _logging = true;
        var result = await PublishStepsAsync(cancellation).ConfigureAwait(false);

        // One place for every way that leaves something to do.
        if (result is PublishResult.PushIncomplete or PublishResult.PageMissing)
        {
            NameLog();
        }

        return result;
    }

    private async Task<PublishResult> PublishStepsAsync(CancellationToken cancellation)
    {
        var ready = await ReadyAsync(cancellation).ConfigureAwait(false);
        if (ready.Stop is { } stop)
        {
            return stop;
        }

        var step = ReleaseStep.PublicCommit;
        string commit;
        string? previous;
        try
        {
            Set(step, StepState.Running);

            // Again, directly before the public commit: the checks took a while.
            if (!await StillAsBuiltAsync(withPackage: false, cancellation).ConfigureAwait(false))
            {
                return PublishResult.StartOver;
            }

            // The value update-ref expects later: whoever moves the branch after this keeps what they put there.
            previous = await PublicBranchAsync(cancellation).ConfigureAwait(false);

            // Before the push, so that the listed command for the release page finds the file.
            WriteNotes();
            var created = await PublicCommit.CreateAsync(
                runner,
                Root,
                options.Version,
                [ReleaseProduct.VersionFile, ReleasePaths.ChangelogRelative],
                ready.Published,
                ready.Marks!,
                Write,
                cancellation).ConfigureAwait(false);
            if (created.Commit is null)
            {
                Write("FEHLER: " + created.Error);
                return PublishResult.StartOver;
            }

            commit = created.Commit;
            Set(step, StepState.Ok);
            step = ReleaseStep.Commit;
            Set(step, StepState.Running);
            cancellation.ThrowIfCancellationRequested();

            // And once more, with the package: the local commit is the point of no return.
            if (!await StillAsBuiltAsync(withPackage: true, cancellation).ConfigureAwait(false))
            {
                return PublishResult.StartOver;
            }

            // Set before git runs: HEAD can move at any time from here, also when git or a receiver of the log fails afterwards.
            _committed = true;
            switch (await CommitAsync().ConfigureAwait(false))
            {
                case false:
                    _committed = false;
                    Revert();
                    Write("FEHLER: git commit ist fehlgeschlagen. Die Meldung oben beheben, dann neu bauen.");
                    return PublishResult.StartOver;
                case null:
                    Write($"FEHLER: Nicht pushen. Der Commit {LocalMessage} liegt nicht wie erwartet auf {ReleaseProduct.MainBranch} direkt "
                        + "über dem gebauten Stand, oder das ließ sich nicht prüfen. Sieh dir den Stand an (git log -2, "
                        + "git branch --show-current, git status), bevor du weitermachst.");
                    Set(step, StepState.Failed);
                    return PublishResult.PushIncomplete;
            }
        }
        catch (OperationCanceledException)
        {
            Revert();
            Write("Abgebrochen.");
            return PublishResult.StartOver;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception)
        {
            Write("FEHLER: " + exception.Message);
            return PublishResult.StartOver;
        }
        finally
        {
            // Also for an error nobody expected.
            if (!_committed)
            {
                Revert();
                Set(step, StepState.Failed);
            }
        }

        return await PushAsync(commit, previous ?? new string('0', commit.Length), cancellation).ConfigureAwait(false);
    }

    /// <summary>Only <c>gh release create</c> again, after a push that went through; true when the page exists then.</summary>
    public async Task<bool> RetryReleasePageAsync(CancellationToken cancellation)
    {
        _logging = true;
        if (!_pushed)
        {
            Write("FEHLER: In diesem Lauf wurde noch nichts vollständig gepusht; die Release-Seite kommt erst danach.");
            return false;
        }

        var published = await ReleasePageAsync(cancellation).ConfigureAwait(false);
        if (!published)
        {
            NameLog();
        }

        return published;
    }

    private void NameLog() => Write(LogFile is { } file
        ? $"Dieses Protokoll liegt auch in {file}"
        : $"Das Protokoll ließ sich nicht vollständig nach {LogPath} schreiben; die Befehle stehen nur hier im Fenster.");

    // Line by line and closed again each time: a crash keeps what was written. A failure never changes a result.
    private void Record(string line)
    {
        if (!_logging)
        {
            return;
        }

        lock (_logLock)
        {
            try
            {
                File.AppendAllText(LogPath, line + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // There is no other log to report it in; NameLog says that the file is not complete.
                _logIncomplete = true;
            }
        }
    }

    /// <summary>A command as the user can type it into PowerShell.</summary>
    internal static string CommandLine(string program, IReadOnlyList<string> arguments)
    {
        // PowerShell takes the typographic single quotes for the plain one.
        static string Quoted(string text) => $"'{Regex.Replace(text, "['\u2018-\u201B]", "$0$0")}'";

        var start = program == "git" ? program : "& " + Quoted(program);
        return string.Join(' ', arguments.Select(argument => PlainArgument.IsMatch(argument) ? argument : Quoted(argument)).Prepend(start));
    }

    // Is the package still what publishing would put out, and may it go out now? Changes nothing unless the answer is StartOver.
    private async Task<Readiness> ReadyAsync(CancellationToken cancellation)
    {
        var notReady = new Readiness(PublishResult.NotReady);
        if (IsLocalFeed || _committed || !_packaged || Files.Count == 0)
        {
            Write(_committed
                ? "FEHLER: Dieser Lauf hat den Release-Commit schon angelegt."
                : "FEHLER: Veröffentlichen braucht ein in diesem Lauf gebautes und signiertes Paket (kein Test-Feed).");
            return notReady;
        }

        var result = notReady;
        try
        {
            Set(ReleaseStep.Checks, StepState.Running);
            cancellation.ThrowIfCancellationRequested();
            if (!await StillAsBuiltAsync(withPackage: true, cancellation).ConfigureAwait(false))
            {
                return result = new Readiness(PublishResult.StartOver);
            }

            var marks = await PrivateMarks.ReadAsync(runner, Root, options.UserProfile, Write, cancellation).ConfigureAwait(false);
            var checks = new ReleaseChecks(options, runner, Write);
            var (problems, published) = await checks.PublishProblemsAsync(marks, cancellation).ConfigureAwait(false);
            foreach (var problem in problems)
            {
                Write("FEHLER: " + problem);
            }

            if (problems.Count == 0)
            {
                result = new Readiness(null, published, marks);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            // Cancelling discards a built run.
            Revert();
            Write("Abgebrochen.");
            return result = new Readiness(PublishResult.StartOver);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception)
        {
            Write("FEHLER: " + exception.Message);
            return result;
        }
        finally
        {
            Set(ReleaseStep.Checks, result.Stop is null ? StepState.Ok : StepState.Failed);
        }
    }

    // False when what was built is no longer what would go out; then the run is reverted.
    private async Task<bool> StillAsBuiltAsync(bool withPackage, CancellationToken cancellation)
    {
        var reason = await MismatchAsync(cancellation).ConfigureAwait(false) ?? (withPackage ? PackageProblem() : null);
        if (reason is null)
        {
            return true;
        }

        // Before the log: a receiver that throws must not keep the files from being restored.
        Revert();
        Write($"FEHLER: {reason} Veröffentlicht wird nur, was gebaut wurde: verwerfen und neu bauen.");
        return false;
    }

    // Null when ZIP, manifest and signature still belong together. A file that is missing or cannot be read is a problem too.
    private string? PackageProblem()
    {
        try
        {
            var manifest = File.ReadAllBytes(Manifest);
            if (!ManifestSignature.Verify(manifest, File.ReadAllText(Signature), [options.PublicKey, options.SparePublicKey]))
            {
                return "Die Signatur des Pakets passt nicht zum Manifest.";
            }

            return UpdateManifest.Parse(manifest) == UpdateManifest.Create(Zip, options.Version)
                ? null
                : "Das Paket (ZIP) passt nicht zum signierten Manifest.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"Eine Datei des Pakets fehlt oder lässt sich nicht lesen ({exception.Message}).";
        }
    }

    // Null when the branch does not exist.
    private async Task<string?> PublicBranchAsync(CancellationToken cancellation)
    {
        var branch = $"refs/heads/{ReleaseProduct.PublicRemote}";
        var result = await RunAsync("git", ["rev-parse", "--verify", "--quiet", branch], null, cancellation).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => result.Output.FirstOrDefault()?.Trim(),
            1 => null,
            _ => throw new InvalidDataException($"git rev-parse {branch} ist fehlgeschlagen."),
        };
    }

    // Null when the repository is as the build left it. A git call that fails is an exception, never an answer.
    private async Task<string?> MismatchAsync(CancellationToken cancellation)
    {
        var branch = await GitAsync(["branch", "--show-current"], cancellation).ConfigureAwait(false);
        if (branch.FirstOrDefault()?.Trim() != ReleaseProduct.MainBranch)
        {
            return $"Der Branch ist nicht mehr {ReleaseProduct.MainBranch}.";
        }

        var head = await GitAsync(["rev-parse", "--verify", "HEAD"], cancellation).ConfigureAwait(false);
        if (head.FirstOrDefault()?.Trim() != BuiltFrom)
        {
            return "Seit dem Bauen gibt es einen anderen Commit (HEAD).";
        }

        var status = await GitAsync(ReleaseChecks.StatusArguments, cancellation).ConfigureAwait(false);
        var changed = ReleaseChecks.StatusEntries(status).Select(entry => entry.Path).ToList();
        string[] expected = [ReleaseProduct.VersionFile, ReleasePaths.ChangelogRelative];
        var others = changed.Except(expected, StringComparer.Ordinal).ToList();
        if (others.Count > 0)
        {
            return $"Seit dem Bauen geändert: {string.Join(", ", others)}.";
        }

        return changed.Count == expected.Length && FilesAsBuilt() ? null : "Version oder Changelog wurde seit dem Bauen geändert.";
    }

    private bool FilesAsBuilt() =>
        _rewritten.Count == 2
        && _rewritten.All(file => File.Exists(file.Path) && File.ReadAllBytes(file.Path).AsSpan().SequenceEqual(file.Written));

    private async Task<IReadOnlyList<string>> GitAsync(string[] arguments, CancellationToken cancellation)
    {
        var result = await RunAsync("git", arguments, null, cancellation).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.Output
            : throw new InvalidDataException($"git {arguments[0]} ist fehlgeschlagen. Im Projektordner von Hand ausführen und die Meldung beheben.");
    }

    private string LocalMessage => $"chore(release): {Tag}";

    // True: the release commit is on main, directly on top of the built one. False: git commit failed and HEAD has not moved.
    // Null: unknown, or anything else; nothing may be pushed then.
    // Not cancellable: it takes milliseconds, and half a state would be hard to explain.
    private async Task<bool?> CommitAsync()
    {
        var succeeded = false;
        try
        {
            string[] arguments = ["commit", "-m", LocalMessage, "--", ReleaseProduct.VersionFile, ReleasePaths.ChangelogRelative];
            succeeded = (await RunAsync("git", arguments, null, CancellationToken.None).ConfigureAwait(false)).ExitCode == 0;
        }
        catch (Exception exception)
        {
            Write("FEHLER: " + exception.Message);
        }

        // git can fail after it has moved HEAD, so only HEAD tells what happened.
        try
        {
            var log = await GitAsync(["log", "-1", "--no-show-signature", "--format=%H|%P|%s", "HEAD"], CancellationToken.None).ConfigureAwait(false);
            var head = log.FirstOrDefault()?.Trim().Split('|', 3);
            if (!succeeded && head?[0] == BuiltFrom)
            {
                return false;
            }

            var branch = await GitAsync(["branch", "--show-current"], CancellationToken.None).ConfigureAwait(false);
            return head is [_, var parent, var subject]
                && parent == BuiltFrom
                && branch.FirstOrDefault()?.Trim() == ReleaseProduct.MainBranch
                && (succeeded || subject == LocalMessage)
                    ? true
                    : null;
        }
        catch (Exception exception)
        {
            Write("FEHLER: " + exception.Message);
            return null;
        }
    }

    // The local commit and the public one have to hold the same files, apart from the private entries.
    private async Task<string?> DifferenceAsync(string commit)
    {
        if (!FilesAsBuilt())
        {
            return "Version oder Changelog wurde während des Veröffentlichens geändert.";
        }

        var differing = await GitAsync(["diff-tree", "-r", "-z", "--no-renames", "--name-only", "HEAD", commit], CancellationToken.None)
            .ConfigureAwait(false);
        var others = differing.SelectMany(line => line.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            .Where(path => !ReleaseChecks.IsPrivate(path))
            .ToList();
        return others.Count == 0 ? null : $"Lokaler und öffentlicher Commit unterscheiden sich: {string.Join(", ", others)}.";
    }

    // After the local commit: every error ends as a result, because what happened stays.
    private async Task<PublishResult> PushAsync(string commit, string previous, CancellationToken cancellation)
    {
        string? problem;
        try
        {
            problem = await DifferenceAsync(commit).ConfigureAwait(false) is { } difference
                ? $"{difference} Der öffentliche Stand passt nicht zum lokalen Commit {LocalMessage}."
                : null;
        }
        catch (Exception exception)
        {
            problem = $"Der öffentliche Commit ließ sich nicht mit dem lokalen vergleichen ({exception.Message}).";
        }

        if (problem is not null)
        {
            Write($"FEHLER: {problem} Nicht pushen. Den öffentlichen Commit ansehen mit git show {commit}, den lokalen mit git log -p -1.");
            Set(ReleaseStep.Commit, StepState.Failed);
            return PublishResult.PushIncomplete;
        }

        Set(ReleaseStep.Commit, StepState.Ok);
        Set(ReleaseStep.Push, StepState.Running);

        // The checked hash, never the branch name: the branch could have moved.
        string[][] commands =
        [
            ["update-ref", $"refs/heads/{ReleaseProduct.PublicRemote}", commit, previous],

            // Neither signing nor following tags, whatever the machine has configured: an editor nobody sees, or a private tag going along.
            ["tag", "--no-sign", Tag, commit],
            ["push", "--no-follow-tags", ReleaseProduct.PublicRemote, $"{commit}:refs/heads/{ReleaseProduct.MainBranch}"],
            ["push", "--no-follow-tags", ReleaseProduct.PublicRemote, $"{commit}:refs/tags/{Tag}"],
        ];
        for (var index = 0; index < commands.Length; index++)
        {
            if (await TryGitAsync(commands[index], cancellation).ConfigureAwait(false))
            {
                continue;
            }

            Write($"Nachholen, im Ordner {Root} der Reihe nach ausführen:");
            Write("Einzeln ausführen und beim ersten Fehler aufhören.");
            foreach (var rest in commands.Skip(index))
            {
                Write("  " + CommandLine("git", rest));
            }

            Write("  " + CommandLine(Gh, PageArguments()));
            Set(ReleaseStep.Push, StepState.Failed);
            return PublishResult.PushIncomplete;
        }

        _pushed = true;
        Set(ReleaseStep.Push, StepState.Ok);
        var page = await ReleasePageAsync(cancellation).ConfigureAwait(false);
        Write($"{ReleaseProduct.MainBranch} liegt noch nicht im privaten Repo. Bei Gelegenheit: git push origin {ReleaseProduct.MainBranch}");
        return page ? PublishResult.Published : PublishResult.PageMissing;
    }

    // Only a push can be cancelled; the two local commands take milliseconds.
    private async Task<bool> TryGitAsync(string[] arguments, CancellationToken cancellation)
    {
        var push = arguments[0] == "push";
        try
        {
            var result = await RunAsync("git", arguments, push ? ReleaseChecks.NoPrompt : null, push ? cancellation : CancellationToken.None)
                .ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                return true;
            }

            Write($"FEHLER: git {arguments[0]} ist fehlgeschlagen (Exitcode {result.ExitCode}).");
        }
        catch (OperationCanceledException)
        {
            Write("Abgebrochen.");
        }
        catch (Exception exception)
        {
            Write("FEHLER: " + exception.Message);
        }

        return false;
    }

    private string Gh => options.GhPath ?? "gh";

    private string[] PageArguments() =>
    [
        "release", "create", Tag,
        .. Files.Select(file => file.Path),
        "--repo", options.PublicRepository,
        "--title", Tag,
        "--notes-file", NotesFile,

        // Without it gh would create a missing tag itself, on the wrong commit.
        "--verify-tag",
    ];

    private void WriteNotes() => WriteBytes(NotesFile, Encoding.UTF8.GetBytes(Changelog.Markdown(Notes)));

    private async Task<bool> ReleasePageAsync(CancellationToken cancellation)
    {
        Set(ReleaseStep.GitHubRelease, StepState.Running);

        // Again right before the upload: the files may have been changed since the checks, above all before a retry.
        if (PackageProblem() is { } problem)
        {
            Write($"FEHLER: {problem} Dieses Paket nicht hochladen, sondern eine höhere Version veröffentlichen.");
            Set(ReleaseStep.GitHubRelease, StepState.Failed);
            return false;
        }

        try
        {
            if (!File.Exists(NotesFile))
            {
                WriteNotes();
            }

            var result = await RunAsync(Gh, PageArguments(), null, cancellation).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                Write($"Release {Tag} veröffentlicht.");
                Set(ReleaseStep.GitHubRelease, StepState.Ok);
                return true;
            }

            Write($"FEHLER: gh release create ist fehlgeschlagen (Exitcode {result.ExitCode}).");
        }
        catch (OperationCanceledException)
        {
            Write("Abgebrochen.");
        }
        catch (Exception exception)
        {
            Write("FEHLER: " + exception.Message);
        }

        Write($"Commit und Tag {Tag} sind schon auf GitHub, nur die Release-Seite fehlt. „Release-Seite nachholen“ wiederholt nur diesen Schritt. "
            + $"Von Hand, im Ordner {Root}:");
        Write($"Zuerst auf https://github.com/{options.PublicRepository}/releases nach einem Entwurf oder einem fertigen Release {Tag} "
            + "schauen; einen Entwurf vor dem Wiederholen löschen.");
        Write("  " + CommandLine(Gh, PageArguments()));
        Set(ReleaseStep.GitHubRelease, StepState.Failed);
        return false;
    }

    // Stop is null when publishing may go on; then the other two are set.
    private sealed record Readiness(PublishResult? Stop, string? Published = null, PrivateMarks? Marks = null);
}
