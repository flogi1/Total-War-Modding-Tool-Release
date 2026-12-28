using System.Text.Json;
using TotalWarModTool.GameProfiles;

namespace TotalWarModTool.Objects;

/// <summary>Small readers shared by the loaders of the profile folder (category files, wizard file). Property names are matched ignoring case.</summary>
internal static class JsonReading
{
    internal static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>Without owner the detail reads "name is missing or not a non-empty string."; with owner it reads "owner.name is missing.".</summary>
    internal static bool TryGetRequiredString(JsonElement element, string name, out string value, out string detail, string? owner = null)
    {
        value = string.Empty;
        if (!TryGetProperty(element, name, out var property)
            || property.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(property.GetString()))
        {
            detail = owner is null ? name + " is missing or not a non-empty string." : owner + "." + name + " is missing.";
            return false;
        }

        value = property.GetString()!;
        detail = string.Empty;
        return true;
    }

    internal static bool TryGetOptionalString(JsonElement element, string name, out string? value, out string detail)
    {
        value = null;
        detail = string.Empty;
        if (!TryGetProperty(element, name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(property.GetString()))
        {
            detail = name + " must be a non-empty string when present.";
            return false;
        }

        value = property.GetString();
        return true;
    }

    /// <summary>
    /// Reads the object parent[propertyName] with a required table and column and an optional via (a text ref, plus the table the loc key is reached through).
    /// Without owner the details read "propertyName must be an object with table and column." and "propertyName.via must be a non-empty string when present.";
    /// with owner they read "owner.propertyName is missing." and "owner.propertyName.column is missing.", and via is not read at all (the wizard file ignores it).
    /// </summary>
    internal static bool TryGetTextRef(JsonElement parent, string propertyName, out TextRef? value, out string? via, out string detail, string? owner = null)
    {
        value = null;
        via = null;
        if (!TryGetProperty(parent, propertyName, out var text) || text.ValueKind != JsonValueKind.Object)
        {
            detail = owner is null ? propertyName + " must be an object with table and column." : owner + "." + propertyName + " is missing.";
            return false;
        }

        var path = owner is null ? propertyName : owner + "." + propertyName;
        if (!TryGetRequiredString(text, "table", out var table, out detail, path)
            || !TryGetRequiredString(text, "column", out var column, out detail, path))
        {
            if (owner is null)
            {
                detail = propertyName + " must be an object with table and column.";
            }

            return false;
        }

        if (owner is null && !TryGetOptionalString(text, "via", out via, out detail))
        {
            detail = path + "." + detail;
            return false;
        }

        value = new TextRef(table, column);
        return true;
    }
}
