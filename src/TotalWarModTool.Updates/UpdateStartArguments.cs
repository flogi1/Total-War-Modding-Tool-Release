namespace TotalWarModTool.Updates;

/// <summary>Why an update did not happen. The code on the command line is a contract; a code this version does not know is Unknown.</summary>
public enum UpdateStopReason
{
    Unknown,            // no code
    CancelledByUser,    // cancelled
    Elevated,           // elevated
    NotWritable,        // not-writable
    NoInstallList,      // no-install-list
    ForeignEntries,     // foreign-entries
    IncompleteBackup,   // incomplete-backup
    FileError,          // file-error
    StartFailed,        // start-failed
    NoStartSignal,      // no-start-signal
}

/// <summary>What the normal app learns at start about a preceding update.</summary>
public sealed record UpdateStartInfo(AppVersion? Applied, AppVersion? From, AppVersion? Failed, AppVersion? Cancelled, UpdateStopReason Reason)
{
    public bool IsUpdateStart => Applied is not null || Failed is not null || Cancelled is not null;
}

/// <summary>
/// Start arguments with which the update mode starts the normal app again. They are a contract like <see cref="ApplyUpdateArguments"/>:
/// after a failure the newer updater calls the older app. That is why versions stay <c>major.minor.patch</c>: a newer updater must keep
/// writing them so.
/// </summary>
public static class UpdateStartArguments
{
    public const string Applied = "--update-applied";

    public const string From = "--update-from";

    public const string Failed = "--update-failed";

    public const string Cancelled = "--update-cancelled";

    public const string Reason = "--update-reason";

    /// <summary>The one place for the codes, used for writing and reading. <see cref="UpdateStopReason.Unknown"/> has none.</summary>
    private static readonly (UpdateStopReason Reason, string Code)[] Codes =
    [
        (UpdateStopReason.CancelledByUser, "cancelled"),
        (UpdateStopReason.Elevated, "elevated"),
        (UpdateStopReason.NotWritable, "not-writable"),
        (UpdateStopReason.NoInstallList, "no-install-list"),
        (UpdateStopReason.ForeignEntries, "foreign-entries"),
        (UpdateStopReason.IncompleteBackup, "incomplete-backup"),
        (UpdateStopReason.FileError, "file-error"),
        (UpdateStopReason.StartFailed, "start-failed"),
        (UpdateStopReason.NoStartSignal, "no-start-signal"),
    ];

    public static IReadOnlyList<string> ForApplied(AppVersion to, AppVersion from) => [Applied, to.ToString(), From, from.ToString()];

    public static IReadOnlyList<string> ForFailed(AppVersion to, UpdateStopReason reason) => Stopped(Failed, to, reason);

    public static IReadOnlyList<string> ForCancelled(AppVersion to, UpdateStopReason reason) => Stopped(Cancelled, to, reason);

    public static UpdateStartInfo Parse(IReadOnlyList<string> args)
    {
        var options = CommandLine.ReadOptions(args, 0);
        var code = options.GetValueOrDefault(Reason);

        // No match gives the default tuple, whose reason is Unknown.
        var reason = Codes.FirstOrDefault(c => c.Code == code).Reason;
        return new UpdateStartInfo(
            Version(options, Applied), Version(options, From), Version(options, Failed), Version(options, Cancelled), reason);
    }

    private static IReadOnlyList<string> Stopped(string name, AppVersion to, UpdateStopReason reason)
    {
        var code = Codes.FirstOrDefault(c => c.Reason == reason).Code;
        return code is null ? [name, to.ToString()] : [name, to.ToString(), Reason, code];
    }

    private static AppVersion? Version(Dictionary<string, string> options, string name) =>
        AppVersion.TryParse(options.GetValueOrDefault(name), out var version) ? version : null;
}
