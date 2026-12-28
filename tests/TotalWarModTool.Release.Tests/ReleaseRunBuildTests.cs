using System.ComponentModel;
using System.Text;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>Build, package and signature. Neither git nor dotnet is started.</summary>
public sealed class ReleaseRunBuildTests : IDisposable
{
    private const string Props = "<Project>\r\n  <PropertyGroup>\r\n    <Version>0.3.0</Version>\r\n  </PropertyGroup>\r\n</Project>\r\n";

    private const string ChangelogText = "Unreleased\r\nNew\r\n- a\r\nChanged\r\nFixed\r\n- umlauts äöü\r\n\r\nv0.3.0 (25.09.2026)\r\nNew\r\n- old\r\n";

    private const string Head = "1111111111111111111111111111111111111111";

    private static readonly AppVersion V040 = new(0, 4, 0);

    private readonly TempDir _dir = new();

    private readonly FakeCommandRunner _runner = new(offline: true);

    private readonly List<string> _log = [];

    private readonly List<(ReleaseStep Step, StepState State)> _steps = [];

    public ReleaseRunBuildTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.Changelog)!);
        File.WriteAllText(Paths.VersionFile, Props);
        File.WriteAllText(Paths.Changelog, ChangelogText);
        File.WriteAllBytes(KeyFile, TestKeys.PrivateKey);
        _runner.Respond = Answer;
    }

    public void Dispose() => _dir.Dispose();

    private ReleasePaths Paths => new(Path.Combine(_dir.Path, "repo with space"));

    private string KeyFile => _dir.File("release-key.p8");

    private string Output => Paths.OutputFor(V040, localFeed: false);

    private string Zip => Path.Combine(Output, UpdateProduct.ZipName(V040));

    private static CommandResult? Answer(string program, IReadOnlyList<string> arguments) => (program, arguments[0]) switch
    {
        ("git", "config") => new CommandResult(0, ["privat@example.com"]),
        ("git", "remote") => new CommandResult(0, ["https://github.com/alice/private-repo.git"]),
        ("git", "rev-parse") => new CommandResult(0, [Head]),
        _ => null,
    };

    private void Override(Func<string, IReadOnlyList<string>, CommandResult?> first) =>
        _runner.Respond = (program, arguments) => first(program, arguments) ?? Answer(program, arguments);

    private ReleaseRun Run(string? localFeed = null, string? publicKey = null, string spareKey = "")
    {
        var options = new ReleaseOptions(
            Paths,
            V040,
            Changelog.UnreleasedBlock(ChangelogText),
            localFeed,
            new DateOnly(2026, 9, 27),
            KeyFile,
            publicKey ?? TestKeys.PublicKey,
            spareKey,
            "alice/public-tool",
            null,
            @"C:\Users\alice",
            DateTime.MaxValue);
        var run = new ReleaseRun(options, _runner);
        run.Log += _log.Add;
        run.StepChanged += (step, state) => _steps.Add((step, state));
        return run;
    }

    private IEnumerable<FakeCall> Dotnet => _runner.Calls.Where(call => call.Program == "dotnet");

    private void AssertFilesUntouched()
    {
        Assert.Equal(Encoding.UTF8.GetBytes(Props), File.ReadAllBytes(Paths.VersionFile));
        Assert.Equal(Encoding.UTF8.GetBytes(ChangelogText), File.ReadAllBytes(Paths.Changelog));
    }

    [Fact]
    public async Task Build_tests_and_publish_run_with_the_same_properties()
    {
        var run = Run();

        Assert.True(await run.BuildAsync(CancellationToken.None));

        var build = Paths.BuildFolderFor(V040, localFeed: false);
        var app = Paths.AppFolderFor(V040, localFeed: false);
        var shared = $"-p:Version=0.4.0 -p:PathMap={Paths.Root}=/_ -p:EnableSourceLink=false -p:IncludeSourceRevisionInInformationalVersion=false"
            + " -p:DebugType=portable -p:EmbedAllSources=false";
        Assert.Equal(
            new[]
            {
                $"dotnet build TotalWarModTool.slnx -c Release --artifacts-path {build} {shared}",
                $"dotnet test TotalWarModTool.slnx -c Release --no-build --artifacts-path {build}",
                $"dotnet publish src/TotalWarModTool.App -c Release -r win-x64 --self-contained true --artifacts-path {build} {shared} -o {app}",
            },
            Dotnet.Select(call => call.Line));
        Assert.Contains("<Version>0.4.0</Version>", File.ReadAllText(Paths.VersionFile));
        Assert.StartsWith(Changelog.EmptyUnreleased + "\r\nv0.4.0 (27.09.2026)", File.ReadAllText(Paths.Changelog));
        Assert.Equal("New\r\n- a\r\nFixed\r\n- umlauts äöü\r\n", run.Notes);
        Assert.Equal(Head, run.BuiltFrom);
        var manifest = UpdateManifest.Parse(File.ReadAllBytes(Path.Combine(Output, UpdateProduct.ManifestName)));
        Assert.Equal(UpdateManifest.Create(Zip, V040), manifest);
        Assert.Equal(
            new[] { ReleaseStep.Build, ReleaseStep.Tests, ReleaseStep.Publish, ReleaseStep.Package },
            _steps.Where(step => step.State == StepState.Ok).Select(step => step.Step));
        Assert.Empty(Directory.EnumerateFiles(Paths.Root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task The_tests_run_without_game_data()
    {
        Assert.True(await Run().BuildAsync(CancellationToken.None));

        var environment = Dotnet.Single(call => call.Arguments[0] == "test").Environment!;
        Assert.Null(environment["TWMT_WH3_DIR"]);
        Assert.Null(environment["TWMT_RPFM_CLI"]);
        Assert.Equal("en", environment["DOTNET_CLI_UI_LANGUAGE"]);
        var warning = _log.IndexOf("Die App-Tests öffnen gleich Fenster. Bitte so lange nicht klicken oder tippen.");
        Assert.InRange(warning, 0, _log.FindIndex(line => line.StartsWith("> dotnet test", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(
        "Passed!  - Failed:     0, Passed:    40, Skipped:    13, Total:    53|Passed!  - Failed:     0, Passed:     7, Skipped:     2, Total:     9",
        "15 Tests übersprungen (ohne Spieldaten).")]
    [InlineData("Passed!", "Zahl der übersprungenen Tests nicht erkannt.")]
    public async Task The_skipped_tests_are_summed_up(string output, string expected)
    {
        Override((program, arguments) => program == "dotnet" && arguments[0] == "test" ? new CommandResult(0, output.Split('|')) : null);

        Assert.True(await Run().BuildAsync(CancellationToken.None));

        Assert.Contains(expected, _log);
    }

    [Theory]
    [InlineData("build", ReleaseStep.Build)]
    [InlineData("test", ReleaseStep.Tests)]
    [InlineData("publish", ReleaseStep.Publish)]
    public async Task A_failing_command_fails_its_step_and_reverts(string command, ReleaseStep failed)
    {
        Override((program, arguments) => program == "dotnet" && arguments[0] == command ? new CommandResult(1, []) : null);

        Assert.False(await Run().BuildAsync(CancellationToken.None));

        Assert.Equal([failed], _steps.Where(step => step.State == StepState.Failed).Select(step => step.Step));
        AssertFilesUntouched();
    }

    [Fact]
    public async Task Cancelling_reverts()
    {
        Override((program, arguments) => program == "dotnet" && arguments[0] == "test" ? throw new OperationCanceledException() : null);

        Assert.False(await Run().BuildAsync(CancellationToken.None));

        Assert.Contains("Abgebrochen.", _log);
        AssertFilesUntouched();
    }

    [Fact]
    public async Task A_program_that_cannot_start_fails_and_reverts()
    {
        Override((program, _) => program == "dotnet" ? throw new Win32Exception(2) : null);

        Assert.False(await Run().BuildAsync(CancellationToken.None));

        Assert.Contains((ReleaseStep.Build, StepState.Failed), _steps);
        AssertFilesUntouched();
    }

    [Fact]
    public async Task Unreadable_private_marks_fail_before_anything_is_written()
    {
        Override((_, arguments) => arguments[0] == "config" ? new CommandResult(128, []) : null);

        Assert.False(await Run().BuildAsync(CancellationToken.None));

        Assert.Empty(Dotnet);
        AssertFilesUntouched();
    }

    [Theory]
    [InlineData("TotalWarModTool.exe")]
    [InlineData("TotalWarModTool.pdb")]
    public async Task A_package_without_exe_or_pdb_fails(string missing)
    {
        Override((program, arguments) =>
        {
            if (program != "dotnet" || arguments[0] != "publish")
            {
                return null;
            }

            var app = Directory.CreateDirectory(Paths.AppFolderFor(V040, localFeed: false)).FullName;
            foreach (var name in new[] { "TotalWarModTool.exe", "TotalWarModTool.pdb" }.Where(name => name != missing))
            {
                File.WriteAllBytes(Path.Combine(app, name), TestPdb.Create("/_/src/App.cs"));
            }

            return new CommandResult(0, []);
        });

        Assert.False(await Run().BuildAsync(CancellationToken.None));

        Assert.Contains(_log, line => line.StartsWith("FEHLER: ", StringComparison.Ordinal) && line.Contains(missing));
        Assert.False(File.Exists(Zip));
        AssertFilesUntouched();
    }

    [Fact]
    public async Task A_private_mark_in_the_package_fails_and_reverts()
    {
        _runner.AppPdb = TestPdb.Create(@"C:\Users\alice\mods\App.cs");

        Assert.False(await Run().BuildAsync(CancellationToken.None));

        Assert.Contains(_log, line => line.Contains("TotalWarModTool.pdb: Benutzerpfad"));
        Assert.Contains((ReleaseStep.Package, StepState.Failed), _steps);
        Assert.False(File.Exists(Zip));
        AssertFilesUntouched();
    }

    [Fact]
    public async Task A_pdb_that_cannot_be_searched_fails_and_reverts()
    {
        _runner.AppPdb = Encoding.UTF8.GetBytes("not a portable pdb");

        Assert.False(await Run().BuildAsync(CancellationToken.None));

        Assert.Contains((ReleaseStep.Package, StepState.Failed), _steps);
        Assert.False(File.Exists(Zip));
        AssertFilesUntouched();
    }

    // A publish of its own, for an update library the fake runner cannot write; null leaves the library out.
    private void PublishWithLibrary(byte[]? library) => Override((program, arguments) =>
    {
        if (program != "dotnet" || arguments[0] != "publish")
        {
            return null;
        }

        var app = Directory.CreateDirectory(arguments[arguments.ToList().IndexOf("-o") + 1]).FullName;
        File.WriteAllText(Path.Combine(app, UpdateProduct.ExecutableName), "exe");
        File.WriteAllBytes(Path.Combine(app, "TotalWarModTool.pdb"), TestPdb.Create("/_/src/App.cs"));
        if (library is not null)
        {
            File.WriteAllBytes(Path.Combine(app, "TotalWarModTool.Updates.dll"), library);
        }

        return new CommandResult(0, []);
    });

    private void AssertPackageRefused(bool localFeed, string line)
    {
        Assert.Contains(line, _log);
        Assert.Single(_log, entry => entry.StartsWith("FEHLER: ", StringComparison.Ordinal));
        Assert.Equal([ReleaseStep.Package], _steps.Where(step => step.State == StepState.Failed).Select(step => step.Step));
        var zip = Path.Combine(Paths.OutputFor(V040, localFeed), UpdateProduct.ZipName(V040, localFeed));
        Assert.False(File.Exists(zip));
        AssertFilesUntouched();
    }

    private static string UnknownKey(string which) =>
        $"FEHLER: Die gebaute App kennt {which} nicht, mit dem dieses Werkzeug prüft. Sie würde das nächste Update ablehnen. "
        + "Werkzeug schließen, build-release-tool.bat ausführen, neu starten.";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_package_whose_app_knows_another_key_is_refused(bool localFeed)
    {
        _runner.AppKeys = ["another key"];

        Assert.False(await Run(localFeed ? _dir.File("feed") : null).BuildAsync(CancellationToken.None));

        AssertPackageRefused(localFeed, UnknownKey("den ersten Schlüssel"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_missing_spare_key_in_the_app_is_refused(bool localFeed)
    {
        var run = Run(localFeed ? _dir.File("feed") : null, spareKey: "the spare key");

        Assert.False(await run.BuildAsync(CancellationToken.None));

        AssertPackageRefused(localFeed, UnknownKey("den Ersatzschlüssel"));
    }

    [Fact]
    public async Task The_key_is_found_at_an_odd_position()
    {
        PublishWithLibrary([0, .. Encoding.Unicode.GetBytes(TestKeys.PublicKey)]);

        Assert.True(await Run().BuildAsync(CancellationToken.None), string.Join('\n', _log));
    }

    [Fact]
    public async Task An_empty_spare_key_is_not_searched()
    {
        _runner.AppKeys = [TestKeys.PublicKey];

        Assert.True(await Run(spareKey: " ").BuildAsync(CancellationToken.None), string.Join('\n', _log));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_package_without_the_update_library_is_refused(bool localFeed)
    {
        PublishWithLibrary(null);

        Assert.False(await Run(localFeed ? _dir.File("feed") : null).BuildAsync(CancellationToken.None));

        var app = Paths.AppFolderFor(V040, localFeed);
        AssertPackageRefused(localFeed, $"FEHLER: TotalWarModTool.Updates.dll fehlt in {app}.");
    }

    [Theory]
    [InlineData(false, "\n")]
    [InlineData(false, "\r\n")]
    [InlineData(true, "\n")]
    [InlineData(true, "\r\n")]
    public async Task Revert_restores_the_exact_bytes(bool byteOrderMark, string newline)
    {
        byte[] Bytes(string text) => [.. byteOrderMark ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(text.Replace("\r\n", newline))];
        var props = Bytes(Props);
        var changelog = Bytes(ChangelogText);
        File.WriteAllBytes(Paths.VersionFile, props);
        File.WriteAllBytes(Paths.Changelog, changelog);
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        Assert.Equal(Bytes(Props.Replace("0.3.0", "0.4.0")), File.ReadAllBytes(Paths.VersionFile));

        run.Revert();

        Assert.Equal(props, File.ReadAllBytes(Paths.VersionFile));
        Assert.Equal(changelog, File.ReadAllBytes(Paths.Changelog));
        var lines = _log.Count;
        run.Revert();
        Assert.Equal(lines, _log.Count);
    }

    [Fact]
    public async Task Revert_keeps_a_file_somebody_changed_since()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        File.AppendAllText(Paths.Changelog, "- added by hand\r\n");
        var edited = File.ReadAllBytes(Paths.Changelog);

        run.Revert();

        Assert.Equal(edited, File.ReadAllBytes(Paths.Changelog));
        Assert.Equal(Encoding.UTF8.GetBytes(Props), File.ReadAllBytes(Paths.VersionFile));
        Assert.Single(_log, line => line.StartsWith("Changelog.txt wurde seit dem Bauen geändert", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_file_that_could_not_be_written_is_not_called_changed()
    {
        File.SetAttributes(Paths.Changelog, FileAttributes.ReadOnly);
        try
        {
            Assert.False(await Run().BuildAsync(CancellationToken.None));

            AssertFilesUntouched();
            Assert.DoesNotContain(_log, line => line.Contains("seit dem Bauen geändert"));
            Assert.Empty(Directory.EnumerateFiles(Paths.Root, "*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            File.SetAttributes(Paths.Changelog, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task Nothing_to_restore_gives_an_empty_list()
    {
        var run = Run();
        run.Revert();
        Assert.Empty(run.NotRestored);
        Assert.True(await run.BuildAsync(CancellationToken.None));

        run.Revert();

        Assert.Empty(run.NotRestored);
    }

    [Fact]
    public async Task A_restore_that_failed_and_then_succeeded_leaves_nothing_behind()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        File.SetAttributes(Paths.Changelog, FileAttributes.ReadOnly);
        try
        {
            run.Revert();
        }
        finally
        {
            File.SetAttributes(Paths.Changelog, FileAttributes.Normal);
        }

        Assert.Equal([new UnrestoredFile(Paths.Changelog, ChangedBySomeoneElse: false)], run.NotRestored);

        run.Revert();

        Assert.Empty(run.NotRestored);
        AssertFilesUntouched();
    }

    [Fact]
    public async Task A_file_somebody_else_changed_stays_listed_and_is_not_written_again()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        var written = File.ReadAllBytes(Paths.Changelog);
        File.AppendAllText(Paths.Changelog, "- added by hand\r\n");
        var expected = new UnrestoredFile(Paths.Changelog, ChangedBySomeoneElse: true);

        run.Revert();
        Assert.Equal([expected], run.NotRestored);

        // Even when it looks like the build's text again: no further attempt touches it.
        File.WriteAllBytes(Paths.Changelog, written);
        run.Revert();

        Assert.Equal([expected], run.NotRestored);
        Assert.Equal(written, File.ReadAllBytes(Paths.Changelog));
        Assert.Single(_log, line => line.Contains("bleibt stehen"));
    }

    [Fact]
    public async Task A_changed_file_leaves_the_list_once_somebody_restored_it()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        File.AppendAllText(Paths.Changelog, "- added by hand\r\n");
        run.Revert();

        File.WriteAllText(Paths.Changelog, ChangelogText);
        run.Revert();

        Assert.Empty(run.NotRestored);
    }

    [Fact]
    public async Task A_changed_file_that_is_locked_later_is_never_advised_to_be_restored()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        File.AppendAllText(Paths.Changelog, "- added by hand\r\n");
        run.Revert();
        _log.Clear();

        using (new FileStream(Paths.Changelog, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            run.Revert();
        }

        Assert.Equal([new UnrestoredFile(Paths.Changelog, ChangedBySomeoneElse: true)], run.NotRestored);
        Assert.DoesNotContain(_log, line => line.Contains("git restore"));
    }

    [Fact]
    public async Task A_deleted_file_counts_as_changed_by_somebody_else()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        File.Delete(Paths.Changelog);

        run.Revert();

        Assert.Equal([new UnrestoredFile(Paths.Changelog, ChangedBySomeoneElse: true)], run.NotRestored);
        Assert.False(File.Exists(Paths.Changelog));
    }

    [Fact]
    public async Task The_output_folder_is_emptied_before_the_build_not_after()
    {
        var stale = Path.Combine(Output, "app", "stale.dll");
        var built = Path.Combine(Paths.BuildFolderFor(V040, localFeed: false), "built.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(stale, "old");
        bool? staleSeenByBuild = null;
        Override((program, arguments) =>
        {
            if (program == "dotnet" && arguments[0] == "build")
            {
                staleSeenByBuild = File.Exists(stale);
                Directory.CreateDirectory(Path.GetDirectoryName(built)!);
                File.WriteAllText(built, "new");
            }

            return null;
        });

        Assert.True(await Run().BuildAsync(CancellationToken.None));

        Assert.False(staleSeenByBuild);
        Assert.True(File.Exists(built));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancelling_during_publish_does_not_end_as_built(bool localFeed)
    {
        using var cancellation = new CancellationTokenSource();
        Override((program, arguments) =>
        {
            if (program == "dotnet" && arguments[0] == "publish")
            {
                cancellation.Cancel();
            }

            return null;
        });

        Assert.False(await Run(localFeed ? _dir.File("feed") : null).BuildAsync(cancellation.Token));

        Assert.DoesNotContain((ReleaseStep.Package, StepState.Ok), _steps);
        AssertFilesUntouched();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancelling_during_packaging_does_not_end_as_built(bool localFeed)
    {
        using var cancellation = new CancellationTokenSource();
        var run = Run(localFeed ? _dir.File("feed") : null);
        run.Log += line =>
        {
            // Written when the manifest is done, the last thing of the package.
            if (line.Contains("SHA-256"))
            {
                cancellation.Cancel();
            }
        };

        Assert.False(await run.BuildAsync(cancellation.Token));

        Assert.DoesNotContain((ReleaseStep.Package, StepState.Ok), _steps);
        AssertFilesUntouched();
    }

    [Fact]
    public async Task A_step_handler_that_throws_does_not_skip_the_restore()
    {
        Override((program, arguments) => program == "dotnet" && arguments[0] == "test" ? new CommandResult(1, []) : null);
        var run = Run();
        run.StepChanged += (_, state) =>
        {
            if (state == StepState.Failed)
            {
                throw new InvalidOperationException("window closed");
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => run.BuildAsync(CancellationToken.None));

        AssertFilesUntouched();
    }

    [Fact]
    public async Task A_log_handler_that_throws_does_not_stop_the_restore()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        run.Log += line =>
        {
            if (line.Contains("zurückgenommen"))
            {
                throw new InvalidOperationException("window closed");
            }
        };

        run.Revert();

        AssertFilesUntouched();
    }

    [Theory]
    [InlineData("Readme/Changelog.txt", "Directory.Build.props", true)]
    [InlineData("Directory.Build.props", "Changelog", false)]
    public async Task The_manual_restore_names_only_the_file_that_failed(string locked, string notNamed, bool warnsAboutLoss)
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        var file = Path.Combine(Paths.Root, locked);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            run.Revert();
        }
        finally
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        var hint = Assert.Single(_log, line => line.Contains("git restore"));
        Assert.Contains($"git restore {locked}", hint);
        Assert.DoesNotContain(notNamed, hint);
        Assert.Equal(warnsAboutLoss, hint.Contains("verloren"));
    }

    [Fact]
    public async Task A_locked_output_folder_says_to_close_the_app()
    {
        Directory.CreateDirectory(Output);
        using var held = new FileStream(Path.Combine(Output, "running.exe"), FileMode.Create, FileAccess.Write, FileShare.None);

        Assert.False(await Run().BuildAsync(CancellationToken.None));

        Assert.Contains(_log, line => line.Contains("App schließen") && line.Contains(Output));
        Assert.Empty(Dotnet);
        AssertFilesUntouched();
    }

    [Fact]
    public async Task A_second_build_is_refused_while_the_files_of_the_first_are_rewritten()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        var changelog = File.ReadAllBytes(Paths.Changelog);
        _runner.Calls.Clear();

        Assert.False(await run.BuildAsync(CancellationToken.None));

        Assert.Empty(_runner.Calls);
        Assert.Equal(changelog, File.ReadAllBytes(Paths.Changelog));
        run.Revert();
        AssertFilesUntouched();
    }

    [Fact]
    public async Task Signing_needs_a_successful_build_of_this_run()
    {
        // The package of an earlier run is lying there.
        Assert.True(await Run(localFeed: _dir.File("feed")).BuildAsync(CancellationToken.None));
        var run = Run(localFeed: _dir.File("feed"));

        Assert.Equal(SignResult.VerifyFailed, run.Sign(TestKeys.Password));
        Override((program, arguments) => program == "dotnet" && arguments[0] == "build" ? new CommandResult(1, []) : null);
        Assert.False(await run.BuildAsync(CancellationToken.None));
        Assert.Equal(SignResult.VerifyFailed, run.Sign(TestKeys.Password));

        Assert.Empty(run.Files);
        Assert.False(File.Exists(Path.Combine(Paths.OutputFor(V040, localFeed: true), UpdateProduct.SignatureName)));
    }

    [Theory]
    [InlineData("release-output")]
    [InlineData("release-output/feed")]
    [InlineData("RELEASE-OUTPUT/0.4.0-feed")]
    [InlineData("")]
    [InlineData("..")]
    public async Task A_feed_folder_in_or_around_the_release_output_is_refused(string relative)
    {
        var feed = Path.Combine(Paths.Root, relative);
        var run = Run(localFeed: feed);
        Assert.True(await run.BuildAsync(CancellationToken.None));
        var zip = Path.Combine(Paths.OutputFor(V040, localFeed: true), UpdateProduct.ZipName(V040, test: true));

        Assert.Equal(SignResult.Ok, run.Sign(TestKeys.Password));

        Assert.Equal((ReleaseStep.LocalFeed, StepState.Failed), _steps[^1]);
        Assert.True(File.Exists(zip));
        Assert.False(File.Exists(Path.Combine(feed, LocalFeed.ReleaseFile)));
    }

    [Fact]
    public async Task A_feed_folder_beside_the_release_output_is_fine()
    {
        var run = Run(localFeed: Path.Combine(Paths.Root, "release-output-feed"));
        Assert.True(await run.BuildAsync(CancellationToken.None));

        Assert.Equal(SignResult.Ok, run.Sign(TestKeys.Password));

        Assert.Equal((ReleaseStep.LocalFeed, StepState.Ok), _steps[^1]);
    }

    [Fact]
    public async Task A_wrong_password_keeps_the_sign_step_open()
    {
        var run = Run();
        Assert.True(await run.BuildAsync(CancellationToken.None));

        Assert.Equal(SignResult.WrongPassword, run.Sign("wrong"));
        Assert.Equal((ReleaseStep.Sign, StepState.Waiting), _steps[^1]);
        Assert.Empty(run.Files);
        Assert.Equal(SignResult.Ok, run.Sign(TestKeys.Password));

        Assert.Equal(
            new[] { Zip, Path.Combine(Output, UpdateProduct.ManifestName), Path.Combine(Output, UpdateProduct.SignatureName) },
            run.Files.Select(file => file.Path));
        Assert.All(run.Files, file => Assert.Equal(new FileInfo(file.Path).Length, file.Bytes));
        Assert.True(ManifestSignature.Verify(File.ReadAllBytes(run.Files[1].Path), File.ReadAllText(run.Files[2].Path), TestKeys.PublicKey));
        Assert.DoesNotContain(_log, line => line.Contains(TestKeys.Password));
    }

    [Fact]
    public async Task A_key_that_does_not_fit_the_public_key_fails()
    {
        var other = ManifestSignature.CreateKeyPair("other").PublicKey;
        _runner.AppKeys = [other];
        var run = Run(publicKey: other);
        Assert.True(await run.BuildAsync(CancellationToken.None));

        Assert.Equal(SignResult.VerifyFailed, run.Sign(TestKeys.Password));

        Assert.Equal((ReleaseStep.Sign, StepState.Failed), _steps[^1]);
        Assert.Empty(run.Files);
    }

    [Fact]
    public async Task The_test_feed_builds_debug_without_git_and_tests_and_leaves_the_files()
    {
        var run = Run(localFeed: _dir.File("feed"));

        Assert.True(await run.BuildAsync(CancellationToken.None));

        Assert.Equal(["build", "publish"], _runner.Calls.Select(call => call.Arguments[0]));
        Assert.All(_runner.Calls, call => Assert.Contains("Debug", call.Arguments));
        Assert.Contains((ReleaseStep.Tests, StepState.Skipped), _steps);
        Assert.True(File.Exists(Path.Combine(Paths.OutputFor(V040, localFeed: true), UpdateProduct.ZipName(V040, test: true))));
        Assert.False(Directory.Exists(Output));
        AssertFilesUntouched();
    }

    [Fact]
    public async Task The_feed_replaces_only_its_own_files()
    {
        var feed = Directory.CreateDirectory(_dir.File("feed")).FullName;
        File.WriteAllText(Path.Combine(feed, "TotalWarModTool-0.1.0-win-x64.zip"), "old");
        File.WriteAllText(Path.Combine(feed, "other.txt"), "stays");
        var run = Run(localFeed: feed);
        Assert.True(await run.BuildAsync(CancellationToken.None));

        Assert.Equal(SignResult.Ok, run.Sign(TestKeys.Password));

        Assert.Equal(
            new[] { "other.txt", LocalFeed.ReleaseFile, UpdateProduct.ZipName(V040, test: true), UpdateProduct.ManifestName, UpdateProduct.SignatureName }
                .Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(feed).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal((ReleaseStep.LocalFeed, StepState.Ok), _steps[^1]);
    }

    [Fact]
    public async Task The_feed_package_is_marked_as_a_test()
    {
        var feed = _dir.File("feed");
        var run = Run(localFeed: feed);
        Assert.True(await run.BuildAsync(CancellationToken.None));

        Assert.Equal(SignResult.Ok, run.Sign(TestKeys.Password));

        var manifest = UpdateManifest.Parse(File.ReadAllBytes(Path.Combine(feed, UpdateProduct.ManifestName)));
        Assert.True(manifest!.Test);
        Assert.Equal(UpdateProduct.ZipName(V040, test: true), manifest.Asset);
        Assert.True(File.Exists(Path.Combine(feed, manifest.Asset)));
    }

    [Fact]
    public async Task A_feed_package_without_the_mark_is_replaced()
    {
        var feed = Directory.CreateDirectory(_dir.File("feed")).FullName;
        var old = Path.Combine(feed, UpdateProduct.ZipName(V040));
        File.WriteAllText(old, "old");
        var run = Run(localFeed: feed);
        Assert.True(await run.BuildAsync(CancellationToken.None));

        Assert.Equal(SignResult.Ok, run.Sign(TestKeys.Password));

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(Path.Combine(feed, UpdateProduct.ZipName(V040, test: true))));
    }

    [Fact]
    public async Task A_feed_folder_that_cannot_be_written_fails_its_step()
    {
        var feed = _dir.File("feed");
        File.WriteAllText(feed, "a file, not a folder");
        var run = Run(localFeed: feed);
        Assert.True(await run.BuildAsync(CancellationToken.None));

        Assert.Equal(SignResult.Ok, run.Sign(TestKeys.Password));

        Assert.Equal((ReleaseStep.LocalFeed, StepState.Failed), _steps[^1]);
    }
}
