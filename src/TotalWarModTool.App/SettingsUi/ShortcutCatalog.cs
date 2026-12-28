using System.Windows.Input;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App;

/// <summary>The groups of the shortcuts page, in the order of the page.</summary>
internal enum ShortcutGroup
{
    MainWindow,
    Grid,
    Object,
    Dialogs,
}

/// <summary>A key with its modifiers, as a KeyBinding or the key handling of the table grid sees it.</summary>
internal readonly record struct ShortcutKey(Key Key, ModifierKeys Modifiers);

/// <summary>
/// One line of the shortcuts page. <paramref name="Keys"/> are the keys the tool binds itself (a KeyBinding or a key of TableGrid.HandleKey);
/// empty for mouse gestures, keys that WPF controls handle themselves and keys handled in the code-behind of a single window.
/// </summary>
internal sealed record ShortcutEntry(ShortcutGroup Group, Func<AppTexts, string> Gesture, Func<AppTexts, string> Action, IReadOnlyList<ShortcutKey> Keys);

/// <summary>
/// The one list of the fixed shortcuts. A new KeyBinding or a new key in TableGrid.HandleKey goes here too; ShortcutCatalogTests fails
/// otherwise. Gesture texts that the menu or the toolbar show are the same text members, never copies.
/// </summary>
internal static class ShortcutCatalog
{
    private static ShortcutKey K(Key key, ModifierKeys modifiers = ModifierKeys.None) => new(key, modifiers);

    private static ShortcutEntry Toolbar(string id, params ShortcutKey[] keys) =>
        new(ShortcutGroup.MainWindow, t => t.ToolbarGesture(id) ?? string.Empty, t => t.ToolbarLabel(id), keys);

    private static ShortcutEntry Entry(ShortcutGroup group, Func<AppTexts, string> gesture, Func<AppTexts, string> action, params ShortcutKey[] keys) =>
        new(group, gesture, action, keys);

    public static IReadOnlyList<ShortcutEntry> All { get; } =
    [
        Toolbar(ToolbarItemIds.Save, K(Key.S, ModifierKeys.Control)),
        Toolbar(ToolbarItemIds.SaveAll, K(Key.S, ModifierKeys.Control | ModifierKeys.Shift)),
        Toolbar(ToolbarItemIds.Undo, K(Key.Z, ModifierKeys.Control)),
        Toolbar(ToolbarItemIds.Redo, K(Key.Y, ModifierKeys.Control)),
        Toolbar(ToolbarItemIds.RefreshPacks, K(Key.F5)),
        Toolbar(ToolbarItemIds.Build, K(Key.B, ModifierKeys.Control)),
        Toolbar(ToolbarItemIds.BuildAndInstall, K(Key.B, ModifierKeys.Control | ModifierKeys.Shift)),
        Toolbar(ToolbarItemIds.Catalog, K(Key.K, ModifierKeys.Control | ModifierKeys.Shift)),
        Toolbar(ToolbarItemIds.Search, K(Key.F, ModifierKeys.Control | ModifierKeys.Shift)),
        Entry(ShortcutGroup.MainWindow, t => t.ShortcutsCloseTabGesture, t => t.ShortcutsCloseTab, K(Key.W, ModifierKeys.Control)),
        Entry(ShortcutGroup.MainWindow, t => t.ShortcutsNextTabGesture, t => t.ShortcutsNextTab),
        Entry(ShortcutGroup.MainWindow, t => t.ShortcutsPreviousTabGesture, t => t.ShortcutsPreviousTab),
        Entry(ShortcutGroup.MainWindow, t => t.ShortcutsTabHeaderKeysGesture, t => t.ShortcutsTabHeaderKeys),
        Entry(ShortcutGroup.MainWindow, t => t.ShortcutsMiddleClickGesture, t => t.ShortcutsMiddleClickTab),
        Entry(ShortcutGroup.MainWindow, t => t.ShortcutsOpenFileGesture, t => t.ShortcutsOpenFile),

        Entry(ShortcutGroup.Grid, t => t.GridInsertRowGesture, t => t.GridInsertRow, K(Key.Insert)),
        Entry(ShortcutGroup.Grid, t => t.GridDeleteRowsGesture, t => t.GridDeleteRows, K(Key.Delete)),
        Entry(ShortcutGroup.Grid, t => t.GridDuplicateRowsGesture, t => t.GridDuplicateRows, K(Key.D, ModifierKeys.Control)),
        Entry(ShortcutGroup.Grid, t => t.GridCopyGesture, t => t.GridCopy, K(Key.C, ModifierKeys.Control)),
        Entry(ShortcutGroup.Grid, t => t.GridPasteGesture, t => t.GridPaste, K(Key.V, ModifierKeys.Control)),
        Entry(ShortcutGroup.Grid, t => t.ShortcutsEditCellGesture, t => t.ShortcutsEditCell),
        Entry(ShortcutGroup.Grid, t => t.ShortcutsEnterGesture, t => t.ShortcutsCommitCell),
        Entry(ShortcutGroup.Grid, t => t.ShortcutsEscGesture, t => t.ShortcutsDiscardCell),
        Entry(ShortcutGroup.Grid, t => t.ShortcutsUndoTypingGesture, t => t.ShortcutsUndoTyping,
            K(Key.Z, ModifierKeys.Control), K(Key.Y, ModifierKeys.Control)),

        Entry(ShortcutGroup.Object, t => t.ObjectsApplyGesture, t => t.ObjectsApply, K(Key.Return, ModifierKeys.Control)),
        Entry(ShortcutGroup.Object, t => t.ShortcutsBackGesture, t => t.ObjectsBack, K(Key.Left, ModifierKeys.Alt)),
        Entry(ShortcutGroup.Object, t => t.ShortcutsForwardGesture, t => t.ObjectsForward, K(Key.Right, ModifierKeys.Alt)),
        Entry(ShortcutGroup.Object, t => t.ShortcutsCtrlClickGesture, t => t.ShortcutsFollowLink),
        Entry(ShortcutGroup.Object, t => t.ShortcutsNewTabClickGesture, t => t.ShortcutsFollowLinkNewTab),
        Entry(ShortcutGroup.Object, t => t.ShortcutsSuggestGesture, t => t.ShortcutsSuggest, K(Key.Space, ModifierKeys.Control)),

        Entry(ShortcutGroup.Dialogs, t => t.ShortcutsEnterGesture, t => t.ShortcutsDialogOk),
        Entry(ShortcutGroup.Dialogs, t => t.ShortcutsEscGesture, t => t.ShortcutsDialogCancel),
        Entry(ShortcutGroup.Dialogs, t => t.ShortcutsDownGesture, t => t.ShortcutsFilterToList),
        Entry(ShortcutGroup.Dialogs, t => t.ShortcutsEnterGesture, t => t.ShortcutsListToName),
        Entry(ShortcutGroup.Dialogs, t => t.ShortcutsMoveEntryGesture, t => t.ShortcutsMoveEntry),
        Entry(ShortcutGroup.Dialogs, t => t.ShortcutsEnterGesture, t => t.ShortcutsCommitField),
    ];

    /// <summary>The title of a group on the page.</summary>
    public static string GroupTitle(AppTexts texts, ShortcutGroup group) => group switch
    {
        ShortcutGroup.MainWindow => texts.ShortcutsGroupMainWindow,
        ShortcutGroup.Grid => texts.ShortcutsGroupGrid,
        ShortcutGroup.Object => texts.ShortcutsGroupObject,
        _ => texts.ShortcutsGroupDialogs,
    };
}
