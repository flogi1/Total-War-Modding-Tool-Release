using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Catalog;

/// <summary>
/// How a candidate rule names the rows of its target table: the loc text of <see cref="CandidateRule.NameText"/> for the candidate key, or for the
/// cell of <see cref="CandidateRule.NameVia"/> when set. The catalog and the typing suggestions name candidates through this one helper.
/// </summary>
internal sealed class CandidateNames
{
    private readonly string? _prefix;
    private readonly int _viaIndex;
    private readonly TableDefinition _definition;
    private readonly LocTable _loc;

    private CandidateNames(string? prefix, int viaIndex, TableDefinition definition, LocTable loc)
    {
        _prefix = prefix;
        _viaIndex = viaIndex;
        _definition = definition;
        _loc = loc;
    }

    /// <summary>
    /// The names of the rows of <paramref name="table"/> (the target of the rule). A NameVia that is not a field of the table gives no names and
    /// a problem; otherwise <paramref name="problem"/> is null.
    /// </summary>
    public static CandidateNames For(CandidateRule rule, MergedTable table, TableDefinition definition, LocTable loc, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(loc);
        problem = null;
        var viaIndex = rule.NameVia is null ? -1 : table.FieldIndex(rule.NameVia);
        if (rule.NameVia is not null && viaIndex < 0)
        {
            problem = "nameText via '" + rule.NameVia + "' is not a field of " + table.TableName;
        }

        var prefix = rule.NameText is { } nameText && problem is null ? LocPrefix(nameText) : null;
        return new CandidateNames(prefix, viaIndex, definition, loc);
    }

    /// <summary>"land_units_tables" and "onscreen_name" give "land_units_onscreen_name_": loc keys spell the table without "_tables".</summary>
    public static string LocPrefix(TextRef text) => ObjectText.ShortTableName(text.Table) + "_" + text.Column + "_";

    /// <summary>The name of the row whose candidate key is <paramref name="candidateKey"/>; null when the rule names nothing or the loc lacks the text.</summary>
    public string? Of(MergedRow row, string candidateKey)
    {
        if (_prefix is null)
        {
            return null;
        }

        var nameKey = _viaIndex < 0 ? candidateKey : CellText.Format(_definition.Fields[_viaIndex].Type, row.Cells[_viaIndex]);
        return _loc.TryGet(_prefix + nameKey, out var text) ? text.Text : null;
    }
}
