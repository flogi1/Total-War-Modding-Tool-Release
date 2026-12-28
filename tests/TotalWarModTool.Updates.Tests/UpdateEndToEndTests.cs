using static TotalWarModTool.Updates.Tests.InstallationFixture;

namespace TotalWarModTool.Updates.Tests;

/// <summary>The whole way from a feed to the exchanged program folder. Only the processes and the pauses are fakes.</summary>
public sealed class UpdateEndToEndTests : IDisposable
{
    private static readonly (string PublicKey, byte[] PrivateKey) Key = ManifestSignature.CreateKeyPair("test");

    private readonly InstallationFixture _it = new();
    private readonly TempDir _feed = new();
    private readonly FakeProcessControl _processes = new();
    private readonly SortedDictionary<string, string> _newVersion;

    public UpdateEndToEndTests()
    {
        // The new version of the fixture becomes the package; its staging folder is what the update has to build itself.
        var zip = _feed.File(UpdateProduct.ZipName(NewVersion, test: true));
        ReleasePackaging.CreateZip(_it.Staging, zip);
        _newVersion = Snapshot(_it.Staging);
        Directory.Delete(_it.Paths.VersionFolder(NewVersion), recursive: true);

        var manifest = UpdateManifest.Create(zip, NewVersion, test: true).ToJson();
        File.WriteAllBytes(_feed.File(UpdateProduct.ManifestName), manifest);
        File.WriteAllText(_feed.File(UpdateProduct.SignatureName), ManifestSignature.Sign(manifest, Key.PrivateKey, "test"));
        LocalFeed.Write(_feed.Path, NewVersion);
    }

    public void Dispose()
    {
        _feed.Dispose();
        _it.Dispose();
    }

    [Fact]
    public async Task An_update_from_a_feed_replaces_the_program()
    {
        Write(_it.Program, "notes.txt", "of the user");
        _processes.OnStartNew = pid => UpdateStartMarker.Write(_it.Paths, NewVersion, pid);

        Assert.Equal(ApplyOutcome.Applied, await UpdateAsync());
        _it.CleanUp();

        _newVersion.Add("notes.txt", Convert.ToBase64String("of the user"u8));
        Assert.Equal(_newVersion, Snapshot(_it.Program));
        AssertNothingLeftOver();
        Assert.False(Directory.Exists(_it.Paths.VersionFolder(NewVersion)));
        Assert.Equal(["--update-applied", "1.2.0", "--update-from", "1.1.0"], Assert.Single(_processes.Started).Args);
    }

    [Fact]
    public async Task Without_a_start_signal_the_old_program_is_back_byte_for_byte()
    {
        Write(_it.Program, "notes.txt", "of the user");
        var old = Snapshot(_it.Program);

        Assert.Equal(ApplyOutcome.RolledBack, await UpdateAsync());

        Assert.Equal(old, Snapshot(_it.Program));
        AssertNothingLeftOver();
        Assert.Equal(["--update-failed", "1.2.0", "--update-reason", "no-start-signal"], _processes.Started[^1].Args);
    }

    private void AssertNothingLeftOver()
    {
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        Assert.False(Directory.Exists(_it.Paths.FailedFolder));
    }

    /// <summary>First what the running app does, then what the update mode does with the arguments it gets from it.</summary>
    private async Task<ApplyOutcome> UpdateAsync()
    {
        using var client = new HttpClient(new LocalFeedHandler(_feed.Path));
        var check = await new UpdateChecker(client, "o/r").CheckAsync(OldVersion, CancellationToken.None);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, check.Status);

        var preparer = new UpdatePreparer(
            new UpdateDownloader(client, OldVersion), _it.Paths, [Key.PublicKey], allowTestPackages: true, _it.Log);
        var prepared = await preparer.PrepareAsync(check.Release!, OldVersion, null, CancellationToken.None);
        Assert.Equal(UpdateProblem.None, prepared.Problem);
        var commandLine = new ApplyUpdateArguments(
            ApplyUpdateArguments.CurrentProtocol, _it.Program, 42, OldVersion, prepared.Update!.Version, "de").ToArguments();

        // The app has ended.
        prepared.Update.Dispose();

        var arguments = ApplyUpdateArguments.Parse(commandLine)!;
        var paths = new UpdatePaths(_it.UpdateRoot, arguments.Target);
        var runner = new UpdateRunner(arguments, prepared.Update.StagingFolder, paths, _it.Log, _processes, _it.Applier(),
            new FakeDelay().Wait, elevated: false);
        return await runner.RunAsync(new FakeRunnerUi(), CancellationToken.None);
    }
}
