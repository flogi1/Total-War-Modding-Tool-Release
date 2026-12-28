using TotalWarModTool.ReleaseSigner;

namespace TotalWarModTool.Release.Tests;

// Only the file and password rules: no key is generated here.
public sealed class KeyFilesTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("elevenchars", "elevenchars", false)]
    [InlineData("twelve chars", "twelve chars", true)]
    [InlineData("twelve chars", "Twelve chars", false)]
    [InlineData("twelve chars", "", false)]
    public void A_password_needs_twelve_characters_and_the_same_repetition(string password, string repeated, bool accepted) =>
        Assert.Equal(accepted, KeyFiles.PasswordProblem(password, repeated) is null);

    [Fact]
    public void A_new_key_file_is_written_with_its_folder()
    {
        var file = Path.Combine(_temp.Path, "new-folder", "release-key.p8");
        Assert.Null(KeyFiles.ExistingFileProblem(file));

        KeyFiles.WriteNew(file, [1, 2, 3]);

        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
    }

    [Fact]
    public void An_existing_public_key_file_is_refused_too()
    {
        var file = _temp.File("release-key.p8");
        File.WriteAllText(_temp.File("release-key.pub.txt"), "old");

        Assert.Equal(_temp.File("release-key.pub.txt"), KeyFiles.PublicKeyFile(file));
        Assert.Contains("release-key.pub.txt", KeyFiles.ExistingFileProblem(file));
    }

    [Fact]
    public void An_existing_key_file_is_never_overwritten()
    {
        var file = _temp.File("release-key.p8");
        File.WriteAllBytes(file, [9]);

        Assert.NotNull(KeyFiles.ExistingFileProblem(file));
        Assert.Throws<IOException>(() => KeyFiles.WriteNew(file, [1, 2, 3]));
        Assert.Equal([9], File.ReadAllBytes(file));
    }
}
