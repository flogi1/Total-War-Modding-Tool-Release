using System.Text;
using System.Text.Json;

namespace TotalWarModTool.Localization;

/// <summary>Line and position (both 1-based) and message of an error in a locale file.</summary>
public sealed record LocaleParseError(long Line, long Position, string Message)
{
    /// <summary>The file could not be read at all (locked, no access): there is no line to look at.</summary>
    public bool IsUnreadable { get; init; }
}

/// <summary>Content of a locale file: its texts (without comment keys) and the error if the file is broken or cannot be read.</summary>
public sealed record LocaleFile(IReadOnlyDictionary<string, string> Texts, LocaleParseError? Error);

/// <summary>Reads a flat JSON locale file (<c>locales/&lt;language&gt;.json</c>) into key/text pairs.</summary>
public static class LocaleFileReader
{
    private static readonly IReadOnlyDictionary<string, string> NoTexts = new Dictionary<string, string>();
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Keys starting with an underscore are comments, values that are not strings are ignored. Empty texts are kept in the result;
    /// callers treat them as missing. A missing file gives an empty result without an error.
    /// A file that cannot be read (locked, no access) gives an empty result with an error that says so (<see cref="LocaleParseError.IsUnreadable"/>).
    /// A broken file (invalid JSON, a root that is not an object, bytes that are not valid UTF-8 e.g. saved as ANSI, or a string that cannot be read e.g. a lone surrogate
    /// escape) gives an empty result with the error.
    /// </summary>
    public static LocaleFile Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new LocaleFile(NoTexts, null);
            }

            // JsonDocument accepts invalid UTF-8 bytes and only throws later when a text is read, so check the encoding first.
            var bytes = File.ReadAllBytes(path);
            var content = bytes.AsMemory(bytes.AsSpan().StartsWith(Utf8Bom) ? Utf8Bom.Length : 0);
            try
            {
                StrictUtf8.GetCharCount(content.Span);
            }
            catch (DecoderFallbackException ex)
            {
                return new LocaleFile(NoTexts, NotUtf8Error(content.Span, ex.Index));
            }

            using var document = JsonDocument.Parse(content);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new LocaleFile(NoTexts, new LocaleParseError(1, 1, "The root of the file is not a JSON object."));
            }

            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!property.Name.StartsWith('_') && property.Value.ValueKind == JsonValueKind.String)
                    {
                        texts[property.Name] = property.Value.GetString()!;
                    }
                }
            }
            catch (InvalidOperationException ex)
            {
                // Valid JSON that cannot be turned into a .NET string, e.g. a lone surrogate escape (\ud800). The position is unknown.
                return new LocaleFile(NoTexts, new LocaleParseError(1, 1, $"A key or text in the file cannot be read (check the \\u escape sequences): {ex.Message}"));
            }

            return new LocaleFile(texts, null);
        }
        catch (JsonException ex)
        {
            return new LocaleFile(NoTexts, new LocaleParseError((ex.LineNumber ?? 0) + 1, (ex.BytePositionInLine ?? 0) + 1, ex.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LocaleFile(NoTexts, new LocaleParseError(1, 1, ex.Message) { IsUnreadable = true });
        }
    }

    // Line and position (1-based, in bytes) of the first byte that is not valid UTF-8.
    private static LocaleParseError NotUtf8Error(ReadOnlySpan<byte> content, int index)
    {
        var lastLineBreak = content[..index].LastIndexOf((byte)'\n');
        var line = content[..index].Count((byte)'\n') + 1L;
        return new LocaleParseError(line, index - lastLineBreak, "The file is not valid UTF-8. Save it as UTF-8.");
    }
}
