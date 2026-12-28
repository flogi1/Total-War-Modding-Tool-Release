namespace TotalWarModTool.App;

/// <summary>Start: go on. Stop: end without a message. Cancelled: end like a cancelled start.</summary>
public enum StartCheckDecision { Start, Stop, Cancelled }

/// <summary>Note: what the start message says about the check; null when it was complete.</summary>
public sealed record StartCheckResult(StartCheckDecision Decision, string? Note = null);
