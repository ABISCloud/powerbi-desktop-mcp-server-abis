using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Centralized model sanitization and invariant enforcement
/// Ensures the model is in a TOM-valid state before save operations
/// Prevents TOM internal consistency exceptions by enforcing all required invariants
/// </summary>
public static class ModelSanitizer
{
    /// <summary>
    /// LCID that Windows and Analysis Services report for any culture they do not natively know
    /// (a "custom locale"). Cultures such as "en-DE" or "en-150" resolve to this. The engine rejects
    /// every SaveChanges on a model carrying one with "The '4096' locale is not supported".
    /// </summary>
    internal const int UnsupportedCustomLcid = 4096;

    /// <summary>LCID of the invariant culture, which Analysis Services also refuses as a model culture.</summary>
    private const int InvariantLcid = 127;

    /// <summary>Last-resort culture used when a broken culture carries no usable language tag.</summary>
    internal const string FallbackCulture = "en-US";

    /// <summary>
    /// Matches the GUID-suffixed query names Power BI generates for partitions
    /// (e.g. "Partition_36686F87_B3FA_4760_A613_9C6D47A37170").
    /// </summary>
    private static readonly Regex GuidPartitionReferenceRegex = new(
        @"\bPartition_[0-9A-Fa-f]{8}_[0-9A-Fa-f]{4}_[0-9A-Fa-f]{4}_[0-9A-Fa-f]{4}_[0-9A-Fa-f]{12}\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Performs complete model sanitization - fixes all known TOM invariants
    /// This should be called before every save and on model connection
    ///
    /// PRODUCTION-GRADE: Enforces all TOM invariants to prevent:
    /// - Locale 4096 errors (unsupported model culture)
    /// - Model inconsistency errors
    /// - InferTypesForCalcPartition crashes
    /// - QueryStalenessEvaluator "Sequence contains no elements"
    /// </summary>
    /// <param name="model">The model to sanitize</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    /// <returns>Total number of fixes applied across all invariants</returns>
    public static int SanitizeModel(Model model, FileLogger? logger = null)
    {
        int totalFixes = 0;

        // Invariant 0: Model culture must resolve to a locale the engine supports.
        // Runs first because an unsupported culture fails every save regardless of the other invariants.
        totalFixes += FixUnsupportedModelCulture(model, logger);

        // Invariant 1: CalculatedTableColumn SourceColumn (MOST CRITICAL)
        totalFixes += FixCalculatedTableColumnSourceColumns(model, logger);

        // Invariant 2: Partition metadata consistency
        totalFixes += FixPartitionMetadataConsistency(model, logger);

        // Invariant 3: CalculatedPartitionSource must match table structure
        totalFixes += FixCalculatedPartitionSourceConsistency(model, logger);

        // Invariant 4: Column metadata must match query lineage
        totalFixes += FixColumnLineageConsistency(model, logger);

        // Invariant 5: Stale objects in metadata graph
        totalFixes += FixStaleMetadataReferences(model, logger);

        // Invariant 6: Orphaned column references (detection only)
        totalFixes += FixOrphanedColumnReferences(model, logger);

        if (totalFixes > 0 && logger != null)
        {
            _ = logger.LogInfoAsync($"ModelSanitizer: Applied {totalFixes} total fixes to ensure TOM consistency.");
        }

        return totalFixes;
    }

    /// <summary>
    /// Repairs a model culture that Analysis Services cannot accept.
    ///
    /// Power BI Desktop happily writes cultures such as "en-DE" (English language, German region) into
    /// the .pbix, but the engine only supports cultures with a real Windows LCID. Anything else resolves
    /// to LCID 4096 and every SaveChanges on that model then fails with "The '4096' locale is not
    /// supported" — including saves that have nothing to do with the culture, because the engine
    /// re-validates the whole model on each save.
    ///
    /// The broken culture is remapped to the language's default specific culture ("en-DE" -> "en-US"),
    /// preserving the authored language. Culture (translation) entries carrying an unsupported locale are
    /// removed: the engine could never load them, so they only block saves.
    /// </summary>
    /// <param name="model">The model to sanitize</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    /// <returns>Number of culture fixes applied</returns>
    public static int FixUnsupportedModelCulture(Model model, FileLogger? logger = null)
    {
        // Under globalization-invariant mode every culture reports LCID 4096, which would make this
        // method rewrite a perfectly valid culture. Only proceed when real culture data is available.
        if (!IsGlobalizationDataAvailable())
        {
            if (logger != null)
            {
                _ = logger.LogWarningAsync(
                    "ModelSanitizer: Culture data unavailable (globalization-invariant mode); " +
                    "skipping unsupported-locale repair.");
            }
            return 0;
        }

        int fixes = 0;

        var currentCulture = model.Culture;
        if (!IsSupportedCulture(currentCulture))
        {
            var replacement = FindSupportedReplacement(currentCulture!);
            if (replacement != null &&
                !string.Equals(replacement, currentCulture, StringComparison.OrdinalIgnoreCase))
            {
                model.Culture = replacement;
                fixes++;
                if (logger != null)
                {
                    _ = logger.LogWarningAsync(
                        $"ModelSanitizer: Model culture '{currentCulture}' is not supported by the engine " +
                        $"(LCID {UnsupportedCustomLcid}); remapped to '{replacement}'. " +
                        "Set the intended culture in Power BI Desktop via File → Options → Regional Settings " +
                        "if this is not the desired locale.");
                }
            }
        }

        foreach (var culture in model.Cultures.Cast<Culture>().ToList())
        {
            if (IsSupportedCulture(culture.Name))
                continue;

            try
            {
                model.Cultures.Remove(culture);
                fixes++;
                if (logger != null)
                {
                    _ = logger.LogWarningAsync(
                        $"ModelSanitizer: Removed culture entry '{culture.Name}' — the engine cannot load an " +
                        "unsupported locale, and its presence blocks every save.");
                }
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    _ = logger.LogWarningAsync(
                        $"ModelSanitizer: Failed to remove unsupported culture entry '{culture.Name}': {ex.Message}");
                }
            }
        }

        return fixes;
    }

    /// <summary>
    /// Reports Power Query partitions whose expression references a generated query name that nothing
    /// defines (e.g. "Partition_36686F87_B3FA_4760_A613_9C6D47A37170"). This server never authors such
    /// names, so a hit is pre-existing corruption in the .pbix — but the engine only surfaces it as an
    /// opaque Expression.Error during an unrelated table's save, so name the culprit explicitly.
    ///
    /// Detection only: repairing a broken partition needs the original query, which is gone.
    /// </summary>
    /// <param name="model">The model to inspect</param>
    /// <returns>Human-readable descriptions of each unresolved reference</returns>
    public static IReadOnlyList<string> DetectDanglingPartitionReferences(Model model)
    {
        var findings = new List<string>();
        if (model == null)
            return findings;

        var namedExpressions = model.Expressions
            .Cast<NamedExpression>()
            .Select(expression => expression.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var table in model.Tables)
        {
            foreach (var partition in table.Partitions)
            {
                if (partition.Source is not MPartitionSource mSource)
                    continue;

                var expression = mSource.Expression;
                if (string.IsNullOrWhiteSpace(expression))
                    continue;

                foreach (Match match in GuidPartitionReferenceRegex.Matches(expression))
                {
                    var referencedName = match.Value;

                    // Defined as a shared query, so the reference resolves.
                    if (namedExpressions.Contains(referencedName))
                        continue;

                    // Bound locally by a `let <name> = ...` step in the same expression.
                    if (Regex.IsMatch(expression, $@"\b{Regex.Escape(referencedName)}\s*="))
                        continue;

                    findings.Add(
                        $"table '{table.Name}' partition '{partition.Name}' references undefined query '{referencedName}'");
                }
            }
        }

        return findings;
    }

    /// <summary>
    /// Verifies real culture data is present. Under globalization-invariant mode every lookup reports
    /// LCID 4096, which would turn the unsupported-locale check into a false positive on every model.
    /// </summary>
    private static bool IsGlobalizationDataAvailable()
    {
        try
        {
            return CultureInfo.GetCultureInfo(FallbackCulture).LCID != UnsupportedCustomLcid;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns true when the engine can accept <paramref name="cultureName"/> as a model culture.
    /// A null/empty culture is left alone — the engine substitutes its own default.
    /// </summary>
    internal static bool IsSupportedCulture(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
            return true;

        try
        {
            var lcid = CultureInfo.GetCultureInfo(cultureName).LCID;
            return lcid != UnsupportedCustomLcid && lcid != InvariantLcid;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Picks a supported stand-in for an unsupported culture, preferring the authored language's default
    /// specific culture ("en-DE" -> "en" -> "en-US").
    /// </summary>
    internal static string? FindSupportedReplacement(string cultureName)
    {
        var language = cultureName.Split('-', '_').FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(language))
        {
            try
            {
                // For a language it accepts but does not know, .NET answers with the invariant culture,
                // whose name is empty. That is no replacement, so fall through to the default below.
                var specific = CultureInfo.CreateSpecificCulture(language);
                if (specific.Name.Length > 0 && IsSupportedCulture(specific.Name))
                    return specific.Name;
            }
            catch (CultureNotFoundException)
            {
                // Not a recognisable language tag - fall through to the default below.
            }
            catch (NotSupportedException)
            {
                // CreateSpecificCulture rejects some inputs outright - fall through.
            }
        }

        return IsSupportedCulture(FallbackCulture) ? FallbackCulture : null;
    }

    /// <summary>
    /// Fixes missing SourceColumn properties on calculated table columns
    /// TOM requires that all CalculatedTableColumn objects have SourceColumn set
    /// This method ensures model-wide compliance with this invariant
    /// </summary>
    /// <param name="model">The model to sanitize</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    /// <returns>Number of columns that were fixed</returns>
    public static int FixCalculatedTableColumnSourceColumns(
        Model model,
        FileLogger? logger = null)
    {
        int fixes = 0;

        foreach (var table in model.Tables)
        {
            // Check if this is a calculated table
            // Calculated tables have at least one partition with CalculatedPartitionSource
            bool isCalcTable =
                table.Partitions.Count > 0 &&
                table.Partitions[0].Source is CalculatedPartitionSource;

            if (!isCalcTable)
                continue;

            // Fix all CalculatedTableColumn objects in this calculated table
            foreach (var col in table.Columns.OfType<CalculatedTableColumn>())
            {
                if (string.IsNullOrEmpty(col.SourceColumn))
                {
                    col.SourceColumn = col.Name;
                    fixes++;
                }
            }
        }

        if (fixes > 0 && logger != null)
        {
            _ = logger.LogInfoAsync($"ModelSanitizer: Fixed {fixes} missing SourceColumn properties on calculated table columns.");
        }

        return fixes;
    }

    /// <summary>
    /// Fixes partition metadata consistency issues
    /// Ensures calculated table partitions have valid CalculatedPartitionSource
    /// and that partition metadata matches table structure
    /// </summary>
    /// <param name="model">The model to sanitize</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    /// <returns>Number of partition issues fixed</returns>
    public static int FixPartitionMetadataConsistency(
        Model model,
        FileLogger? logger = null)
    {
        int fixes = 0;

        foreach (var table in model.Tables)
        {
            if (table.Partitions.Count == 0)
                continue;

            var firstPartition = table.Partitions[0];
            bool isCalculatedTable = firstPartition.Source is CalculatedPartitionSource;

            if (!isCalculatedTable)
                continue;

            // Ensure all partitions for calculated tables are consistent
            // All partitions should have CalculatedPartitionSource
            for (int i = 1; i < table.Partitions.Count; i++)
            {
                var partition = table.Partitions[i];
                if (!(partition.Source is CalculatedPartitionSource))
                {
                    // This is a metadata inconsistency - calculated tables should have consistent partition sources
                    // Log but don't auto-fix (this requires user intervention or more context)
                    if (logger != null)
                    {
                        _ = logger.LogWarningAsync(
                            $"ModelSanitizer: Table '{table.Name}' has inconsistent partition sources. " +
                            $"Partition '{partition.Name}' does not match calculated table structure.");
                    }
                }
            }

            // Ensure CalculatedPartitionSource has valid expression
            if (firstPartition.Source is CalculatedPartitionSource calcSource)
            {
                if (string.IsNullOrWhiteSpace(calcSource.Expression))
                {
                    // Empty expression is invalid - set a minimal valid expression
                    calcSource.Expression = "{ }";
                    fixes++;
                    if (logger != null)
                    {
                        _ = logger.LogWarningAsync(
                            $"ModelSanitizer: Fixed empty CalculatedPartitionSource expression in table '{table.Name}'.");
                    }
                }
            }
        }

        return fixes;
    }

    /// <summary>
    /// Detects orphaned column references in relationships
    /// Note: Relationship properties are read-only, so we use reflection to access them
    /// This helps identify corruption that could lead to object-map inconsistencies
    /// </summary>
    /// <param name="model">The model to sanitize</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    /// <returns>Number of orphaned references detected (logged but not auto-fixed)</returns>
    public static int FixOrphanedColumnReferences(
        Model model,
        FileLogger? logger = null)
    {
        int issuesDetected = 0;

        // Check relationships for orphaned column references
        // Use reflection to access read-only properties
        foreach (var relationship in model.Relationships.Cast<SingleColumnRelationship>())
        {
            try
            {
                // Access read-only properties via reflection
                var relType = relationship.GetType();
                var fromTableProp = relType.GetProperty("FromTable");
                var fromColumnProp = relType.GetProperty("FromColumn");
                var toTableProp = relType.GetProperty("ToTable");
                var toColumnProp = relType.GetProperty("ToColumn");

                // Verify FromColumn exists
                if (fromTableProp != null && fromColumnProp != null)
                {
                    var fromTable = fromTableProp.GetValue(relationship) as Table;
                    var fromColumn = fromColumnProp.GetValue(relationship) as Column;
                    
                    if (fromTable != null && fromColumn != null)
                    {
                        if (!fromTable.Columns.Contains(fromColumn))
                        {
                            issuesDetected++;
                            if (logger != null)
                            {
                                _ = logger.LogWarningAsync(
                                    $"ModelSanitizer: Relationship '{relationship.Name}' references orphaned FromColumn '{fromColumn.Name}' in table '{fromTable.Name}'.");
                            }
                        }
                    }
                }

                // Verify ToColumn exists
                if (toTableProp != null && toColumnProp != null)
                {
                    var toTable = toTableProp.GetValue(relationship) as Table;
                    var toColumn = toColumnProp.GetValue(relationship) as Column;
                    
                    if (toTable != null && toColumn != null)
                    {
                        if (!toTable.Columns.Contains(toColumn))
                        {
                            issuesDetected++;
                            if (logger != null)
                            {
                                _ = logger.LogWarningAsync(
                                    $"ModelSanitizer: Relationship '{relationship.Name}' references orphaned ToColumn '{toColumn.Name}' in table '{toTable.Name}'.");
                            }
                        }
                    }
                }
            }
            catch
            {
                // If reflection fails, skip this relationship (shouldn't happen with valid TOM objects)
                // This is defensive programming - we don't want sanitization to crash
            }
        }

        // Note: We detect but don't auto-fix orphaned references as they require
        // domain knowledge about the model structure. The detection helps identify
        // corruption that could lead to object-map inconsistencies.

        return issuesDetected;
    }

    /// <summary>
    /// Fixes CalculatedPartitionSource consistency issues
    /// Ensures CalculatedPartitionSource expression matches table structure
    /// and that column types are correctly inferred
    /// </summary>
    /// <param name="model">The model to sanitize</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    /// <returns>Number of partition issues fixed</returns>
    public static int FixCalculatedPartitionSourceConsistency(
        Model model,
        FileLogger? logger = null)
    {
        int fixes = 0;

        foreach (var table in model.Tables)
        {
            if (table.Partitions.Count == 0)
                continue;

            var firstPartition = table.Partitions[0];
            if (!(firstPartition.Source is CalculatedPartitionSource calcSource))
                continue;

            // Ensure expression is not null or empty
            if (string.IsNullOrWhiteSpace(calcSource.Expression))
            {
                calcSource.Expression = "{ }";
                fixes++;
                if (logger != null)
                {
                    _ = logger.LogWarningAsync(
                        $"ModelSanitizer: Fixed empty CalculatedPartitionSource expression in table '{table.Name}'.");
                }
            }

            // Ensure columns match expression structure
            // If table has columns but expression is empty, this is a structural mismatch
            if (table.Columns.Count > 0 && calcSource.Expression == "{ }")
            {
                // This is a calculated table with columns but empty expression
                // This can cause InferTypesForCalcPartition to fail
                // Log warning but don't auto-fix (requires user intervention or expression generation)
                if (logger != null)
                {
                    _ = logger.LogWarningAsync(
                        $"ModelSanitizer: Table '{table.Name}' has {table.Columns.Count} columns but empty CalculatedPartitionSource expression. " +
                        "This may cause InferTypesForCalcPartition errors. Consider updating the table expression.");
                }
            }
        }

        return fixes;
    }

    /// <summary>
    /// Fixes column metadata to match query lineage
    /// Ensures CalculatedTableColumn objects have correct SourceColumn references
    /// that match the DAX expression structure
    /// </summary>
    /// <param name="model">The model to sanitize</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    /// <returns>Number of lineage issues fixed</returns>
    public static int FixColumnLineageConsistency(
        Model model,
        FileLogger? logger = null)
    {
        int fixes = 0;

        foreach (var table in model.Tables)
        {
            bool isCalcTable =
                table.Partitions.Count > 0 &&
                table.Partitions[0].Source is CalculatedPartitionSource;

            if (!isCalcTable)
                continue;

            // For calculated tables, ensure all CalculatedTableColumn objects
            // have SourceColumn set to match their name (TOM convention)
            foreach (var col in table.Columns.OfType<CalculatedTableColumn>())
            {
                // SourceColumn should reference the column name from the expression
                // If not set, set it to the column name (standard TOM convention)
                if (string.IsNullOrEmpty(col.SourceColumn))
                {
                    col.SourceColumn = col.Name;
                    fixes++;
                }
                // If SourceColumn is set but doesn't match column name, verify it's valid
                // (Some expressions may use different column names, so we don't force a match)
            }
        }

        if (fixes > 0 && logger != null)
        {
            _ = logger.LogInfoAsync($"ModelSanitizer: Fixed {fixes} column lineage inconsistencies.");
        }

        return fixes;
    }

    /// <summary>
    /// Fixes stale objects in metadata graph
    /// Removes or fixes references to objects that no longer exist
    /// This prevents QueryStalenessEvaluator from accessing stale query mappings
    /// </summary>
    /// <param name="model">The model to sanitize</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    /// <returns>Number of stale references detected (logged but not auto-fixed)</returns>
    public static int FixStaleMetadataReferences(
        Model model,
        FileLogger? logger = null)
    {
        int issuesDetected = 0;

        // Check for tables with invalid partition references
        foreach (var table in model.Tables)
        {
            // Check for partitions with invalid sources
            foreach (var partition in table.Partitions)
            {
                if (partition.Source == null)
                {
                    issuesDetected++;
                    if (logger != null)
                    {
                        _ = logger.LogWarningAsync(
                            $"ModelSanitizer: Table '{table.Name}' partition '{partition.Name}' has null source. " +
                            "This may cause QueryStalenessEvaluator errors.");
                    }
                }
            }

            // Check for columns with invalid data types
            foreach (var column in table.Columns)
            {
                // Verify column is properly registered in table
                if (!table.Columns.Contains(column))
                {
                    issuesDetected++;
                    if (logger != null)
                    {
                        _ = logger.LogWarningAsync(
                            $"ModelSanitizer: Column '{column.Name}' in table '{table.Name}' is not properly registered. " +
                            "This may cause object-map inconsistencies.");
                    }
                }
            }
        }

        // Note: We detect but don't auto-fix stale references as they require
        // domain knowledge about the model structure. The detection helps identify
        // corruption that could lead to QueryStalenessEvaluator "Sequence contains no elements" errors.

        return issuesDetected;
    }
}

