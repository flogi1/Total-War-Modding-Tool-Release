namespace TotalWarModTool.Updates.Tests;

/// <summary>An invented old version in a program folder and a new one in a staging folder, for the tests that swap them.</summary>
internal sealed class InstallationFixture : IDisposable
{
    public const string Exe = UpdateProduct.ExecutableName;

    public static readonly AppVersion OldVersion = new(1, 1, 0);
    public static readonly AppVersion NewVersion = new(1, 2, 0);

    private readonly TempDir _temp = new();

    public InstallationFixture()
    {
        Paths = new UpdatePaths(UpdateRoot, _temp.File("Program Ä"));
        Write(Program, UpdateProduct.InstallListName, $"{Exe}\r\nold-only.dll\r\nprofiles\r\n");
        Write(Program, Exe, "old");
        Write(Program, "old-only.dll", "old");
        Write(Program, @"profiles\a.json", "old");
        Write(Staging, UpdateProduct.InstallListName, $"{Exe}\r\nlocales\r\nprofiles\r\n");
        Write(Staging, Exe, "new");
        Write(Staging, @"locales\de.json", "new");
        Write(Staging, @"profiles\a.json", "new");
    }

    public string UpdateRoot => _temp.File("updates");

    public UpdatePaths Paths { get; }

    public string Program => Paths.InstallFolder;

    public string Staging => Paths.StagingFolder(NewVersion);

    public string Marker => Path.Combine(Paths.BackupFolder, UpdatePaths.IncompleteMarkerName);

    public FakeAppLog Log { get; } = new();

    public void Dispose()
    {
        // A test that fails can leave read-only files, which nobody could delete.
        foreach (var entry in new DirectoryInfo(_temp.Path).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }

        _temp.Dispose();
    }

    public static void SetReadOnly(string path) => File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);

    public UpdateApplier Applier(Action<string>? beforeCopyFile = null) =>
        new(Paths, Log, attempts: 3, retryDelay: TimeSpan.FromMilliseconds(1)) { BeforeCopyFile = beforeCopyFile };

    public void CleanUp(AppVersion? current = null) => UpdateCleanup.Run(Paths, current ?? NewVersion, Log);

    /// <summary>Writes a file with its folders and returns its path.</summary>
    public static string Write(string folder, string name, string content)
    {
        var file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }

    /// <summary>Every file below the folder with its content (Base64), without the two folders of the updater.</summary>
    public static SortedDictionary<string, string> Snapshot(string folder)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(folder, file);
            if (name.Split('\\')[0] is not (UpdatePaths.BackupFolderName or UpdatePaths.FailedFolderName))
            {
                files.Add(name, Convert.ToBase64String(File.ReadAllBytes(file)));
            }
        }

        return files;
    }

    /// <summary>Opened so that nobody can move, delete or overwrite it.</summary>
    public static FileStream LockFile(string file) => File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
}
