using TotalWarModTool.Schema;

namespace TotalWarModTool.Objects;

/// <summary>The grammar of a block line, shared by <see cref="ObjectTextParser"/> and <see cref="ObjectText.FieldAt"/>.</summary>
internal static class LineGrammar
{
    /// <summary>
    /// The pattern read backwards: the first literal must start the text, the last one end it, the others are searched in order, and a
    /// placeholder takes the (trimmed) text up to the next literal. A text that ends where the pattern's last literal ends is complete.
    /// </summary>
    internal static bool TryMatchPattern(IReadOnlyList<ObjectText.PatternPart> parts, string text, out List<(string Name, string Value)> values)
    {
        var matched = TryMatchPatternSpans(parts, text, out var spans);
        values = spans.Select(span => (span.Name, text.Substring(span.Start, span.Length))).ToList();
        return matched;
    }

    /// <summary>
    /// <see cref="TryMatchPattern"/> with the place of each value instead of its text: Start and Length cover the value as
    /// <see cref="string.Trim()"/> leaves it (an empty value starts where the white space before it ends).
    /// </summary>
    internal static bool TryMatchPatternSpans(IReadOnlyList<ObjectText.PatternPart> parts, string text, out List<(string Name, int Start, int Length)> spans)
    {
        spans = [];
        var position = 0;
        string? pending = null;
        var pendingStart = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (part.IsPlaceholder)
            {
                if (pending is not null)
                {
                    return false;
                }

                pending = part.Text;
                pendingStart = position;
                continue;
            }

            int index;
            if (i == 0)
            {
                if (!text.StartsWith(part.Text, StringComparison.Ordinal))
                {
                    return false;
                }

                index = 0;
            }
            else if (i == parts.Count - 1)
            {
                index = text.EndsWith(part.Text, StringComparison.Ordinal) ? text.Length - part.Text.Length : -1;
            }
            else
            {
                index = text.IndexOf(part.Text, position, StringComparison.Ordinal);
            }

            if (index < position)
            {
                return false;
            }

            if (pending is not null)
            {
                spans.Add(TrimmedSpan(pending, text, pendingStart, index));
                pending = null;
            }

            position = index + part.Text.Length;
        }

        if (pending is not null)
        {
            spans.Add(TrimmedSpan(pending, text, pendingStart, text.Length));
            return true;
        }

        return position == text.Length;
    }

    /// <summary>The part of text[start..end] that Trim keeps.</summary>
    private static (string Name, int Start, int Length) TrimmedSpan(string name, string text, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        return (name, start, end - start);
    }

    internal static (int End, int Next)? FindNextField(string value, TableDefinition definition)
    {
        for (var i = 0; i + 1 < value.Length; i++)
        {
            if (value[i] != ' ' || value[i + 1] != ' ')
            {
                continue;
            }

            var next = i;
            while (next < value.Length && value[next] == ' ')
            {
                next++;
            }

            if (next < value.Length && StartsWithAssignment(value, next, definition))
            {
                return (i, next);
            }

            i = next - 1;
        }

        return null;
    }

    private static bool StartsWithAssignment(string text, int start, TableDefinition definition)
    {
        foreach (var field in definition.Fields)
        {
            if (text.Length - start < field.Name.Length || string.Compare(text, start, field.Name, 0, field.Name.Length, StringComparison.OrdinalIgnoreCase) != 0)
            {
                continue;
            }

            var position = start + field.Name.Length;
            while (position < text.Length && text[position] == ' ')
            {
                position++;
            }

            if (position < text.Length && text[position] == '=')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>"name = value": the name is everything before the first '=' (no spaces), the value starts after one optional space.</summary>
    internal static bool TryAssignment(string text, out string name, out string value)
    {
        name = string.Empty;
        value = string.Empty;
        var equals = text.IndexOf('=', StringComparison.Ordinal);
        if (equals <= 0)
        {
            return false;
        }

        name = text[..equals].Trim();
        if (name.Length == 0 || name.Any(char.IsWhiteSpace))
        {
            return false;
        }

        value = text[(equals + 1)..];
        if (value.StartsWith(' '))
        {
            value = value[1..];
        }

        return true;
    }
}
