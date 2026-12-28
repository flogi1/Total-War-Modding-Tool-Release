namespace TotalWarModTool.App;

// Texts of the shortcuts page of the settings window. Gestures that the menu or the toolbar show have their texts there and are reused.
public sealed partial class AppTexts
{
    public string SettingsCategoryShortcuts => T("settings.category.shortcuts", "Keyboard shortcuts");

    public string SettingsShortcutsHint => T("settings.shortcuts.hint", "For reference only; the keyboard shortcuts cannot be changed.");

    public string ShortcutsGroupMainWindow => T("shortcuts.groupMainWindow", "Main window");

    public string ShortcutsGroupGrid => T("shortcuts.groupGrid", "Table grid");

    public string ShortcutsGroupObject => T("shortcuts.groupObject", "Object view");

    public string ShortcutsGroupDialogs => T("shortcuts.groupDialogs", "Dialogs");

    public string ShortcutsCloseTabGesture => T("shortcuts.closeTabGesture", "Ctrl+W");

    public string ShortcutsCloseTab => T("shortcuts.closeTab", "Close the tab");

    public string ShortcutsNextTabGesture => T("shortcuts.nextTabGesture", "Ctrl+Tab");

    public string ShortcutsNextTab => T("shortcuts.nextTab", "Next tab");

    public string ShortcutsPreviousTabGesture => T("shortcuts.previousTabGesture", "Ctrl+Shift+Tab");

    public string ShortcutsPreviousTab => T("shortcuts.previousTab", "Previous tab");

    public string ShortcutsTabHeaderKeysGesture => T("shortcuts.tabHeaderKeysGesture", "Arrow keys, Home, End");

    public string ShortcutsTabHeaderKeys => T("shortcuts.tabHeaderKeys", "Choose a tab while a tab header has the focus");

    public string ShortcutsMiddleClickGesture => T("shortcuts.middleClickGesture", "Middle click");

    public string ShortcutsMiddleClickTab => T("shortcuts.middleClickTab", "Close the tab under the mouse (on its header)");

    public string ShortcutsOpenFileGesture => T("shortcuts.openFileGesture", "Enter, double click");

    public string ShortcutsOpenFile => T("shortcuts.openFile", "In the explorer: open the selected file in a tab");

    public string ShortcutsEditCellGesture => T("shortcuts.editCellGesture", "F2, double click, typing");

    public string ShortcutsEditCell => T("shortcuts.editCell", "Edit the cell");

    public string ShortcutsEnterGesture => T("shortcuts.enterGesture", "Enter");

    public string ShortcutsCommitCell => T("shortcuts.commitCell", "Take the typed value and go to the next row");

    public string ShortcutsEscGesture => T("shortcuts.escGesture", "Esc");

    public string ShortcutsDiscardCell => T("shortcuts.discardCell", "Discard the typed value");

    public string ShortcutsUndoTypingGesture => T("shortcuts.undoTypingGesture", "Ctrl+Z, Ctrl+Y");

    public string ShortcutsUndoTyping => T("shortcuts.undoTyping", "While a cell is being edited: undo or redo the typing in it");

    public string ShortcutsBackGesture => T("shortcuts.backGesture", "Alt+Left");

    public string ShortcutsForwardGesture => T("shortcuts.forwardGesture", "Alt+Right");

    public string ShortcutsCtrlClickGesture => T("shortcuts.ctrlClickGesture", "Ctrl+click");

    public string ShortcutsFollowLink => T("shortcuts.followLink", "Follow the reference under the mouse");

    public string ShortcutsNewTabClickGesture => T("shortcuts.newTabClickGesture", "Ctrl+Shift+click, middle click");

    public string ShortcutsFollowLinkNewTab => T("shortcuts.followLinkNewTab", "Open the reference in a new tab");

    public string ShortcutsSuggestGesture => T("shortcuts.suggestGesture", "Ctrl+Space");

    public string ShortcutsSuggest => T("shortcuts.suggest", "Show suggestions");

    public string ShortcutsDialogOk => T("shortcuts.dialogOk", "Press the default button (usually OK)");

    public string ShortcutsDialogCancel => T("shortcuts.dialogCancel", "Cancel or close the dialog");

    public string ShortcutsDownGesture => T("shortcuts.downGesture", "Down arrow");

    public string ShortcutsFilterToList => T("shortcuts.filterToList", "From the filter box into the list (New table, New building, New trait)");

    public string ShortcutsListToName => T("shortcuts.listToName", "In the list: take the choice and go on to the name or key");

    public string ShortcutsMoveEntryGesture => T("shortcuts.moveEntryGesture", "Alt+Up, Alt+Down");

    public string ShortcutsMoveEntry => T("shortcuts.moveEntry", "Settings: move the entry in a list");

    public string ShortcutsCommitField => T("shortcuts.commitField", "Settings: take the value of a field");
}
