namespace TotalWarModTool.Objects;

public enum DiagnosticSeverity
{
    Error,
    Warning,
}

public enum DiagnosticKind
{
    UnknownLineForm,
    HeadChanged,
    UnknownField,
    UnknownSection,
    HiddenSection,
    FieldWithoutRow,
    SentenceMismatch,
    FieldRepeated,
    ControlCharacter,
    UnterminatedText,
    RootFieldMissing,
    EmptyText,
    KeyRepeated,
    DuplicateCountExceeded,
    RootKeyChanged,
    InvalidValue,
    ReferenceNotFound,
    TextWithoutOwnerKey,
    RequiredValueEmpty,
    TextKeyWithoutText,
    NoFreeTextKey,
    ParentMissing,
    ParentNotInBlock,
}

/// <summary>Line is 1-based (0: none, from a copy). Detail is short technical English (the App translates by Kind; it shows Detail only for a diagnostic without a line, and in logs).</summary>
public sealed record BlockDiagnostic(int Line, DiagnosticSeverity Severity, DiagnosticKind Kind, string Detail);

public sealed record ParsedField(string Name, string Text, int Line);

public sealed record ParsedText(string Column, string Text, int Line);

/// <summary>A quoted value of a text field of the category: the text itself, not a key (spec 5.3).</summary>
public sealed record ParsedTextField(string Field, string Text, int Line);

/// <summary>
/// Fields hold the key fields and field lines of the row. The field that points at the root is never among them; in a passed-through
/// section the parent field is one of them. Texts are its loc lines. TextFields are its quoted text fields.
/// </summary>
public sealed record ParsedRow(IReadOnlyList<ParsedField> Fields, IReadOnlyList<ParsedText> Texts, int Line)
{
    public IReadOnlyList<ParsedTextField> TextFields { get; init; } = [];
}

/// <summary>
/// FieldName is the field of SourceTable that points at the root, or at the parent row when Through is set (resolved by the parser from
/// the section head, the graph and the category).
/// </summary>
public sealed record ParsedSection(string SourceTable, string FieldName, IReadOnlyList<ParsedRow> Rows, int Line)
{
    /// <summary>Set for a passed-through section: the section its rows point at.</summary>
    public SectionParent? Through { get; init; }
}

public sealed record ParsedObject(ObjectId Id, IReadOnlyList<ParsedField> Root, IReadOnlyList<ParsedText> Texts, IReadOnlyList<ParsedSection> Sections,
    IReadOnlyList<BlockDiagnostic> Diagnostics)
{
    public bool HasErrors => Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
}
