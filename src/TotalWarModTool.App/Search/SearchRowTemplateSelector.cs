using System.Windows;
using System.Windows.Controls;

namespace TotalWarModTool.App;

/// <summary>Picks the template of a line of the hit list by its kind. The kinds are nested records, which an implicit DataType cannot name.</summary>
public sealed class SearchRowTemplateSelector : DataTemplateSelector
{
    public DataTemplate? HeaderTemplate { get; set; }

    /// <summary>Object and row hits.</summary>
    public DataTemplate? KeyHitTemplate { get; set; }

    public DataTemplate? TextHitTemplate { get; set; }

    public DataTemplate? MoreTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => item switch
    {
        SearchRow.Header => HeaderTemplate,
        SearchRow.KeyHit => KeyHitTemplate,
        SearchRow.TextHit => TextHitTemplate,
        SearchRow.More => MoreTemplate,
        _ => base.SelectTemplate(item, container),
    };
}
