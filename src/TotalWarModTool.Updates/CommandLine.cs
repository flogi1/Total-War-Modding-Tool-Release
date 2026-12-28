namespace TotalWarModTool.Updates;

/// <summary>Reading of command lines.</summary>
public static class CommandLine
{
    /// <summary>
    /// Reads <c>--name value</c> pairs from <paramref name="start"/> on. A <c>--name</c> without a following value gets "". Unknown names
    /// simply end up in the result; the caller only asks for the ones it knows. Repeated names: the last one wins.
    /// </summary>
    public static Dictionary<string, string> ReadOptions(IReadOnlyList<string> args, int start)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = start; i < args.Count; i++)
        {
            var name = args[i];
            if (!name.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            var value = i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "";
            options[name] = value;
        }

        return options;
    }
}
