using TotalWarModTool.Projects;

namespace TotalWarModTool.App;

// Texts of the build chain in the status bar: the four step buttons and the reasons shown in their tooltips.
public sealed partial class AppTexts
{
    // One property per label so the locale check (which only calls members with default arguments) sees every key.
    public string ChainApplyOpen => T("chain.apply.open", "● Apply");

    public string ChainApplyDone => T("chain.apply.done", "Applied ✓");

    public string ChainSaveOpen => T("chain.save.open", "● Save");

    public string ChainSaveDone => T("chain.save.done", "Saved ✓");

    public string ChainBuildOpen => T("chain.build.open", "● Build");

    public string ChainBuildDone => T("chain.build.done", "Built ✓");

    public string ChainBuildStale => T("chain.build.stale", "Built (older)");

    public string ChainBuildUnknown => T("chain.build.unknown", "Build ?");

    public string ChainInstallOpen => T("chain.install.open", "● Install");

    public string ChainInstallDone => T("chain.install.done", "Installed ✓");

    public string ChainInstallStale => T("chain.install.stale", "Installed (older)");

    public string ChainInstallUnknown => T("chain.install.unknown", "Install ?");

    /// <summary>Label of a chain step button. Apply and Save only know Open and Done; Stale and Unknown cannot occur there and read as Open.</summary>
    public string ChainStepText(ChainStep step, ChainStatus status) => (step, status) switch
    {
        (ChainStep.Apply, ChainStatus.Done) => ChainApplyDone,
        (ChainStep.Save, ChainStatus.Done) => ChainSaveDone,
        (ChainStep.Save, _) => ChainSaveOpen,
        (ChainStep.Build, ChainStatus.Done) => ChainBuildDone,
        (ChainStep.Build, ChainStatus.Stale) => ChainBuildStale,
        (ChainStep.Build, ChainStatus.Unknown) => ChainBuildUnknown,
        (ChainStep.Build, _) => ChainBuildOpen,
        (ChainStep.Install, ChainStatus.Done) => ChainInstallDone,
        (ChainStep.Install, ChainStatus.Stale) => ChainInstallStale,
        (ChainStep.Install, ChainStatus.Unknown) => ChainInstallUnknown,
        (ChainStep.Install, _) => ChainInstallOpen,
        _ => ChainApplyOpen,
    };

    public string ChainAllDone => T("chain.allDone", "The game has your current state.");

    /// <param name="tabs">Titles of the object tabs, already joined.</param>
    public string ChainUnappliedTabs(string tabs) =>
        F("chain.reason.unappliedTabs", "Object tabs with text that is not applied yet: {0}", tabs);

    /// <param name="tabs">Titles of the tabs, already joined.</param>
    public string ChainUnsavedTabs(string tabs) => F("chain.reason.unsavedTabs", "Tabs with unsaved changes: {0}", tabs);

    /// <summary>Appended to a shortened tab list.</summary>
    public string ChainMoreTabs(int more) => F("chain.moreTabs", "and {0} more", more);

    public string ChainNoBuiltPack(string packName) =>
        F("chain.reason.noBuiltPack", "No pack has been built yet (build\\{0} is missing).", packName);

    /// <param name="file">The source file that is newer than the built pack.</param>
    public string ChainSourceNewer(string file) => F("chain.reason.sourceNewer", "{0} is newer than the built pack.", file);

    public string ChainPackFolderUnreadable(string detail) =>
        F("chain.reason.packFolderUnreadable", "The pack folder cannot be read: {0}", detail);

    public string ChainBuildFolderUnreadable(string detail) =>
        F("chain.reason.buildFolderUnreadable", "The build folder cannot be read: {0}", detail);

    public string ChainTimedOut(int seconds) =>
        F("chain.reason.timedOut", "The check took longer than {0} seconds and was stopped.", seconds);

    public string ChainNotInstalled => T("chain.reason.notInstalled", "The pack has not been installed yet.");

    public string ChainDataFileMissing => T("chain.reason.dataFileMissing", "The installed pack is missing from the data folder.");

    public string ChainDataFileChanged =>
        T("chain.reason.dataFileChanged", "The pack in the data folder is not the one this tool installed.");

    public string ChainInstalledFromUnknown =>
        T("chain.reason.installedFromUnknown", "Install once, then the tool knows the state.");

    public string ChainNoBuiltPackToCompare => T("chain.reason.noBuiltPackToCompare", "There is no built pack to compare with.");

    public string ChainBuildChanged(string built, string installedFrom) =>
        F("chain.reason.buildChanged", "The built pack ({0}) differs from the installed one ({1}).", built, installedFrom);

    /// <summary>Size and time of a pack file, e.g. "1234 bytes, 2026-10-17 12:00".</summary>
    public string ChainFingerprint(long length, string time) => F("chain.fingerprint", "{0} bytes, {1}", length, time);
}
