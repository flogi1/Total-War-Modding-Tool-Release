namespace TotalWarModTool.GameProfiles;

/// <summary>A text column kept in the loc files: the table whose rows own the text and the column that holds its key.</summary>
public sealed record TextRef(string Table, string Column);
