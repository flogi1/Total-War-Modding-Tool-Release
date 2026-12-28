namespace TotalWarModTool.App;

/// <summary>
/// Why a backup is not put in without a question. ObjectChanged: the text is in its object tab already, but the object is not the one it was
/// written for.
/// </summary>
public enum RecoveryQuestion { Interrupted, BaseChanged, TabHasChanges, FileMissing, ObjectChanged }

/// <summary>
/// Use: put the backup in. Drop: delete it. Later: leave it for the next start. For a text that is in its tab already: keep it, discard it, or
/// ask again after the next build.
/// </summary>
public enum RecoveryAnswer { Use, Drop, Later }

/// <summary>The questions about backups of unsaved work.</summary>
public interface IRecoveryDialogs
{
    /// <summary>Closing the window: <see cref="RecoveryAnswer.Later"/>.</summary>
    RecoveryAnswer Ask(RecoveryQuestion question, string file, DateTimeOffset savedAt);

    /// <summary>
    /// The text in the object tab was written while another project was active, and "Apply" would write it into the active one. Closing the
    /// window: <see cref="RecoveryAnswer.Later"/>.
    /// </summary>
    /// <param name="activeProject">Null: no project is active.</param>
    RecoveryAnswer AskProject(string objectName, DateTimeOffset savedAt, string savedProject, string? activeProject);

    /// <summary>True: delete the backups that cannot be used. Closing the window: false, keep them.</summary>
    bool AskDropUnusable(IReadOnlyList<string> lines);

    /// <summary>Damaged backups; copies of them were kept.</summary>
    void ShowBroken(IReadOnlyList<string> lines);
}
