namespace TotalWarModTool.Session;

/// <summary>The stored form of <see cref="SessionObjectTab"/>, for session.json and the backups. Read leniently: any member may be null.</summary>
internal sealed class ObjectTabFile
{
    public List<RefFile?>? History { get; set; }
    public int? Position { get; set; }

    public static ObjectTabFile From(SessionObjectTab tab) => new()
    {
        History = tab.History.Select(entry => (RefFile?)new RefFile
        {
            Table = entry.Table,
            KeyValues = entry.KeyValues.Select(value => (string?)value).ToList(),
            RootPackPath = entry.RootPackPath,
        }).ToList(),
        Position = tab.Position,
    };

    // Null when the tab cannot be used: no history, or an entry without a table or without key values (a null key value included).
    // Only the last MaxObjectHistory entries are kept (the same limit as the tab itself); the position follows its entry and is clamped.
    public SessionObjectTab? Repair()
    {
        if (History is not { Count: > 0 } rawHistory)
        {
            return null;
        }

        var history = new List<SessionObjectRef>();
        foreach (var raw in rawHistory)
        {
            if (raw is not { Table: { Length: > 0 } table, KeyValues: { Count: > 0 } rawKey } || rawKey.Any(value => value is null))
            {
                return null;
            }

            history.Add(new SessionObjectRef(table, rawKey.Select(value => value!).ToList(), raw.RootPackPath));
        }

        var position = Position ?? 0;
        if (history.Count > SessionStore.MaxObjectHistory)
        {
            var cut = history.Count - SessionStore.MaxObjectHistory;
            history.RemoveRange(0, cut);
            position -= cut;
        }

        return new SessionObjectTab(history, Math.Clamp(position, 0, history.Count - 1));
    }

    internal sealed class RefFile
    {
        public string? Table { get; set; }
        public List<string?>? KeyValues { get; set; }
        public string? RootPackPath { get; set; }
    }
}
