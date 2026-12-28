using System.Reflection.Metadata;
using System.Text;

namespace TotalWarModTool.Release;

/// <summary>Searches a folder (the package, or an export of the public tree) for private marks.</summary>
public static class PackageScan
{
    /// <summary>
    /// "file: label" for every hit below the folder, ignoring ASCII case: in the content of a file as UTF-8 and UTF-16 (both byte orders), in its path relative
    /// to the folder, and in the document names of a portable PDB. An unreadable file throws, a <c>.pdb</c> that is no portable PDB throws
    /// <see cref="InvalidDataException"/>.
    /// </summary>
    public static IReadOnlyList<string> Find(string folder, IReadOnlyList<PrivateMark> marks, CancellationToken cancellation)
    {
        var needles = marks
            .SelectMany(mark => new[]
            {
                (mark, Bytes: Encoding.UTF8.GetBytes(mark.Text), Form: TextForm.Utf8),
                (mark, Bytes: Encoding.Unicode.GetBytes(mark.Text), Form: TextForm.Utf16),
                (mark, Bytes: Encoding.BigEndianUnicode.GetBytes(mark.Text), Form: TextForm.Utf16BigEndian),
            })
            .ToList();
        var hits = new List<string>();

        // This overload also returns hidden files and throws on a folder it may not read.
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            cancellation.ThrowIfCancellationRequested();
            var content = File.ReadAllBytes(file);
            var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
            var names = new List<string> { relative };
            if (file.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
            {
                names.AddRange(DocumentNames(content, relative));
            }

            // Both separators: a repository is written with "/", a user folder also with "\".
            var texts = names
                .SelectMany(name => new[] { name.Replace('\\', '/'), name.Replace('/', '\\') })
                .Select(Encoding.UTF8.GetBytes)
                .ToList();
            var labels = needles
                .Where(needle => Contains(content, needle.Bytes, needle.Form, needle.mark.WholeName)
                    || (needle.Form == TextForm.Utf8 && texts.Any(text => Contains(text, needle.Bytes, needle.Form, needle.mark.WholeName))))
                .Select(needle => needle.mark.Label)
                .Distinct();
            hits.AddRange(labels.Select(label => $"{relative}: {label}"));
        }

        return hits;
    }

    // A portable PDB stores every part of a document path on its own, so that no byte search finds two folders in a row.
    private static List<string> DocumentNames(byte[] content, string relative)
    {
        try
        {
            using var provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(content));
            var reader = provider.GetMetadataReader();
            return reader.Documents.Select(handle => reader.GetString(reader.GetDocument(handle).Name)).ToList();
        }
        catch (Exception exception) when (exception is BadImageFormatException or InvalidOperationException or ArgumentException or OverflowException or IOException)
        {
            throw new InvalidDataException($"{relative} ist keine lesbare portable PDB und lässt sich nicht durchsuchen.", exception);
        }
    }

    private static bool Contains(ReadOnlySpan<byte> content, ReadOnlySpan<byte> needle, TextForm form, bool wholeName)
    {
        // Jump from one candidate to the next by a byte that is not the zero of a big endian character: there are zeros everywhere.
        var anchor = form == TextForm.Utf16BigEndian ? 1 : 0;
        var lower = Lower(needle[anchor]);
        var upper = lower is >= (byte)'a' and <= (byte)'z' ? (byte)(lower - 32) : lower;
        for (var start = 0; start <= content.Length - needle.Length; start++)
        {
            var found = content[(start + anchor)..(content.Length - needle.Length + anchor + 1)].IndexOfAny(lower, upper);
            if (found < 0)
            {
                return false;
            }

            start += found;
            if (Matches(content.Slice(start, needle.Length), needle) && !(wholeName && NameGoesOn(content[(start + needle.Length)..], form)))
            {
                return true;
            }
        }

        return false;
    }

    // Not Ascii.EqualsIgnoreCase: that one never matches text with umlauts.
    private static bool Matches(ReadOnlySpan<byte> content, ReadOnlySpan<byte> needle)
    {
        for (var i = 0; i < needle.Length; i++)
        {
            if (Lower(content[i]) != Lower(needle[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static byte Lower(byte value) => value is >= (byte)'A' and <= (byte)'Z' ? (byte)(value + 32) : value;

    private static bool NameGoesOn(ReadOnlySpan<byte> rest, TextForm form)
    {
        var width = form == TextForm.Utf8 ? 1 : 2;
        if (rest.Length < width)
        {
            return false;
        }

        var (low, high) = form switch
        {
            TextForm.Utf8 => (rest[0], (byte)0),
            TextForm.Utf16 => (rest[0], rest[1]),
            _ => (rest[1], rest[0]),
        };
        var next = (char)low;
        return high == 0 && (char.IsAsciiLetterOrDigit(next) || next is '-' or '_');
    }

    private enum TextForm
    {
        Utf8,
        Utf16,
        Utf16BigEndian,
    }
}
