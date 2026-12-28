using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>Picks the text for each reason the update library reports.</summary>
internal static class UpdateMessages
{
    private const string NoDetail = "?";

    public static string Of(AppTexts texts, UpdateCheckProblem problem, string? detail) => problem switch
    {
        UpdateCheckProblem.Network => texts.UpdateCheckNetwork,
        UpdateCheckProblem.HttpStatus => texts.UpdateCheckStatus(detail ?? NoDetail),
        UpdateCheckProblem.Unreadable => texts.UpdateCheckUnreadable,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };

    public static string Of(AppTexts texts, UpdateProblem problem, string? detail) => problem switch
    {
        UpdateProblem.NoSignedPackage => texts.UpdateProblemNoSignedPackage,
        UpdateProblem.BadSignature => texts.UpdateProblemBadSignature,
        UpdateProblem.InvalidManifest => texts.UpdateProblemInvalidManifest,
        UpdateProblem.TestPackage => texts.UpdateProblemTestPackage,
        UpdateProblem.VersionMismatch => texts.UpdateProblemVersionMismatch,
        UpdateProblem.NotNewer => texts.UpdateProblemNotNewer,
        UpdateProblem.ProtocolTooNew => texts.UpdateProblemProtocolTooNew,
        UpdateProblem.AssetMissing => texts.UpdateProblemAssetMissing,
        UpdateProblem.SizeMismatch => texts.UpdateProblemSizeMismatch,
        UpdateProblem.HashMismatch => texts.UpdateProblemHashMismatch,
        UpdateProblem.InvalidPackage => texts.UpdateProblemInvalidPackage,
        UpdateProblem.FileError => texts.UpdateProblemFileError(detail ?? NoDetail),
        UpdateProblem.Network => texts.UpdateProblemNetwork,
        UpdateProblem.AlreadyRunning => texts.UpdateInstallAlreadyRunning,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };

    public static string Of(AppTexts texts, InstallProblem problem, UpdatePaths paths) => problem switch
    {
        InstallProblem.NoInstallList => texts.UpdateInstallNoInstallList,
        InstallProblem.Elevated => texts.UpdateInstallElevated,
        InstallProblem.NotWritable => texts.UpdateInstallNotWritable(paths.InstallFolder),
        InstallProblem.IncompleteBackup => texts.UpdateInstallIncompleteBackup(paths.BackupFolder),
        InstallProblem.AlreadyRunning => texts.UpdateInstallAlreadyRunning,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };

    public static string Of(AppTexts texts, UpdateStopReason reason, UpdatePaths paths) => reason switch
    {
        UpdateStopReason.Unknown => texts.UpdateReasonUnknown,
        UpdateStopReason.CancelledByUser => texts.UpdateReasonCancelled,
        UpdateStopReason.Elevated => Of(texts, InstallProblem.Elevated, paths),
        UpdateStopReason.NotWritable => Of(texts, InstallProblem.NotWritable, paths),
        UpdateStopReason.NoInstallList => Of(texts, InstallProblem.NoInstallList, paths),
        UpdateStopReason.ForeignEntries => texts.UpdateReasonForeignEntries,
        UpdateStopReason.IncompleteBackup => Of(texts, InstallProblem.IncompleteBackup, paths),
        UpdateStopReason.FileError => texts.UpdateReasonFileError,
        UpdateStopReason.StartFailed => texts.UpdateReasonStartFailed,
        UpdateStopReason.NoStartSignal => texts.UpdateReasonNoStartSignal,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    /// <param name="waitingFor">Number of open windows; 0 while waiting means that another update is running.</param>
    public static string Of(AppTexts texts, UpdateRunnerPhase phase, int waitingFor) => phase switch
    {
        UpdateRunnerPhase.Waiting => waitingFor == 0 ? texts.UpdateApplyWaitingOther : texts.UpdateApplyWaiting(waitingFor),
        UpdateRunnerPhase.Swapping => texts.UpdateApplySwapping,
        UpdateRunnerPhase.Starting => texts.UpdateApplyStarting,
        UpdateRunnerPhase.Checking => texts.UpdateApplyChecking,
        UpdateRunnerPhase.RollingBack => texts.UpdateApplyRollingBack,
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null),
    };
}
