using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Editing;

namespace TotalWarModTool.App;

/// <summary>
/// The suggestion list of the object block editor: AvalonEdit's CompletionWindow over the value span of a line. The built-in filter only looks
/// at ICompletionData.Text, which would hide entries that match by their detail, so it is off: the caller filters and refills the list.
/// The window is a window of its own and AvalonEdit gives it and its items system colours, so they take the theme tokens here.
/// </summary>
internal static class EditorCompletion
{
    /// <summary>The narrowest the window gets; it grows with its widest entry up to <see cref="MaxListWidth"/>.</summary>
    internal const double MinListWidth = 320;

    /// <summary>The widest the window gets.</summary>
    internal const double MaxListWidth = 640;

    /// <summary>The key of the item style in Themes/Controls.xaml.</summary>
    internal const string ItemStyleKey = "ThemeCompletionItem";

    /// <summary>
    /// Opens the window over [startOffset, endOffset] of the document. The first item is selected. The window closes by itself when the caret leaves
    /// the span or the user inserts an item.
    /// </summary>
    public static CompletionWindow Open(TextArea textArea, int startOffset, int endOffset, IReadOnlyList<ICompletionData> items)
    {
        ArgumentNullException.ThrowIfNull(textArea);
        ArgumentNullException.ThrowIfNull(items);
        var window = new CompletionWindow(textArea)
        {
            StartOffset = startOffset,
            EndOffset = endOffset,
            CloseWhenCaretAtBeginning = false,
        };
        window.CompletionList.IsFiltering = false;
        SizeToEntries(window);
        ApplyTheme(window, textArea);
        Fill(window, items);
        window.Show();
        return window;
    }

    /// <summary>Replaces the items of an open window and selects the first.</summary>
    public static void Refill(CompletionWindow window, IReadOnlyList<ICompletionData> items)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(items);
        Fill(window, items);
    }

    // AvalonEdit fixes the width at 175, too narrow for a key with its name and source: the window follows its widest entry within the bounds.
    // The height keeps following the entries as AvalonEdit has it (up to its MaxHeight).
    private static void SizeToEntries(CompletionWindow window)
    {
        window.ClearValue(FrameworkElement.WidthProperty);
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.MinWidth = MinListWidth;
        window.MaxWidth = MaxListWidth;
    }

    private static void ApplyTheme(CompletionWindow window, TextArea textArea)
    {
        SetBrushes(window);
        window.CompletionList.ApplyTemplate();
        if (window.CompletionList.ListBox is { } list)
        {
            SetBrushes(list);
            // AvalonEdit's template sets its own item style (system highlight), which only a local value replaces.
            if (textArea.TryFindResource(ItemStyleKey) is Style itemStyle)
            {
                list.ItemContainerStyle = itemStyle;
            }
        }
    }

    private static void SetBrushes(Control control)
    {
        control.SetResourceReference(Control.BackgroundProperty, ThemePalette.ResourcePrefix + "PanelBackground");
        control.SetResourceReference(Control.ForegroundProperty, ThemePalette.ResourcePrefix + "Text");
        control.SetResourceReference(Control.BorderBrushProperty, ThemePalette.ResourcePrefix + "ControlBorder");
    }

    private static void Fill(CompletionWindow window, IReadOnlyList<ICompletionData> items)
    {
        var data = window.CompletionList.CompletionData;
        data.Clear();
        foreach (var item in items)
        {
            data.Add(item);
        }

        window.CompletionList.SelectedItem = items.Count > 0 ? items[0] : null;
    }
}
