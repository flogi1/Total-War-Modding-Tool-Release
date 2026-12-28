using TotalWarModTool.Objects;
using TotalWarModTool.Session;

namespace TotalWarModTool.App;

/// <summary>The history of an object tab in the form the session and the backups store, and back.</summary>
internal static class ObjectHistory
{
    /// <summary>A copy of the history and the position; what the tab does later does not reach it.</summary>
    public static SessionObjectTab Capture(ObjectTabViewModel tab) => new(
        tab.History.Select(entry => new SessionObjectRef(entry.Table, [.. entry.KeyValues], entry.RootPackPath)).ToList(), tab.Position);

    public static IReadOnlyList<ObjectRef> Read(SessionObjectTab stored) =>
        stored.History.Select(entry => new ObjectRef(entry.Table, [.. entry.KeyValues], entry.RootPackPath)).ToList();
}
