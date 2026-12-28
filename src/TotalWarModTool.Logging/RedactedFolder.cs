namespace TotalWarModTool.Logging;

/// <summary>A folder whose path must not leave the machine, and what <see cref="PathRedactor"/> writes instead of it.</summary>
public sealed record RedactedFolder(string Path, string Placeholder);
