using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// One entry of the suggestion list: the text to type, the muted detail (loc name or row count) and a badge for the source it comes from.
/// Text is only what gets typed; the list does not filter by it (the editor filters itself), so Content carries what the user reads.
/// </summary>
internal sealed class SuggestionCompletionData : ICompletionData
{
    private readonly Suggestion _suggestion;
    private readonly string? _sourceText;
    private readonly Func<string, Brush?> _brushOf;
    private TextBlock? _content;

    /// <param name="sourceText">The name of the source (pack file or project), already shown in the user's language; null for none.</param>
    /// <param name="brushOf">Looks up a theme brush by resource key.</param>
    public SuggestionCompletionData(Suggestion suggestion, string? sourceText, Func<string, Brush?> brushOf)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        ArgumentNullException.ThrowIfNull(brushOf);
        _suggestion = suggestion;
        _sourceText = sourceText;
        _brushOf = brushOf;
    }

    public ImageSource? Image => null;

    public string Text => _suggestion.Text;

    public object Content => _content ??= BuildContent();

    public object? Description => DescriptionText();

    public double Priority => 0;

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        ArgumentNullException.ThrowIfNull(textArea);
        ArgumentNullException.ThrowIfNull(completionSegment);
        textArea.Document.Replace(completionSegment, Text);
    }

    private string? DescriptionText()
    {
        var lines = new[] { _suggestion.Detail, _sourceText }.Where(line => !string.IsNullOrEmpty(line)).ToList();
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private TextBlock BuildContent()
    {
        var block = new TextBlock();
        block.Inlines.Add(new Run(_suggestion.Text));
        if (!string.IsNullOrEmpty(_suggestion.Detail))
        {
            block.Inlines.Add(Colored("  " + _suggestion.Detail, ThemePalette.ResourcePrefix + "ObjectTrailing"));
        }

        if (!string.IsNullOrEmpty(_sourceText))
        {
            block.Inlines.Add(Colored("  " + _sourceText, BadgeKeyOf(_suggestion.Source)));
        }

        return block;
    }

    private Run Colored(string text, string brushKey)
    {
        var run = new Run(text);
        if (_brushOf(brushKey) is { } brush)
        {
            run.Foreground = brush;
        }

        return run;
    }

    private static string BadgeKeyOf(SourceKind? source) => ThemePalette.ResourcePrefix + source switch
    {
        SourceKind.Mod => "ObjectMod",
        SourceKind.Project => "ObjectProject",
        SourceKind.Vanilla => "ObjectVanilla",
        _ => "ObjectTrailing",
    };
}
