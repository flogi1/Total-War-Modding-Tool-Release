using System.Security.Cryptography;
using System.Text;
using TotalWarModTool.Release;
using TotalWarModTool.ReleaseSigner;
using TotalWarModTool.Updates;

// Key tool of the maintainer: creates the release key, checks a key file and checks a signature. Releases run in the release tool. German on purpose.
try
{
    return args switch
    {
        ["keygen"] => KeyGen(ReleaseProduct.KeyFile),
        ["keygen", "--key", var file] => KeyGen(file),
        ["check-key", "--key", var file] => CheckKey(file),
        ["verify", var manifest] => Verify(manifest, UpdateProduct.PublicKeys),
        ["verify", var manifest, "--public-key", var publicKey] => Verify(manifest, [publicKey]),
        _ => Usage(),
    };
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or CryptographicException)
{
    Console.Error.WriteLine("FEHLER: " + exception.Message);
    return 1;
}

static int KeyGen(string path)
{
    var keyFile = Path.GetFullPath(path);
    if (KeyFiles.ExistingFileProblem(keyFile) is { } existing)
    {
        return Fail(existing);
    }

    if (KeyboardProblem("keygen") is { } noKeyboard)
    {
        return Fail(noKeyboard);
    }

    var password = ReadPassword("Passwort für den privaten Schlüssel: ");
    var repeated = ReadPassword("Passwort wiederholen: ");
    if (KeyFiles.PasswordProblem(password, repeated) is { } problem)
    {
        return Fail(problem);
    }

    var (publicKey, privateKey) = ManifestSignature.CreateKeyPair(password);
    KeyFiles.WriteNew(keyFile, privateKey);
    Console.WriteLine($"Privater Schlüssel: {keyFile}");
    Console.WriteLine("JETZT SICHERN: Datei und Passwort außerhalb dieses Rechners aufbewahren (USB-Stick, Passwortmanager). "
        + "Ohne sie gibt es keine Auto-Updates mehr.");
    Console.WriteLine();
    Console.WriteLine("Öffentlicher Schlüssel, eintragen in src/TotalWarModTool.Updates/UpdateProduct.cs:");
    Console.WriteLine("als ProductionPublicKey, wenn es der erste Schlüssel ist, als SparePublicKey, wenn es der Ersatz ist. "
        + "Den Ersatz nicht auf diesem Rechner aufbewahren.");
    Console.WriteLine(publicKey);

    // After the output: the key is shown even when this fails.
    KeyFiles.WriteNew(KeyFiles.PublicKeyFile(keyFile), Encoding.ASCII.GetBytes(publicKey));
    return 0;
}

// Only reads the file, and shows nothing of its content or of the password.
static int CheckKey(string path)
{
    var keyFile = Path.GetFullPath(path);
    if (!File.Exists(keyFile))
    {
        return Fail($"{keyFile} gibt es nicht.");
    }

    if (KeyboardProblem("check-key") is { } noKeyboard)
    {
        return Fail(noKeyboard);
    }

    var privateKey = File.ReadAllBytes(keyFile);
    var password = ReadPassword("Passwort dieser Schlüsseldatei: ");
    KeyMatch match;
    try
    {
        match = KeyCheck.Match(privateKey, password, UpdateProduct.ProductionPublicKey, UpdateProduct.SparePublicKey);
    }
    catch (CryptographicException)
    {
        return Fail("Falsches Passwort oder kaputte Schlüsseldatei.");
    }

    switch (match)
    {
        case KeyMatch.Production:
            Console.WriteLine("In Ordnung: Die Datei gehört zum ersten Schlüssel (ProductionPublicKey).");
            return 0;
        case KeyMatch.Spare:
            Console.WriteLine("In Ordnung: Die Datei gehört zum Ersatzschlüssel (SparePublicKey).");
            return 0;
        default:
            return Fail("Die Datei gehört zu keinem öffentlichen Schlüssel in UpdateProduct.cs."
                + (string.IsNullOrWhiteSpace(UpdateProduct.SparePublicKey) ? " Ein Ersatzschlüssel ist dort noch nicht eingetragen." : ""));
    }
}

static int Verify(string manifestFile, IReadOnlyList<string> publicKeys)
{
    if (publicKeys.All(string.IsNullOrWhiteSpace))
    {
        return Fail("Kein öffentlicher Schlüssel: weder in UpdateProduct.cs eingetragen noch mit --public-key angegeben.");
    }

    var ok = ManifestSignature.Verify(File.ReadAllBytes(manifestFile), File.ReadAllText(manifestFile + ".sig"), publicKeys);
    Console.WriteLine(ok ? "Signatur gültig." : "SIGNATUR UNGÜLTIG.");
    return ok ? 0 : 1;
}

// A password from a file or a pipe would be readable by others, and the repetition of keygen would check nothing.
static string? KeyboardProblem(string command) => Console.IsInputRedirected
    ? $"Das Passwort wird nur von der Tastatur gelesen. {command} in einer Konsole ohne Umleitung ausführen."
    : null;

static string ReadPassword(string prompt)
{
    Console.Write(prompt);
    var text = new StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter)
        {
            Console.WriteLine();
            return text.ToString();
        }

        if (key.Key == ConsoleKey.Backspace)
        {
            if (text.Length > 0)
            {
                text.Length--;
            }
        }
        else if (!char.IsControl(key.KeyChar))
        {
            text.Append(key.KeyChar);
        }
    }
}

static int Fail(string message)
{
    Console.Error.WriteLine("FEHLER: " + message);
    return 1;
}

static int Usage()
{
    Console.Error.WriteLine("""
        Verwendung:
          keygen [--key <Datei>]
          check-key --key <Datei>
          verify <update-manifest.json> [--public-key <Base64>]
        """);
    return 1;
}
