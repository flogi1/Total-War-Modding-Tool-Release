using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.Objects;

public sealed record LoadOrderRequest(
    GameProfile Profile,
    string InstallPath,
    PackCatalogResult Catalog,
    string? ProjectFolder,
    string? ProjectName,
    /// <summary>Pack of the root row when it might not be active; null when the root comes from vanilla or the project.</summary>
    string? RootPackPath,
    /// <summary>Active mods to use instead of reading used_mods.txt; null reads the file.</summary>
    UsedMods? ActiveMods = null,
    /// <summary>File names of the packs the active project installs into the data folder; such a pack is no mod source and no root pack. Null or empty leaves every pack in.</summary>
    IReadOnlyCollection<string>? OwnPackNames = null);

/// <summary>
/// Entries: of LaunchPlanner.Resolve; those with a problem are left out. LastProject: a project that is not in the playset and is added behind
/// everything; null for none.
/// </summary>
public sealed record PlaysetOrderRequest(GameProfile Profile, string InstallPath, PackCatalogResult Catalog,
    IReadOnlyList<ResolvedEntry> Entries, LaunchProjectInfo? LastProject);

/// <summary>Works out which packs and which project feed the object view, in which order, plus the loc pack of the game language. Reads only.</summary>
public static class LoadOrderResolver
{
    public const string UsedModsFileName = "used_mods.txt";
    public const string LanguageFileName = "language.txt";

    public static LoadOrder Resolve(LoadOrderRequest request)
    {
        var profile = request.Profile;
        var dataFolder = Path.Combine(request.InstallPath, profile.DataFolder);
        var sources = VanillaSources(request.Catalog);
        var warnings = new List<LoadOrderWarning>();

        AddUsedMods(request, dataFolder, sources, warnings);

        if (request.RootPackPath is { } rootPath && !Contains(sources, rootPath) && !IsOwnPack(rootPath, dataFolder, request.OwnPackNames))
        {
            sources.Add(new TableSource(SourceKind.Mod, Path.GetFileName(rootPath), rootPath));
            warnings.Add(new LoadOrderWarning(LoadOrderProblem.RootPackAdded, Path.GetFileName(rootPath), "The pack of the root row is not in the active mod list; it was added behind the mods."));
        }

        if (request.ProjectFolder is { } projectFolder)
        {
            sources.Add(new TableSource(SourceKind.Project, request.ProjectName ?? Path.GetFileName(projectFolder), projectFolder));
        }

        var locPack = ResolveLocPack(profile, dataFolder, sources, warnings);
        return new LoadOrder(sources, locPack, warnings);
    }

    /// <summary>
    /// What the game will load for a playset, with the project folders at the place of their entries: vanilla, the entries in order, LastProject.
    /// A pack in the data folder that one of these projects installs (PackName or Installed.FileName) is no source. used_mods.txt is not read.
    /// </summary>
    public static LoadOrder ResolvePlayset(PlaysetOrderRequest request)
    {
        var profile = request.Profile;
        var dataFolder = Path.Combine(request.InstallPath, profile.DataFolder);
        var sources = VanillaSources(request.Catalog);
        var warnings = new List<LoadOrderWarning>();
        var entries = request.Entries.Where(e => e.Problem == LaunchEntryProblem.None).ToList();

        // Collected up front: the installed pack of a project may stand before the project in the order.
        var ownPackNames = entries.Select(e => e.Project)
            .Append(request.LastProject)
            .OfType<LaunchProjectInfo>()
            .SelectMany(p => new[] { p.PackName, p.Installed?.FileName })
            .OfType<string>()
            .ToList();

        var addedProjects = new HashSet<Guid>();
        void AddProject(LaunchProjectInfo project)
        {
            if (addedProjects.Add(project.Id))
            {
                sources.Add(new TableSource(SourceKind.Project, project.Name, project.Folder));
            }
        }

        foreach (var entry in entries)
        {
            if (entry.Project is { } project)
            {
                AddProject(project);
                continue;
            }

            // A pack that is gone by now stays a source, so reading it reports the problem.
            var path = Path.Combine(entry.Folder ?? dataFolder, entry.PackName);
            if (!Contains(sources, path) && !IsOwnPack(path, dataFolder, ownPackNames))
            {
                sources.Add(new TableSource(SourceKind.Mod, entry.PackName, path));
            }
        }

        if (request.LastProject is { } lastProject)
        {
            AddProject(lastProject);
        }

        var locPack = ResolveLocPack(profile, dataFolder, sources, warnings);
        return new LoadOrder(sources, locPack, warnings);
    }

    private static List<TableSource> VanillaSources(PackCatalogResult catalog) =>
        catalog.Packs
            .Where(p => p.Origin == PackOrigin.Vanilla)
            .Select(p => new TableSource(SourceKind.Vanilla, p.Name, p.Path))
            .ToList();

    private static void AddUsedMods(LoadOrderRequest request, string dataFolder, List<TableSource> sources, List<LoadOrderWarning> warnings)
    {
        var used = request.ActiveMods ?? ReadUsedMods(request.InstallPath, warnings);
        if (used is null)
        {
            return;
        }

        var searchFolders = used.WorkingDirectories.Where(Directory.Exists).Append(dataFolder).ToList();
        foreach (var modName in used.ModNames)
        {
            var path = FindMod(searchFolders, modName);
            if (path is null)
            {
                warnings.Add(new LoadOrderWarning(LoadOrderProblem.ModPackMissing, modName, "The pack of an active mod was not found."));
                continue;
            }

            if (!Contains(sources, path) && !IsOwnPack(path, dataFolder, request.OwnPackNames))
            {
                sources.Add(new TableSource(SourceKind.Mod, Path.GetFileName(path), path));
            }
        }
    }

    private static UsedMods? ReadUsedMods(string installPath, List<LoadOrderWarning> warnings)
    {
        var usedModsPath = Path.Combine(installPath, UsedModsFileName);
        if (!File.Exists(usedModsPath))
        {
            warnings.Add(new LoadOrderWarning(LoadOrderProblem.UsedModsMissing, UsedModsFileName, "used_mods.txt was not found in the game folder."));
            return null;
        }

        var text = TryReadAllText(usedModsPath, out var error);
        if (text is null)
        {
            warnings.Add(new LoadOrderWarning(LoadOrderProblem.UsedModsUnreadable, UsedModsFileName, "used_mods.txt cannot be read: " + error));
            return null;
        }

        return UsedModsFile.Parse(text);
    }

    /// <summary>A name with a path separator or a parent reference is never combined into a path.</summary>
    private static string? FindMod(List<string> searchFolders, string modName)
    {
        if (modName.IndexOfAny(['/', '\\']) >= 0 || modName.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        foreach (var folder in searchFolders)
        {
            var path = Path.Combine(folder, modName);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static TableSource? ResolveLocPack(GameProfile profile, string dataFolder, List<TableSource> sources, List<LoadOrderWarning> warnings)
    {
        var languagePath = Path.Combine(dataFolder, LanguageFileName);
        string? packName = profile.DefaultLocPack;
        if (File.Exists(languagePath))
        {
            var text = TryReadAllText(languagePath, out var error);
            if (text is null)
            {
                warnings.Add(new LoadOrderWarning(LoadOrderProblem.LanguageFileUnreadable, LanguageFileName, "language.txt cannot be read: " + error));
            }
            else if (profile.LocPacks is { } locPacks && locPacks.TryGetValue(text.Trim().ToUpperInvariant(), out var mapped))
            {
                packName = mapped;
            }
        }

        if (string.IsNullOrEmpty(packName) || packName.IndexOfAny(['/', '\\']) >= 0 || packName.Contains("..", StringComparison.Ordinal))
        {
            warnings.Add(new LoadOrderWarning(LoadOrderProblem.LocPackMissing, packName, "No loc pack is defined for the game language."));
            return null;
        }

        var packPath = Path.Combine(dataFolder, packName);
        if (!File.Exists(packPath))
        {
            warnings.Add(new LoadOrderWarning(LoadOrderProblem.LocPackMissing, packName, "The loc pack of the game language was not found in the data folder."));
            return null;
        }

        var existing = sources.Find(s => s.Kind == SourceKind.Vanilla && string.Equals(s.Path, packPath, StringComparison.OrdinalIgnoreCase));
        return existing ?? new TableSource(SourceKind.Vanilla, packName, packPath);
    }

    /// <summary>True for a pack of one of the own projects inside the data folder; a same-named copy in another folder is a real mod.</summary>
    private static bool IsOwnPack(string path, string dataFolder, IReadOnlyCollection<string>? ownPackNames)
    {
        if (ownPackNames is not { Count: > 0 })
        {
            return false;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(path))?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var data = Path.GetFullPath(dataFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(folder, data, StringComparison.OrdinalIgnoreCase)
            && ownPackNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
    }

    private static bool Contains(List<TableSource> sources, string path) =>
        sources.Exists(s => s.Kind != SourceKind.Project && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));

    private static string? TryReadAllText(string path, out string error)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            error = "";
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return null;
        }
    }
}
