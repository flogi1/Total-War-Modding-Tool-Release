using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects;

/// <summary>
/// The difference between the built object and the parsed block text (spec 5.3): rows to set, insert and delete, and loc texts to set and
/// insert. A pure function; the writing is another step.
/// </summary>
public static class ObjectDiff
{
    private const char KeySeparator = '\u0001';

    /// <summary>
    /// The diagnostics of the parsed object are carried over first, then the diff's own. With errors in the parsed object the diff is still
    /// computed where possible (so the App can show both), but callers must not apply a result with HasErrors. category tells which sections
    /// are hidden: their rows are never touched. referenceExists null means "do not check references". locKeyExists answers whether a loc
    /// key exists over the load order; null means "do not check the keys of text fields".
    /// </summary>
    public static ObjectChanges Compute(ObjectView baseline, ParsedObject parsed, CategoryDefinition? category, ReferenceGraph graph,
        ReferenceExists? referenceExists, Func<string, bool>? locKeyExists = null)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(graph);
        return new Run(baseline, parsed, category, graph, referenceExists, locKeyExists).Execute();
    }

    private sealed class Run
    {
        private readonly ObjectView _baseline;
        private readonly ParsedObject _parsed;
        private readonly CategoryDefinition? _category;
        private readonly ReferenceGraph _graph;
        private readonly ReferenceExists? _exists;
        private readonly Func<string, bool>? _locKeyExists;
        private readonly List<BlockDiagnostic> _diagnostics = [];
        private readonly List<RowChange> _rows = [];
        private readonly List<TextChange> _texts = [];

        // Lines of texts that are empty in the baseline and stay empty: the parser warns about every empty text, the diff knows which are new.
        private readonly HashSet<int> _alreadyEmptyLines = [];
        private readonly List<TextKeyRequest> _requests = [];
        private readonly Dictionary<string, LocEntry> _baselineTexts = new(StringComparer.Ordinal);

        // For the passed-through section being diffed: the parent keys as stored, by their trimmed form.
        private Dictionary<string, string> _storedParentKeys = new(StringComparer.Ordinal);

        public Run(ObjectView baseline, ParsedObject parsed, CategoryDefinition? category, ReferenceGraph graph, ReferenceExists? exists,
            Func<string, bool>? locKeyExists)
        {
            _baseline = baseline;
            _parsed = parsed;
            _category = category;
            _graph = graph;
            _exists = exists;
            _locKeyExists = locKeyExists;
            foreach (var entry in baseline.Texts)
            {
                _baselineTexts.TryAdd(entry.Key, entry);
            }
        }

        public ObjectChanges Execute()
        {
            _diagnostics.AddRange(_parsed.Diagnostics);
            var definition = _graph.Current(_baseline.Id.Table);
            if (definition is null)
            {
                return Result();
            }

            DiffRoot(definition);
            var rootShort = ObjectText.ShortTableName(_baseline.Id.Table);
            foreach (var text in _parsed.Texts)
            {
                AddText(rootShort + "_" + text.Column + "_" + _baseline.Id.JoinedKey, text);
            }

            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var section in _parsed.Sections)
            {
                if (done.Add(SectionKey(section.SourceTable, section.FieldName)))
                {
                    DiffSection(section, FindBaselineSection(section.SourceTable, section.FieldName));
                }
            }

            foreach (var section in _baseline.Sections)
            {
                if (section.Rows.Count > 0 && !done.Contains(SectionKey(section.SourceTable, section.FieldName)) && !IsHidden(section))
                {
                    DiffSection(null, section);
                }
            }

            return Result();
        }

        private ObjectChanges Result() => new(_rows, _texts,
            _diagnostics.Where(d => d.Kind != DiagnosticKind.EmptyText || !_alreadyEmptyLines.Contains(d.Line)).ToList()) { TextKeyRequests = _requests };

        private void Add(int line, DiagnosticKind kind, string detail, DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
            _diagnostics.Add(new BlockDiagnostic(line, severity, kind, detail));

        private static string SectionKey(string table, string field) => table + "." + field;

        private ObjectSection? FindBaselineSection(string table, string field) =>
            _baseline.Sections.FirstOrDefault(s => string.Equals(s.SourceTable, table, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.FieldName, field, StringComparison.OrdinalIgnoreCase));

        /// <summary>The fields the sentence pattern of the section names; null when the section is not shown as a sentence.</summary>
        private HashSet<string>? PatternFields(ParsedSection section) =>
            ObjectText.RuleFor(_category, section.SourceTable, section.FieldName) is { Mode: SectionMode.Sentence, Pattern: { } text }
                && ObjectText.TryParsePattern(text, out var parts)
                ? parts.Where(part => part.IsPlaceholder).Select(part => part.Text).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;

        private bool IsHidden(ObjectSection section) => ObjectText.RuleFor(_category, section.SourceTable, section.FieldName) is { Hidden: true };

        // ---- root ----

        private void DiffRoot(TableDefinition definition)
        {
            var table = _baseline.Id.Table;
            var keyIndexes = _graph.KeyFields(table);
            var (texts, invalid) = ParseCells(definition, _parsed.Root);
            var lines = LinesOf(definition, _parsed.Root);

            if (_baseline.Root is null)
            {
                var cells = new string[definition.Fields.Count];
                for (var i = 0; i < cells.Length; i++)
                {
                    var keyPosition = keyIndexes.ToList().IndexOf(i);
                    cells[i] = texts[i] ?? (keyPosition >= 0 && keyPosition < _baseline.Id.KeyValues.Count
                        ? _baseline.Id.KeyValues[keyPosition]
                        : DefaultText(definition.Fields[i].Type));
                    if (keyPosition >= 0 && keyPosition < _baseline.Id.KeyValues.Count
                        && !string.Equals(cells[i], _baseline.Id.KeyValues[keyPosition], StringComparison.Ordinal))
                    {
                        Add(lines[i] ?? 1, DiagnosticKind.RootKeyChanged, "the key field '" + definition.Fields[i].Name + "' cannot be changed");
                    }

                    if (texts[i] is not null && !invalid[i])
                    {
                        CheckReference(table, definition.Fields[i], texts[i]!, lines[i] ?? 1);
                    }
                }

                _rows.Add(new RowChange(RowChangeKind.Insert, table, null, null, cells, [], null, 1));
                return;
            }

            var baselineTexts = CellsOf(definition, _baseline.Root);
            var changed = new List<string>();
            var result = (string[])baselineTexts.Clone();
            for (var i = 0; i < result.Length; i++)
            {
                if (texts[i] is not { } text)
                {
                    continue;
                }

                if (keyIndexes.Contains(i))
                {
                    if (!SameValue(baselineTexts[i], text))
                    {
                        Add(lines[i] ?? 1, DiagnosticKind.RootKeyChanged, "the key field '" + definition.Fields[i].Name + "' cannot be changed");
                    }

                    continue;
                }

                if (SameValue(baselineTexts[i], text))
                {
                    continue;
                }

                result[i] = KeepTrailingWhitespace(baselineTexts[i], text);
                changed.Add(definition.Fields[i].Name);
                if (!invalid[i])
                {
                    CheckReference(table, definition.Fields[i], text, lines[i] ?? 1);
                }
            }

            if (changed.Count > 0)
            {
                _rows.Add(new RowChange(RowChangeKind.Set, table, null, null, result, changed, _baseline.Root.Provenance, 1, baselineTexts));
            }
        }

        // ---- sections ----

        private void DiffSection(ParsedSection? parsedSection, ObjectSection? baselineSection)
        {
            var table = parsedSection?.SourceTable ?? baselineSection!.SourceTable;
            var fieldName = parsedSection?.FieldName ?? baselineSection!.FieldName;
            var definition = _graph.Current(table);
            var fieldIndex = definition is null ? -1 : IndexOf(definition, fieldName);
            if (definition is null || fieldIndex < 0)
            {
                return;
            }

            // A passed-through row gets no value from the root: its field names the parent row and is a cell like any other. So no field
            // points at the root (pointing -1, no root value), and the parent field is part of the row identity when it is a key.
            var through = parsedSection?.Through ?? baselineSection?.Through;
            var pointing = through is null ? fieldIndex : -1;
            var rootValue = through is null ? RootValueOf(table, fieldName) : string.Empty;
            if (rootValue is null)
            {
                Add(parsedSection?.Line ?? 0, DiagnosticKind.UnknownSection, "the root value for '" + fieldName + "' cannot be resolved");
                return;
            }

            var keyIndexes = _graph.KeyFields(table);
            var baselineRows = baselineSection?.Rows ?? [];
            var baselineCells = baselineRows.Select(r => CellsOf(definition, r)).ToList();
            var matched = new bool[baselineRows.Count];
            var line = parsedSection?.Line ?? 0;

            var parentError = false;
            if (parsedSection is not null && through is not null)
            {
                var parents = ParentKeys(through);
                _storedParentKeys = StoredParentKeys(through, parents);
                var rows = RowsWithParent(parsedSection, through, parents);
                parentError = rows.Count < parsedSection.Rows.Count;
                parsedSection = parsedSection with { Rows = rows, Through = through };
            }

            if (parsedSection is not null)
            {
                if (keyIndexes.Count > 0)
                {
                    MatchByKey(parsedSection, definition, pointing, rootValue, keyIndexes, baselineRows, baselineCells, matched);
                }
                else
                {
                    MatchByFields(parsedSection, definition, pointing, rootValue, baselineRows, baselineCells, matched);
                }
            }

            // A row with a parent error stands for a row of the object that cannot be told for sure (the parent value may be missing or
            // mistyped), so nothing of the section counts as removed; the error keeps the text from being applied anyway.
            if (parentError)
            {
                return;
            }

            for (var i = 0; i < baselineRows.Count; i++)
            {
                if (!matched[i])
                {
                    var value = RootValueFor(definition, fieldName, pointing, rootValue, baselineCells[i]);
                    _rows.Add(new RowChange(RowChangeKind.Delete, table, fieldName, value, baselineCells[i], [], baselineRows[i].Provenance, line, baselineCells[i]));
                }
            }
        }

        /// <summary>
        /// The rows of a passed-through section that name a row of the parent section of the parsed text; every other row is an error. The
        /// measure is the text, not the load order: a parent may be new in it, or gone from it.
        /// </summary>
        private List<ParsedRow> RowsWithParent(ParsedSection section, SectionParent through, HashSet<string> parents)
        {
            var parentName = ObjectText.ShortTableName(through.Table);
            var rows = new List<ParsedRow>();
            foreach (var row in section.Rows)
            {
                var field = FindField(row, section.FieldName);
                var value = field?.Text.TrimEnd() ?? string.Empty;
                if (value.Length == 0)
                {
                    Add(field?.Line ?? row.Line, DiagnosticKind.ParentMissing, section.FieldName + " (" + parentName + ")");
                }
                else if (!parents.Contains(value))
                {
                    Add(field!.Line, DiagnosticKind.ParentNotInBlock, "'" + value + "' (" + parentName + ")");
                }
                else
                {
                    rows.Add(row);
                }
            }

            return rows;
        }

        /// <summary>The key values of the rows of the parent section, wherever it stands in the text, without trailing whitespace.</summary>
        private HashSet<string> ParentKeys(SectionParent through) =>
            new(ThroughTarget.ParentKeys(_parsed, _graph, through.Table, through.FieldName), StringComparer.Ordinal);

        /// <summary>
        /// The stored keys of the parent rows of the object that still stand in the text, by their trimmed form. The block trims every value,
        /// but the object is built by exact keys, so a new or moved row has to carry the stored one. A key stored without trailing whitespace wins.
        /// </summary>
        private Dictionary<string, string> StoredParentKeys(SectionParent through, HashSet<string> parsedKeys)
        {
            var stored = new Dictionary<string, string>(StringComparer.Ordinal);
            var section = FindBaselineSection(through.Table, through.FieldName);
            if (section is null || KeyName(through.Table) is not { } keyName)
            {
                return stored;
            }

            foreach (var row in section.Rows)
            {
                var key = row.Fields.FirstOrDefault(f => string.Equals(f.Name, keyName, StringComparison.OrdinalIgnoreCase))?.Text;
                var trimmed = key?.TrimEnd();
                if (trimmed is not null && parsedKeys.Contains(trimmed) && (trimmed == key || !stored.ContainsKey(trimmed)))
                {
                    stored[trimmed] = key!;
                }
            }

            return stored;
        }

        /// <summary>The key of the parent row as stored, for a parent value of the text; the value itself for a parent that is new in it.</summary>
        private string StoredParentKey(string value) => _storedParentKeys.GetValueOrDefault(value.TrimEnd(), value);

        /// <summary>The name of the single key field of the table, or null.</summary>
        private string? KeyName(string table)
        {
            var definition = _graph.Current(table);
            var keyIndexes = _graph.KeyFields(table);
            return definition is null || keyIndexes.Count != 1 ? null : definition.Fields[keyIndexes[0]].Name;
        }

        private static ParsedField? FindField(ParsedRow row, string name) =>
            row.Fields.LastOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>RootValue of a row change: the root's key value, or in a passed-through section (pointing -1) the parent value of the row.</summary>
        private static string RootValueFor(TableDefinition definition, string fieldName, int pointing, string rootValue, string[] cells) =>
            pointing >= 0 ? rootValue : cells[IndexOf(definition, fieldName)];

        /// <summary>
        /// The field that names the root or the parent row is not checked against the load order: the root exists, and a parent may be new in
        /// this text (RowsWithParent checks it).
        /// </summary>
        private static bool IsSectionField(ParsedSection section, FieldDefinition field) =>
            string.Equals(field.Name, section.FieldName, StringComparison.OrdinalIgnoreCase);

        private void MatchByKey(ParsedSection section, TableDefinition definition, int pointing, string rootValue, IReadOnlyList<int> keyIndexes,
            IReadOnlyList<ObjectRow> baselineRows, List<string[]> baselineCells, bool[] matched)
        {
            // The pointing field is the same in every row of the section, so it is not part of the identity.
            var identity = keyIndexes.Where(i => i != pointing).ToList();
            var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (var i = 0; i < baselineRows.Count; i++)
            {
                var key = string.Join(KeySeparator, identity.Select(k => baselineCells[i][k].TrimEnd()));
                if (!groups.TryGetValue(key, out var group))
                {
                    group = [];
                    groups[key] = group;
                }

                group.Add(i);
            }

            // Spec 5.10: an integer key may stay open in a new row; IntegerKeyAssignment gives it a value before the write plan. A key that
            // references another table is never open: it needs a row of that table, so an empty one stays an error.
            var integerKeys = identity
                .Where(k => definition.Fields[k].Type is FieldType.I32 or FieldType.I64 && definition.Fields[k].Reference is null)
                .ToList();
            var patternFields = PatternFields(section);

            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in section.Rows)
            {
                var (texts, invalid) = ParseCells(definition, row.Fields, integerKeys);
                var lines = LinesOf(definition, row.Fields);
                foreach (var k in integerKeys)
                {
                    if (texts[k] is null && patternFields is not null && !patternFields.Contains(definition.Fields[k].Name))
                    {
                        texts[k] = string.Empty;
                    }
                }

                var missing = identity.Where(k => texts[k] is null).ToList();
                if (missing.Count > 0)
                {
                    Add(row.Line, DiagnosticKind.UnknownLineForm, "key field " + definition.Fields[missing[0]].Name + " missing");
                    continue;
                }

                // A row with an open integer key matches no row of the object (their keys are never empty): it is always new, and several of them
                // do not repeat one another. It has no key a text could belong to yet.
                var open = integerKeys.Where(k => texts[k]!.Length == 0).ToList();
                if (open.Count > 0)
                {
                    InsertRow(section, definition, pointing, rootValue, row, texts, invalid, lines, open);
                    AddRowTexts(section, row, null);
                    continue;
                }

                var key = string.Join(KeySeparator, identity.Select(k => texts[k]!.TrimEnd()));
                seen[key] = seen.GetValueOrDefault(key) + 1;
                var ordinal = seen[key] - 1;
                groups.TryGetValue(key, out var group);

                if (group is not null && ordinal < group.Count)
                {
                    var index = group[ordinal];
                    matched[index] = true;
                    SetRow(section, definition, pointing, rootValue, row, texts, invalid, lines, baselineRows[index], baselineCells[index]);
                    AddRowTexts(section, row, baselineRows[index].RowId?.JoinedKey);
                    continue;
                }

                if (group is null && ordinal == 0)
                {
                    var cells = InsertRow(section, definition, pointing, rootValue, row, texts, invalid, lines);
                    AddRowTexts(section, row, string.Concat(keyIndexes.Select(k => cells[k])));
                    continue;
                }

                if (group is { Count: > 1 })
                {
                    Add(row.Line, DiagnosticKind.DuplicateCountExceeded, "more rows with this key than the object has");
                }
                else
                {
                    Add(row.Line, DiagnosticKind.KeyRepeated, "the key appears twice");
                }
            }
        }

        private void MatchByFields(ParsedSection section, TableDefinition definition, int pointing, string rootValue,
            IReadOnlyList<ObjectRow> baselineRows, List<string[]> baselineCells, bool[] matched)
        {
            foreach (var row in section.Rows)
            {
                var (texts, invalid) = ParseCells(definition, row.Fields);
                var lines = LinesOf(definition, row.Fields);
                var cells = new string[definition.Fields.Count];
                for (var i = 0; i < cells.Length; i++)
                {
                    cells[i] = i == pointing ? rootValue : texts[i] ?? DefaultText(definition.Fields[i].Type);
                }

                var index = -1;
                for (var i = 0; i < baselineCells.Count && index < 0; i++)
                {
                    if (!matched[i] && baselineCells[i].Zip(cells, SameValue).All(same => same))
                    {
                        index = i;
                    }
                }

                if (index >= 0)
                {
                    matched[index] = true;
                }
                else
                {
                    InsertRow(section, definition, pointing, rootValue, row with { TextFields = [] }, texts, invalid, lines);
                }

                // A keyless row has no key a loc key could be built from, and no wish key for a text field of its own.
                foreach (var textField in row.TextFields)
                {
                    Add(textField.Line, DiagnosticKind.TextWithoutOwnerKey, "the text field '" + textField.Field + "' is in a row without a key");
                }

                AddRowTexts(section, row, null);
            }
        }

        private void SetRow(ParsedSection section, TableDefinition definition, int pointing, string rootValue, ParsedRow row, string?[] texts,
            bool[] invalid, int?[] lines, ObjectRow baselineRow, string[] baselineCells)
        {
            var result = (string[])baselineCells.Clone();
            var changed = new List<string>();
            for (var i = 0; i < result.Length; i++)
            {
                if (i == pointing || texts[i] is not { } text || SameValue(baselineCells[i], text))
                {
                    continue;
                }

                // A parent field outside the key can move a row to another parent: it takes that parent's stored key, not the old row's whitespace.
                result[i] = pointing < 0 && IsSectionField(section, definition.Fields[i])
                    ? StoredParentKey(text)
                    : KeepTrailingWhitespace(baselineCells[i], text);
                changed.Add(definition.Fields[i].Name);
                if (!invalid[i] && !IsSectionField(section, definition.Fields[i]))
                {
                    CheckReference(section.SourceTable, definition.Fields[i], text, lines[i] ?? row.Line);
                }
            }

            var requests = new List<PendingRequest>();
            foreach (var textField in row.TextFields)
            {
                if (TextFieldIndex(section, definition, pointing, textField) is not { } found)
                {
                    continue;
                }

                var (index, prefix, _) = found;
                var name = definition.Fields[index].Name;
                var value = baselineRow.Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))?.TextValue;
                if (value?.Text is { } shown && string.Equals(ObjectText.NormalizeLineBreaks(shown), textField.Text, StringComparison.Ordinal))
                {
                    // Rule 1: unchanged, a shared key too. The block shows every line break as a newline, so the stored text is compared so.
                    if (textField.Text.Length == 0)
                    {
                        _alreadyEmptyLines.Add(textField.Line);
                    }

                    continue;
                }

                if (value is { OtherUsers: 0 })
                {
                    // Rule 2: only this row uses the key (the load order says so), so its text is overwritten; the field keeps its key.
                    var key = value.Prefix + baselineCells[index];
                    _texts.Add(value.Text is null
                        ? new TextChange(TextChangeKind.Insert, key, textField.Text, null, textField.Line)
                        : new TextChange(TextChangeKind.Set, key, textField.Text, value.Source, textField.Line));
                    continue;
                }

                // Rule 3: a shared key or an empty field forks; the cell stays empty until TextKeyAssignment gives the new key.
                result[index] = string.Empty;
                if (!changed.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    changed.Add(name);
                }

                requests.Add(new PendingRequest(found, textField));
            }

            CheckRequired(section, definition, pointing, result, invalid, lines, row.Line, requests);
            if (changed.Count > 0)
            {
                var value = RootValueFor(definition, section.FieldName, pointing, rootValue, baselineCells);
                _rows.Add(new RowChange(RowChangeKind.Set, section.SourceTable, section.FieldName, value, result, changed, baselineRow.Provenance, row.Line, baselineCells));
                AddRequests(definition, RootValueFor(definition, section.FieldName, pointing, rootValue, result), requests);
            }
        }

        private string[] InsertRow(ParsedSection section, TableDefinition definition, int pointing, string rootValue, ParsedRow row, string?[] texts,
            bool[] invalid, int?[] lines, IReadOnlyList<int>? openKeys = null)
        {
            var cells = new string[definition.Fields.Count];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = i == pointing ? rootValue : texts[i] ?? DefaultText(definition.Fields[i].Type);
                if (!IsSectionField(section, definition.Fields[i]) && texts[i] is not null && !invalid[i] && openKeys?.Contains(i) != true)
                {
                    CheckReference(section.SourceTable, definition.Fields[i], texts[i]!, lines[i] ?? row.Line);
                }
            }

            if (pointing < 0)
            {
                var parent = IndexOf(definition, section.FieldName);
                cells[parent] = StoredParentKey(cells[parent]);
            }

            // Rule 3: a quoted text in a new row always forks. Whether its key is shared is decided by the load order, never by the baseline,
            // and a new row (a copy, say) has an empty baseline: overwriting would change the shared text of the original.
            var requests = new List<PendingRequest>();
            foreach (var textField in row.TextFields)
            {
                if (TextFieldIndex(section, definition, pointing, textField) is { } found)
                {
                    cells[found.Index] = string.Empty;
                    requests.Add(new PendingRequest(found, textField));
                }
            }

            CheckRequired(section, definition, pointing, cells, invalid, lines, row.Line, requests);
            var value = RootValueFor(definition, section.FieldName, pointing, rootValue, cells);
            _rows.Add(new RowChange(RowChangeKind.Insert, section.SourceTable, section.FieldName, value, cells, [], null, row.Line));
            AddRequests(definition, value, requests);
            return cells;
        }

        private sealed record PendingRequest((int Index, string Prefix, IReadOnlyList<string> SharingFields) Field, ParsedTextField Text)
        {
            public int Index => Field.Index;
        }

        /// <summary>
        /// The field index, loc key prefix and the text fields of the table with that prefix for a quoted text field of the row; null for a field
        /// the table or the category does not have as a text field.
        /// </summary>
        private (int Index, string Prefix, IReadOnlyList<string> SharingFields)? TextFieldIndex(ParsedSection section, TableDefinition definition,
            int pointing, ParsedTextField textField)
        {
            var index = IndexOf(definition, textField.Field);
            return index < 0 || index == pointing || _category?.TextFieldOf(section.SourceTable, textField.Field) is not { } rule
                ? null
                : (index, rule.Prefix, _category.FieldsWithPrefix(section.SourceTable, rule.Prefix));
        }

        /// <summary>The requests of the row change just added: their RowIndex is its index (rows are only ever appended).</summary>
        private void AddRequests(TableDefinition definition, string wishKey, List<PendingRequest> requests)
        {
            foreach (var request in requests)
            {
                _requests.Add(new TextKeyRequest(_rows.Count - 1, definition.Fields[request.Index].Name, request.Field.Prefix, request.Field.SharingFields,
                    wishKey, request.Text.Text, request.Text.Line));
            }
        }

        /// <summary>
        /// A field the category marks as required that the row leaves empty is a warning (Detail: the field name), on its field line or else on the row head. Every row of
        /// the block is checked, unchanged ones too: a value saved empty earlier is not shown by the block. An invalid value has its error already.
        /// A field with a key request is empty only until the key is given.
        /// </summary>
        private void CheckRequired(ParsedSection section, TableDefinition definition, int pointing, string[] cells, bool[] invalid, int?[] lines, int rowLine,
            List<PendingRequest> requests)
        {
            if (_category is null)
            {
                return;
            }

            for (var i = 0; i < cells.Length; i++)
            {
                if (i != pointing && !invalid[i] && string.IsNullOrWhiteSpace(cells[i]) && !requests.Exists(r => r.Index == i)
                    && _category.IsRequired(section.SourceTable, definition.Fields[i].Name))
                {
                    Add(lines[i] ?? rowLine, DiagnosticKind.RequiredValueEmpty, definition.Fields[i].Name,
                        DiagnosticSeverity.Warning);
                }
            }
        }

        // ---- texts ----

        private void AddRowTexts(ParsedSection section, ParsedRow row, string? joinedKey)
        {
            foreach (var text in row.Texts)
            {
                if (joinedKey is null)
                {
                    Add(text.Line, DiagnosticKind.TextWithoutOwnerKey, "the row has no key a text can belong to");
                    continue;
                }

                AddText(ObjectText.ShortTableName(section.SourceTable) + "_" + text.Column + "_" + joinedKey, text);
            }
        }

        private void AddText(string key, ParsedText text)
        {
            if (!_baselineTexts.TryGetValue(key, out var existing))
            {
                _texts.Add(new TextChange(TextChangeKind.Insert, key, text.Text, null, text.Line));
            }
            else if (!string.Equals(existing.Text, text.Text, StringComparison.Ordinal))
            {
                _texts.Add(new TextChange(TextChangeKind.Set, key, text.Text, existing.Source, text.Line));
            }
            else if (text.Text.Length == 0)
            {
                _alreadyEmptyLines.Add(text.Line);
            }
        }

        // ---- cells ----

        /// <summary>
        /// The text of every field of the table the block gave (null where it did not), normalised through the field type. A text that does
        /// not fit the type is an error and stays as typed. A field of <paramref name="mayStayEmpty"/> left empty is "" without a diagnostic.
        /// </summary>
        private (string?[] Texts, bool[] Invalid) ParseCells(TableDefinition definition, IReadOnlyList<ParsedField> fields,
            IReadOnlyList<int>? mayStayEmpty = null)
        {
            var texts = new string?[definition.Fields.Count];
            var invalid = new bool[definition.Fields.Count];
            foreach (var field in fields)
            {
                var index = IndexOf(definition, field.Name);
                if (index < 0)
                {
                    continue;
                }

                if (mayStayEmpty?.Contains(index) == true && string.IsNullOrWhiteSpace(field.Text))
                {
                    texts[index] = string.Empty;
                    continue;
                }

                if (TryNormalize(definition.Fields[index].Type, field.Text, out var normalised, out var reason))
                {
                    texts[index] = normalised;
                }
                else
                {
                    texts[index] = field.Text;
                    invalid[index] = true;
                    Add(field.Line, DiagnosticKind.InvalidValue, "'" + definition.Fields[index].Name + "': " + reason);
                }
            }

            return (texts, invalid);
        }

        private static int?[] LinesOf(TableDefinition definition, IReadOnlyList<ParsedField> fields)
        {
            var lines = new int?[definition.Fields.Count];
            foreach (var field in fields)
            {
                var index = IndexOf(definition, field.Name);
                if (index >= 0)
                {
                    lines[index] = field.Line;
                }
            }

            return lines;
        }

        private static string[] CellsOf(TableDefinition definition, ObjectRow row)
        {
            var cells = new string[definition.Fields.Count];
            for (var i = 0; i < cells.Length; i++)
            {
                var value = row.Fields.FirstOrDefault(f => string.Equals(f.Name, definition.Fields[i].Name, StringComparison.OrdinalIgnoreCase));
                cells[i] = value?.Text ?? DefaultText(definition.Fields[i].Type);
            }

            return cells;
        }

        private static bool TryNormalize(FieldType type, string text, out string normalised, out string reason)
        {
            normalised = text;
            reason = string.Empty;
            if (type == FieldType.Unsupported)
            {
                return true;
            }

            if (!CellText.TryParse(type, text, out var value, out var why))
            {
                reason = why;
                return false;
            }

            try
            {
                normalised = CellText.Format(type, value);
            }
            catch (ArgumentException)
            {
                normalised = text;
            }

            return true;
        }

        /// <summary>
        /// The block shows values without their trailing whitespace, so an edited value gets the stored ending back. A value that was cleared
        /// stays empty: the user removed it, whitespace included.
        /// </summary>
        private static string KeepTrailingWhitespace(string baseline, string parsed)
        {
            var trimmed = baseline.TrimEnd();
            return trimmed.Length < baseline.Length && parsed.Length > 0 && !char.IsWhiteSpace(parsed[^1])
                ? parsed + baseline[trimmed.Length..]
                : parsed;
        }

        /// <summary>
        /// The block trims the end of every value, so a stored value that differs from the parsed one only by whitespace at its end (536 real
        /// values end with a space) is unchanged. An edit of such a value is still seen.
        /// </summary>
        private static bool SameValue(string baseline, string parsed) =>
            string.Equals(baseline, parsed, StringComparison.Ordinal) || string.Equals(baseline.TrimEnd(), parsed, StringComparison.Ordinal);

        private static string DefaultText(FieldType type) => type == FieldType.Unsupported ? string.Empty : CellText.Format(type, CellText.DefaultValue(type));

        private static int IndexOf(TableDefinition definition, string name)
        {
            for (var i = 0; i < definition.Fields.Count; i++)
            {
                if (string.Equals(definition.Fields[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>The key value of the root that the field of the section points at (the target column of the reference).</summary>
        private string? RootValueOf(string table, string fieldName)
        {
            var reference = _graph.Incoming(_baseline.Id.Table).FirstOrDefault(r =>
                string.Equals(r.SourceTable, table, StringComparison.OrdinalIgnoreCase) && string.Equals(r.FieldName, fieldName, StringComparison.OrdinalIgnoreCase));
            var rootDefinition = _graph.Current(_baseline.Id.Table);
            if (reference is null || rootDefinition is null)
            {
                return null;
            }

            var keys = _graph.KeyFields(_baseline.Id.Table);
            for (var position = 0; position < keys.Count && position < _baseline.Id.KeyValues.Count; position++)
            {
                if (string.Equals(rootDefinition.Fields[keys[position]].Name, reference.TargetColumn, StringComparison.OrdinalIgnoreCase))
                {
                    return _baseline.Id.KeyValues[position];
                }
            }

            return null;
        }

        /// <summary>
        /// A value that names no row of the target table is a warning. A text field of the category is no such reference (spec 5.5): its target
        /// exists only as loc, so its key is checked against the loc entry instead, when a query for loc keys was given.
        /// </summary>
        private void CheckReference(string table, FieldDefinition field, string value, int line)
        {
            if (value.Length == 0)
            {
                return;
            }

            if (_category?.TextFieldOf(table, field.Name) is { } textField)
            {
                var key = textField.Prefix + value;
                if (_locKeyExists is not null && !_locKeyExists(key))
                {
                    Add(line, DiagnosticKind.TextKeyWithoutText, key, DiagnosticSeverity.Warning);
                }

                return;
            }

            if (_exists is null || field.Reference is null)
            {
                return;
            }

            if (!_exists(_graph.ResolveTableName(field.Reference.Table), field.Reference.Column, value))
            {
                Add(line, DiagnosticKind.ReferenceNotFound, "'" + value + "' is not in " + field.Reference.Table + "." + field.Reference.Column,
                    DiagnosticSeverity.Warning);
            }
        }
    }
}
