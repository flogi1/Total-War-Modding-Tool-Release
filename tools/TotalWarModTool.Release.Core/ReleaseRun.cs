using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TotalWarModTool.Storage;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>The steps of a release, in their order.</summary>
public enum ReleaseStep
{
    Checks,
    Build,
    Tests,
    Publish,
    Package,
    Sign,
    LocalFeed,
    PublicCommit,
    Commit,
    Push,
    GitHubRelease,
}

/// <summary>How far one step is.</summary>
public enum StepState
{
    Waiting,
    Running,
    Ok,
    Failed,
    Skipped,
}

/// <summary>Outcome of signing.</summary>
public enum SignResult
{
    Ok,
    WrongPassword,
    VerifyFailed,
}

/// <summary>
/// The input of one run. With a <paramref name="LocalFeedFolder"/> it only builds a test feed: Debug, without git, tests, changelog and
/// upload. <paramref name="ToolBuiltUtc"/> is when the running tool was written, read once at its start: newer sources lock building.
/// </summary>
public sealed record ReleaseOptions(
    ReleasePaths Paths,
    AppVersion Version,
    string UnreleasedBlock,
    string? LocalFeedFolder,
    DateOnly Today,
    string KeyFile,
    string PublicKey,
    string SparePublicKey,
    string PublicRepository,
    string? GhPath,
    string UserProfile,
    DateTime ToolBuiltUtc);

/// <summary>Build problems lock everything, publish problems only the last button.</summary>
public sealed record CheckResult(IReadOnlyList<string> Build, IReadOnlyList<string> Publish);

/// <summary>A file the build changed that does not have its original content back.</summary>
/// <param name="Path">Full path of the file.</param>
/// <param name="ChangedBySomeoneElse">
/// Somebody changed or deleted it since the build, so it stays as it is. Otherwise it could not be read or written, and the next
/// <see cref="ReleaseRun.Revert"/> tries again.
/// </param>
public sealed record UnrestoredFile(string Path, bool ChangedBySomeoneElse);

/// <summary>
/// One release in steps: checks, build with tests and package, signature, publishing. <see cref="Revert"/> takes back the two files that the
/// build changes and discards the run; a failed or cancelled build does that itself.
/// </summary>
public sealed partial class ReleaseRun(ReleaseOptions options, ICommandRunner runner)
{
    private const string PdbExtension = ".pdb";

    private static readonly Regex SkippedCount = new(@"Skipped:\s+(\d+),", RegexOptions.CultureInvariant);

    private readonly List<Rewritten> _rewritten = [];

    private IReadOnlyList<UnrestoredFile> _notRestored = [];

    // Set by a successful build of this run; only its package is signed.
    private bool _packaged;

    /// <summary>A step changed its state. Raised from other threads as well.</summary>
    public event Action<ReleaseStep, StepState>? StepChanged;

    /// <summary>A line for the protocol. Raised from other threads as well, so the receiver has to get to its own thread.</summary>
    public event Action<string>? Log;

    /// <summary>Package, manifest and signature with their sizes, after signing.</summary>
    public IReadOnlyList<(string Path, long Bytes)> Files { get; private set; } = [];

    /// <summary>The notes of this version from the changelog, after the build; empty for the test feed.</summary>
    public string Notes { get; private set; } = string.Empty;

    /// <summary>
    /// Files that are not back in their original state right now, recomputed by every <see cref="Revert"/>. Empty after a successful one,
    /// and after the release commit.
    /// </summary>
    public IReadOnlyList<UnrestoredFile> NotRestored => _committed ? [] : _notRestored;

    /// <summary>The commit the package was built from; null before the build and for the test feed.</summary>
    internal string? BuiltFrom { get; private set; }

    private bool IsLocalFeed => options.LocalFeedFolder is not null;

    private string Root => Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Paths.Root));

    private string Output => options.Paths.OutputFor(options.Version, IsLocalFeed);

    private string AppFolder => options.Paths.AppFolderFor(options.Version, IsLocalFeed);

    private string Zip => Path.Combine(Output, UpdateProduct.ZipName(options.Version, IsLocalFeed));

    private string Manifest => Path.Combine(Output, UpdateProduct.ManifestName);

    private string Signature => Path.Combine(Output, UpdateProduct.SignatureName);

    /// <summary>All preflight checks. Changes nothing but the fetched state of the public repository.</summary>
    public async Task<CheckResult> CheckAsync(CancellationToken cancellation)
    {
        Set(ReleaseStep.Checks, StepState.Running);
        var checks = new ReleaseChecks(options, runner, Write);
        CheckResult result;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (IsLocalFeed)
            {
                result = new CheckResult(checks.LocalFeedProblems(), []);
            }
            else
            {
                var (build, marks) = await checks.BuildProblemsAsync(cancellation).ConfigureAwait(false);
                var (publish, _) = await checks.PublishProblemsAsync(marks, cancellation).ConfigureAwait(false);
                result = new CheckResult(build, publish);
            }
        }
        catch (OperationCanceledException)
        {
            Set(ReleaseStep.Checks, StepState.Waiting);
            throw;
        }

        foreach (var problem in result.Build)
        {
            Write("FEHLER: " + problem);
        }

        foreach (var problem in result.Publish)
        {
            Write("HINWEIS (nur Veröffentlichen): " + problem);
        }

        Set(ReleaseStep.Checks, result.Build.Count == 0 ? StepState.Ok : StepState.Failed);
        return result;
    }

    /// <summary>
    /// Empties the output folder, writes version and changelog (not for the test feed), builds, tests, publishes and packs. False on an
    /// error or when cancelled; the two files are as before then. A call is refused, and nothing changes, while an earlier build of this run
    /// has not been reverted, and for good after the release commit.
    /// </summary>
    public async Task<bool> BuildAsync(CancellationToken cancellation)
    {
        // Outside of the try: a refused call must not take the files of the earlier build back.
        if (_committed)
        {
            // A build would empty the output folder that the release page still needs.
            Write("FEHLER: Dieser Lauf hat den Release-Commit schon angelegt. Er baut nicht noch einmal.");
            return false;
        }

        if (_rewritten.Count > 0)
        {
            Write("FEHLER: Dieser Lauf hat Version und Changelog schon geändert. Erst den Lauf verwerfen (Abbrechen), dann neu bauen.");
            return false;
        }

        _packaged = false;

        // A new build empties the output folder; its protocol is not the one of a publishing.
        _logging = false;
        _logIncomplete = false;
        var step = ReleaseStep.Build;
        var built = false;
        try
        {
            Set(step, StepState.Running);

            // Everything that can fail without a trace comes before the first change.
            PrivateMarks? marks = null;
            if (!IsLocalFeed)
            {
                marks = await PrivateMarks.ReadAsync(runner, Root, options.UserProfile, Write, cancellation).ConfigureAwait(false);
                var head = await RunAsync("git", ["rev-parse", "--verify", "HEAD"], null, cancellation).ConfigureAwait(false);
                if (head.ExitCode != 0 || head.Output.Count == 0)
                {
                    Write("FEHLER: git rev-parse HEAD ist fehlgeschlagen. Im Projektordner von Hand ausführen und die Meldung beheben.");
                    return false;
                }

                BuiltFrom = head.Output[0].Trim();
            }

            cancellation.ThrowIfCancellationRequested();

            // Before the build: the build folder lies inside of it.
            if (Directory.Exists(Output))
            {
                EmptyOutput();
            }

            if (!IsLocalFeed)
            {
                WriteReleaseFiles();
            }

            var configuration = IsLocalFeed ? "Debug" : "Release";
            var buildFolder = options.Paths.BuildFolderFor(options.Version, IsLocalFeed);

            // The same for build and publish: no local paths, no commit hash, and debug data that can be searched.
            string[] properties =
            [
                $"-p:Version={options.Version}",
                $"-p:PathMap={Root}=/_",
                "-p:EnableSourceLink=false",
                "-p:IncludeSourceRevisionInInformationalVersion=false",
                "-p:DebugType=portable",
                "-p:EmbedAllSources=false",
            ];

            string[] build = ["build", ReleaseProduct.SolutionName, "-c", configuration, "--artifacts-path", buildFolder, .. properties];
            if (!await DotnetAsync(build, cancellation).ConfigureAwait(false))
            {
                return false;
            }

            Set(step, StepState.Ok);
            step = ReleaseStep.Tests;
            if (IsLocalFeed)
            {
                Set(step, StepState.Skipped);
            }
            else
            {
                Set(step, StepState.Running);
                if (!await TestAsync(configuration, buildFolder, cancellation).ConfigureAwait(false))
                {
                    return false;
                }

                Set(step, StepState.Ok);
            }

            step = ReleaseStep.Publish;
            Set(step, StepState.Running);
            string[] publish =
            [
                "publish", ReleaseProduct.AppProjectFolder, "-c", configuration, "-r", "win-x64", "--self-contained", "true",
                "--artifacts-path", buildFolder, .. properties, "-o", AppFolder,
            ];
            if (!await DotnetAsync(publish, cancellation).ConfigureAwait(false))
            {
                return false;
            }

            Set(step, StepState.Ok);
            step = ReleaseStep.Package;
            Set(step, StepState.Running);
            if (!Package(marks, cancellation))
            {
                return false;
            }

            cancellation.ThrowIfCancellationRequested();
            Set(step, StepState.Ok);
            built = true;
            _packaged = true;
            return true;
        }
        catch (OperationCanceledException)
        {
            Write("Abgebrochen.");
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception)
        {
            Write("FEHLER: " + exception.Message);
            return false;
        }
        finally
        {
            // Also for an error nobody expected.
            if (!built)
            {
                // The restore first: the receiver of the event may throw.
                Revert();
                Set(step, StepState.Failed);
            }
        }
    }

    /// <summary>Signs the manifest and verifies it; for the test feed it then writes the feed. The password is not kept.</summary>
    public SignResult Sign(string password)
    {
        Set(ReleaseStep.Sign, StepState.Running);
        if (!_packaged)
        {
            Write("FEHLER: In diesem Lauf wurde noch kein Paket gebaut. Erst „Bauen und testen“.");
            Set(ReleaseStep.Sign, StepState.Failed);
            return SignResult.VerifyFailed;
        }

        try
        {
            var manifest = File.ReadAllBytes(Manifest);
            string signature;
            try
            {
                signature = ManifestSignature.Sign(manifest, File.ReadAllBytes(options.KeyFile), password);
            }
            catch (CryptographicException)
            {
                Write("FEHLER: Falsches Passwort oder kaputte Schlüsseldatei.");
                Set(ReleaseStep.Sign, StepState.Waiting);
                return SignResult.WrongPassword;
            }

            WriteBytes(Signature, Encoding.ASCII.GetBytes(signature));
            if (!ManifestSignature.Verify(manifest, signature, [options.PublicKey, options.SparePublicKey]))
            {
                Write("FEHLER: Die Signatur passt zu keinem öffentlichen Schlüssel in UpdateProduct.cs.");
                Set(ReleaseStep.Sign, StepState.Failed);
                return SignResult.VerifyFailed;
            }

            Files = new[] { Zip, Manifest, Signature }.Select(file => (file, new FileInfo(file).Length)).ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Write("FEHLER: " + exception.Message);
            Set(ReleaseStep.Sign, StepState.Failed);
            return SignResult.VerifyFailed;
        }

        Write("Signatur gültig.");
        Set(ReleaseStep.Sign, StepState.Ok);
        if (options.LocalFeedFolder is { } feed)
        {
            WriteLocalFeed(feed);
        }

        return SignResult.Ok;
    }

    /// <summary>
    /// Writes back the original bytes of version and changelog and discards the built package: it is not signed or published any more. A file
    /// that was changed since the build stays, for good. Does nothing the second time and after the release commit, and never throws; a file
    /// that could not be written is tried again on the next call. <see cref="NotRestored"/> says what is left.
    /// </summary>
    public void Revert()
    {
        if (_committed)
        {
            return;
        }

        _packaged = false;
        Files = [];

        // Both files first, the log afterwards: a receiver that throws must not keep the second file from being restored.
        var messages = new List<string>();
        var left = new List<UnrestoredFile>();
        foreach (var file in _rewritten.ToList())
        {
            var name = Path.GetFileName(file.Path);
            try
            {
                var current = File.Exists(file.Path) ? File.ReadAllBytes(file.Path) : null;

                // Nothing to do for a file that has its original bytes: the write failed, or somebody restored it.
                if (current is not null && current.AsSpan().SequenceEqual(file.Original))
                {
                    _rewritten.Remove(file);
                }
                else if (!file.Foreign && current is not null && current.AsSpan().SequenceEqual(file.Written))
                {
                    WriteBytes(file.Path, file.Original);
                    _rewritten.Remove(file);
                    messages.Add($"{name} zurückgenommen.");
                }
                else
                {
                    // Said once; the file is never written again, whatever it looks like later.
                    if (!file.Foreign)
                    {
                        file.Foreign = true;
                        messages.Add($"{name} wurde seit dem Bauen geändert und bleibt stehen. Bitte selbst prüfen.");
                    }

                    left.Add(new UnrestoredFile(file.Path, ChangedBySomeoneElse: true));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                left.Add(new UnrestoredFile(file.Path, file.Foreign));
                if (file.Foreign)
                {
                    // Locked for a moment, but it holds somebody's own changes: no advice that would delete them.
                    continue;
                }

                var restore = file.Path == options.Paths.Changelog
                    ? $"git restore {ReleasePaths.ChangelogRelative} (eigene nicht committete Änderungen daran gehen dabei verloren)"
                    : $"git restore {ReleaseProduct.VersionFile}";
                messages.Add($"FEHLER: {name} ließ sich nicht zurücknehmen ({exception.Message}). Von Hand: {restore}");
            }
        }

        // Before the log: a receiver already sees the new list.
        _notRestored = left;

        foreach (var message in messages)
        {
            try
            {
                Write(message);
            }
            catch (Exception)
            {
                // The log itself failed, so there is nowhere to report it; Revert must not throw.
            }
        }
    }

    private void EmptyOutput()
    {
        try
        {
            Directory.Delete(Output, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Write($"FEHLER: {Output} lässt sich nicht leeren. Läuft noch eine daraus gestartete App? Erst die App schließen.");
            throw;
        }
    }

    // Both new texts are computed before the first write.
    private void WriteReleaseFiles()
    {
        var props = File.ReadAllBytes(options.Paths.VersionFile);
        var changelog = File.ReadAllBytes(options.Paths.Changelog);
        var propsText = Decode(props);
        var newProps = ReleaseVersion.WithVersion(propsText, ReleaseVersion.Current(propsText), options.Version);
        var released = Changelog.Release(Decode(changelog), options.UnreleasedBlock, options.Version, options.Today);
        Notes = Changelog.NotesFor(released, options.Version);

        Rewrite(options.Paths.VersionFile, props, Encode(newProps, props));
        Rewrite(options.Paths.Changelog, changelog, Encode(released, changelog));
    }

    // Remembered before the write, so that a failure in between is taken back too.
    private void Rewrite(string path, byte[] original, byte[] written)
    {
        _rewritten.Add(new Rewritten(path, original, written));
        WriteBytes(path, written);
    }

    private static string Decode(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content));
        return reader.ReadToEnd();
    }

    // UTF-8, with a byte order mark when the file had one.
    private static byte[] Encode(string text, byte[] original)
    {
        var mark = Encoding.UTF8.Preamble;
        return original.AsSpan().StartsWith(mark) ? [.. mark, .. Encoding.UTF8.GetBytes(text)] : Encoding.UTF8.GetBytes(text);
    }

    private static void WriteBytes(string path, byte[] content)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temp, content);
            AtomicFile.Replace(temp, path);
        }
        finally
        {
            // Gone already after a successful replace.
            File.Delete(temp);
        }
    }

    private async Task<bool> TestAsync(string configuration, string buildFolder, CancellationToken cancellation)
    {
        // Without game data the run is repeatable; English makes the summary readable.
        var environment = new Dictionary<string, string?>
        {
            ["TWMT_WH3_DIR"] = null,
            ["TWMT_RPFM_CLI"] = null,
            ["DOTNET_CLI_UI_LANGUAGE"] = "en",
        };
        Write("Die App-Tests öffnen gleich Fenster. Bitte so lange nicht klicken oder tippen.");
        var result = await RunAsync(
            "dotnet",
            ["test", ReleaseProduct.SolutionName, "-c", configuration, "--no-build", "--artifacts-path", buildFolder],
            environment,
            cancellation).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return false;
        }

        var skipped = result.Output.Select(line => SkippedCount.Match(line)).Where(match => match.Success).ToList();
        Write(skipped.Count == 0
            ? "Zahl der übersprungenen Tests nicht erkannt."
            : $"{skipped.Sum(match => int.Parse(match.Groups[1].Value))} Tests übersprungen (ohne Spieldaten).");
        return true;
    }

    // The marks are null for the test feed, which is never published.
    private bool Package(PrivateMarks? marks, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var library = typeof(UpdateProduct).Assembly.GetName().Name + ".dll";
        string[] required = marks is null
            ? [UpdateProduct.ExecutableName, library]
            : [UpdateProduct.ExecutableName, Path.ChangeExtension(UpdateProduct.ExecutableName, PdbExtension), library];
        foreach (var name in required)
        {
            if (!File.Exists(Path.Combine(AppFolder, name)))
            {
                Write($"FEHLER: {name} fehlt in {AppFolder}.");
                return false;
            }
        }

        if (marks is not null)
        {
            var hits = PackageScan.Find(AppFolder, marks.Package, cancellation);
            foreach (var hit in hits)
            {
                Write($"FEHLER: Private Angabe im Paket: {hit}");
            }

            if (hits.Count > 0)
            {
                return false;
            }
        }

        if (!KnowsReleaseKeys(Path.Combine(AppFolder, library)))
        {
            return false;
        }

        cancellation.ThrowIfCancellationRequested();
        ReleasePackaging.CreateZip(AppFolder, Zip);
        cancellation.ThrowIfCancellationRequested();
        var manifest = UpdateManifest.Create(Zip, options.Version, IsLocalFeed);
        WriteBytes(Manifest, manifest.ToJson());
        Write($"{Zip} ({manifest.Size / 1024 / 1024} MB, SHA-256 {manifest.Sha256})");
        return true;
    }

    // The tool carries its keys in its own exe: an app built with other ones would refuse every later update.
    private bool KnowsReleaseKeys(string library)
    {
        var content = File.ReadAllBytes(library);
        foreach (var (key, name) in new[] { (options.PublicKey, "den ersten Schlüssel"), (options.SparePublicKey, "den Ersatzschlüssel") })
        {
            // The compiler stores string literals as UTF-16 LE, at odd positions too.
            if (!string.IsNullOrWhiteSpace(key) && content.AsSpan().IndexOf(Encoding.Unicode.GetBytes(key)) < 0)
            {
                Write($"FEHLER: Die gebaute App kennt {name} nicht, mit dem dieses Werkzeug prüft. Sie würde das nächste Update ablehnen. "
                    + "Werkzeug schließen, build-release-tool.bat ausführen, neu starten.");
                return false;
            }
        }

        return true;
    }

    private void WriteLocalFeed(string feed)
    {
        Set(ReleaseStep.LocalFeed, StepState.Running);
        try
        {
            // The feed replaces files of its own names: in or around the release output these would be real packages.
            var releaseOutput = Path.GetDirectoryName(Path.GetFullPath(Output))!;
            if (ReleaseChecks.FeedFolderProblem(feed, releaseOutput) is { } problem)
            {
                Write("FEHLER: " + problem);
                Set(ReleaseStep.LocalFeed, StepState.Failed);
                return;
            }

            Directory.CreateDirectory(feed);

            // Only the feed's own files are replaced: a wrongly chosen folder loses nothing else.
            foreach (var file in Directory.EnumerateFiles(feed))
            {
                if (IsFeedFile(Path.GetFileName(file)))
                {
                    File.Delete(file);
                }
            }

            foreach (var (path, _) in Files)
            {
                File.Copy(path, Path.Combine(feed, Path.GetFileName(path)));
            }

            LocalFeed.Write(feed, options.Version);
            Write($"Lokaler Feed fertig: {feed} (Debug-Build, Programmordner: {AppFolder})");
            Set(ReleaseStep.LocalFeed, StepState.Ok);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Write("FEHLER: " + exception.Message);
            Set(ReleaseStep.LocalFeed, StepState.Failed);
        }
    }

    private static bool IsFeedFile(string name) =>
        (name.StartsWith(UpdateProduct.ZipPrefix, StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(UpdateProduct.ZipSuffix, StringComparison.OrdinalIgnoreCase))
        || name is UpdateProduct.ManifestName or UpdateProduct.SignatureName or LocalFeed.ReleaseFile;

    private async Task<bool> DotnetAsync(string[] arguments, CancellationToken cancellation) =>
        (await RunAsync("dotnet", arguments, null, cancellation).ConfigureAwait(false)).ExitCode == 0;

    private Task<CommandResult> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment,
        CancellationToken cancellation)
    {
        Write($"> {program} {string.Join(' ', arguments)}");
        // Answers with -z separate by NUL, which a text box cannot show.
        return runner.RunAsync(program, arguments, Root, environment, line => Write(line.Replace('\0', ' ')), cancellation);
    }

    // After the release commit a receiver that throws must not turn what happened into an error.
    private void Set(ReleaseStep step, StepState state)
    {
        try
        {
            StepChanged?.Invoke(step, state);
        }
        catch (Exception) when (_committed)
        {
            // The window is the only place to report it, and it just failed.
        }
    }

    private void Write(string line)
    {
        // Before the receiver: one that throws must not keep the line from the file.
        Record(line);
        try
        {
            Log?.Invoke(line);
        }
        catch (Exception) when (_committed)
        {
            // The log itself failed, so there is nowhere to report it.
        }
    }

    private sealed record Rewritten(string Path, byte[] Original, byte[] Written)
    {
        // Somebody else changed the file since the build.
        public bool Foreign { get; set; }
    }
}
