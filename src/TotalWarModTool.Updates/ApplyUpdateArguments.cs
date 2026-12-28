using System.Globalization;

namespace TotalWarModTool.Updates;

/// <summary>
/// Call of the update mode: <c>--apply-update --protocol 1 --target … --wait-pid … --from-version … --to-version … [--lang …]</c>.
/// This command line is a contract across all versions: the old version calls the new one. Parameters may be added, existing ones must
/// never go away or change their meaning; unknown ones are ignored. <c>--apply-update</c> always stays the first argument. Versions stay
/// <c>major.minor.patch</c>: a newer version must keep writing them so, because the other side may be older.
/// </summary>
public sealed record ApplyUpdateArguments(
    int Protocol, string Target, int WaitPid, AppVersion FromVersion, AppVersion ToVersion, string? Language)
{
    public const string Switch = "--apply-update";

    public const int CurrentProtocol = UpdateManifest.SupportedApplyProtocol;

    public IReadOnlyList<string> ToArguments()
    {
        var args = new List<string>
        {
            Switch,
            "--protocol", Protocol.ToString(CultureInfo.InvariantCulture),
            "--target", Target,
            "--wait-pid", WaitPid.ToString(CultureInfo.InvariantCulture),
            "--from-version", FromVersion.ToString(),
            "--to-version", ToVersion.ToString(),
        };
        if (!string.IsNullOrEmpty(Language))
        {
            args.AddRange(["--lang", Language]);
        }

        return args;
    }

    /// <summary>Null if this is not a call of the update mode or a required value is missing or invalid.</summary>
    public static ApplyUpdateArguments? Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] != Switch)
        {
            return null;
        }

        var options = CommandLine.ReadOptions(args, 1);
        if (!TryInt(options, "--protocol", out var protocol) || protocol < 1
            || !options.TryGetValue("--target", out var target) || !Path.IsPathFullyQualified(target)
            || !TryInt(options, "--wait-pid", out var pid)
            || !AppVersion.TryParse(options.GetValueOrDefault("--from-version"), out var from)
            || !AppVersion.TryParse(options.GetValueOrDefault("--to-version"), out var to))
        {
            return null;
        }

        var language = options.GetValueOrDefault("--lang");
        return new ApplyUpdateArguments(
            protocol, Path.TrimEndingDirectorySeparator(target), pid, from, to, string.IsNullOrEmpty(language) ? null : language);
    }

    private static bool TryInt(Dictionary<string, string> options, string name, out int value)
    {
        value = 0;
        return options.TryGetValue(name, out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
