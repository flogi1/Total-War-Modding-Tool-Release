using System.Diagnostics;
using System.Globalization;
using System.Text;
using TotalWarModTool.Objects;
using TotalWarModTool.Operations;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Projects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Catalog;

/// <summary>
/// The in-memory search index of a load order (spec 4.2b, 5.4): every keyed row of every schema table and every game text. Holds only table
/// name, key, source and (for object tables) the display name per row, no cells. Read-only after construction.
/// </summary>
public sealed class WorkspaceIndex
{
    /// <summary>The <see cref="OperationProgress.Item"/> of the last progress report, for the pass over the game texts.</summary>
    public const string LocProgressItem = "loc";

    // Size model (spec assumption 3), x64: record overhead and list slot per entry, object overhead and UTF-16 text per string. Measured on
    // WH3 (2026-10-25) within 10 % of the real memory of the index.
    private const long RecordBytes = 40;
    private const long SlotBytes = 8;
    private const long StringBytes = 26;
    private const long CharBytes = 2;

    private WorkspaceIndex(IReadOnlyList<IndexEntry> entries, IReadOnlyList<LocIndexEntry> texts, IReadOnlySet<string> objectTables,
        string signature, int tableCount, long estimatedBytes, TimeSpan buildDuration)
    {
        Entries = entries;
        Texts = texts;
        ObjectTables = objectTables;
        Signature = signature;
        TableCount = tableCount;
        EstimatedBytes = estimatedBytes;
        BuildDuration = buildDuration;
    }

    /// <summary>The keyed rows, tables in ordinal order, rows in the order of the merged table.</summary>
    public IReadOnlyList<IndexEntry> Entries { get; }

    /// <summary>The game texts, keys in ordinal order.</summary>
    public IReadOnlyList<LocIndexEntry> Texts { get; }

    /// <summary>The object tables passed to Build (compared ignoring case); their rows got a display name.</summary>
    public IReadOnlySet<string> ObjectTables { get; }

    /// <summary>The <see cref="SignatureOf"/> of the load order, taken before the first table was read.</summary>
    public string Signature { get; }

    /// <summary>The tables that contributed at least one entry.</summary>
    public int TableCount { get; }

    /// <summary>
    /// Rough size: 48 bytes per entry and text (record and list slot) plus per string (key, name, loc key, text; every table name once)
    /// 26 bytes and 2 bytes per character.
    /// </summary>
    public long EstimatedBytes { get; }

    public TimeSpan BuildDuration { get; }

    /// <summary>True when the pack files and project files of the order are unchanged since the index was built.</summary>
    public bool IsCurrent(LoadOrder order) => Signature == SignatureOf(order);

    /// <summary>
    /// The object id of an entry, for opening its row: <see cref="ObjectId.TryParseDisplayKey"/> with the key field count of the table in
    /// <paramref name="graph"/> (the graph the index was built with). Null when the table has no key fields or the key does not split into them.
    /// </summary>
    public ObjectId? IdOf(IndexEntry entry, ReferenceGraph graph)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(graph);
        return ObjectId.TryParseDisplayKey(entry.Table, entry.Key, graph.KeyFields(entry.Table).Count);
    }

    /// <summary>
    /// Reads every schema table (ordinal order) that has key fields and rows, and the loc texts of the order. Progress: one report per schema
    /// table (Done = tables visited, Total = schema table count, Item = table name), then one with Item <see cref="LocProgressItem"/>.
    /// Throws only <see cref="OperationCanceledException"/>; the token is checked per table.
    /// </summary>
    public static WorkspaceIndex Build(GameSchema schema, ReferenceGraph graph, TableStore tables, LocStore loc, LoadOrder order,
        IEnumerable<string> objectTables, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(objectTables);

        var stopwatch = Stopwatch.StartNew();
        ct.ThrowIfCancellationRequested();
        // Taken first: a file that changes during the build makes the index stale instead of hiding the change.
        var signature = SignatureOf(order);
        var objects = new HashSet<string>(objectTables, StringComparer.OrdinalIgnoreCase);
        var texts = loc.Get(order, ct);

        // The schema's own key strings: one instance per table, shared by all its entries.
        var names = schema.Tables.Keys.ToArray();
        Array.Sort(names, StringComparer.Ordinal);
        long total = names.Length;

        var entries = new List<IndexEntry>();
        long bytes = 0;
        var tableCount = 0;
        for (var i = 0; i < names.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var table = names[i];
            if (graph.KeyFields(table).Count > 0)
            {
                var before = entries.Count;
                bytes += AddRows(tables.Get(table, order, ct), table, objects.Contains(table) ? texts : null, entries);
                if (entries.Count > before)
                {
                    tableCount++;
                    bytes += StringSize(table);
                }
            }

            progress?.Report(new OperationProgress(i + 1, total, table));
        }

        ct.ThrowIfCancellationRequested();
        progress?.Report(new OperationProgress(total, total, LocProgressItem));
        var keys = texts.KeysWithPrefix(string.Empty);
        var locEntries = new List<LocIndexEntry>(keys.Count);
        foreach (var key in keys)
        {
            if (texts.TryGet(key, out var text))
            {
                locEntries.Add(new LocIndexEntry(key, text.Text, text.Source.Kind));
                bytes += RecordBytes + SlotBytes + StringSize(key) + StringSize(text.Text);
            }
        }

        stopwatch.Stop();
        return new WorkspaceIndex(entries, locEntries, objects, signature, tableCount, bytes, stopwatch.Elapsed);
    }

    /// <summary>
    /// The state of the files behind the order, one line per source in order and then the loc pack ("loc|none" without one): "kind|path|length|ticks" for a pack file
    /// ("kind|path|missing" when it cannot be read); for a project every file below its pack folder, recursively and sorted ordinal
    /// ("project|path|missing" when the folder is missing or unreadable, "project|path|empty" when it holds no file). Reads no table and never throws.
    /// </summary>
    public static string SignatureOf(LoadOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var lines = new StringBuilder();
        foreach (var source in order.Sources)
        {
            if (source.Kind == SourceKind.Project)
            {
                AppendProject(lines, source.Path);
            }
            else
            {
                AppendFile(lines, KindText(source.Kind), source.Path);
            }
        }

        if (order.LocPack is { } locPack)
        {
            AppendFile(lines, KindText(locPack.Kind), locPack.Path);
        }
        else
        {
            // Keeps sources [A, B] without loc pack apart from sources [A] with loc pack B.
            AppendLine(lines, "loc|none");
        }

        return lines.ToString();
    }

    /// <summary>Adds one entry per row of the table and returns their estimated bytes; names come from loc when given.</summary>
    private static long AddRows(MergedTable merged, string table, LocTable? loc, List<IndexEntry> entries)
    {
        var definition = merged.Definition;
        var keyFields = merged.KeyFields;
        if (definition is null || keyFields.Count == 0 || merged.Rows.Count == 0)
        {
            return 0;
        }

        var types = new FieldType[keyFields.Count];
        for (var k = 0; k < types.Length; k++)
        {
            types[k] = definition.Fields[keyFields[k]].Type;
        }

        long bytes = 0;
        foreach (var row in merged.Rows)
        {
            string key;
            string? name = null;
            if (loc is null && types.Length == 1)
            {
                // A text cell formats to its own string instance: the key is shared with the cell, not copied.
                key = CellText.Format(types[0], row.Cells[keyFields[0]]);
            }
            else
            {
                var values = new string[types.Length];
                for (var k = 0; k < values.Length; k++)
                {
                    values[k] = CellText.Format(types[k], row.Cells[keyFields[k]]);
                }

                key = values.Length == 1 ? values[0] : string.Join(ObjectId.DisplayKeySeparator, values);
                if (loc is not null)
                {
                    name = ObjectBuilder.DisplayName(loc, new ObjectId(table, values));
                }
            }

            var source = row.Provenance.Source;
            entries.Add(new IndexEntry(table, key, source.Kind, source.Name, name));
            bytes += RecordBytes + SlotBytes + StringSize(key) + (name is null ? 0 : StringSize(name));
        }

        return bytes;
    }

    private static long StringSize(string text) => StringBytes + CharBytes * text.Length;

    private static void AppendFile(StringBuilder lines, string kind, string path)
    {
        var fingerprint = string.IsNullOrEmpty(path) ? null : FileFingerprint.TryRead(path);
        AppendLine(lines, fingerprint is null
            ? kind + "|" + path + "|missing"
            : kind + "|" + path + "|" + fingerprint.Length.ToString(CultureInfo.InvariantCulture) + "|"
                + fingerprint.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
    }

    private static void AppendProject(StringBuilder lines, string folder)
    {
        const string Kind = "project";
        string[] files;
        try
        {
            // An empty project path would resolve against the working directory.
            var pack = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, ProjectFile.PackFolder);
            if (pack is null || !Directory.Exists(pack))
            {
                AppendLine(lines, Kind + "|" + folder + "|missing");
                return;
            }

            files = Directory.GetFiles(pack, "*", SearchOption.AllDirectories);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLine(lines, Kind + "|" + folder + "|missing");
            return;
        }

        if (files.Length == 0)
        {
            AppendLine(lines, Kind + "|" + folder + "|empty");
            return;
        }

        Array.Sort(files, StringComparer.Ordinal);
        foreach (var file in files)
        {
            AppendFile(lines, Kind, file);
        }
    }

    private static void AppendLine(StringBuilder lines, string line)
    {
        if (lines.Length > 0)
        {
            lines.Append('\n');
        }

        lines.Append(line);
    }

    private static string KindText(SourceKind kind) => kind switch
    {
        SourceKind.Vanilla => "vanilla",
        SourceKind.Mod => "mod",
        _ => "project",
    };
}
