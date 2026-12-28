using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace TotalWarModTool.Release.Tests;

/// <summary>A real portable PDB with one document name.</summary>
internal static class TestPdb
{
    public static byte[] Create(string document)
    {
        var metadata = new MetadataBuilder();
        metadata.AddDocument(metadata.GetOrAddDocumentName(document), default, default, default);
        var blob = new BlobBuilder();
        new PortablePdbBuilder(metadata, ImmutableArray.Create(new int[MetadataTokens.TableCount]), default).Serialize(blob);
        return blob.ToArray();
    }
}
