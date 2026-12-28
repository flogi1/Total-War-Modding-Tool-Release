using TotalWarModTool.Storage;

namespace TotalWarModTool.Categories;

/// <summary>Outcome of <see cref="TabCategoryStore.Load"/>. The notes are technical English, one per repair.</summary>
public sealed record TabCategoryLoadResult(LoadStatus Status, string? BadCopyPath, IReadOnlyList<string> Notes);

/// <summary>
/// Holds the category list of the user as categories.json in the roaming root. The list is global (not per game or project).
/// A broken file never blocks the start: it is copied to a .bad file and the defaults are used. Unusable values in a readable
/// file are repaired on load and reported as notes.
/// </summary>
public sealed class TabCategoryStore
{
    public const int SchemaVersion = 1;
    public const string FileName = "categories.json";

    private IReadOnlyList<TabCategory> _categories = TabCategoryDefaults.Create();
    private string? _protectedReason;

    public TabCategoryStore(string roamingRoot)
    {
        FilePath = Path.Combine(roamingRoot, FileName);
    }

    public string FilePath { get; }

    /// <summary>The current list in matching order, <c>other</c> last. The defaults until a file was loaded or saved.</summary>
    public IReadOnlyList<TabCategory> Categories => _categories;

    /// <summary>Why the file must not be overwritten (it was loaded as newer or unreadable; the list holds the defaults then); null when saving is allowed.</summary>
    public string? ProtectedReason => _protectedReason;

    /// <summary>Raised after the list changed (not when a load found the same content).</summary>
    public event EventHandler? Changed;

    public TabCategory? Find(string id) => _categories.FirstOrDefault(c => c.Id == id);

    /// <summary>
    /// Reads the file and takes its repaired list as <see cref="Categories"/>. Never throws for file problems. After the
    /// statuses <see cref="LoadStatus.NewerVersion"/> and <see cref="LoadStatus.Unreadable"/> the list is the defaults and
    /// <see cref="Save"/> refuses to overwrite the file.
    /// </summary>
    public TabCategoryLoadResult Load()
    {
        var result = JsonFileStore.Load(FilePath, SchemaVersion, () => new CategoryListFile());
        _protectedReason = result.Status switch
        {
            LoadStatus.NewerVersion => $"'{FilePath}' was written by a newer version of the tool",
            LoadStatus.Unreadable => $"'{FilePath}' could not be read",
            _ => null,
        };

        // A file that was not used is replaced by the defaults, whatever it held.
        var normalized = result.Status is LoadStatus.Loaded
            ? TabCategoryMatcher.Normalize(ToModel(result.Value.Categories))
            : new NormalizeResult(TabCategoryDefaults.Create(), []);
        var next = normalized.Categories;
        var notes = normalized.Notes;
        var differs = !SameContent(_categories, next);
        _categories = next;
        if (differs)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return new TabCategoryLoadResult(result.Status, result.BadCopyPath, notes);
    }

    /// <summary>
    /// Normalizes the list, takes it as <see cref="Categories"/>, raises <see cref="Changed"/> and writes the file atomically.
    /// <see cref="IOException"/> and <see cref="UnauthorizedAccessException"/> of the file system leave this method after the
    /// list was taken over; the caller reports them. Throws <see cref="InvalidOperationException"/> before changing anything
    /// when the file was loaded as newer or unreadable: saving would destroy what it holds.
    /// </summary>
    public void Save(IReadOnlyList<TabCategory> categories)
    {
        if (_protectedReason is not null)
        {
            throw new InvalidOperationException($"The category list was not saved: {_protectedReason}. Saving would overwrite it.");
        }

        _categories = TabCategoryMatcher.Normalize(categories).Categories;
        Changed?.Invoke(this, EventArgs.Empty);

        var file = new CategoryListFile
        {
            Categories = _categories.Select(c => (CategoryFile?)new CategoryFile
            {
                Id = c.Id,
                Name = c.Name,
                ColorHex = c.ColorHex,
                Rules = c.Rules.Select(r => (string?)r).ToList(),
            }).ToList(),
        };
        JsonFileStore.Save(FilePath, SchemaVersion, file);
    }

    private static bool SameContent(IReadOnlyList<TabCategory> a, IReadOnlyList<TabCategory> b) =>
        a.Count == b.Count
        && a.Zip(b).All(p => p.First.Id == p.Second.Id
            && p.First.Name == p.Second.Name
            && p.First.ColorHex == p.Second.ColorHex
            && p.First.Rules.SequenceEqual(p.Second.Rules));

    // Every member of the file is nullable: System.Text.Json delivers JSON null and missing properties as null, whatever the annotations say.
    // A missing list stays null so that Normalize gives the defaults.
    private static List<TabCategory>? ToModel(List<CategoryFile?>? raw) =>
        raw?.Where(c => c is not null).Select(c => new TabCategory(
            c!.Id ?? string.Empty,
            c.Name ?? string.Empty,
            c.ColorHex ?? string.Empty,
            (c.Rules ?? []).Where(r => r is not null).Select(r => r!).ToList())).ToList();

    // The file format. Separate from the model so that the file can be read leniently. schemaVersion is added by JsonFileStore.
    private sealed class CategoryListFile
    {
        public List<CategoryFile?>? Categories { get; set; }
    }

    private sealed class CategoryFile
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? ColorHex { get; set; }
        public List<string?>? Rules { get; set; }
    }
}
