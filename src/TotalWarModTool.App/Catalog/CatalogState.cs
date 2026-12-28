namespace TotalWarModTool.App;

/// <summary>What the catalog shows (spec 5.8).</summary>
public enum CatalogState
{
    /// <summary>The selected tab is no object tab.</summary>
    NoObjectTab,

    /// <summary>The object tab has no ready result, or the stores cannot be made; the reason says which.</summary>
    NotBuilt,

    /// <summary>The caret stands in no section: one row per section of the object.</summary>
    Overview,

    /// <summary>The candidates of the caret section are being built.</summary>
    Loading,

    /// <summary>The candidates of the caret section.</summary>
    Candidates,

    /// <summary>The caret section has no rule with candidates.</summary>
    NoCatalogForSection,

    /// <summary>The candidates of the caret section could not be built.</summary>
    BuildFailed,

    /// <summary>The values of the field at the caret (spec Haertung 5.9).</summary>
    Values,
}
