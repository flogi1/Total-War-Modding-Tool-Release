using TotalWarModTool.Objects;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>
/// The environment of the current load order. Order and OrderWithPack read files: call them off the UI thread. OrderWithPack gives the
/// order with the first catalog pack of this file name (ignoring case) as root pack, null when the catalog has none.
/// </summary>
internal sealed record OrderCapture(Func<LoadOrder> Order, Func<string, LoadOrder?> OrderWithPack, IReadOnlyCollection<string> OwnPackNames,
    string DataFolder, IReadOnlyList<PackSource> CatalogPacks);
