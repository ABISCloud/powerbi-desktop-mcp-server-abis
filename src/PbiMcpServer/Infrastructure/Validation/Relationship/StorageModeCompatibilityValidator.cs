using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validates storage mode compatibility for relationships in composite models
/// </summary>
public sealed class StorageModeCompatibilityValidator : IRelationshipValidator
{
    public void Validate(RelationshipValidationContext context)
    {
        var fromStorageMode = GetStorageMode(context.FromTable);
        var toStorageMode = GetStorageMode(context.ToTable);

        // Same storage mode - always OK
        if (fromStorageMode == toStorageMode)
            return;

        // Import ↔ Import - OK (already handled above)
        // Import ↔ Dual - OK
        // DirectQuery ↔ DirectQuery - OK (source-dependent, but allowed)
        // DirectQuery ↔ Import - Restricted (may work but has limitations)

        var isDirectQueryFrom = fromStorageMode == "DirectQuery";
        var isDirectQueryTo = toStorageMode == "DirectQuery";
        var isImportFrom = fromStorageMode == "Import";
        var isImportTo = toStorageMode == "Import";
        var isDualFrom = fromStorageMode == "Dual";
        var isDualTo = toStorageMode == "Dual";

        // DirectQuery ↔ Import - warn about performance and limitations
        if ((isDirectQueryFrom && isImportTo) || (isImportFrom && isDirectQueryTo))
        {
            var suggestions = new List<string>
            {
                $"Relationship between DirectQuery table ('{context.FromTableName}') and Import table ('{context.ToTableName}') may have performance limitations",
                "DirectQuery ↔ Import relationships:",
                "  - Filter propagation may be slower",
                "  - Some DAX functions may not work as expected",
                "  - Consider using Dual storage mode for better compatibility",
                "  - Or convert one table to match the other's storage mode"
            };

            // Warn but don't block - Power BI allows this, but it's not optimal
            throw new RelationshipValidationException(
                $"Storage mode mismatch: '{context.FromTableName}' ({fromStorageMode}) ↔ '{context.ToTableName}' ({toStorageMode}). " +
                $"DirectQuery ↔ Import relationships may have performance limitations.",
                suggestions,
                "StorageModeMismatch");
        }

        // Dual ↔ DirectQuery or Dual ↔ Import - OK, but warn about potential issues
        if ((isDualFrom && (isDirectQueryTo || isImportTo)) || (isDualTo && (isDirectQueryFrom || isImportFrom)))
        {
            // Dual mode is flexible, so this is usually OK - just informational
            // Don't throw, but could log a warning if we had a warning system
        }
    }

    private string GetStorageMode(Table table)
    {
        try
        {
            var partitions = table.Partitions.Cast<Partition>();
            if (!partitions.Any())
                return "Unknown";

            var modes = partitions.Select(p => p.Mode.ToString()).Distinct().ToList();

            if (modes.Count == 1)
                return modes[0];

            // Mixed modes
            if (modes.Contains("DirectQuery") && modes.Contains("Import"))
                return "Dual";

            return modes.FirstOrDefault() ?? "Unknown";
        }
        catch
        {
            return "Unknown";
        }
    }
}

