using System.Diagnostics;

namespace TotalWarModTool.Logging.Tests;

public class PathRedactorTests
{
    private static PathRedactor Profile(string path) => new([new RedactedFolder(path, "%USERPROFILE%")]);

    private static readonly PathRedactor Muster = new(
    [
        new RedactedFolder(@"C:\Users\Max Muster", "%USERPROFILE%"),
        new RedactedFolder(@"C:\Users\MAXMUS~1", "%USERPROFILE%"),
        new RedactedFolder(@"D:\Daten\Max Muster\AppData\Roaming", "%APPDATA%"),
        new RedactedFolder(@"C:\Users\Max Muster\AppData\Local", "%LOCALAPPDATA%"),
        new RedactedFolder(@"C:\Users\MAXMUS~1\AppData\Local\Temp", "%TEMP%"),
    ]);

    [Theory]
    [InlineData(@"open C:\Users\alice\AppData\x.json", @"open %USERPROFILE%\AppData\x.json")]
    [InlineData(@"open c:\users\ALICE\x", @"open %USERPROFILE%\x")]
    [InlineData(@"open D:\Games\data", @"open D:\Games\data")]
    public void Redact_replaces_profile_path(string text, string expected) =>
        Assert.Equal(expected, Profile(@"C:\Users\alice").Redact(text));

    [Theory]
    [InlineData(@"c:\users\MAX MUSTER\x", @"%USERPROFILE%\x")]
    [InlineData(@"C:/Users/Max Muster/x", @"%USERPROFILE%/x")]
    [InlineData(@"file:///C:/Users/Max%20Muster/x", @"file:///%USERPROFILE%/x")]
    [InlineData(@"C:\\Users\\Max Muster\\x", @"%USERPROFILE%\\x")]
    [InlineData(@"C:\Users\MAXMUS~1\AppData\Local\Temp\x", @"%TEMP%\x")]
    [InlineData(@"D:\Daten\Max Muster\AppData\Roaming\TotalWarModTool\x", @"%APPDATA%\TotalWarModTool\x")]
    [InlineData(@"\\?\C:\Users\Max Muster\x", @"\\?\%USERPROFILE%\x")]
    [InlineData(@"C:\Users\Max Mustermann\x", @"C:\Users\%USER%\x")]
    [InlineData(@"C:\Users\Max Muster.CORP\x", @"C:\Users\%USER%\x")]
    [InlineData(@"the path 'C:\Users\Max Muster' is denied", @"the path '%USERPROFILE%' is denied")]
    [InlineData(@"C:\Users\Max Muster and D:\x", @"%USERPROFILE% and D:\x")]
    [InlineData(@"C:\Users\Public\x C:\Users\Default\x", @"C:\Users\Public\x C:\Users\Default\x")]
    [InlineData(@"C:\Users\%USER%\x", @"C:\Users\%USER%\x")]
    [InlineData(@"Pack 12 of 400 read", @"Pack 12 of 400 read")]
    public void Every_spelling_of_the_profile_is_replaced(string text, string expected) =>
        Assert.Equal(expected, Muster.Redact(text));

    [Fact] public void Another_account_whose_name_begins_like_the_own_is_not_cut() =>
        Assert.Equal(@"C:\Users\%USER%\x", Profile(@"C:\Users\Max").Redact(@"C:\Users\Max Muster\x"));

    [Fact] public void An_encoded_umlaut_is_found() =>
        Assert.Equal("file:///%USERPROFILE%/x", Profile(@"C:\Users\Jörg Müller").Redact(new Uri(@"C:\Users\Jörg Müller\x").AbsoluteUri));

    [Fact] public void Without_folders_only_the_account_name_is_replaced() =>
        Assert.Equal(@"open C:\Users\%USER%\x and D:\alice\x", new PathRedactor([]).Redact(@"open C:\Users\alice\x and D:\alice\x"));

    [Fact] public void A_drive_root_and_an_empty_path_are_ignored()
    {
        var redactor = new PathRedactor([new RedactedFolder(@"D:\", "%A%"), new RedactedFolder("", "%B%")]);
        Assert.Equal(@"D:\x", redactor.Redact(@"D:\x"));
    }

    // The limit only catches backtracking that has run away.
    [Fact] public void Half_a_megabyte_is_fast()
    {
        var text = string.Concat(Enumerable.Repeat("C:", 256 * 1024));
        var watch = Stopwatch.StartNew();
        var result = Muster.Redact(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal(text, result);
    }
}
