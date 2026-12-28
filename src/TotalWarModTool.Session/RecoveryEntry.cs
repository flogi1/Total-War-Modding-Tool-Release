namespace TotalWarModTool.Session;

/// <summary>One backup of unsaved work: exactly one of File and Object is set.</summary>
public sealed record RecoveryEntry(Guid Id, string GameId, DateTimeOffset SavedAt, RecoveryFileState? File, RecoveryObjectState? Object = null);

/// <summary>A table or loc file: the project and the path below its pack folder ('\'), the file it was based on (null: unknown) and the TSV text.</summary>
public sealed record RecoveryFileState(Guid ProjectId, string RelativeFile, long? BaseLength, string? BaseHash, string Text);

/// <summary>An object tab: its history, the text, the block text it was based on (empty: unknown) and the project that was active (null: none).</summary>
public sealed record RecoveryObjectState(SessionObjectTab Tab, string Text, string BaselineText, Guid? ProjectId, string? ProjectName);

public enum RecoveryProblemKind { Broken, NewerVersion }

/// <summary>
/// A backup that cannot be read. Path: for Broken the .bad copy (the file itself when copying failed), else the file.
/// GameId: null when it cannot be told.
/// </summary>
public sealed record RecoveryProblem(Guid Id, string? GameId, RecoveryProblemKind Kind, string Path);

public sealed record RecoveryContent(IReadOnlyList<RecoveryEntry> Entries, IReadOnlyList<RecoveryProblem> Problems);
