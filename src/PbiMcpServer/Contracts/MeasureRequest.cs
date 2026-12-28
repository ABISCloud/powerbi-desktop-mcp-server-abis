namespace PbiMcpServer.Contracts;

/// <summary>
/// Request to create or update a measure
/// </summary>
public class UpsertMeasureRequest
{
    public string Database { get; set; } = "Model";
    public string Table { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
    public string? FormatString { get; set; }
    public string? DisplayFolder { get; set; }
    public string? Description { get; set; }
}

/// <summary>
/// Request to delete a measure
/// </summary>
public class DeleteMeasureRequest
{
    public string Database { get; set; } = "Model";
    public string MeasureName { get; set; } = string.Empty;
}

/// <summary>
/// Response from measure operations
/// </summary>
public class MeasureResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? Table { get; set; }
    public string? Measure { get; set; }
}

