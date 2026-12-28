using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Rules;

/// <summary>
/// Operation intent - what is being attempted
/// Separates operation type and target object names from other concerns
/// </summary>
public class OperationIntent
{
    public OperationType OperationType { get; set; }
    public string? TableName { get; set; }
    public string? MeasureName { get; set; }
    public string? ColumnName { get; set; }
}

/// <summary>
/// Expression context - what is being validated
/// Separates expression and data type from operation intent
/// </summary>
public class ExpressionContext
{
    public string? Expression { get; set; }
    public string? DataType { get; set; }
}

/// <summary>
/// Model state - health and metadata
/// Separates model health and structure information
/// </summary>
public class ModelState
{
    public ModelHealthState HealthState { get; set; } = ModelHealthState.Clean;
    public ModelMetadata? Metadata { get; set; }
}

/// <summary>
/// User consent - risk opt-ins
/// Separates user consent decisions from operation details
/// </summary>
public class UserConsent
{
    public bool OptInForMediumRisk { get; set; } = false;
}

/// <summary>
/// Context for operation validation against architectural rules
/// Refactored to separate concerns: intent, expression, model state, and user consent
/// Maintains backward compatibility with original OperationContext properties
/// </summary>
public class OperationContext
{
    // Separated concerns
    public OperationIntent Intent { get; set; } = new();
    public ExpressionContext ExpressionContext { get; set; } = new();
    public ModelState Model { get; set; } = new();
    public UserConsent Consent { get; set; } = new();
    
    // Backward-compatible properties (delegates to separated concerns)
    public OperationType OperationType 
    { 
        get => Intent.OperationType; 
        set => Intent.OperationType = value; 
    }
    
    public string? Expression 
    { 
        get => ExpressionContext.Expression; 
        set => ExpressionContext.Expression = value; 
    }
    
    public string? TableName 
    { 
        get => Intent.TableName; 
        set => Intent.TableName = value; 
    }
    
    public string? MeasureName 
    { 
        get => Intent.MeasureName; 
        set => Intent.MeasureName = value; 
    }
    
    public string? ColumnName 
    { 
        get => Intent.ColumnName; 
        set => Intent.ColumnName = value; 
    }
    
    public string? DataType 
    { 
        get => ExpressionContext.DataType; 
        set => ExpressionContext.DataType = value; 
    }
    
    public ModelHealthState ModelHealthState 
    { 
        get => Model.HealthState; 
        set => Model.HealthState = value; 
    }
    
    public ModelMetadata? ModelMetadata 
    { 
        get => Model.Metadata; 
        set => Model.Metadata = value; 
    }
    
    public bool UserOptInForMediumRisk 
    { 
        get => Consent.OptInForMediumRisk; 
        set => Consent.OptInForMediumRisk = value; 
    }
    
    // Note: IsUpdatingExistingMashupQuery and HasVerifiedMashupMapping
    // are NOT set by callers - they are computed server-side in capabilities
}

/// <summary>
/// Operation types for validation
/// </summary>
public enum OperationType
{
    CreateTable,
    CreateMeasure,
    CreatePowerQueryTable,
    UpdateTable,
    UpdateMeasure,
    DeleteTable,
    DeleteMeasure,
    CreateColumn,
    UpdateColumn,
    DeleteColumn,
    CreateRelationship,
    UpdateRelationship,
    DeleteRelationship
}

/// <summary>
/// Architectural rule types - classify rules by their purpose and failure semantics
/// </summary>
public enum ArchitecturalRuleType
{
    /// <summary>
    /// Safety rules: Prevent model corruption - hard stop, no overrides
    /// Examples: Model health checks, DATATABLE blocking
    /// </summary>
    Safety,
    
    /// <summary>
    /// Structural rules: Prevent invalid TOM objects - block with fix guidance
    /// Examples: Column name validation, data type compatibility
    /// </summary>
    Structural,
    
    /// <summary>
    /// Semantic rules: Prevent DAX misuse - block or warn
    /// Examples: Expression type validation (table vs scalar)
    /// </summary>
    Semantic
}

