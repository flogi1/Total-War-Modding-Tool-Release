namespace TotalWarModTool.Launch.Tests;

public class UsedModsFileTests
{
    [Fact]
    public void Parse_reads_directories_and_mods_in_file_order()
    {
        const string text = "add_working_directory \"D:\\SteamLibrary\\steamapps\\workshop\\content\\1142710\\3807929920\";\r\n"
            + "add_working_directory \"D:\\SteamLibrary\\steamapps\\workshop\\content\\1142710\\2859802328\";\r\n"
            + "mod \"end_times_mp_narrative_fix.pack\";\r\n"
            + "mod \"QueBatAutResv1.pack\";\r\n";

        var result = UsedModsFile.Parse(text);

        Assert.Equal(
            [@"D:\SteamLibrary\steamapps\workshop\content\1142710\3807929920", @"D:\SteamLibrary\steamapps\workshop\content\1142710\2859802328"],
            result.WorkingDirectories);
        Assert.Equal(["end_times_mp_narrative_fix.pack", "QueBatAutResv1.pack"], result.ModNames);
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public void Parse_ignores_unknown_lines_blank_lines_and_missing_semicolons(string newline)
    {
        var text = string.Join(newline, "", "# x", "mod \"a.pack\"", "mod a.pack", "unknown \"b.pack\";", "");

        var result = UsedModsFile.Parse(text);

        Assert.Equal(["a.pack"], result.ModNames);
        Assert.Empty(result.WorkingDirectories);
    }

    [Fact]
    public void Format_writes_directories_then_mods_with_newline_at_end()
    {
        var text = UsedModsFile.Format(new UsedMods([@"D:\ws\1"], ["a.pack", "b.pack"]));

        Assert.Equal("add_working_directory \"D:\\ws\\1\";\nmod \"a.pack\";\nmod \"b.pack\";\n", text);
    }

    [Fact]
    public void Format_then_Parse_round_trips()
    {
        var mods = new UsedMods([@"D:\ws\1", @"D:\ws\2"], ["a.pack", "!!x y.pack"]);

        var parsed = UsedModsFile.Parse(UsedModsFile.Format(mods));

        Assert.Equal(mods.WorkingDirectories, parsed.WorkingDirectories);
        Assert.Equal(mods.ModNames, parsed.ModNames);
    }

    [Fact]
    public void Format_of_empty_lists_is_empty()
    {
        Assert.Equal("", UsedModsFile.Format(new UsedMods([], [])));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/b.pack")]
    [InlineData("a\\b.pack")]
    [InlineData("..")]
    [InlineData("a\".pack")]
    [InlineData("a\nb.pack")]
    public void CheckModName_rejects_bad_names_and_Format_throws(string name)
    {
        Assert.NotNull(UsedModsFile.CheckModName(name));
        Assert.Throws<ArgumentException>(() => UsedModsFile.Format(new UsedMods([], [name])));
    }

    [Fact]
    public void CheckModName_accepts_a_plain_name() => Assert.Null(UsedModsFile.CheckModName("!!x y.pack"));

    [Fact]
    public void Format_rejects_a_directory_with_a_newline_or_quote()
    {
        Assert.Throws<ArgumentException>(() => UsedModsFile.Format(new UsedMods(["D:\\a\"b"], [])));
        Assert.Throws<ArgumentException>(() => UsedModsFile.Format(new UsedMods(["D:\\a\nb"], [])));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Format_rejects_an_empty_directory(string directory)
    {
        Assert.Throws<ArgumentException>(() => UsedModsFile.Format(new UsedMods([directory], [])));
    }
}
