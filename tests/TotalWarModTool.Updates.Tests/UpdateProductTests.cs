using System.Security.Cryptography;

namespace TotalWarModTool.Updates.Tests;

public class UpdateProductTests
{
    [Fact]
    public void The_zip_name_carries_the_version()
    {
        Assert.Equal("TotalWarModTool-0.2.0-win-x64.zip", UpdateProduct.ZipName(new AppVersion(0, 2, 0)));
    }

    [Fact]
    public void The_zip_name_of_a_test_feed_is_different()
    {
        Assert.Equal("TotalWarModTool-0.2.0-test-win-x64.zip", UpdateProduct.ZipName(new AppVersion(0, 2, 0), test: true));
    }

    // Older copies look for exactly these two files: with other names they would never find an update again.
    [Fact]
    public void The_names_of_manifest_and_signature_never_change()
    {
        Assert.Equal("update-manifest.json", UpdateProduct.ManifestName);
        Assert.Equal("update-manifest.json.sig", UpdateProduct.SignatureName);
    }

    [Fact]
    public void The_release_page_belongs_to_the_public_repository()
    {
        Assert.Equal("https://github.com/flogi1/Total-War-Modding-Tool-Release/releases", UpdateProduct.ReleasesPage);
        Assert.True(ReleaseParser.IsGitHubUrl(UpdateProduct.ReleasesPage));
    }

    [Fact]
    public void The_production_key_never_changes_by_accident()
    {
        Assert.Equal(
            "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEW5iZ1C+qIWY/S8PkWMYzSEUbo1kWqoIvcgQ8DXvNlOBH8JvrWS2qJXj3JEYoczRzchvQYlZwzgahYNohNHZgvg==",
            UpdateProduct.ProductionPublicKey);
        Assert.Equal(
            "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEbWwegmaqusNsrcVZVPLm0TNDASiSrmQeqS4uXyPnl9DFa/3CGyRE+5IeqACjOkgeLRIKdwxIwHC+to1/XGhLwQ==",
            UpdateProduct.SparePublicKey);
    }

    [Fact]
    public void The_two_keys_are_different_and_usable()
    {
        Assert.Equal(2, UpdateProduct.PublicKeys.Distinct().Count());
        Assert.All(UpdateProduct.PublicKeys, publicKey =>
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            Assert.Equal(ECCurve.NamedCurves.nistP256.Oid.Value, key.ExportParameters(false).Curve.Oid.Value);
        });
    }
}
