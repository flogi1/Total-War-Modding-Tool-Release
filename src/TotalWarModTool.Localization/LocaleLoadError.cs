namespace TotalWarModTool.Localization;

/// <summary>A language file that could not be used. <paramref name="IsUserFile"/>: it lies in the folder of the user, not in the program folder.</summary>
public sealed record LocaleLoadError(string FilePath, bool IsUserFile, LocaleParseError Error);
