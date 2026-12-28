namespace TotalWarModTool.App;

// Texts of the backup of unsaved work.
public sealed partial class AppTexts
{
    public string StatusHintRecoveryFailed => T("status.recoveryFailed",
        "Unsaved changes could not be backed up. Save your work; the log has the details.");

    public string RecoveryTitle => T("recovery.title",
        "Unsaved changes from last time");

    public string RecoveryInterrupted(DateTime savedAt) => F("recovery.interrupted",
        "The app did not run on for long after this backup of {0} was restored. Restore it again?", savedAt);

    public string RecoveryBaseChanged(DateTime savedAt) => F("recovery.baseChanged",
        "There is a backup of {0}, but the file is not the one it was based on. If you keep the current version, the backup is deleted.", savedAt);

    public string RecoveryTabHasChanges(DateTime savedAt) => F("recovery.tabHasChanges",
        "There is a backup of {0}, but the tab already has new unsaved changes. If you keep the current version, the backup is deleted.", savedAt);

    public string RecoveryFileMissing(DateTime savedAt) => F("recovery.fileMissing",
        "There is a backup of {0}, but the file is no longer in the project.", savedAt);

    public string RecoveryUse => T("recovery.use",
        "Use the backup");

    public string RecoveryKeepCurrent => T("recovery.keepCurrent",
        "Keep the current version");

    public string RecoveryOpen => T("recovery.open",
        "Open the backup");

    public string RecoveryRestore => T("recovery.restore",
        "Restore");

    public string RecoveryDiscard => T("recovery.discard",
        "Discard");

    public string RecoveryLater => T("recovery.later",
        "Later");

    public string RecoveryKeep => T("recovery.keep",
        "Keep");

    public string RecoveryUnusable => T("recovery.unusable",
        "These backups cannot be used. If you keep them, you are asked again at the next start.");

    public string RecoveryBroken => T("recovery.broken",
        "These backups are damaged. Copies were kept:");

    public string RecoveryReasonProject => T("recovery.reason.project",
        "the project is not in the list or cannot be opened");

    public string RecoveryReasonFile => T("recovery.reason.file",
        "the file cannot be edited as a table or loc file");

    public string RecoveryReasonUnreadable => T("recovery.reason.unreadable",
        "the file cannot be read right now");

    public string RecoveryReasonVersion => T("recovery.reason.version",
        "the table has another version now");

    public string RecoveryReasonText => T("recovery.reason.text",
        "the content of the backup cannot be read");

    public string RecoveryReasonOlder => T("recovery.reason.older",
        "there is a newer backup of the same file");

    public string RecoveryReasonNewerVersion => T("recovery.reason.newerVersion",
        "it was written by a newer version of this app");

    public string RecoveryQuestionOpen => T("recovery.questionOpen",
        "It is still open whether the restored text fits. Refresh the object to be asked again.");

    public string RecoveryObjectChanged(DateTime savedAt) => F("recovery.objectChanged",
        "This text comes from a backup of {0}, but the object has changed since then. Keep the text?", savedAt);

    public string RecoveryOtherProject(DateTime savedAt, string savedProject, string activeProject) => F("recovery.otherProject",
        "This text comes from a backup of {0}. The project \"{1}\" was active then, now it is \"{2}\". Applying would write it into \"{2}\". Keep the text?",
        savedAt, savedProject, activeProject);

    public string RecoveryNoProject(DateTime savedAt, string savedProject) => F("recovery.noProject",
        "This text comes from a backup of {0}. The project \"{1}\" was active then, now none is. Keep the text?", savedAt, savedProject);

    public string RecoveryKeepText => T("recovery.keepText",
        "Keep the restored text");

    public string RecoveryDiscardText => T("recovery.discardText",
        "Discard restored text");

    public string RecoveryHint => T("recovery.hint",
        "This text was restored after a crash. It is not applied yet.");

    public string RecoveryDiscardConfirm(string objectName) => F("recovery.discardConfirm",
        "Discard the restored text of \"{0}\"? This cannot be undone.", objectName);

    public string RecoveryWaitingText => T("recovery.waitingText",
        "This text can only be applied after the object was built. The tab is built now; then try again.");

    public string StatusHintRestoredTabsOne => T("status.restoredTabs.one",
        "1 tab with unsaved changes was restored.");

    public string StatusHintRestoredTabsMany(int count) => F("status.restoredTabs.many",
        "{0} tabs with unsaved changes were restored.", count);
}
