namespace TotalWarModTool.ReleaseSigner;

/// <summary>The rules of <c>keygen</c> that need no keyboard.</summary>
public static class KeyFiles
{
    /// <summary>Shortest password the private key is protected with.</summary>
    public const int MinimumPasswordLength = 12;

    /// <summary>Null when the password can be used.</summary>
    public static string? PasswordProblem(string password, string repeated)
    {
        if (password.Length < MinimumPasswordLength)
        {
            return $"Passwort zu kurz (mindestens {MinimumPasswordLength} Zeichen).";
        }

        return password == repeated ? null : "Die Wiederholung stimmt nicht.";
    }

    /// <summary>The file beside the key that holds the public key.</summary>
    public static string PublicKeyFile(string keyFile) => Path.ChangeExtension(keyFile, ".pub.txt");

    /// <summary>Null when neither the key file nor the public key file exists yet.</summary>
    public static string? ExistingFileProblem(string keyFile)
    {
        var existing = new[] { keyFile, PublicKeyFile(keyFile) }.FirstOrDefault(File.Exists);
        return existing is null
            ? null
            : $"{existing} existiert schon. Ein neuer Schlüssel würde alle bestehenden Installationen vom Auto-Update abschneiden.";
    }

    /// <summary>Writes a new file and its folder; throws <see cref="IOException"/> when the file exists.</summary>
    public static void WriteNew(string keyFile, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(keyFile))!);
        using var stream = new FileStream(keyFile, FileMode.CreateNew, FileAccess.Write);
        stream.Write(content);
    }
}
