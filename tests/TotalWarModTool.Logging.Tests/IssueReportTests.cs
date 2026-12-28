namespace TotalWarModTool.Logging.Tests;

public class IssueReportTests
{
    private const string Repository = "owner/name";

    private static string Address(Exception exception) =>
        IssueReport.BuildAddress(Repository, exception, "ui", "0.1.0", "Microsoft Windows 10.0.26100", ".NET 8.0.30");

    private static (string Title, string Body) Read(string address)
    {
        var parts = address[(address.IndexOf('?') + 1)..].Split('&').Select(part => part.Split('=', 2))
            .ToDictionary(part => part[0], part => Uri.UnescapeDataString(part[1]));
        return (parts["title"], parts["body"]);
    }

    private static Exception Thrown(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            return ex;
        }

        throw new InvalidOperationException("Nothing was thrown.");
    }

    private static void ThrowWithPath() => throw new IOException(@"cannot read C:\Users\alice\Mein Mod.pack");

    private static void ThrowWrapped()
    {
        try
        {
            ThrowWithPath();
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException("Mein Mod", ex);
        }
    }

    private static void Recurse(int depth)
    {
        if (depth == 0)
        {
            throw new InvalidOperationException("deep");
        }

        Recurse(depth - 1);
    }

    [Fact] public void The_address_points_to_the_issues_of_the_repository()
    {
        Assert.StartsWith("https://github.com/owner/name/issues/new?title=", Address(new IOException("x")));
        Assert.Equal("https://github.com/owner/name/issues/new", IssueReport.PlainAddress(Repository));
    }

    [Fact] public void The_report_has_the_title_the_questions_and_the_facts()
    {
        var (title, body) = Read(Address(Thrown(ThrowWithPath)));

        Assert.Equal("Unexpected error: IOException (0.1.0)", title);
        Assert.StartsWith("### What were you doing?\n\n(Please describe it here.)\n\n### Details\n\n", body);
        Assert.Contains("\n### Error\n\n```\nVersion: 0.1.0\nWindows: Microsoft Windows 10.0.26100\n.NET: .NET 8.0.30\nSource: ui\n\nTypes: System.IO.IOException\n\n", body);
        Assert.EndsWith("\n```", body);
    }

    [Fact] public void No_message_and_no_path_get_into_the_report()
    {
        var (_, body) = Read(Address(Thrown(ThrowWrapped)));

        Assert.DoesNotContain("alice", body);
        Assert.DoesNotContain("Mein Mod", body);
        Assert.DoesNotContain(".cs", body);
        Assert.DoesNotContain("line ", body);
        Assert.Contains("System.InvalidOperationException", body);
        Assert.Contains("System.IO.IOException", body);
        Assert.Contains(nameof(ThrowWithPath), body);
    }

    [Fact] public void The_innermost_error_comes_first_below_the_types()
    {
        var (_, body) = Read(Address(Thrown(ThrowWrapped)));

        Assert.Contains("Types: System.InvalidOperationException > System.IO.IOException\n", body);
        Assert.True(body.IndexOf("\nSystem.IO.IOException\n", StringComparison.Ordinal)
            < body.IndexOf("\nSystem.InvalidOperationException\n", StringComparison.Ordinal));
    }

    [Fact] public void All_errors_of_an_aggregate_are_named()
    {
        var (_, body) = Read(Address(new AggregateException(new IOException("a"), new ArgumentException("b"))));

        Assert.Contains("Types: System.AggregateException > System.IO.IOException > System.ArgumentException\n", body);
    }

    [Fact] public void An_error_that_was_never_thrown_has_no_stack()
    {
        var (_, body) = Read(Address(new IOException("x")));

        Assert.EndsWith("Types: System.IO.IOException\n\nSystem.IO.IOException\n```", body);
    }

    [Fact] public void A_long_report_is_cut_at_whole_lines()
    {
        var error = Thrown(() => Recurse(300));

        var address = Address(error);
        var (_, body) = Read(address);

        Assert.InRange(address.Length, IssueReport.MaxAddressLength - 400, IssueReport.MaxAddressLength);
        Assert.EndsWith("\n(shortened)\n```", body);
        Assert.StartsWith("### What were you doing?\n\n(Please describe it here.)\n", body);
        var lines = body.Split('\n');
        Assert.All(lines.Where(line => line.StartsWith("   at ", StringComparison.Ordinal)), line => Assert.EndsWith(")", line.TrimEnd()));
    }

    [Fact] public void Many_inner_errors_still_fit()
    {
        Exception error = new IOException("x");
        for (var i = 0; i < 199; i++)
        {
            error = new InvalidOperationException("x", error);
        }

        var address = Address(error);
        var (_, body) = Read(address);

        Assert.True(address.Length <= IssueReport.MaxAddressLength);
        var types = body.Split('\n').Single(line => line.StartsWith("Types: ", StringComparison.Ordinal));
        Assert.Equal(11, types.Split(" > ").Length);
        Assert.EndsWith(" > and 190 more", types);
    }

    private sealed class ÜbelException : Exception;

    [Fact] public void Umlauts_survive()
    {
        var (title, body) = Read(Address(new ÜbelException()));

        Assert.Equal("Unexpected error: ÜbelException (0.1.0)", title);
        Assert.Contains("ÜbelException", body);
    }
}
