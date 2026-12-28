namespace TotalWarModTool.GameCrash.Tests;

public class BadModsReportParserTests
{
    // The report of a real crash, spec 3.2.
    private const string Measured =
        "first_invalid_database_record:2141874119\n" +
        "first_invalid_database_table:building_units_allowed_tables\n" +
        "first_invalid_packfile:schmiede.pack\n" +
        "BadMods\n" +
        "schmiede.pack\n";

    private static BadModsReport Parsed(string text)
    {
        var report = BadModsReportParser.Parse(text);
        Assert.NotNull(report);
        return report;
    }

    private static void AssertMeasuredValues(BadModsReport report)
    {
        Assert.Equal("2141874119", report.Record);
        Assert.Equal("building_units_allowed_tables", report.Table);
        Assert.Equal("schmiede.pack", report.PackFile);
        Assert.Equal(["schmiede.pack"], report.BadMods);
        Assert.True(report.NamesRow);
    }

    [Fact]
    public void The_measured_report_is_read()
    {
        var report = Parsed(Measured);

        AssertMeasuredValues(report);
        Assert.Equal(Measured, report.RawText);
    }

    [Fact]
    public void Windows_line_ends_and_padding_are_trimmed()
    {
        var text =
            "  first_invalid_database_record : 2141874119  \r\n" +
            "\r\n" +
            "first_invalid_database_table: building_units_allowed_tables \r\n" +
            "   \r\n" +
            "first_invalid_packfile:\tschmiede.pack\t\r\n" +
            " BadMods \r\n" +
            "\r\n" +
            "  schmiede.pack  \r\n" +
            "\r\n";

        AssertMeasuredValues(Parsed(text));
    }

    [Fact]
    public void A_leading_byte_order_mark_is_ignored()
    {
        var report = Parsed("\uFEFF" + Measured);

        AssertMeasuredValues(report);
        Assert.Equal("\uFEFF" + Measured, report.RawText);
    }

    [Fact]
    public void Several_bad_mods_are_listed_in_order()
    {
        var report = Parsed("BadMods\nc.pack\na.pack\nb.pack\n");

        Assert.Equal(["c.pack", "a.pack", "b.pack"], report.BadMods);
    }

    [Fact]
    public void A_report_with_only_bad_mods_names_no_row()
    {
        var report = Parsed("BadMods\na.pack\n");

        Assert.Null(report.Record);
        Assert.Null(report.Table);
        Assert.Null(report.PackFile);
        Assert.Equal(["a.pack"], report.BadMods);
        Assert.False(report.NamesRow);
    }

    [Fact]
    public void A_report_without_bad_mods_has_an_empty_list()
    {
        var report = Parsed("first_invalid_database_table:x_tables\n");

        Assert.Equal("x_tables", report.Table);
        Assert.Empty(report.BadMods);
        Assert.False(report.NamesRow);
    }

    [Fact]
    public void Keys_are_matched_ignoring_case_and_unknown_keys_are_skipped()
    {
        var report = Parsed("something_else:1\nFIRST_INVALID_DATABASE_TABLE:x_tables\nbadmods\na.pack\n");

        Assert.Equal("x_tables", report.Table);
        Assert.Null(report.Record);
        Assert.Null(report.PackFile);
        Assert.Equal(["a.pack"], report.BadMods);
    }

    [Fact]
    public void The_value_starts_after_the_first_colon()
    {
        var report = Parsed("first_invalid_packfile:a:b.pack\n");

        Assert.Equal("a:b.pack", report.PackFile);
    }

    [Fact]
    public void The_first_occurrence_of_a_key_wins()
    {
        var report = Parsed("first_invalid_database_record:1\nfirst_invalid_database_record:2\n");

        Assert.Equal("1", report.Record);
    }

    [Fact]
    public void An_empty_value_counts_as_missing()
    {
        var report = Parsed("first_invalid_database_record:\nfirst_invalid_database_table:x_tables\nfirst_invalid_packfile:a.pack\n");

        Assert.Null(report.Record);
        Assert.False(report.NamesRow);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n")]
    [InlineData("hello")]
    [InlineData("a:b")]
    public void Text_without_a_known_line_is_no_report(string text)
    {
        Assert.Null(BadModsReportParser.Parse(text));
    }
}
