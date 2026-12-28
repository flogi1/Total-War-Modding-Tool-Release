namespace TotalWarModTool.Updates;

/// <summary>Everything in this library that belongs to this product and not to the mechanism.</summary>
public static class UpdateProduct
{
    // static readonly, not const: an empty const would make the checks for it unreachable code.
    /// <summary>"owner/name" of the public repository, where releases appear.</summary>
    public static readonly string PublicRepository = "flogi1/Total-War-Modding-Tool-Release";

    /// <summary>Where the user gets a release by hand.</summary>
    public static string ReleasesPage => $"https://github.com/{PublicRepository}/releases";

    /// <summary>Base64 SubjectPublicKeyInfo of the release key. A different key cuts every existing installation off from updates.</summary>
    public static readonly string ProductionPublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEW5iZ1C+qIWY/S8PkWMYzSEUbo1kWqoIvcgQ8DXvNlOBH8JvrWS2qJXj3JEYoczRzchvQYlZwzgahYNohNHZgvg==";

    /// <summary>Base64 SubjectPublicKeyInfo of the spare key, which is only used when the first one is lost. It never changes either.</summary>
    public static readonly string SparePublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEbWwegmaqusNsrcVZVPLm0TNDASiSrmQeqS4uXyPnl9DFa/3CGyRE+5IeqACjOkgeLRIKdwxIwHC+to1/XGhLwQ==";

    /// <summary>Every key an update may be signed with.</summary>
    public static IReadOnlyList<string> PublicKeys => [ProductionPublicKey, SparePublicKey];

    /// <summary>File name of the app's executable.</summary>
    public const string ExecutableName = "TotalWarModTool.exe";

    /// <summary>File inside the package that lists the top level entries of the installation.</summary>
    public const string InstallListName = "twmt-install-files.txt";

    /// <summary>File name of the release's package description.</summary>
    public const string ManifestName = "update-manifest.json";

    /// <summary>File name of the manifest's signature.</summary>
    public const string SignatureName = "update-manifest.json.sig";

    /// <summary>Start of the package's file name, before the version.</summary>
    public const string ZipPrefix = "TotalWarModTool-";

    /// <summary>End of the package's file name, after the version.</summary>
    public const string ZipSuffix = "-win-x64.zip";

    /// <summary>File name of the package of one version; a package of a test feed is visibly different.</summary>
    public static string ZipName(AppVersion version, bool test = false) => $"{ZipPrefix}{version}{(test ? "-test" : "")}{ZipSuffix}";
}
