using TotalWarModTool.Editing;

namespace TotalWarModTool.App;

// What the backup of unsaved work needs from the tabs (see the classes in Recovery\).
public sealed partial class DocumentsController
{
    /// <summary>
    /// The changes of the tab were saved or given up: after a save, after a reload, and when the tab left the list. Not raised by undo, which
    /// can be taken back with redo.
    /// </summary>
    public event EventHandler<EditableRowsTabViewModel>? ChangesSettled;

    private void OnChangesSettled(EditableRowsTabViewModel tab) => ChangesSettled?.Invoke(this, tab);

    /// <summary>
    /// Puts the rows into the tab as one step. A cell in edit mode is committed first, so that the step is the latest one; a value that is
    /// not valid is dropped.
    /// </summary>
    internal void RestoreRows(EditableRowsTabViewModel tab, RowsReplacement rows)
    {
        if (!CommitPendingEdits([tab]))
        {
            tab.DiscardPendingEdit();
        }

        _history.Execute(tab.Document.ReplaceRows(rows));
    }
}
