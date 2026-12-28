using TotalWarModTool.Objects;
using TotalWarModTool.Objects.Tests;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.TestSchema;

namespace TotalWarModTool.GameCrash.Tests;

/// <summary>Schema and request for the resolver tests.</summary>
internal static class CrashFixture
{
    public static readonly GameSchema Schema = TestSchema.Build(
        ("buildings_tables", 1, [Field("key", key: true), Field("chain", reference: ("chains", "key"))]),
        ("chains_tables", 1, [Field("key", key: true)]),
        ("units_tables", 1, [Field("unit", key: true), Field("caste")]),
        ("allowed_tables", 1, [Field("building", reference: ("buildings", "key")), Field("unit", reference: ("units", "unit")),
            Field("key", FieldType.I32, key: true), Field("note", reference: ("note_texts", "key"))]),
        ("pairs_tables", 1, [Field("a", key: true), Field("b", key: true), Field("n", FieldType.I32)]),
        ("plain_tables", 1, [Field("x")]),
        // Its reference names a column that units_tables does not have.
        ("lost_tables", 1, [Field("key", key: true), Field("unit", reference: ("units", "nope"))]),
        ("many_tables", 1, [Field("key", key: true), Field("u1", reference: ("units", "unit")), Field("u2", reference: ("units", "unit")),
            Field("u3", reference: ("units", "unit")), Field("u4", reference: ("units", "unit")),
            Field("u5", reference: ("units", "unit")), Field("u6", reference: ("units", "unit"))]));

    public static readonly ReferenceGraph Graph = ReferenceGraph.Build(Schema, GameTableVersions.Empty);

    public static TableStore NewStore() => new(Schema, Graph);

    public static BadModsReport Report(string record, string table, string pack) => new(record, table, pack, [pack], "");

    /// <summary>OwnPackNames empty, OrderWithPack returns null, no other projects, no required fields, no category tables; change with `with`.</summary>
    public static CrashResolveRequest Request(BadModsReport report, LoadOrder order) =>
        new(report, order, [], _ => null, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), [], []);
}
