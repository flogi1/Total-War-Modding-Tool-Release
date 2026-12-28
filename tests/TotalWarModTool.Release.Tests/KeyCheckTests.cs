using System.Security.Cryptography;
using TotalWarModTool.ReleaseSigner;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

public class KeyCheckTests
{
    private static readonly Lazy<string> Other = new(() => ManifestSignature.CreateKeyPair(TestKeys.Password).PublicKey);

    [Fact]
    public void The_public_key_that_belongs_to_the_file_is_named()
    {
        Assert.Equal(KeyMatch.Production, Match(TestKeys.PublicKey, Other.Value));
        Assert.Equal(KeyMatch.Spare, Match(Other.Value, TestKeys.PublicKey));
    }

    [Fact]
    public void A_key_that_belongs_to_none_is_noticed()
    {
        Assert.Equal(KeyMatch.None, Match(Other.Value, Other.Value));
        // The spare is not entered yet.
        Assert.Equal(KeyMatch.None, Match(Other.Value, ""));
    }

    [Fact]
    public void A_wrong_password_is_no_answer_about_the_key() =>
        Assert.ThrowsAny<CryptographicException>(() => KeyCheck.Match(TestKeys.PrivateKey, "wrong password", TestKeys.PublicKey, Other.Value));

    private static KeyMatch Match(string productionKey, string spareKey) =>
        KeyCheck.Match(TestKeys.PrivateKey, TestKeys.Password, productionKey, spareKey);
}
