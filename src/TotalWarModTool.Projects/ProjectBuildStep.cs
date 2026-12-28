using TotalWarModTool.Operations;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Projects;

/// <summary>
/// What one build step needs. <paramref name="DataFolder"/> null: only build, do not install. <paramref name="Recorded"/> is the pack the tool
/// installed for the project last time (null when none).
/// </summary>
public sealed record BuildStepRequest(string ProjectFolder, ModProject Project, GameSchema? Schema, GameTableVersions GameVersions,
    DateTimeOffset BuildTime, string? DataFolder, InstalledPack? Recorded, IReadOnlySet<string> VanillaPackNames, Func<string> NewGuid);

/// <summary>
/// What the install part of a run did. Uninstalled and Installed are null when that step did not run. Cancelled: the old pack was
/// removed and the install was cancelled afterwards.
/// </summary>
public sealed record InstallRun(InstallResult? Uninstalled, InstallResult? Installed, bool Cancelled);

/// <summary>What one build step did. Written is null when the plan had problems; Install is null when the pack was not to be installed or was not written.</summary>
public sealed record BuildStepRun(BuildPlan Plan, BuildResult? Written, InstallRun? Install);

/// <summary>The build-and-install step of a project, for a pool thread: shared by the build command and by whatever needs a fresh pack per project.</summary>
public static class ProjectBuildStep
{
    /// <summary>Computes the build, writes the pack and, with a data folder, installs it. Stops after the plan when it has problems.</summary>
    public static BuildStepRun Run(BuildStepRequest request, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        var project = request.Project;
        var plan = ProjectBuilder.ComputeBuild(request.ProjectFolder, project, request.Schema, request.GameVersions, request.NewGuid, progress, ct);
        if (plan.Problems.Count > 0)
        {
            return new BuildStepRun(plan, null, null);
        }

        var written = ProjectBuilder.WriteBuild(request.ProjectFolder, project, plan, request.BuildTime, progress, ct);
        if (written.Outcome != BuildOutcome.Built || request.DataFolder is not { } dataFolder)
        {
            return new BuildStepRun(plan, written, null);
        }

        return new BuildStepRun(plan, written,
            RunInstallOnly(written.PackPath!, project.PackName, request.Recorded, dataFolder, request.VanillaPackNames, progress, ct));
    }

    /// <summary>
    /// The install part of a run: copies the built pack into the data folder. The pack name may have changed since the last
    /// install: the old pack goes first, so that no stray file of ours stays behind.
    /// </summary>
    public static InstallRun RunInstallOnly(string builtPack, string packName, InstalledPack? recorded, string dataFolder, IReadOnlySet<string> vanilla,
        IProgress<OperationProgress> progress, CancellationToken ct)
    {
        var sameName = recorded is null || string.Equals(recorded.FileName, packName, StringComparison.OrdinalIgnoreCase);
        var request = new InstallRequest(dataFolder, packName, sameName ? recorded : null, vanilla);
        InstallResult? uninstalled = null;
        if (recorded is not null && !sameName)
        {
            // Nothing is removed unless the new pack can be installed afterwards: a file under the new name that is not ours (or any
            // other reason against the new name) stops the run here, with the old pack and its record untouched.
            var ownership = PackInstaller.CheckOwnership(request);
            if (ownership != InstallProblem.None)
            {
                return new InstallRun(null, new InstallResult(ownership, null, null), false);
            }

            // The last moment a cancel may stop the run without a trace: after the removal the run must end with a value.
            ct.ThrowIfCancellationRequested();
            progress.Report(new OperationProgress(0, null, recorded.FileName));
            uninstalled = PackInstaller.Uninstall(new InstallRequest(dataFolder, recorded.FileName, recorded, vanilla));
            if (uninstalled.Problem != InstallProblem.None)
            {
                return new InstallRun(uninstalled, null, false);
            }
        }

        try
        {
            progress.Report(new OperationProgress(0, null, packName));
            return new InstallRun(uninstalled, PackInstaller.Install(builtPack, request, ct), false);
        }
        catch (OperationCanceledException) when (uninstalled is not null)
        {
            // The old pack is gone. Ending without a value would leave its record in the list, so the cancel becomes the result.
            return new InstallRun(uninstalled, null, true);
        }
    }
}
