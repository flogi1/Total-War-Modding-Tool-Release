using System.Security.Cryptography;
using System.Text;

namespace TotalWarModTool.Updates.Tests;

public class ManifestSignatureTests
{
    private static readonly byte[] Data = Encoding.UTF8.GetBytes("""{"version":"1.2.0"}""");

    // RFC 6979, A.2.5: P-256, SHA-256, message "sample"; the signature as r followed by s.
    private const string Rfc6979Key = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEYP7UuiVanTHJYet0xjVtaMBJuJI7Yfps5mliLmDyn7Z5A/4QCLi8maQa6elWKLxk8vGyDC1+n1F3o8KU1EYimQ==";
    private const string Rfc6979Signature = "79SLKqy2qP0RQN2c1F6B1p0sh3tWqvmRw00OqE6vNxb3yxyULWV8QdQ2x6G24p9l8+kA27mv9AZNxKsvhDrNqA==";

    [Fact]
    public void The_known_signature_of_rfc_6979_is_accepted()
    {
        Assert.True(ManifestSignature.Verify("sample"u8.ToArray(), Rfc6979Signature, Rfc6979Key));
        Assert.False(ManifestSignature.Verify("Sample"u8.ToArray(), Rfc6979Signature, Rfc6979Key));
    }

    [Fact]
    public void Either_key_confirms_a_signature()
    {
        var (first, firstPrivate) = ManifestSignature.CreateKeyPair("secret");
        var (spare, sparePrivate) = ManifestSignature.CreateKeyPair("secret");

        Assert.True(ManifestSignature.Verify(Data, ManifestSignature.Sign(Data, firstPrivate, "secret"), [first, spare]));
        Assert.True(ManifestSignature.Verify(Data, ManifestSignature.Sign(Data, sparePrivate, "secret"), [first, spare]));
    }

    [Fact]
    public void A_third_key_an_empty_list_and_empty_keys_do_not()
    {
        var (publicKey, privateKey) = ManifestSignature.CreateKeyPair("secret");
        var (first, _) = ManifestSignature.CreateKeyPair("secret");
        var signature = ManifestSignature.Sign(Data, privateKey, "secret");

        Assert.False(ManifestSignature.Verify(Data, signature, [first, ""]));
        Assert.False(ManifestSignature.Verify(Data, signature, []));
        Assert.False(ManifestSignature.Verify(Data, signature, ["", " "]));
        Assert.True(ManifestSignature.Verify(Data, signature, ["", publicKey]));
    }

    [Fact]
    public void Signed_data_is_confirmed_with_the_matching_key()
    {
        var (publicKey, privateKey) = ManifestSignature.CreateKeyPair("secret");
        var signature = ManifestSignature.Sign(Data, privateKey, "secret");

        Assert.True(ManifestSignature.Verify(Data, signature, publicKey));
        Assert.True(ManifestSignature.Verify(Data, signature + "\r\n", publicKey));
    }

    [Fact]
    public void One_changed_byte_breaks_the_check()
    {
        var (publicKey, privateKey) = ManifestSignature.CreateKeyPair("secret");
        var signature = ManifestSignature.Sign(Data, privateKey, "secret");
        var changed = (byte[])Data.Clone();
        changed[^2] ^= 1;

        Assert.False(ManifestSignature.Verify(changed, signature, publicKey));
    }

    [Fact]
    public void A_foreign_key_and_broken_input_give_false()
    {
        var (publicKey, privateKey) = ManifestSignature.CreateKeyPair("secret");
        var (otherPublicKey, _) = ManifestSignature.CreateKeyPair("other");
        var signature = ManifestSignature.Sign(Data, privateKey, "secret");

        Assert.False(ManifestSignature.Verify(Data, signature, otherPublicKey));
        Assert.False(ManifestSignature.Verify(Data, "not base64!", publicKey));
        Assert.False(ManifestSignature.Verify(Data, signature, ""));
        Assert.False(ManifestSignature.Verify(Data, signature, "AAAA"));
        Assert.False(ManifestSignature.Verify(Data, signature, "not base64!"));
    }

    [Fact]
    public void A_wrong_password_throws()
    {
        var (_, privateKey) = ManifestSignature.CreateKeyPair("secret");

        Assert.ThrowsAny<CryptographicException>(() => ManifestSignature.Sign(Data, privateKey, "wrong"));
    }
}
