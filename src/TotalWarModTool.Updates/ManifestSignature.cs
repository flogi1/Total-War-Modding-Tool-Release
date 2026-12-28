using System.Security.Cryptography;

namespace TotalWarModTool.Updates;

/// <summary>
/// Signature of the update manifest: ECDSA P-256 with SHA-256, in IEEE P1363 format as Base64. The side that signs and the side that
/// verifies both use this class, so they cannot drift apart.
/// </summary>
public static class ManifestSignature
{
    private const DSASignatureFormat Format = DSASignatureFormat.IeeeP1363FixedFieldConcatenation;

    /// <summary>Public key as Base64 (SubjectPublicKeyInfo), private key as password protected PKCS#8.</summary>
    public static (string PublicKey, byte[] EncryptedPrivateKey) CreateKeyPair(string password)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var protection = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);
        return (Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), key.ExportEncryptedPkcs8PrivateKey(password, protection));
    }

    /// <summary>Throws <see cref="CryptographicException"/> for a wrong password or a broken key file.</summary>
    public static string Sign(byte[] data, byte[] encryptedPrivateKey, string password)
    {
        using var key = ECDsa.Create();
        key.ImportEncryptedPkcs8PrivateKey(password, encryptedPrivateKey, out _);
        return Convert.ToBase64String(key.SignData(data, HashAlgorithmName.SHA256, Format));
    }

    /// <summary>Whether one of the keys confirms the signature. Empty keys are skipped; no key at all gives false.</summary>
    public static bool Verify(byte[] data, string signature, IReadOnlyList<string> publicKeys) =>
        publicKeys.Any(publicKey => Verify(data, signature, publicKey));

    /// <summary>Never throws: an empty or broken key, a broken signature and wrong data give <see langword="false"/>.</summary>
    public static bool Verify(byte[] data, string signature, string publicKey)
    {
        if (string.IsNullOrWhiteSpace(publicKey))
        {
            return false;
        }

        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return key.VerifyData(data, Convert.FromBase64String(signature.Trim()), HashAlgorithmName.SHA256, Format);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }
}
