using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>The row an object tab shall put the caret on once its block is built; Field: the field whose line is wanted, null for the row's first line.</summary>
internal sealed record RowTarget(ObjectId Row, string? Field);
