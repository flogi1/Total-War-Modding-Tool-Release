using System.ComponentModel;

namespace TotalWarModTool.Release;

/// <summary>
/// One text that must not be public. <paramref name="Label"/> names it in messages; with <paramref name="WholeName"/> a hit only counts when
/// the name does not go on behind it.
/// </summary>
public sealed record PrivateMark(string Label, string Text, bool WholeName = false);

/// <summary>Texts that must never be public: the user folder, the private address, the private repository, the private commit.</summary>
public sealed record PrivateMarks(IReadOnlyList<PrivateMark> Source, IReadOnlyList<PrivateMark> Package)
{
    /// <summary>Throws InvalidDataException when git cannot be asked. An empty user.email gives no mark.</summary>
    public static async Task<PrivateMarks> ReadAsync(
        ICommandRunner runner,
        string root,
        string userProfile,
        Action<string> log,
        CancellationToken cancellation)
    {
        var source = UserFolderMarks(userProfile);

        // The answers to these two are what has to stay private: they never reach the log.
        var email = await AskAsync(["config", "user.email"], quiet: true).ConfigureAwait(false);
        if (email.ExitCode == 0)
        {
            // The public address is in every public commit and in the sources of this tool: searching for it would stop every release.
            if (FirstLine(email) is { Length: > 0 } address && !address.Equals(ReleaseProduct.PublicEmail, StringComparison.OrdinalIgnoreCase))
            {
                source.Add(new PrivateMark("private Mail-Adresse", address));
            }
        }
        else if (email.ExitCode != 1)
        {
            throw Failed("config user.email", email.ExitCode);
        }

        var origin = await AskAsync(["remote", "get-url", "origin"], quiet: true).ConfigureAwait(false);
        if (origin.ExitCode == 0)
        {
            var repository = RepositoryOf(FirstLine(origin))
                ?? throw new InvalidDataException("Aus der Adresse von origin lässt sich kein \"Besitzer/Name\" lesen.");
            source.Add(new PrivateMark("privates Repository", repository, WholeName: true));
        }
        else if (origin.ExitCode != 2)
        {
            // 2 is "no such remote".
            throw Failed("remote get-url origin", origin.ExitCode);
        }

        var head = await AskAsync(["rev-parse", "--verify", "HEAD"], quiet: false).ConfigureAwait(false);
        if (head.ExitCode != 0 || FirstLine(head).Length == 0)
        {
            throw Failed("rev-parse HEAD", head.ExitCode);
        }

        // The hash is for the package only: the build could put it into a binary.
        var package = new List<PrivateMark>(source) { new("Hash des privaten Commits", FirstLine(head)) };
        return new PrivateMarks(source, package);

        async Task<CommandResult> AskAsync(string[] arguments, bool quiet)
        {
            try
            {
                return await runner.RunAsync("git", arguments, root, null, quiet ? _ => { } : log, cancellation).ConfigureAwait(false);
            }
            catch (Win32Exception exception)
            {
                throw new InvalidDataException($"git lässt sich nicht starten: {exception.Message}", exception);
            }
        }
    }

    /// <summary>"owner/name" from https, ssh and file addresses, without ".git"; null when there are not two parts.</summary>
    public static string? RepositoryOf(string url)
    {
        var path = url.Trim();
        var scheme = path.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            // Skip the host; a file address has an empty one.
            var slash = path.IndexOf('/', scheme + 3);
            path = slash < 0 ? string.Empty : path[slash..];
        }
        else
        {
            // "user@host:owner/name" or a drive letter.
            var colon = path.IndexOf(':');
            if (colon >= 0)
            {
                path = path[(colon + 1)..];
            }
        }

        path = path.Replace('\\', '/').TrimEnd('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^4];
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(part => !part.EndsWith(':')).ToArray();
        return parts.Length < 2 ? null : $"{parts[^2]}/{parts[^1]}";
    }

    // The last two folders of the profile path, without the drive, in the three ways a path gets written.
    private static List<PrivateMark> UserFolderMarks(string userProfile)
    {
        var parts = userProfile.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Where(part => !part.EndsWith(':')).ToArray();
        if (parts.Length < 2)
        {
            throw new InvalidDataException("Der Benutzerordner hat keine zwei Ordnerebenen; ohne ihn lässt sich nicht nach dem Benutzerpfad suchen.");
        }

        return new[] { @"\", @"\\", "/" }
            .Select(separator => new PrivateMark("Benutzerpfad", parts[^2] + separator + parts[^1]))
            .ToList();
    }

    private static string FirstLine(CommandResult result) => result.Output.Count == 0 ? string.Empty : result.Output[0].Trim();

    private static InvalidDataException Failed(string command, int exitCode) => new($"git {command} ist fehlgeschlagen (Exitcode {exitCode}).");
}
