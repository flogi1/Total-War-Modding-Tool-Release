namespace TotalWarModTool.GameProfiles;

/// <summary>Everything the read libraries need to know about one Total War game. All values come from a profile file.</summary>
public sealed record GameProfile(
    string Id,
    string DisplayName,
    int SteamAppId,
    string InstallFolderName,
    string DataFolder,
    string PackFormat,
    string SchemaFile,
    IReadOnlyList<string> VanillaPackTypes,
    string? VanillaManifestFile,
    /// <summary>Language code of data/language.txt (upper case) to loc pack file name, for example "DE" to "local_ge.pack". Never null after loading.</summary>
    IReadOnlyDictionary<string, string>? LocPacks = null,
    /// <summary>Loc pack when the language is unknown or language.txt is missing; null means no texts.</summary>
    string? DefaultLocPack = null,
    /// <summary>How to start the game; null means the profile knows no game start.</summary>
    LaunchProfile? Launch = null,
    /// <summary>Tables that map cultures, subcultures and factions to each other; null means the profile knows no culture mapping.</summary>
    FactionProfile? Factions = null,
    /// <summary>Where the game writes its crash report; null means the profile knows no crash report.</summary>
    CrashReportProfile? CrashReport = null);

/// <summary>Where the game writes its crash report. BadModsReport is relative to the roaming folder of the user (%APPDATA%), '/' as separator.</summary>
public sealed record CrashReportProfile(string BadModsReport)
{
    /// <summary>The full path of the report below the given roaming folder.</summary>
    public string ReportPath(string roamingRoot) => Path.Combine([roamingRoot, .. BadModsReport.Split('/')]);
}

/// <summary>
/// Game start data of a profile. Pack paths use '/' as separator and are relative to the root of a pack.
/// </summary>
/// <param name="Executable">Plain file name of the game executable in the install folder.</param>
/// <param name="ModListArgumentSuffix">Text appended to the mod list file name in the command line argument; may be empty.</param>
/// <param name="ConsoleLoggingFile">Pack path of the marker file that enables script console logging; null when unsupported.</param>
/// <param name="IntroMovies">Pack paths of the intro movies that can be blanked; empty when there are none.</param>
public sealed record LaunchProfile(
    string Executable,
    string ModListArgumentSuffix,
    string? ConsoleLoggingFile,
    IReadOnlyList<string> IntroMovies);

/// <summary>
/// The tables that connect a faction to its subculture and culture. Used to map units, effects and technologies to a culture.
/// </summary>
/// <param name="CultureTable">Table that lists the cultures.</param>
/// <param name="SubcultureTable">Table that lists the subcultures.</param>
/// <param name="SubcultureCultureField">Field of the subculture table that points to the culture.</param>
/// <param name="FactionTable">Table that lists the factions.</param>
/// <param name="FactionSubcultureField">Field of the faction table that points to the subculture.</param>
/// <param name="PrefixMarker">Text inside a key that separates the subculture part from the rest, for example "_sc_".</param>
/// <param name="CultureNameText">Loc text of the culture name; null when the profile gives none.</param>
public sealed record FactionProfile(
    string CultureTable,
    string SubcultureTable,
    string SubcultureCultureField,
    string FactionTable,
    string FactionSubcultureField,
    string PrefixMarker,
    TextRef? CultureNameText);

/// <summary>A profile file that was skipped, with a short technical reason.</summary>
public sealed record ProfileProblem(string FileName, string Detail);

public sealed record ProfileLoadResult(IReadOnlyList<GameProfile> Profiles, IReadOnlyList<ProfileProblem> Problems);
