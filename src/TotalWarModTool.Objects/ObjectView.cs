using TotalWarModTool.Schema;

namespace TotalWarModTool.Objects;

/// <summary>Table (with suffix) and the key values in KeyFields order. Equality is ordinal on the values and ignores case on the table.</summary>
public sealed class ObjectId : IEquatable<ObjectId>
{
    /// <summary>What <see cref="DisplayKey"/> puts between the key values.</summary>
    public const string DisplayKeySeparator = " | ";

    /// <summary>Throws ArgumentException when a key value is null, so a builder never sees one.</summary>
    public ObjectId(string table, IReadOnlyList<string> keyValues)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(keyValues);
        var values = keyValues.ToArray();
        if (Array.IndexOf(values, null) >= 0)
        {
            throw new ArgumentException("A key value is null.", nameof(keyValues));
        }

        Table = table;
        KeyValues = values;
        JoinedKey = string.Concat(KeyValues);
        DisplayKey = string.Join(DisplayKeySeparator, KeyValues);
    }

    /// <summary>
    /// The inverse of <see cref="DisplayKey"/> for a table with <paramref name="keyCount"/> key fields: one key field takes the whole string as
    /// its value, several split it at <see cref="DisplayKeySeparator"/> (empty values stay). Null when keyCount is below 1 or the parts do not
    /// match keyCount; a value that itself contains the separator cannot be told apart and gives null or a wrong split.
    /// </summary>
    public static ObjectId? TryParseDisplayKey(string table, string displayKey, int keyCount)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(displayKey);
        if (keyCount < 1)
        {
            return null;
        }

        if (keyCount == 1)
        {
            return new ObjectId(table, [displayKey]);
        }

        var parts = displayKey.Split(DisplayKeySeparator, StringSplitOptions.None);
        return parts.Length == keyCount ? new ObjectId(table, parts) : null;
    }

    public string Table { get; }

    public IReadOnlyList<string> KeyValues { get; }

    /// <summary>The values joined with "" — the form loc keys use.</summary>
    public string JoinedKey { get; }

    /// <summary>
    /// The values joined with <see cref="DisplayKeySeparator"/> — the form the head, links and tab titles show; <see cref="TryParseDisplayKey"/>
    /// reads it back. JoinedKey stays the form for loc lookups.
    /// </summary>
    public string DisplayKey { get; }

    public bool Equals(ObjectId? other)
    {
        if (other is null)
        {
            return false;
        }

        if (!string.Equals(Table, other.Table, StringComparison.OrdinalIgnoreCase) || KeyValues.Count != other.KeyValues.Count)
        {
            return false;
        }

        for (var i = 0; i < KeyValues.Count; i++)
        {
            if (!string.Equals(KeyValues[i], other.KeyValues[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as ObjectId);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Table, StringComparer.OrdinalIgnoreCase);
        foreach (var value in KeyValues)
        {
            hash.Add(value, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    public override string ToString() => Table + ":" + string.Join('|', KeyValues);
}

public enum ReferenceResolution
{
    None,
    Found,
    NotFound,
    LocOnly,
    Unchecked,
}

/// <summary>Target is set for Found, and for Unchecked when the target table has exactly one key field and the referenced column is that key field. LocOnly is a reference whose target table is unknown to the schema but whose loc text exists (also in section rows, which never ask the table store). LocText is the loc text for LocOnly and the display name for Found when one exists. IsKey tells that the field is a key field of its table.</summary>
public sealed record FieldValue(string Name, FieldType Type, string Text, TableReference? Reference, ReferenceResolution Resolution, ObjectId? Target, string? LocText,
    bool IsKey = false)
{
    /// <summary>Set for a text field of a section row (the category says so) with a non-empty key; null otherwise.</summary>
    public TextFieldValue? TextValue { get; init; }
}

/// <summary>
/// The text a text field points at: the loc entry Prefix + key, read by the exact key only. Text and Source are null without a loc entry.
/// OtherUsers is the number of other rows of the load order that use the key in a text field with the same prefix.
/// </summary>
public sealed record TextFieldValue(string Prefix, string? Text, TableSource? Source, int OtherUsers);

/// <summary>RowId is null for tables without key. OtherEnd is set for rows of junction sections.</summary>
public sealed record ObjectRow(IReadOnlyList<FieldValue> Fields, RowProvenance Provenance, ObjectId? RowId, FieldValue? OtherEnd);

/// <summary>The parent section of a passed-through section: its table (with suffix) and its field that points at the root.</summary>
public sealed record SectionParent(string Table, string FieldName);

/// <summary>FieldName is the field of SourceTable that points at the root, or, with Through set, at a row of the parent section.</summary>
public sealed record ObjectSection(string SourceTable, string FieldName, bool IsJunction, IReadOnlyList<ObjectRow> Rows)
{
    /// <summary>Set for a passed-through section; null for a section that points at the root itself.</summary>
    public SectionParent? Through { get; init; }
}

/// <summary>Table without the _tables suffix, as the loc key spells it. Owner is the object the text belongs to: the root, a found reference target or a section row.</summary>
public sealed record LocEntry(string Table, string Column, string Key, string Text, TableSource Source, ObjectId Owner);

public enum ObjectWarningKind
{
    RootNotFound,
    SourceProblem,
    TableNotInSchema,
    LoadOrder,
}

/// <summary>Detail is short technical English, not a UI text.</summary>
public sealed record ObjectWarning(ObjectWarningKind Kind, string? Name, string Detail);

/// <summary>
/// The immutable model of one object: its row, its loc texts and the rows of other tables that point at it. Tables lists every table the
/// build asked the store for (the root first, then in fetch order, each once ignoring case), so the App can keep
/// <see cref="TableStore.SignatureOf"/> for each and <see cref="LocStore.SignatureOf"/> and compare them later to tell a stale view.
/// </summary>
public sealed record ObjectView(ObjectId Id, ObjectRow? Root, IReadOnlyList<LocEntry> Texts, IReadOnlyList<ObjectSection> Sections,
    IReadOnlyList<ObjectWarning> Warnings, LoadOrder Order, IReadOnlyList<string> Tables);
