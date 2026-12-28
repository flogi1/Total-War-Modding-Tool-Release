using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>One key pair for all tests (creating it is slow on purpose); the password is invented.</summary>
internal static class TestKeys
{
    public const string Password = "test password";

    private static readonly Lazy<(string PublicKey, byte[] EncryptedPrivateKey)> Pair = new(() => ManifestSignature.CreateKeyPair(Password));

    public static string PublicKey => Pair.Value.PublicKey;

    public static byte[] PrivateKey => Pair.Value.EncryptedPrivateKey;
}
