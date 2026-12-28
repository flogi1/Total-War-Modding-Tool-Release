using System.Security.Cryptography;
using TotalWarModTool.Updates;

namespace TotalWarModTool.ReleaseSigner;

/// <summary>Which of the public keys in the app belongs to a private key.</summary>
public enum KeyMatch
{
    None,
    Production,
    Spare,
}

/// <summary>The decision of <c>check-key</c>. It reads and writes no file.</summary>
public static class KeyCheck
{
    /// <summary>
    /// Signs random bytes and verifies them like the app does. Throws <see cref="CryptographicException"/> for a wrong password or a broken
    /// key file.
    /// </summary>
    public static KeyMatch Match(byte[] encryptedPrivateKey, string password, string productionKey, string spareKey)
    {
        var data = RandomNumberGenerator.GetBytes(32);
        var signature = ManifestSignature.Sign(data, encryptedPrivateKey, password);
        if (ManifestSignature.Verify(data, signature, productionKey))
        {
            return KeyMatch.Production;
        }

        return ManifestSignature.Verify(data, signature, spareKey) ? KeyMatch.Spare : KeyMatch.None;
    }
}
