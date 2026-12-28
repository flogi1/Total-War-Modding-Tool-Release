using System.Diagnostics;

namespace TotalWarModTool.Logging;

/// <summary>
/// The report a user can send as a public GitHub issue. It names exception types and methods only: messages, file paths and line numbers
/// stay out, because they can contain names of files, mods and accounts. The text is English for the developer.
/// </summary>
public static class IssueReport
{
    /// <summary>GitHub answers a longer address with an error.</summary>
    public const int MaxAddressLength = 6000;

    private const int MaxTypes = 10;

    private const string Introduction =
        "### What were you doing?\n\n(Please describe it here.)\n\n### Details\n\n"
        + "This report leaves out the error message, because it can contain names of your files or mods. This page is public.\n"
        + "If you do not mind, use \"Copy details\" in the error window and paste the text here.\n\n### Error\n\n```\n";

    private const string End = "\n```";

    /// <summary>The address that opens a prepared issue. At most <see cref="MaxAddressLength"/> characters; the stacks are cut at the end.</summary>
    public static string BuildAddress(string repository, Exception exception, string source, string appVersion, string os, string framework)
    {
        var errors = new List<Exception>();
        Collect(exception, errors);

        var types = string.Join(" > ", errors.Take(MaxTypes).Select(TypeName));
        if (errors.Count > MaxTypes)
        {
            types += $" > and {errors.Count - MaxTypes} more";
        }

        var facts = $"Version: {appVersion}\nWindows: {os}\n.NET: {framework}\nSource: {source}\n\nTypes: {types}\n\n";
        var title = $"Unexpected error: {exception.GetType().Name} ({appVersion})";
        var start = $"{PlainAddress(repository)}?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(Introduction + facts)}";

        // The innermost cause first: what is cut at the end is what helps least.
        var stacks = new List<string>();
        for (var i = errors.Count - 1; i >= 0; i--)
        {
            stacks.Add(TypeName(errors[i]));
            stacks.AddRange(StackLines(errors[i]));
        }

        var address = start + Uri.EscapeDataString(string.Join('\n', stacks) + End);
        while (address.Length > MaxAddressLength && stacks.Count > 0)
        {
            stacks.RemoveAt(stacks.Count - 1);
            address = start + Uri.EscapeDataString(string.Join('\n', stacks.Append("(shortened)")) + End);
        }

        return address;
    }

    /// <summary>An empty issue of the repository, short enough to read and type.</summary>
    public static string PlainAddress(string repository) => $"https://github.com/{repository}/issues/new";

    private static void Collect(Exception exception, List<Exception> errors)
    {
        errors.Add(exception);
        var inner = exception is AggregateException aggregate
            ? aggregate.InnerExceptions
            : (IEnumerable<Exception>)(exception.InnerException is { } cause ? [cause] : []);
        foreach (var error in inner)
        {
            Collect(error, errors);
        }
    }

    private static string TypeName(Exception exception) => exception.GetType().ToString();

    // Not Exception.StackTrace and not ToString: those carry file paths and the message.
    private static IEnumerable<string> StackLines(Exception exception) =>
        new StackTrace(exception, fNeedFileInfo: false).ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 0);
}
