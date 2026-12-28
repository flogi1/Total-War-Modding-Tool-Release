using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TotalWarModTool.Updates;

/// <summary>
/// Signed package description of a release (<c>update-manifest.json</c>). It contains the version so that an old, validly signed
/// package cannot be offered under a new tag. A package of a test feed is marked with <see cref="Test"/>, so that the signature covers it.
/// </summary>
public sealed record UpdateManifest(AppVersion Version, string Asset, string Sha256, long Size, int MinApplyProtocol, bool Test = false)
{
    /// <summary>Highest protocol of the update mode that this version supports.</summary>
    public const int SupportedApplyProtocol = 1;

    // What a package asks of the installed version. It rises only when an older update mode could not apply the package, not with
    // every protocol this version learns.
    private const int RequiredApplyProtocol = 1;

    /// <summary><see langword="null"/> for invalid JSON, missing fields or unsafe values.</summary>
    public static UpdateManifest? Parse(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryString(root, "version", out var versionText) || !AppVersion.TryParse(versionText, out var version)
                || !TryString(root, "asset", out var asset) || !IsSafeZipName(asset)
                || !TryString(root, "sha256", out var sha) || !IsSha256(sha)
                || !root.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number || !size.TryGetInt64(out var bytes) || bytes <= 0
                || !root.TryGetProperty("minApplyProtocol", out var protocol) || protocol.ValueKind != JsonValueKind.Number
                || !protocol.TryGetInt32(out var minProtocol) || minProtocol < 1
                || !TryTestMark(root, out var test))
            {
                return null;
            }

            return new UpdateManifest(version, asset, sha.ToLowerInvariant(), bytes, minProtocol, test);
        }
        // InvalidOperationException: GetString on a value that is no valid Unicode.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// The first rule that forbids installing this package from <paramref name="release"/>, or <see cref="UpdateProblem.None"/>.
    /// The signature has to be checked before. The protocol comes before the asset, so that a later release may rename the package
    /// and still tells old versions that they cannot install it themselves. That holds only while the asset stays a plain "*.zip" name:
    /// for another format <see cref="Parse"/> gives null in old versions. The app offers the release page either way.
    /// </summary>
    public UpdateProblem Check(ReleaseInfo release, AppVersion installed, bool allowTestPackage)
    {
        if (Test && !allowTestPackage)
        {
            return UpdateProblem.TestPackage;
        }

        if (Version != release.Version)
        {
            return UpdateProblem.VersionMismatch;
        }

        if (Version <= installed)
        {
            return UpdateProblem.NotNewer;
        }

        if (MinApplyProtocol > SupportedApplyProtocol)
        {
            return UpdateProblem.ProtocolTooNew;
        }

        var package = release.FindAsset(Asset);
        if (package is null)
        {
            return UpdateProblem.AssetMissing;
        }

        return package.Size == Size ? UpdateProblem.None : UpdateProblem.SizeMismatch;
    }

    /// <summary>Describes the package at <paramref name="zipPath"/>.</summary>
    public static UpdateManifest Create(string zipPath, AppVersion version, bool test = false)
    {
        using var stream = File.OpenRead(zipPath);
        var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        return new UpdateManifest(version, Path.GetFileName(zipPath), hash, stream.Length, RequiredApplyProtocol, test);
    }

    /// <summary>The bytes that get signed and published.</summary>
    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(
        // A release has no "test" at all.
        new { version = Version.ToString(), asset = Asset, sha256 = Sha256, size = Size, minApplyProtocol = MinApplyProtocol, test = Test ? true : (bool?)null },
        new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

    private static bool TryString(JsonElement root, string name, out string value)
    {
        value = "";
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString()!;
        return true;
    }

    // A missing mark means a release; anything but true or false is not understood.
    private static bool TryTestMark(JsonElement root, out bool test)
    {
        test = false;
        if (!root.TryGetProperty("test", out var element))
        {
            return true;
        }

        test = element.ValueKind == JsonValueKind.True;
        return test || element.ValueKind == JsonValueKind.False;
    }

    /// <summary>Only a plain file name ending in ".zip": no path, no invalid characters.</summary>
    private static bool IsSafeZipName(string name) =>
        name.Length > 4
        && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    private static bool IsSha256(string text) => text.Length == 64 && text.All(Uri.IsHexDigit);
}
