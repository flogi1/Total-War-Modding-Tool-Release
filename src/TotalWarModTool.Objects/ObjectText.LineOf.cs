namespace TotalWarModTool.Objects;

/// <summary>Where a row stands in a rendered block. Line: index into BlockText.Lines. Section: index into ObjectView.Sections, null for the root row.</summary>
public sealed record BlockRowLine(int Line, int? Section);

public static partial class ObjectText
{
    /// <summary>
    /// The line of the row with this id, on its field line when the block shows the field on a line of its own, otherwise on its first line.
    /// Null when the block does not show the row (hidden section, no such row). The first row with the id wins. Pure.
    /// </summary>
    public static BlockRowLine? LineOf(ObjectView view, BlockText block, ObjectId rowId, string? field)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(rowId);

        if (rowId.Equals(view.Root?.RowId))
        {
            var rootLine = FieldLine(block, BlockLineKind.RootField, 0, block.Lines.Count - 1, field)
                ?? FirstLineOfKind(block, BlockLineKind.RootField)
                ?? 0;
            return new BlockRowLine(rootLine, null);
        }

        for (var i = 0; i < view.Sections.Count; i++)
        {
            var rows = view.Sections[i].Rows;
            for (var r = 0; r < rows.Count; r++)
            {
                if (!rowId.Equals(rows[r].RowId))
                {
                    continue;
                }

                var range = block.Sections.FirstOrDefault(s => s.Section == i)?.Rows.FirstOrDefault(row => row.Row == r);
                if (range is not null)
                {
                    return new BlockRowLine(FieldLine(block, BlockLineKind.RowField, range.FirstLine, range.LastLine, field) ?? range.FirstLine, i);
                }
            }
        }

        return null;
    }

    /// <summary>The first line of the kind in first..last that names the field (ignoring case), or null.</summary>
    private static int? FieldLine(BlockText block, BlockLineKind kind, int first, int last, string? field)
    {
        for (var i = first; i <= last; i++)
        {
            var line = block.Lines[i];
            if (line.Kind == kind
                && line.Spans.Any(span => span.Kind == SpanKind.FieldName && string.Equals(span.Text, field, StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        return null;
    }

    private static int? FirstLineOfKind(BlockText block, BlockLineKind kind)
    {
        for (var i = 0; i < block.Lines.Count; i++)
        {
            if (block.Lines[i].Kind == kind)
            {
                return i;
            }
        }

        return null;
    }
}
