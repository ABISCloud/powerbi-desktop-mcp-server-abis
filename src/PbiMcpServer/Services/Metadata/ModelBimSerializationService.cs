using System.Text.Json;
using System.IO;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Metadata;

/// <summary>
/// Service to serialize TOM Model to ABIS BIM format
/// Alpha: Basic serialization with ABIS type annotation
/// </summary>
public class ModelBimSerializationService
{
    private readonly FileLogger? _logger;

    public ModelBimSerializationService(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Serializes TOM Model to ABIS BIM format with ABIS type annotation
    /// </summary>
    public async Task<JsonDocument> SerializeModelToAbisBimAsync(Model model, CancellationToken cancellationToken = default)
    {
        if (model == null)
            throw new ArgumentNullException(nameof(model));

        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Serializing TOM Model to ABIS BIM format...", cancellationToken);

            // TOM Model serialization: Build BIM JSON structure manually from TOM Model
            // TOM doesn't have direct SaveToJson, so we construct the BIM format from model properties
            
            // Validate model has content before serialization
            if (model.Tables.Count == 0 && _logger != null)
            {
                await _logger.LogWarningAsync("Model has no tables - serializing empty model", cancellationToken);
            }
            
            var bimDocument = BuildBimFromModel(model);
            
            // Validate BIM document was created
            if (bimDocument == null)
            {
                throw new InvalidOperationException("BuildBimFromModel returned null");
            }
            
            // Mark as ABIS BIM (not standard PBIP model.bim)
            var abisBim = MarkAsAbisBim(bimDocument);
            
            // Validate final BIM document
            if (abisBim == null)
            {
                throw new InvalidOperationException("MarkAsAbisBim returned null");
            }
            
            var jsonText = abisBim.RootElement.GetRawText();
            
            // Validate JSON is not empty
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                throw new InvalidOperationException("Serialized BIM JSON is empty. Model may not be properly loaded.");
            }
            
            if (_logger != null)
            {
                await _logger.LogInfoAsync($"Model serialized to ABIS BIM format ({jsonText.Length} bytes, {model.Tables.Count} tables)", cancellationToken);
            }
            
            return abisBim;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Error serializing model to ABIS BIM: {ex.Message}", ex, cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Builds BIM JSON structure from TOM Model (Alpha: manual construction)
    /// </summary>
    private JsonDocument BuildBimFromModel(Model model)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            
            // Write compatibilityLevel (convert CompatibilityMode enum to int)
            var compatLevel = model.Database?.CompatibilityMode ?? Microsoft.AnalysisServices.CompatibilityMode.PowerBI;
            var compatLevelInt = compatLevel switch
            {
                Microsoft.AnalysisServices.CompatibilityMode.PowerBI => 1565,
                Microsoft.AnalysisServices.CompatibilityMode.AnalysisServices => 1400,
                _ => 1550 // Default fallback
            };
            writer.WriteNumber("compatibilityLevel", compatLevelInt);
            
            // Write model object
            writer.WritePropertyName("model");
            writer.WriteStartObject();
            
            // Write annotations (including ABIS type)
            writer.WritePropertyName("annotations");
            writer.WriteStartArray();
            
            // Copy existing model annotations
            foreach (var annotation in model.Annotations)
            {
                writer.WriteStartObject();
                writer.WriteString("name", annotation.Name);
                writer.WriteString("value", annotation.Value?.ToString() ?? string.Empty);
                writer.WriteEndObject();
            }
            
            // Add ABIS type annotation
            writer.WriteStartObject();
            writer.WriteString("name", "__ABIS_Type");
            writer.WriteString("value", "abis-bim");
            writer.WriteEndObject();
            
            writer.WriteEndArray();
            
            // Write culture
            if (!string.IsNullOrEmpty(model.Culture))
            {
                writer.WriteString("culture", model.Culture);
            }
            
            // Write cultures array
            if (model.Cultures.Count > 0)
            {
                writer.WritePropertyName("cultures");
                writer.WriteStartArray();
                foreach (var culture in model.Cultures)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", culture.Name);
                    if (culture.LinguisticMetadata != null)
                    {
                        writer.WritePropertyName("linguisticMetadata");
                        writer.WriteStartObject();
                        writer.WritePropertyName("content");
                        // LinguisticMetadata.Content is a string (JSON), parse it if possible
                        var contentStr = culture.LinguisticMetadata.Content ?? "{\"Language\":\"en-US\",\"Version\":\"1.0.0\"}";
                        try
                        {
                            var contentDoc = JsonDocument.Parse(contentStr);
                            contentDoc.RootElement.WriteTo(writer);
                        }
                        catch
                        {
                            // Fallback: write as object
                            writer.WriteStartObject();
                            writer.WriteString("Language", "en-US");
                            writer.WriteString("Version", "1.0.0");
                            writer.WriteEndObject();
                        }
                        writer.WriteString("contentType", culture.LinguisticMetadata.ContentType.ToString().ToLowerInvariant());
                        writer.WriteEndObject();
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            
            // Write dataAccessOptions
            writer.WritePropertyName("dataAccessOptions");
            writer.WriteStartObject();
            writer.WriteBoolean("legacyRedirects", model.DataAccessOptions?.LegacyRedirects ?? true);
            writer.WriteBoolean("returnErrorValuesAsNull", model.DataAccessOptions?.ReturnErrorValuesAsNull ?? true);
            writer.WriteEndObject();
            
            // Write defaultPowerBIDataSourceVersion (enum to string)
            writer.WriteString("defaultPowerBIDataSourceVersion", model.DefaultPowerBIDataSourceVersion.ToString().ToLowerInvariant().Replace("_", ""));
            
            // Write relationships
            writer.WritePropertyName("relationships");
            writer.WriteStartArray();
            foreach (var relationship in model.Relationships.Cast<SingleColumnRelationship>())
            {
                writer.WriteStartObject();
                writer.WriteString("name", relationship.Name);
                writer.WriteString("fromTable", relationship.FromTable?.Name ?? string.Empty);
                writer.WriteString("fromColumn", relationship.FromColumn?.Name ?? string.Empty);
                writer.WriteString("toTable", relationship.ToTable?.Name ?? string.Empty);
                writer.WriteString("toColumn", relationship.ToColumn?.Name ?? string.Empty);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            
            // Write sourceQueryCulture
            if (!string.IsNullOrEmpty(model.SourceQueryCulture))
            {
                writer.WriteString("sourceQueryCulture", model.SourceQueryCulture);
            }
            
            // Write tables
            writer.WritePropertyName("tables");
            writer.WriteStartArray();
            foreach (var table in model.Tables)
            {
                writer.WriteStartObject();
                writer.WriteString("name", table.Name);
                
                // Write table annotations
                writer.WritePropertyName("annotations");
                writer.WriteStartArray();
                foreach (var annotation in table.Annotations)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", annotation.Name);
                    writer.WriteString("value", annotation.Value?.ToString() ?? string.Empty);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                
                // Write columns
                writer.WritePropertyName("columns");
                writer.WriteStartArray();
                foreach (var column in table.Columns)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", column.Name);
                    
                    // Write column annotations
                    writer.WritePropertyName("annotations");
                    writer.WriteStartArray();
                    foreach (var annotation in column.Annotations)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("name", annotation.Name);
                        writer.WriteString("value", annotation.Value?.ToString() ?? string.Empty);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    
                    writer.WriteString("dataType", column.DataType.ToString().ToLowerInvariant());
                    
                    if (!string.IsNullOrEmpty(column.FormatString))
                    {
                        writer.WriteString("formatString", column.FormatString);
                    }
                    
                    if (!string.IsNullOrEmpty(column.LineageTag))
                    {
                        writer.WriteString("lineageTag", column.LineageTag);
                    }
                    
                    // SourceColumn doesn't exist on Column in TOM - skip for Alpha
                    // Note: This is a limitation - real BIM files have this, but TOM doesn't expose it directly
                    
                    if (column is DataColumn dataCol)
                    {
                        writer.WriteString("summarizeBy", dataCol.SummarizeBy.ToString().ToLowerInvariant());
                    }
                    else
                    {
                        writer.WriteString("summarizeBy", "none");
                    }
                    
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                
                // Write lineageTag
                if (!string.IsNullOrEmpty(table.LineageTag))
                {
                    writer.WriteString("lineageTag", table.LineageTag);
                }
                
                // Write measures
                writer.WritePropertyName("measures");
                writer.WriteStartArray();
                foreach (var measure in table.Measures)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", measure.Name);
                    writer.WriteString("expression", measure.Expression);
                    
                    if (!string.IsNullOrEmpty(measure.FormatString))
                    {
                        writer.WriteString("formatString", measure.FormatString);
                    }
                    
                    if (!string.IsNullOrEmpty(measure.DisplayFolder))
                    {
                        writer.WriteString("displayFolder", measure.DisplayFolder);
                    }
                    
                    if (!string.IsNullOrEmpty(measure.LineageTag))
                    {
                        writer.WriteString("lineageTag", measure.LineageTag);
                    }
                    
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                
                // Write partitions (Alpha: simplified)
                writer.WritePropertyName("partitions");
                writer.WriteStartArray();
                foreach (var partition in table.Partitions)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", partition.Name);
                    writer.WriteString("mode", partition.Mode.ToString().ToLowerInvariant());
                    
                    // Write source (simplified for Alpha)
                    if (partition.Source != null)
                    {
                        writer.WritePropertyName("source");
                        writer.WriteStartObject();
                        
                        // For M partition sources, extract expression
                        if (partition.Source is MPartitionSource mSource && mSource.Expression != null)
                        {
                            writer.WritePropertyName("expression");
                            writer.WriteStartArray();
                            var expressionLines = mSource.Expression.Split('\n');
                            foreach (var line in expressionLines)
                            {
                                writer.WriteStringValue(line);
                            }
                            writer.WriteEndArray();
                            writer.WriteString("type", "m");
                        }
                        
                        writer.WriteEndObject();
                    }
                    
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        
        stream.Position = 0;
        return JsonDocument.Parse(stream);
    }

    /// <summary>
    /// Marks BIM document with ABIS type annotation
    /// </summary>
    private JsonDocument MarkAsAbisBim(JsonDocument bim)
    {
        var root = bim.RootElement;
        
        if (!root.TryGetProperty("model", out var modelElement))
        {
            // If no model property, return as-is (shouldn't happen with valid TOM output)
            return bim;
        }

        // Clone and add ABIS annotation
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            
            // Copy compatibilityLevel
            if (root.TryGetProperty("compatibilityLevel", out var compatLevel))
            {
                writer.WritePropertyName("compatibilityLevel");
                compatLevel.WriteTo(writer);
            }
            
            // Copy model with annotations
            writer.WritePropertyName("model");
            writer.WriteStartObject();
            
            // Copy all model properties except annotations (we'll rebuild it)
            foreach (var prop in modelElement.EnumerateObject())
            {
                if (prop.Name != "annotations")
                {
                    writer.WritePropertyName(prop.Name);
                    prop.Value.WriteTo(writer);
                }
            }
            
            // Rebuild annotations array with ABIS annotation
            writer.WritePropertyName("annotations");
            writer.WriteStartArray();
            
            // Copy existing annotations
            if (modelElement.TryGetProperty("annotations", out var existingAnnotations))
            {
                foreach (var ann in existingAnnotations.EnumerateArray())
                {
                    ann.WriteTo(writer);
                }
            }
            
            // Add ABIS type annotation
            writer.WriteStartObject();
            writer.WriteString("name", "__ABIS_Type");
            writer.WriteString("value", "abis-bim");
            writer.WriteEndObject();
            
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        
        stream.Position = 0;
        return JsonDocument.Parse(stream);
    }

    /// <summary>
    /// Extracts basic metadata from ABIS BIM (Alpha: counts only)
    /// </summary>
    public ModelBimMetadata ExtractMetadata(JsonDocument abisBim)
    {
        if (abisBim == null)
            throw new ArgumentNullException(nameof(abisBim));

        var root = abisBim.RootElement;
        var model = root.GetProperty("model");
        
        var compatibilityLevel = root.TryGetProperty("compatibilityLevel", out var compat) 
            ? compat.GetInt32() 
            : 0;
        
        // Count tables
        var tableCount = 0;
        if (model.TryGetProperty("tables", out var tables))
        {
            tableCount = tables.GetArrayLength();
        }
        
        // Count relationships
        var relationshipCount = 0;
        if (model.TryGetProperty("relationships", out var relationships))
        {
            relationshipCount = relationships.GetArrayLength();
        }
        
        // Count measures (across all tables)
        var measureCount = 0;
        if (model.TryGetProperty("tables", out var tablesForMeasures))
        {
            foreach (var table in tablesForMeasures.EnumerateArray())
            {
                if (table.TryGetProperty("measures", out var measures))
                {
                    measureCount += measures.GetArrayLength();
                }
            }
        }
        
        return new ModelBimMetadata
        {
            CompatibilityLevel = compatibilityLevel,
            TableCount = tableCount,
            RelationshipCount = relationshipCount,
            MeasureCount = measureCount
        };
    }

    /// <summary>
    /// Validates ABIS BIM structure (basic validation)
    /// </summary>
    public bool ValidateAbisBimStructure(JsonDocument bim)
    {
        if (bim == null)
            return false;
        
        var root = bim.RootElement;
        
        // Must have compatibilityLevel
        if (!root.TryGetProperty("compatibilityLevel", out _))
            return false;
        
        // Must have model
        if (!root.TryGetProperty("model", out var model))
            return false;
        
        // Model must have ABIS type annotation
        if (!model.TryGetProperty("annotations", out var annotations))
            return false;
        
        bool hasAbisAnnotation = false;
        foreach (var ann in annotations.EnumerateArray())
        {
            if (ann.TryGetProperty("name", out var name) && 
                name.GetString() == "__ABIS_Type" &&
                ann.TryGetProperty("value", out var value) &&
                value.GetString() == "abis-bim")
            {
                hasAbisAnnotation = true;
                break;
            }
        }
        
        return hasAbisAnnotation;
    }
}

/// <summary>
/// Basic metadata extracted from ABIS BIM (Alpha: counts only)
/// </summary>
public class ModelBimMetadata
{
    public int CompatibilityLevel { get; set; }
    public int TableCount { get; set; }
    public int RelationshipCount { get; set; }
    public int MeasureCount { get; set; }
}

