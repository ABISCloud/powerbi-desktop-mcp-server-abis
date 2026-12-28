using System.Text.RegularExpressions;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Service for Power Query M expression management, validation, and analysis.
/// Handles M expression validation, TOM operations, manual workflow generation, and file management.
/// </summary>
public class PowerQueryMService
{
    private readonly FileLogger? _logger;
    private readonly MExpressionValidator _validator;

    public PowerQueryMService(FileLogger? logger = null)
    {
        _logger = logger;
        _validator = new MExpressionValidator(logger);
    }

    /// <summary>
    /// Validates an M expression with comprehensive checks.
    /// </summary>
    public async Task<MExpressionValidationResult> ValidateExpressionAsync(
        string expression,
        ValidationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new ValidationOptions();

        if (_logger != null)
            await _logger.LogInfoAsync($"Validating M expression (length: {expression.Length} chars)...", cancellationToken);

        return _validator.Validate(expression, options);
    }

    /// <summary>
    /// Attempts to set M expression on a table partition via TOM API (Try-Hard Mode).
    /// Uses multiple approaches: MPartitionSource detection, direct property write, and reflection fallback.
    /// Returns true if successful, false if TOM API doesn't support it.
    /// Expected success rate: ~5% (only for certain legacy tables or tables created by MCP itself)
    /// </summary>
    public async Task<bool> TrySetMExpressionViaTomAsync(
        Microsoft.AnalysisServices.Tabular.Table table,
        string expression,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (table == null)
                throw new ArgumentNullException(nameof(table));

            if (table.Partitions.Count == 0)
            {
                if (_logger != null)
                    await _logger.LogWarningAsync(
                        $"Table '{table.Name}' has no partitions. Cannot set M expression.",
                        cancellationToken);
                return false;
            }

            var partition = table.Partitions[0];

            // PATH 1: Try MPartitionSource.Expression (preferred method)
            if (partition.Source is Microsoft.AnalysisServices.Tabular.MPartitionSource mps)
            {
                try
                {
                    mps.Expression = expression;
                    
                    if (_logger != null)
                        await _logger.LogInfoAsync(
                            $"Set MExpression via MPartitionSource.Expression for table '{table.Name}'",
                            cancellationToken);
                    
                    return true;
                }
                catch (Exception ex)
                {
                    if (_logger != null)
                        await _logger.LogDebugAsync(
                            $"MPartitionSource.Expression write failed for table '{table.Name}': {ex.Message}",
                            cancellationToken);
                }
            }

            // PATH 2: Try reflection on MPartitionSource.MExpression (non-public property)
            if (partition.Source is Microsoft.AnalysisServices.Tabular.MPartitionSource mps2)
            {
                try
                {
                    var mpsType = mps2.GetType();
                    var mExpressionProp = mpsType.GetProperty("MExpression", 
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    
                    if (mExpressionProp != null && mExpressionProp.CanWrite)
                    {
                        mExpressionProp.SetValue(mps2, expression);
                        
                        if (_logger != null)
                            await _logger.LogInfoAsync(
                                $"Set MExpression via reflection on MPartitionSource for table '{table.Name}'",
                                cancellationToken);
                        
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    if (_logger != null)
                        await _logger.LogDebugAsync(
                            $"Reflection on MPartitionSource.MExpression failed for table '{table.Name}': {ex.Message}",
                            cancellationToken);
                }
            }

            // PATH 3: Try direct partition.MExpression property (legacy approach)
            var partitionType = partition.GetType();
            var mExpressionProperty = partitionType.GetProperty("MExpression");

            if (mExpressionProperty != null && mExpressionProperty.CanWrite)
            {
                try
                {
                    mExpressionProperty.SetValue(partition, expression);
                    
                    if (_logger != null)
                        await _logger.LogInfoAsync(
                            $"Set MExpression on partition '{partition.Name}' for table '{table.Name}' via direct property",
                            cancellationToken);
                    
                    return true;
                }
                catch (Exception ex)
                {
                    if (_logger != null)
                        await _logger.LogDebugAsync(
                            $"Direct partition.MExpression write failed for table '{table.Name}': {ex.Message}",
                            cancellationToken);
                }
            }

            // PATH 4: Try reflection on partition.MExpression (non-public property)
            try
            {
                var mExpressionPropReflected = partitionType.GetProperty("MExpression",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                
                if (mExpressionPropReflected != null && mExpressionPropReflected.CanWrite)
                {
                    mExpressionPropReflected.SetValue(partition, expression);
                    
                    if (_logger != null)
                        await _logger.LogInfoAsync(
                            $"Set MExpression via reflection on partition for table '{table.Name}'",
                            cancellationToken);
                    
                    return true;
                }
            }
            catch (Exception ex)
            {
                if (_logger != null)
                    await _logger.LogDebugAsync(
                        $"Reflection on partition.MExpression failed for table '{table.Name}': {ex.Message}",
                        cancellationToken);
            }

            // All paths failed
            if (_logger != null)
                await _logger.LogDebugAsync(
                    $"All TOM write paths failed for table '{table.Name}'. MExpression property is read-only or not accessible.",
                    cancellationToken);
            
            return false;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogWarningAsync(
                    $"Failed to set M expression via TOM for table '{table.Name}': {ex.Message}",
                    cancellationToken);
            return false;
        }
    }

    /// <summary>
    /// Generates manual workflow instructions for applying M expressions.
    /// </summary>
    public ManualWorkflowInstructions GenerateManualInstructions(
        string tableName,
        string expression,
        WorkflowType workflowType)
    {
        var instructions = new List<string>();

        switch (workflowType)
        {
            case WorkflowType.Create:
                instructions.AddRange(new[]
                {
                    "1. Open Power BI Desktop",
                    "2. Go to Home → Transform Data",
                    "3. Right-click Queries → New Query → Blank Query",
                    "4. Open Advanced Editor",
                    $"5. Paste the provided M code for '{tableName}'",
                    "6. Rename query to match the table name",
                    "7. Click Done",
                    "8. Click Close & Apply"
                });
                break;

            case WorkflowType.Update:
                instructions.AddRange(new[]
                {
                    "1. Open Power BI Desktop",
                    "2. Go to Home → Transform Data",
                    $"3. Right-click '{tableName}' → Advanced Editor",
                    "4. Select All → Delete existing code",
                    "5. Paste the new M code",
                    "6. Click Done",
                    "7. Click Close & Apply"
                });
                break;

            case WorkflowType.Delete:
                instructions.AddRange(new[]
                {
                    "1. Open Power BI Desktop",
                    "2. Go to Home → Transform Data",
                    $"3. Right-click '{tableName}' → Delete",
                    "4. Confirm deletion",
                    "5. Click Close & Apply"
                });
                break;
        }

        return new ManualWorkflowInstructions
        {
            TableName = tableName,
            WorkflowType = workflowType,
            Instructions = instructions,
            Expression = workflowType != WorkflowType.Delete ? expression : null
        };
    }

    /// <summary>
    /// Saves M expression to a file for manual application.
    /// </summary>
    public async Task<string> SaveExpressionToFileAsync(
        string tableName,
        string expression,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var outputDir = Path.Combine(Directory.GetCurrentDirectory(), "outputs");
            if (!Directory.Exists(outputDir))
                Directory.CreateDirectory(outputDir);

            var fileName = $"{SanitizeFileName(tableName)}.m";
            var filePath = Path.Combine(outputDir, fileName);

            await File.WriteAllTextAsync(filePath, expression, cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync(
                    $"Saved M expression to file: {filePath}",
                    cancellationToken);

            return filePath;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync(
                    $"Failed to save M expression to file: {ex.Message}",
                    ex,
                    cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Analyzes an M expression to extract structure and metadata.
    /// </summary>
    public MExpressionAnalysis AnalyzeExpression(string expression)
    {
        var analysis = new MExpressionAnalysis
        {
            HasLetIn = expression.Contains("let", StringComparison.OrdinalIgnoreCase) &&
                       expression.Contains("in", StringComparison.OrdinalIgnoreCase),
            HasTableFunctions = Regex.IsMatch(expression, @"Table\.\w+", RegexOptions.IgnoreCase),
            UsesRandomValues = expression.Contains("Number.Random()", StringComparison.OrdinalIgnoreCase),
            HasTypeConversions = expression.Contains("Table.TransformColumnTypes", StringComparison.OrdinalIgnoreCase),
            StepCount = CountSteps(expression),
            ExpressionLength = expression.Length
        };

        // Extract step names (rough approximation)
        var stepMatches = Regex.Matches(expression, @"^\s*(\w+)\s*=", RegexOptions.Multiline);
        analysis.StepNames = stepMatches.Cast<Match>()
            .Select(m => m.Groups[1].Value)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        return analysis;
    }

    private int CountSteps(string expression)
    {
        // Count lines that look like step definitions (name = ...)
        var stepPattern = new Regex(@"^\s*\w+\s*=", RegexOptions.Multiline);
        return stepPattern.Matches(expression).Count;
    }

    private string SanitizeFileName(string fileName)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        return string.Join("_", fileName.Split(invalidChars, StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>
/// Validation options for M expression validation.
/// </summary>
public class ValidationOptions
{
    public bool CheckSyntax { get; set; } = true;
    public bool CheckStructure { get; set; } = true;
    public bool CheckFieldReferences { get; set; } = true;
    public bool CheckTypes { get; set; } = true;
}

/// <summary>
/// Result of M expression validation.
/// </summary>
public class MExpressionValidationResult
{
    public bool IsValid { get; set; }
    public List<ValidationError> Errors { get; set; } = new();
    public List<ValidationWarning> Warnings { get; set; } = new();
    public MExpressionStructure? Structure { get; set; }
    public SafetyChecks? SafetyChecks { get; set; }
}

/// <summary>
/// Validation error details.
/// </summary>
public class ValidationError
{
    public string Type { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public int? Line { get; set; }
    public string? Pattern { get; set; }
    public string? Suggestion { get; set; }
}

/// <summary>
/// Validation warning details.
/// </summary>
public class ValidationWarning
{
    public string Type { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// M expression structure analysis.
/// </summary>
public class MExpressionStructure
{
    public bool HasLetIn { get; set; }
    public bool HasFinalStep { get; set; }
    public int StepCount { get; set; }
    public bool UsesTableFunctions { get; set; }
}

/// <summary>
/// Safety checks results.
/// </summary>
public class SafetyChecks
{
    public bool NoFieldSelfReferences { get; set; }
    public bool HasTypeConversions { get; set; }
    public bool HasNullHandling { get; set; }
}

/// <summary>
/// Manual workflow instructions.
/// </summary>
public class ManualWorkflowInstructions
{
    public string TableName { get; set; } = string.Empty;
    public WorkflowType WorkflowType { get; set; }
    public List<string> Instructions { get; set; } = new();
    public string? Expression { get; set; }
}

/// <summary>
/// Type of workflow (create, update, delete).
/// </summary>
public enum WorkflowType
{
    Create,
    Update,
    Delete
}

/// <summary>
/// M expression analysis results.
/// </summary>
public class MExpressionAnalysis
{
    public bool HasLetIn { get; set; }
    public bool HasTableFunctions { get; set; }
    public bool UsesRandomValues { get; set; }
    public bool HasTypeConversions { get; set; }
    public int StepCount { get; set; }
    public int ExpressionLength { get; set; }
    public List<string> StepNames { get; set; } = new();
}


