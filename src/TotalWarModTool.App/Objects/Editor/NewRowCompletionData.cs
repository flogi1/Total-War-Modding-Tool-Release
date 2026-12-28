using System.Windows.Media;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// One entry of the suggestion list on a line that holds no row yet, or on a row head without field lines: it looks like a <see cref="SuggestionCompletionData"/>, but taking it
/// writes the whole row (the line and its indent replaced by the rendered row, as inserting from the catalog does on such a line:
/// <see cref="CandidateFill.WholeRow"/>).
/// </summary>
internal sealed class NewRowCompletionData : ICompletionData
{
    private readonly SuggestionCompletionData _shown;
    private readonly Func<string, CandidateLines> _render;
    private readonly string? _notice;

    /// <param name="sourceText">The name of the source, already shown in the user's language; null for none.</param>
    /// <param name="brushOf">Looks up a theme brush by resource key.</param>
    /// <param name="render">The rendered row for a candidate key.</param>
    /// <param name="notice">What the user should know about the row before taking it; shown as the last line of the description. Null for nothing.</param>
    public NewRowCompletionData(Suggestion suggestion, string? sourceText, Func<string, Brush?> brushOf, Func<string, CandidateLines> render,
        string? notice = null)
    {
        ArgumentNullException.ThrowIfNull(render);
        _shown = new SuggestionCompletionData(suggestion, sourceText, brushOf);
        _render = render;
        _notice = notice;
    }

    public ImageSource? Image => null;

    public string Text => _shown.Text;

    public object Content => _shown.Content;

    public object? Description => _notice is null ? _shown.Description : _shown.Description is string text ? text + "\n" + _notice : _notice;

    public double Priority => 0;

    /// <summary>Replaces the document line of the segment, from its start (the old indent included) to its end, and puts the caret where the row wants it.</summary>
    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        ArgumentNullException.ThrowIfNull(textArea);
        ArgumentNullException.ThrowIfNull(completionSegment);
        var document = textArea.Document;
        var line = document.GetLineByOffset(completionSegment.Offset);
        textArea.Caret.Offset = CandidateFill.Apply(document, line, CandidateFill.WholeRow(document.GetText(line), _render(Text)));
    }
}
