using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>Nothing but the built package and the checked commit gets out, whatever the machine or somebody else does.</summary>
public sealed class ReleaseRunPublishPackageTests : ReleaseRunPublishTestBase
{
    [Fact]
    public async Task Followed_tags_do_not_go_along()
    {
        var parent = PublicCommitObject("Release v0.2.0");
        Publish(parent);
        _repo.Git("tag", "-a", "private-note", parent, "-m", "privat@example.com");
        _repo.Git("config", "push.followTags", "true");
        var run = await SignedRun();

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));

        var commit = _repo.Git("-C", Bare, "rev-parse", "main")[0];
        Assert.Equal([$"refs/heads/main {commit}", $"refs/tags/v0.4.0 {commit}"], Refs(Bare));
    }

    [Fact]
    public async Task Signed_tags_configured_on_the_machine_open_no_editor()
    {
        _repo.Git("config", "tag.gpgSign", "true");
        _repo.Git("config", "core.editor", "false");
        _repo.Git("config", "gpg.program", "false");
        var run = await SignedRun();

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));
    }

    // The first key is lost: the file at its place is the spare one.
    [Fact]
    public async Task A_package_signed_with_the_spare_key_is_accepted()
    {
        _runner.AppKeys = ["a lost key", TestKeys.PublicKey];
        var run = await SignedRun(change: options => options with { PublicKey = "a lost key", SparePublicKey = TestKeys.PublicKey });

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));
    }

    private static void Damage(string output, string how)
    {
        var zip = Path.Combine(output, UpdateProduct.ZipName(new AppVersion(0, 4, 0)));
        switch (how)
        {
            case "zip deleted":
                File.Delete(zip);
                break;
            case "zip changed":
                var bytes = File.ReadAllBytes(zip);
                bytes[^1] ^= 1;
                File.WriteAllBytes(zip, bytes);
                break;
            case "manifest changed":
                File.AppendAllText(Path.Combine(output, UpdateProduct.ManifestName), " ");
                break;
            default:
                File.Delete(Path.Combine(output, UpdateProduct.SignatureName));
                break;
        }
    }

    [Theory]
    [InlineData("zip deleted")]
    [InlineData("zip changed")]
    [InlineData("manifest changed")]
    [InlineData("signature deleted")]
    public async Task A_damaged_package_is_not_published(string how)
    {
        var run = await SignedRun();
        Damage(Output(), how);

        AssertStartedOver(await run.PublishAsync(CancellationToken.None));

        Assert.Contains(_log, line => line.StartsWith("FEHLER: ", StringComparison.Ordinal) && line.Contains("Paket"));
        Assert.Empty(run.Files);
    }

    [Fact]
    public async Task A_package_damaged_during_publishing_is_not_committed()
    {
        var run = await SignedRun();
        Before("commit-tree", () => Damage(Output(), "zip changed"));

        AssertStartedOver(await run.PublishAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("verwerfen und neu bauen")]
    [InlineData("Abgebrochen.")]
    public async Task A_log_that_throws_does_not_keep_the_run_from_being_reverted(string message)
    {
        var run = await SignedRun();
        using var cancellation = new CancellationTokenSource();
        if (message == "Abgebrochen.")
        {
            Before("ls-remote", cancellation.Cancel);
        }
        else
        {
            Damage(Output(), "zip deleted");
        }

        run.Log += line =>
        {
            if (line.Contains(message))
            {
                throw new InvalidOperationException("window closed");
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => run.PublishAsync(cancellation.Token));

        Assert.Contains("0.3.0", File.ReadAllText(PropsFile));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_public_branch_that_moved_is_not_overwritten(bool existed)
    {
        var first = PublicCommitObject("Release v0.2.0");
        Publish(first);
        if (existed)
        {
            _repo.Git("update-ref", "refs/heads/public", first);
        }

        var other = PublicCommitObject("Release v0.3.0");
        var run = await SignedRun();
        Before("commit", () => _repo.Git("update-ref", "refs/heads/public", other));

        Assert.Equal(PublishResult.PushIncomplete, await run.PublishAsync(CancellationToken.None));

        Assert.Equal([other], _repo.Git("rev-parse", "refs/heads/public"));
        Assert.Empty(Pushes);
        var old = existed ? first : new string('0', 40);
        Assert.StartsWith("git update-ref refs/heads/public ", Listed()[0]);
        Assert.EndsWith(" " + old, Listed()[0]);
        Assert.Contains("Einzeln ausführen und beim ersten Fehler aufhören.", _log);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_or_cancelled_release_page_says_to_look_for_a_draft_first(bool cancelled)
    {
        var run = await SignedRun();
        _runner.Respond = (_, arguments) => arguments[0] != "release" ? null
            : cancelled ? throw new OperationCanceledException() : new CommandResult(1, []);

        Assert.Equal(PublishResult.PageMissing, await run.PublishAsync(CancellationToken.None));

        var hint = Assert.Single(_log, line => line.Contains($"https://github.com/{PublicRepository}/releases"));
        Assert.Contains("Entwurf", hint);
        Assert.Contains("löschen", hint);
    }

    [Fact]
    public async Task The_test_git_ignores_the_settings_of_the_machine()
    {
        var run = await SignedRun();

        var settings = _repo.Git("config", "--list", "--show-origin");

        Assert.NotNull(run);
        Assert.All(settings, line => Assert.StartsWith("file:.git/config", line));
    }

    [Fact]
    public async Task A_package_changed_after_the_push_is_not_uploaded()
    {
        var run = await SignedRun();
        _runner.Respond = (_, arguments) => arguments[0] == "release" ? new CommandResult(1, []) : null;
        Assert.Equal(PublishResult.PageMissing, await run.PublishAsync(CancellationToken.None));
        Damage(Output(), "zip changed");
        _runner.Respond = null;
        _runner.Calls.Clear();
        _log.Clear();

        Assert.False(await run.RetryReleasePageAsync(CancellationToken.None));

        Assert.Empty(_runner.Calls);
        Assert.Empty(Listed());
        var line = Assert.Single(_log, text => text.StartsWith("FEHLER: ", StringComparison.Ordinal));
        Assert.Contains("nicht hochladen", line);
        Assert.Contains("höhere Version", line);
        Assert.Equal((ReleaseStep.GitHubRelease, StepState.Failed), _steps[^1]);
    }

    [Fact]
    public async Task A_package_changed_during_the_push_leaves_only_the_page_missing()
    {
        var run = await SignedRun();
        Before("push", () => Damage(Output(), "zip changed"));

        Assert.Equal(PublishResult.PageMissing, await run.PublishAsync(CancellationToken.None));

        Assert.Empty(Gh);
        Assert.Empty(Listed());
    }

    // With log.showSignature the signature check would stand in front of every parsed answer.
    [Fact]
    public async Task Every_parsed_git_log_leaves_the_signature_out()
    {
        Assert.Equal(PublishResult.Published, await (await SignedRun()).PublishAsync(CancellationToken.None));
        _repo.Git("-C", Bare, "update-ref", "-d", "refs/heads/main");
        _repo.Git("-C", Bare, "update-ref", "-d", "refs/tags/v0.4.0");
        AddEntry("b");

        Assert.Equal(PublishResult.Published, await (await SignedRun("0.5.0")).PublishAsync(CancellationToken.None));

        var logs = _runner.Calls.Where(call => call.Program == "git" && call.Arguments[0] is "log" or "show").ToList();
        foreach (var format in new[] { "--format=%an", "--format=%B", "--format=%H|%P|%s" })
        {
            Assert.Contains(logs, call => call.Arguments.Any(argument => argument.StartsWith(format, StringComparison.Ordinal)));
        }

        Assert.All(logs, call => Assert.Contains("--no-show-signature", call.Arguments));
    }
}
