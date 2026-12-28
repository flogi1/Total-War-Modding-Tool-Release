using System.IO.Compression;
using TotalWarModTool.Operations;

namespace TotalWarModTool.Updates.Tests;

/// <summary>End to end over the local feed: a real ZIP, a real manifest and a real signature with a test key.</summary>
public sealed class UpdatePreparerTests : IDisposable
{
    private const string Exe = UpdateProduct.ExecutableName;
    private const string ListName = UpdateProduct.InstallListName;

    private static readonly AppVersion NewVersion = new(1, 2, 0);
    private static readonly AppVersion Installed = new(1, 1, 0);
    private static readonly (string PublicKey, byte[] PrivateKey) Key = ManifestSignature.CreateKeyPair("test");
    private static readonly (string PublicKey, byte[] PrivateKey) SpareKey = ManifestSignature.CreateKeyPair("test");

    private readonly TempDir _temp = new();
    private readonly FakeAppLog _log = new();
    private readonly List<PreparedUpdate> _prepared = [];
    private readonly List<string> _requests = [];

    public void Dispose()
    {
        _prepared.ForEach(update => update.Dispose());
        _temp.Dispose();
    }

    private string Feed => _temp.File("feed");

    private UpdatePaths Paths => new(_temp.File("updates"), _temp.File("install"));

    private string Staging => Paths.StagingFolder(NewVersion);

    private string ZipFileInFeed => Path.Combine(Feed, UpdateProduct.ZipName(NewVersion, test: true));

    private string DownloadedZip => Path.Combine(Paths.DownloadFolder(NewVersion), UpdateProduct.ZipName(NewVersion, test: true));

    [Fact]
    public async Task A_valid_release_is_verified_and_extracted()
    {
        BuildRelease();

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.None, result.Problem);
        Assert.Equal(NewVersion, result.Update!.Version);
        Assert.Equal(Staging, result.Update.StagingFolder);
        AssertStagingIsTheNewPackage();
        Assert.Equal(["locales", Exe], File.ReadAllLines(Path.Combine(Staging, ListName)));
        Assert.False(Directory.Exists(Staging + ".new"));
        Assert.Empty(_log.Warnings);
        Assert.Empty(_log.Errors);
    }

    [Fact]
    public async Task Without_a_signature_or_a_key_there_is_no_package()
    {
        BuildRelease(sign: false);
        Assert.Equal(UpdateProblem.NoSignedPackage, (await PrepareAsync()).Problem);

        BuildRelease();
        Assert.Equal(UpdateProblem.NoSignedPackage, (await PrepareAsync(keys: ["", ""])).Problem);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task A_changed_manifest_has_an_invalid_signature()
    {
        BuildRelease();
        var manifestFile = Path.Combine(Feed, UpdateProduct.ManifestName);
        File.WriteAllText(manifestFile, File.ReadAllText(manifestFile).Replace("\"1.2.0\"", "\"1.2.1\""));
        LocalFeed.Write(Feed, NewVersion);

        Assert.Equal(UpdateProblem.BadSignature, (await PrepareAsync()).Problem);
    }

    [Fact]
    public async Task A_manifest_that_is_too_large_is_invalid()
    {
        BuildRelease();
        File.WriteAllBytes(Path.Combine(Feed, UpdateProduct.ManifestName), new byte[64 * 1024 + 1]);
        LocalFeed.Write(Feed, NewVersion);

        Assert.Equal(UpdateProblem.InvalidManifest, (await PrepareAsync()).Problem);
    }

    [Fact]
    public async Task An_old_signed_package_under_a_new_tag_is_refused()
    {
        BuildRelease(tag: new AppVersion(9, 9, 9));

        Assert.Equal(UpdateProblem.VersionMismatch, (await PrepareAsync()).Problem);
    }

    [Fact]
    public async Task A_swapped_zip_of_the_same_size_fails_the_hash()
    {
        BuildRelease();
        var bytes = File.ReadAllBytes(ZipFileInFeed);
        bytes[^30] ^= 0xFF;
        File.WriteAllBytes(ZipFileInFeed, bytes);

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.HashMismatch, result.Problem);
        Assert.False(Directory.Exists(Staging));
    }

    [Fact]
    public async Task A_leftover_staging_folder_is_replaced()
    {
        BuildRelease();
        Directory.CreateDirectory(Staging);
        File.WriteAllText(Path.Combine(Staging, "old.dll"), "left over");
        Directory.CreateDirectory(Staging + ".new");
        File.WriteAllText(Path.Combine(Staging + ".new", "half.dll"), "left over");

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.None, result.Problem);
        AssertStagingIsTheNewPackage();
        result.Update!.Dispose();
        await AssertOnlyStagingRemainsAsync();
    }

    [Fact]
    public async Task A_zip_with_a_path_outside_is_not_extracted()
    {
        BuildRelease(changeZip: archive => Add(archive, "../../evil.txt"));

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.InvalidPackage, result.Problem);
        Assert.Empty(Directory.GetFiles(_temp.Path, "evil.txt", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(Staging));
        Assert.False(Directory.Exists(Staging + ".new"));
    }

    [Fact]
    public async Task A_path_into_a_folder_with_a_similar_name_is_outside_too()
    {
        BuildRelease(changeZip: archive => Add(archive, "../staging.new-evil/evil.txt"));

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.InvalidPackage, result.Problem);
        Assert.Empty(Directory.GetFiles(_temp.Path, "evil.txt", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("TotalWarModTool.exe:evil")]
    [InlineData("C:evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("locales/a\0b.txt")]
    [InlineData("good.dll.")]
    // Below the top level, where the comparison with the list does not look.
    [InlineData("locales/good.dll.")]
    [InlineData("locales/good.dll ")]
    [InlineData("locales./good.dll")]
    public async Task An_entry_with_a_name_that_is_not_plain_is_refused(string name)
    {
        BuildRelease(changeZip: archive => Add(archive, name));

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.InvalidPackage, result.Problem);
        Assert.False(Directory.Exists(Staging));
        Assert.False(Directory.Exists(Staging + ".new"));
    }

    [Fact]
    public async Task Two_entries_for_the_same_file_are_refused()
    {
        BuildRelease(changeZip: archive => Add(archive, "locales/DE.JSON"));

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.InvalidPackage, result.Problem);
        Assert.False(Directory.Exists(Staging));
        Assert.False(Directory.Exists(Staging + ".new"));
    }

    [Fact]
    public async Task A_signed_file_that_is_no_zip_is_an_invalid_package()
    {
        BuildRelease(package: "no zip at all"u8.ToArray());

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.InvalidPackage, result.Problem);
        Assert.False(Directory.Exists(Staging));
        Assert.False(Directory.Exists(Staging + ".new"));
        Assert.False(UpdateLock.IsHeld(Paths));
    }

    [Fact]
    public async Task A_missing_file_in_the_feed_is_a_network_problem()
    {
        BuildRelease();
        var release = Release();
        File.Delete(ZipFileInFeed);

        var result = await Track(Preparer().PrepareAsync(release, Installed, null, CancellationToken.None));

        Assert.Equal(UpdateProblem.Network, result.Problem);
    }

    [Fact]
    public async Task A_second_window_does_not_touch_the_staging_folder()
    {
        BuildRelease();
        Directory.CreateDirectory(Staging);
        var marker = Path.Combine(Staging, "marker.txt");
        File.WriteAllText(marker, "first window");
        using var held = UpdateLock.TryAcquire(Paths);

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.AlreadyRunning, result.Problem);
        Assert.Null(result.Update);
        Assert.True(File.Exists(marker));
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task A_prepared_update_keeps_a_second_window_out_until_it_is_disposed()
    {
        BuildRelease();
        var first = await PrepareAsync();
        var marker = Path.Combine(Staging, "marker.txt");
        File.WriteAllText(marker, "first window");

        Assert.Equal(UpdateProblem.AlreadyRunning, (await PrepareAsync()).Problem);
        Assert.True(File.Exists(marker));

        first.Update!.Dispose();
        _requests.Clear();
        var second = await PrepareAsync();

        Assert.Equal(UpdateProblem.None, second.Problem);
        Assert.DoesNotContain(_requests, request => request.EndsWith(".zip", StringComparison.Ordinal));
        AssertStagingIsTheNewPackage();

        // Disposing the first one again must not take the lock away from the second.
        first.Update.Dispose();
        Assert.True(UpdateLock.IsHeld(Paths));
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("network")]
    [InlineData("cancelled")]
    [InlineData("unexpected")]
    public async Task A_failed_or_cancelled_preparation_frees_the_lock(string ending)
    {
        BuildRelease();
        using var cancellation = new CancellationTokenSource();
        var release = Release();
        HttpMessageHandler? handler = null;
        switch (ending)
        {
            case "refused":
                File.WriteAllText(Path.Combine(Feed, UpdateProduct.SignatureName), "no signature");
                break;
            case "network":
                handler = FakeHttpHandler.Throwing(new HttpRequestException("offline"));
                break;
            case "cancelled":
                cancellation.Cancel();
                break;
            default:
                handler = FakeHttpHandler.Throwing(new InvalidOperationException("surprise"));
                break;
        }

        var preparer = Preparer(handler);
        Task<PrepareResult> Prepare() => preparer.PrepareAsync(release, Installed, null, cancellation.Token);

        switch (ending)
        {
            case "refused":
                Assert.Equal(UpdateProblem.BadSignature, (await Prepare()).Problem);
                break;
            case "network":
                Assert.Equal(UpdateProblem.Network, (await Prepare()).Problem);
                break;
            case "cancelled":
                await Assert.ThrowsAnyAsync<OperationCanceledException>(Prepare);
                break;
            default:
                await Assert.ThrowsAsync<InvalidOperationException>(Prepare);
                break;
        }

        Assert.False(UpdateLock.IsHeld(Paths));
    }

    [Fact]
    public async Task A_timeout_is_a_network_problem()
    {
        BuildRelease();

        var result = await Track(Preparer(FakeHttpHandler.Throwing(new TaskCanceledException()))
            .PrepareAsync(Release(), Installed, null, CancellationToken.None));

        Assert.Equal(UpdateProblem.Network, result.Problem);
    }

    [Fact]
    public async Task A_file_where_the_own_folder_belongs_is_a_file_error()
    {
        BuildRelease();
        Directory.CreateDirectory(_temp.File("updates"));
        File.WriteAllText(Paths.OwnFolder, "in the way");

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.FileError, result.Problem);
        Assert.NotNull(result.Detail);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task A_test_package_is_refused_by_a_released_app()
    {
        BuildRelease();

        var result = await PrepareAsync(allowTestPackages: false);

        Assert.Equal(UpdateProblem.TestPackage, result.Problem);
        Assert.DoesNotContain(_requests, request => request.EndsWith(".zip", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_package_signed_with_the_spare_key_is_prepared()
    {
        BuildRelease(signingKey: SpareKey.PrivateKey);

        var result = await PrepareAsync(keys: [Key.PublicKey, SpareKey.PublicKey]);

        Assert.Equal(UpdateProblem.None, result.Problem);
    }

    [Theory]
    [InlineData("extra file")]
    [InlineData("missing file")]
    [InlineData("missing exe")]
    [InlineData("missing list")]
    public async Task The_top_level_must_match_the_list(string fault)
    {
        BuildRelease(
            // Removed before packing, so that the list does not name it either.
            withExe: fault != "missing exe",
            changeZip: archive =>
            {
                switch (fault)
                {
                    case "extra file":
                        Add(archive, "extra.dll");
                        break;
                    case "missing file":
                        archive.GetEntry("locales/de.json")!.Delete();
                        break;
                    case "missing list":
                        archive.GetEntry(ListName)!.Delete();
                        break;
                }
            });

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.InvalidPackage, result.Problem);
        Assert.False(Directory.Exists(Staging));
        Assert.False(Directory.Exists(Staging + ".new"));
    }

    [Fact]
    public async Task Cancelling_while_extracting_leaves_no_half_folder()
    {
        BuildRelease();
        using var cancellation = new CancellationTokenSource();
        var progress = new CancelWhenExtracting(cancellation);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Track(Preparer().PrepareAsync(Release(), Installed, progress, cancellation.Token)));

        Assert.Equal(1, progress.ExtractReports);
        Assert.False(Directory.Exists(Staging));
        Assert.False(Directory.Exists(Staging + ".new"));
        Assert.True(File.Exists(DownloadedZip));
        Assert.False(UpdateLock.IsHeld(Paths));
    }

    [Fact]
    public async Task A_staging_folder_with_a_running_program_is_replaced_as_a_whole()
    {
        BuildRelease();
        using var program = new RunningProgram(Staging);
        File.WriteAllText(Path.Combine(Staging, "old.dll"), "old");

        var result = await PrepareAsync();

        Assert.Equal(UpdateProblem.None, result.Problem);
        Assert.True(program.IsRunning);
        AssertStagingIsTheNewPackage();
    }

    [Fact]
    public async Task A_folder_that_cannot_be_deleted_does_not_block_later_attempts()
    {
        BuildRelease();
        using var program = new RunningProgram(Staging);
        // A file the program has not opened: it must not disappear under its feet.
        File.WriteAllText(Path.Combine(Staging, "helper.dll"), "helper");
        var old = Staging + ".old";
        (await PrepareAsync()).Update!.Dispose();
        AssertComplete(old);

        var second = await PrepareAsync();

        Assert.Equal(UpdateProblem.None, second.Problem);
        AssertStagingIsTheNewPackage();
        AssertComplete(old);
        second.Update!.Dispose();

        program.Dispose();
        var third = await PrepareAsync();
        Assert.Equal(UpdateProblem.None, third.Problem);
        third.Update!.Dispose();
        await AssertOnlyStagingRemainsAsync();
    }

    // The preparer tries once to delete an old folder, and Windows or a virus scanner may hold a file for a moment. Every round is one more
    // attempt of the user.
    private async Task AssertOnlyStagingRemainsAsync()
    {
        string[] Folders() => Directory.GetDirectories(Paths.VersionFolder(NewVersion), "staging*");
        for (var round = 0; round < 100 && Folders().Length > 1; round++)
        {
            await Task.Delay(50);
            (await PrepareAsync()).Update!.Dispose();
        }

        Assert.Equal([Staging], Folders());
    }

    private static void AssertComplete(string folder) => Assert.Equal(
        [Exe, "helper.dll"],
        Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));

    private void AssertStagingIsTheNewPackage()
    {
        var files = Directory.GetFiles(Staging, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Staging, file))
            .Order(StringComparer.Ordinal);
        Assert.Equal(new[] { Exe, Path.Combine("locales", "de.json"), ListName }.Order(StringComparer.Ordinal), files);
        Assert.Equal("exe 1.2.0", File.ReadAllText(Path.Combine(Staging, Exe)));
    }

    /// <summary>Builds a complete release of a test feed in the feed folder.</summary>
    private void BuildRelease(AppVersion? tag = null, bool sign = true, byte[]? signingKey = null, bool withExe = true,
        Action<ZipArchive>? changeZip = null, byte[]? package = null)
    {
        var app = _temp.File("app");
        foreach (var folder in new[] { app, Feed })
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        Directory.CreateDirectory(Path.Combine(app, "locales"));
        Directory.CreateDirectory(Feed);
        if (withExe)
        {
            File.WriteAllText(Path.Combine(app, Exe), "exe 1.2.0");
        }

        File.WriteAllText(Path.Combine(app, "locales", "de.json"), "{}");
        ReleasePackaging.CreateZip(app, ZipFileInFeed);
        if (changeZip is not null)
        {
            using var archive = ZipFile.Open(ZipFileInFeed, ZipArchiveMode.Update);
            changeZip(archive);
        }

        if (package is not null)
        {
            File.WriteAllBytes(ZipFileInFeed, package);
        }

        var manifest = UpdateManifest.Create(ZipFileInFeed, NewVersion, test: true).ToJson();
        File.WriteAllBytes(Path.Combine(Feed, UpdateProduct.ManifestName), manifest);
        if (sign)
        {
            File.WriteAllText(Path.Combine(Feed, UpdateProduct.SignatureName),
                ManifestSignature.Sign(manifest, signingKey ?? Key.PrivateKey, "test"));
        }

        LocalFeed.Write(Feed, tag ?? NewVersion);
    }

    private static void Add(ZipArchive archive, string name)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write("added");
    }

    private ReleaseInfo Release() => ReleaseParser.Parse(File.ReadAllBytes(Path.Combine(Feed, LocalFeed.ReleaseFile)))!;

    private UpdatePreparer Preparer(HttpMessageHandler? handler = null, string[]? keys = null, bool allowTestPackages = true)
    {
        var client = new HttpClient(handler ?? new RecordingHandler(new LocalFeedHandler(Feed), _requests));
        return new UpdatePreparer(
            new UpdateDownloader(client, Installed), Paths, keys ?? [Key.PublicKey], allowTestPackages, _log);
    }

    private Task<PrepareResult> PrepareAsync(string[]? keys = null, bool allowTestPackages = true) =>
        Track(Preparer(keys: keys, allowTestPackages: allowTestPackages)
            .PrepareAsync(Release(), Installed, null, CancellationToken.None));

    /// <summary>Remembers every prepared update, so that its lock is released at the end of the test.</summary>
    private async Task<PrepareResult> Track(Task<PrepareResult> preparation)
    {
        var result = await preparation;
        if (result.Update is not null)
        {
            _prepared.Add(result.Update);
        }

        return result;
    }

    private sealed class RecordingHandler(HttpMessageHandler inner, List<string> requests) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class CancelWhenExtracting(CancellationTokenSource cancellation) : IProgress<OperationProgress>
    {
        public int ExtractReports { get; private set; }

        public void Report(OperationProgress value)
        {
            if (value.Total is null)
            {
                ExtractReports++;
                cancellation.Cancel();
            }
        }
    }
}
