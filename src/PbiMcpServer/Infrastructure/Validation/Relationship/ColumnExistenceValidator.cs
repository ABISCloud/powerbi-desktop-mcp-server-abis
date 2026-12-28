using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validates that both tables and columns exist in the model
/// </summary>
public sealed class ColumnExistenceValidator : IRelationshipValidator
{
    public void Validate(RelationshipValidationContext context)
    {
        // Tables are already verified to exist before context is created
        // Just verify columns exist in their respective tables

        if (!context.FromTable.Columns.Contains(context.FromColumnName))
        {
            var suggestions = BuildColumnNotFoundSuggestions(
                context.FromTable,
                context.FromTableName,
                context.FromColumnName);

            throw new RelationshipValidationException(
                $"Column '{context.FromColumnName}' not found in table '{context.FromTableName}'",
                suggestions,
                "ColumnNotFound");
        }

        if (!context.ToTable.Columns.Contains(context.ToColumnName))
        {
            var suggestions = BuildColumnNotFoundSuggestions(
                context.ToTable,
                context.ToTableName,
                context.ToColumnName);

            throw new RelationshipValidationException(
                $"Column '{context.ToColumnName}' not found in table '{context.ToTableName}'",
                suggestions,
                "ColumnNotFound");
        }

        // Set Column objects in context for subsequent validators (RowNumberColumnValidator, DataTypeCompatibilityValidator)
        context.FromColumn = context.FromTable.Columns[context.FromColumnName];
        context.ToColumn = context.ToTable.Columns[context.ToColumnName];
    }

    private List<string> BuildColumnNotFoundSuggestions(Table table, string tableName, string requestedColumnName)
    {
        var suggestions = new List<string>
        {
            $"Verify the column name '{requestedColumnName}' is correct"
        };

        // Get all available columns
        var availableColumns = table.Columns.Cast<Column>()
            .Select(c => c.Name)
            .OrderBy(n => n)
            .ToList();

        if (availableColumns.Count > 0)
        {
            // Add list of available columns (limit to 10 to avoid overwhelming output)
            var columnsList = availableColumns.Take(10).ToList();
            var columnsText = string.Join(", ", columnsList);
            if (availableColumns.Count > 10)
            {
                columnsText += $" (and {availableColumns.Count - 10} more)";
            }
            suggestions.Add($"Available columns in '{tableName}': {columnsText}");

            // Find similar column names (fuzzy matching)
            var similarColumns = FindSimilarColumnNames(requestedColumnName, availableColumns);
            if (similarColumns.Count > 0)
            {
                suggestions.Add($"Did you mean one of these? {string.Join(", ", similarColumns)}");
            }
        }
        else
        {
            suggestions.Add($"Table '{tableName}' has no columns");
        }

        suggestions.Add($"Use list_columns tool to see all available columns in '{tableName}'");

        return suggestions;
    }

    private List<string> FindSimilarColumnNames(string requestedName, List<string> availableColumns)
    {
        var similar = new List<(string Column, int Score)>();

        foreach (var column in availableColumns)
        {
            var score = CalculateSimilarityScore(requestedName, column);
            if (score > 0)
            {
                similar.Add((column, score));
            }
        }

        // Return top 3 most similar columns
        return similar
            .OrderByDescending(x => x.Score)
            .Take(3)
            .Select(x => x.Column)
            .ToList();
    }

    private int CalculateSimilarityScore(string requested, string candidate)
    {
        // Case-insensitive comparison
        var reqLower = requested.ToLowerInvariant();
        var candLower = candidate.ToLowerInvariant();

        // Exact match (case-insensitive)
        if (reqLower == candLower)
            return 100;

        // Contains match (requested is substring of candidate or vice versa)
        if (candLower.Contains(reqLower) || reqLower.Contains(candLower))
            return 50;

        // Starts with match
        if (candLower.StartsWith(reqLower) || reqLower.StartsWith(candLower))
            return 40;

        // Simple Levenshtein-like scoring for common prefixes/suffixes
        var commonPrefix = GetCommonPrefixLength(reqLower, candLower);
        var commonSuffix = GetCommonSuffixLength(reqLower, candLower);
        
        if (commonPrefix >= 3 || commonSuffix >= 3)
            return 30;

        // Check if they share significant characters
        var sharedChars = reqLower.Intersect(candLower).Count();
        if (sharedChars >= Math.Min(reqLower.Length, candLower.Length) / 2)
            return 20;

        return 0;
    }

    private int GetCommonPrefixLength(string a, string b)
    {
        int length = 0;
        int minLength = Math.Min(a.Length, b.Length);
        for (int i = 0; i < minLength && a[i] == b[i]; i++)
        {
            length++;
        }
        return length;
    }

    private int GetCommonSuffixLength(string a, string b)
    {
        int length = 0;
        int minLength = Math.Min(a.Length, b.Length);
        for (int i = 1; i <= minLength && a[^i] == b[^i]; i++)
        {
            length++;
        }
        return length;
    }
}










