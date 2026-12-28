namespace TotalWarModTool.App;

/// <summary>What the dialog shows and what "Report error" opens.</summary>
public sealed record CrashInfo(string Details, string ReportAddress, bool Fatal);
