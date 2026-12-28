using TotalWarModTool.Operations;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Projects.Tests;

public class ProjectBuildStepTests
{
    private static readonly DateTimeOffset BuildTime = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
    private static readonly IReadOnlySet<string> Vanilla = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "data.pack" };

    // A project folder with one raw file in its pack folder (or without a pack folder), and an empty data folder.
    private static (string Folder, ModProject Project, string Data) Fixture(TempDir dir, bool withPackFolder = true)
    {
        var folder = Path.Combine(dir.Path, "proj");
        var project = ProjectFile.CreateNew(folder, "My Mod", "warhammer_3", "my.pack", ["base.pack"]).Project!;
        if (withPackFolder)
        {
            var file = Path.Combine(folder, "pack", "text", "x.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, [1, 2, 3]);
        }
        else
        {
            Directory.Delete(Path.Combine(folder, "pack"), true);
        }

        var data = Path.Combine(dir.Path, "data");
        Directory.CreateDirectory(data);
        return (folder, project, data);
    }

    private static BuildStepRequest Request(string folder, ModProject project, string? dataFolder, InstalledPack? recorded = null) =>
        new(folder, project, null, new GameTableVersions(new Dictionary<string, int>()), BuildTime, dataFolder, recorded, Vanilla, () => TestData.HeaderGuid);

    [Fact] public void Run_without_data_folder_builds_and_does_not_install()
    {
        using var dir = new TempDir();
        var (folder, project, _) = Fixture(dir);
        var run = ProjectBuildStep.Run(Request(folder, project, null), new Progress<OperationProgress>(), CancellationToken.None);
        Assert.Equal((BuildOutcome.Built, true), (run.Written!.Outcome, run.Install is null));
        Assert.True(File.Exists(run.Written.PackPath));
    }

    [Fact] public void Run_with_data_folder_installs_the_built_pack()
    {
        using var dir = new TempDir();
        var (folder, project, data) = Fixture(dir);
        var run = ProjectBuildStep.Run(Request(folder, project, data), new Progress<OperationProgress>(), CancellationToken.None);
        Assert.Equal(InstallProblem.None, run.Install!.Installed!.Problem);
        Assert.True(File.Exists(Path.Combine(data, "my.pack")));
    }

    [Fact] public void Run_with_a_renamed_pack_removes_the_old_pack_first()
    {
        using var dir = new TempDir();
        var (folder, project, data) = Fixture(dir);
        var oldFile = Path.Combine(data, "old.pack");
        File.WriteAllBytes(oldFile, [9, 9]);
        var recorded = new InstalledPack("old.pack", 2, File.GetLastWriteTimeUtc(oldFile));
        var run = ProjectBuildStep.Run(Request(folder, project, data, recorded), new Progress<OperationProgress>(), CancellationToken.None);
        Assert.Equal((InstallProblem.None, InstallProblem.None), (run.Install!.Uninstalled!.Problem, run.Install.Installed!.Problem));
        Assert.False(File.Exists(oldFile));
        Assert.True(File.Exists(Path.Combine(data, "my.pack")));
    }

    [Fact] public void Run_with_problems_writes_nothing()
    {
        using var dir = new TempDir();
        var (folder, project, data) = Fixture(dir, withPackFolder: false);
        var run = ProjectBuildStep.Run(Request(folder, project, data), new Progress<OperationProgress>(), CancellationToken.None);
        Assert.Equal((true, true, true), (run.Plan.Problems.Count > 0, run.Written is null, run.Install is null));
    }

    [Fact] public void RunInstallOnly_installs_a_pack_that_is_already_built()
    {
        using var dir = new TempDir();
        var (_, _, data) = Fixture(dir);
        var built = dir.File("built.pack");
        File.WriteAllBytes(built, [1, 2, 3]);
        var run = ProjectBuildStep.RunInstallOnly(built, "my.pack", null, data, Vanilla, new Progress<OperationProgress>(), CancellationToken.None);
        Assert.Equal((InstallProblem.None, false), (run.Installed!.Problem, run.Cancelled));
        Assert.True(File.Exists(Path.Combine(data, "my.pack")));
    }
}
