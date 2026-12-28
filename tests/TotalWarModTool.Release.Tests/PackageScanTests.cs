using System.Text;

namespace TotalWarModTool.Release.Tests;

public sealed class PackageScanTests : IDisposable
{
    private static readonly PrivateMark User = new("Benutzerpfad", @"Users\alice");

    private static readonly PrivateMark Repository = new("Repository", "a/b", WholeName: true);

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private void Write(string name, string content, Encoding? encoding = null)
    {
        var file = _dir.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, (encoding ?? Encoding.UTF8).GetBytes(content));
    }

    private IReadOnlyList<string> Find(params PrivateMark[] marks) => PackageScan.Find(_dir.Path, marks, CancellationToken.None);

    [Theory]
    [InlineData(@"Users\alice and more")]
    [InlineData(@"more and USERS\Alice")]
    [InlineData(@"x\0y C:\users\ALICE\z")]
    public void A_mark_is_found_at_the_start_at_the_end_and_in_between(string content)
    {
        Write("app.dll", content);

        Assert.Equal(["app.dll: Benutzerpfad"], Find(User));
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    public void A_mark_in_UTF16_is_found_at_even_and_odd_positions(string prefix)
    {
        File.WriteAllBytes(_dir.File("app.dll"), [.. Encoding.UTF8.GetBytes(prefix), .. Encoding.Unicode.GetBytes(@"C:\Users\Alice")]);

        Assert.Equal(["app.dll: Benutzerpfad"], Find(User));
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, "x")]
    public void A_mark_in_UTF16_big_endian_is_found_at_the_end_of_a_file(bool byteOrderMark, string prefix)
    {
        var encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark);
        File.WriteAllBytes(
            _dir.File("app.reg"),
            [.. encoding.GetPreamble(), .. Encoding.UTF8.GetBytes(prefix), .. encoding.GetBytes(@"C:\Users\Alice")]);

        Assert.Equal(["app.reg: Benutzerpfad"], Find(User));
    }

    [Theory]
    [InlineData("see A/B", 1)]
    [InlineData("a/b.git", 1)]
    [InlineData("a/b-public and later a/b", 1)]
    [InlineData("a/b-public", 0)]
    [InlineData("a/b2 and more", 0)]
    public void The_whole_name_rule_holds_for_UTF16_big_endian(string content, int hits)
    {
        Write("f", content, Encoding.BigEndianUnicode);

        Assert.Equal(hits, Find(Repository).Count);
    }

    [Fact]
    public void Umlauts_do_not_hide_a_mark()
    {
        Write("a.txt", @"C:\USERS\jörg");

        Assert.Single(Find(new PrivateMark("Benutzerpfad", @"Users\jörg")));
    }

    [Fact]
    public void Hidden_files_in_subfolders_are_searched_and_each_label_is_named_once()
    {
        Write(Path.Combine("sub", "deeper", "hidden.bin"), @"Users\alice Users/alice a/b");
        File.SetAttributes(_dir.File(Path.Combine("sub", "deeper", "hidden.bin")), FileAttributes.Hidden);

        var hits = Find(User, new PrivateMark("Benutzerpfad", "Users/alice"), Repository);

        const string file = "sub/deeper/hidden.bin";
        Assert.Equal([$"{file}: Benutzerpfad", $"{file}: Repository"], hits);
    }

    [Theory]
    [InlineData("a/b.git")]
    [InlineData("a/b/")]
    [InlineData("see A/B")]
    [InlineData("a/b-public and later a/b")]
    public void A_whole_name_is_found(string content)
    {
        Write("f", content);
        Assert.Single(Find(Repository));

        Write("f", content, Encoding.Unicode);
        Assert.Single(Find(Repository));
    }

    [Theory]
    [InlineData("a/b-public")]
    [InlineData("a/b_x")]
    [InlineData("a/bc")]
    [InlineData("a/b2")]
    public void A_longer_name_is_not_the_whole_name(string content)
    {
        Write("f", content);
        Assert.Empty(Find(Repository));

        Write("f", content, Encoding.Unicode);
        Assert.Empty(Find(Repository));
    }

    [Theory]
    [InlineData("src/Users/alice/name.txt")]
    [InlineData("Users/ALICE.txt")]
    public void A_mark_in_a_relative_path_is_found(string relative)
    {
        Write(relative, "clean");

        Assert.Equal([$"{relative}: Benutzerpfad"], Find(User));
    }

    [Fact]
    public void A_repository_in_a_relative_path_is_found()
    {
        Write("src/a/b/name.txt", "clean");

        Assert.Equal(["src/a/b/name.txt: Repository"], Find(Repository));
    }

    [Fact]
    public void The_folder_itself_is_not_searched()
    {
        Write("name.txt", "clean");

        Assert.Empty(Find(new PrivateMark("Benutzerpfad", Path.GetFileName(_dir.Path))));
    }

    [Theory]
    [InlineData(@"C:\Users\alice\x\A.cs", "app.pdb")]
    [InlineData("C:/Users/alice/x/A.cs", "APP.PDB")]
    public void A_document_name_in_a_pdb_is_found(string document, string name)
    {
        File.WriteAllBytes(_dir.File(name), TestPdb.Create(document));

        Assert.Equal([$"{name}: Benutzerpfad"], Find(User, new PrivateMark("Benutzerpfad", "Users/alice")));
    }

    [Fact]
    public void The_byte_search_alone_misses_a_document_name()
    {
        File.WriteAllBytes(_dir.File("app.bin"), TestPdb.Create(@"C:\Users\alice\x\A.cs"));

        Assert.Empty(Find(User, new PrivateMark("Benutzerpfad", "Users/alice")));
    }

    [Fact]
    public void A_clean_pdb_passes()
    {
        File.WriteAllBytes(_dir.File("app.pdb"), TestPdb.Create("/_/src/A.cs"));

        Assert.Empty(Find(User, Repository));
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("empty")]
    [InlineData("truncated")]
    public void A_broken_pdb_is_an_error_that_names_the_file(string kind)
    {
        var whole = TestPdb.Create("/_/src/A.cs");
        byte[] content = kind switch
        {
            "garbage" => Encoding.UTF8.GetBytes("Microsoft C/C++ MSF 7.00"),
            "empty" => [],
            _ => whole[..(whole.Length / 2)],
        };
        Directory.CreateDirectory(_dir.File("sub"));
        File.WriteAllBytes(_dir.File("sub/broken.pdb"), content);

        var error = Assert.Throws<InvalidDataException>(() => Find(User));

        Assert.Contains("sub/broken.pdb", error.Message);
    }

    [Fact]
    public void A_clean_folder_has_no_hit()
    {
        Write("f", @"Users\bob");
        Write("empty", "");

        Assert.Empty(Find(User, Repository));
    }

    [Fact]
    public void A_locked_file_throws()
    {
        Write("f", "x");
        using var locked = new FileStream(_dir.File("f"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Throws<IOException>(() => Find(User));
    }

    [Fact]
    public void A_missing_folder_throws()
    {
        Assert.Throws<DirectoryNotFoundException>(() => PackageScan.Find(_dir.File("none"), [User], CancellationToken.None));
    }

    [Fact]
    public void Cancelling_stops_the_scan()
    {
        Write("f", "x");

        Assert.Throws<OperationCanceledException>(() => PackageScan.Find(_dir.Path, [User], new CancellationToken(canceled: true)));
    }
}
