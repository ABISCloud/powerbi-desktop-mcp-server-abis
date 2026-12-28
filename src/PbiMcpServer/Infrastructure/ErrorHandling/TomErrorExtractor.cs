using System.Text;
using System.Xml.Linq;
using PbiMcpServer.Infrastructure.Validation.Relationship;

namespace PbiMcpServer.Infrastructure.ErrorHandling;

/// <summary>
/// Extracts comprehensive error information from TOM/Analysis Services exceptions
/// Parses XMLA, AMO, and exception hierarchies
/// </summary>
public static class TomErrorExtractor
{
    public static TomErrorDetails ExtractError(Exception ex)
    {
        var details = new TomErrorDetails
        {
            PrimaryMessage = ex.Message,
            ErrorType = ex.GetType().Name,
            FullStackTrace = ex.StackTrace,
            CorrelationId = Guid.NewGuid().ToString("N")[..16] // Generate correlation ID
        };

        // Extract from exception hierarchy
        ExtractFromExceptionHierarchy(ex, details);

        // Extract from XMLA structures
        ExtractFromXmlaStructures(ex, details);

        // Extract from AMO error collections
        ExtractFromAmoErrors(ex, details);

        // Extract from exception Data dictionary
        ExtractFromExceptionData(ex, details);

        // Extract suggestions from RelationshipValidationException
        ExtractValidationSuggestions(ex, details);

        // Build comprehensive message
        details.ComprehensiveMessage = BuildComprehensiveMessage(details);

        return details;
    }

    private static void ExtractFromExceptionHierarchy(Exception ex, TomErrorDetails details)
    {
        var innerMessages = new List<string>();
        var current = ex.InnerException;
        
        while (current != null)
        {
            innerMessages.Add(current.Message);
            details.InnerExceptionTypes.Add(current.GetType().Name);
            current = current.InnerException;
        }
        
        details.InnerMessages = innerMessages;
    }

    private static void ExtractFromXmlaStructures(Exception ex, TomErrorDetails details)
    {
        // Check for XMLA error in exception data
        if (ex.Data.Contains("xmlaResult"))
        {
            var xmlaResult = ex.Data["xmlaResult"]?.ToString();
            if (!string.IsNullOrEmpty(xmlaResult))
            {
                try
                {
                    var xmlDoc = XDocument.Parse(xmlaResult);
                    var errors = xmlDoc.Descendants(XName.Get("Error", "urn:schemas-microsoft-com:xml-analysis"));
                    
                    foreach (var error in errors)
                    {
                        var errorCode = error.Attribute("Code")?.Value;
                        var errorDescription = error.Attribute("Description")?.Value;
                        var errorSource = error.Attribute("Source")?.Value;
                        var severity = error.Attribute("Severity")?.Value;
                        
                        if (!string.IsNullOrEmpty(errorCode))
                        {
                            details.XmlaErrors.Add(new XmlaError
                            {
                                Code = errorCode,
                                Description = errorDescription ?? "",
                                Source = errorSource ?? ""
                            });
                            
                            // Map to our error code enum (not string)
                            details.ErrorCode = MapXmlaCodeToErrorCode(errorCode);
                            details.RawXmlaCode = errorCode;
                            details.Severity = MapToSeverity(details.ErrorCode ?? PbiErrorCode.Unknown, severity);
                        }
                    }
                }
                catch
                {
                    // Ignore XML parsing errors
                }
            }
        }
    }

    private static void ExtractFromAmoErrors(Exception ex, TomErrorDetails details)
    {
        // Try to extract AMO error collections via reflection
        var amoErrorsProperty = ex.GetType().GetProperty("AmoErrors");
        if (amoErrorsProperty != null)
        {
            var amoErrors = amoErrorsProperty.GetValue(ex);
            if (amoErrors is System.Collections.IEnumerable errors)
            {
                foreach (var error in errors)
                {
                    var errorCode = error.GetType().GetProperty("ErrorCode")?.GetValue(error)?.ToString();
                    var errorDescription = error.GetType().GetProperty("ErrorDescription")?.GetValue(error)?.ToString();
                    var errorLocation = error.GetType().GetProperty("ErrorLocation")?.GetValue(error)?.ToString();
                    
                    if (!string.IsNullOrEmpty(errorCode))
                    {
                        details.AmoErrors.Add(new AmoError
                        {
                            Code = errorCode,
                            Description = errorDescription ?? "",
                            Location = errorLocation ?? ""
                        });
                        
                        // Map to our error code if not already set
                        if (details.ErrorCode == null)
                        {
                            details.ErrorCode = MapAmoCodeToErrorCode(errorCode);
                            details.RawAmoCode = errorCode;
                        }
                    }
                }
            }
        }
        
        // Also check for single AMO error properties
        var errorCodeProp = ex.GetType().GetProperty("ErrorCode");
        if (errorCodeProp != null)
        {
            var code = errorCodeProp.GetValue(ex)?.ToString();
            if (!string.IsNullOrEmpty(code))
            {
                details.RawAmoCode = code;
                details.ErrorCode = MapAmoCodeToErrorCode(code);
                details.Severity = MapToSeverity(details.ErrorCode ?? PbiErrorCode.Unknown, null);
            }
        }
    }

    private static void ExtractFromExceptionData(Exception ex, TomErrorDetails details)
    {
        foreach (var key in ex.Data.Keys)
        {
            var value = ex.Data[key]?.ToString();
            if (!string.IsNullOrEmpty(value))
            {
                details.ExceptionData[key.ToString() ?? ""] = value;
            }
        }
    }

    private static void ExtractValidationSuggestions(Exception ex, TomErrorDetails details)
    {
        // Check if this is a RelationshipValidationException with suggestions
        if (ex is RelationshipValidationException validationEx && validationEx.Suggestions.Any())
        {
            details.Suggestions.AddRange(validationEx.Suggestions);
        }
    }

    private static PbiErrorCode MapXmlaCodeToErrorCode(string xmlaCode)
    {
        // Simplified mapping - only map to InvalidExpression if it's clearly a DAX/expression error
        // Note: Simplified in Phase 4 - removed complex error code mappings
        return xmlaCode switch
        {
            "AMO0011" => PbiErrorCode.InvalidExpression,  // Expression-related errors
            _ => PbiErrorCode.Unknown
        };
    }

    private static PbiErrorCode MapAmoCodeToErrorCode(string amoCode)
    {
        return MapXmlaCodeToErrorCode(amoCode); // Often same codes
    }
    
    private static PbiErrorSeverity MapToSeverity(PbiErrorCode errorCode, string? xmlaSeverity)
    {
        // Map XMLA severity or infer from error code
        if (!string.IsNullOrEmpty(xmlaSeverity))
        {
            return xmlaSeverity.ToUpperInvariant() switch
            {
                "WARNING" => PbiErrorSeverity.Warning,
                "ERROR" => PbiErrorSeverity.Error,
                "CRITICAL" => PbiErrorSeverity.Critical,
                _ => PbiErrorSeverity.Error
            };
        }
        
        // Default to Error severity (simplified in Phase 4)
        return PbiErrorSeverity.Error;
    }

    private static string BuildComprehensiveMessage(TomErrorDetails details)
    {
        var sb = new StringBuilder();
        sb.AppendLine(details.PrimaryMessage);
        
        // Add XMLA errors
        if (details.XmlaErrors.Any())
        {
            sb.AppendLine("\nPower BI Validation Errors:");
            foreach (var error in details.XmlaErrors)
            {
                sb.AppendLine($"  [{error.Code}] {error.Description}");
                if (!string.IsNullOrEmpty(error.Source))
                    sb.AppendLine($"    Location: {error.Source}");
            }
        }
        
        // Add AMO errors
        if (details.AmoErrors.Any())
        {
            sb.AppendLine("\nAnalysis Services Errors:");
            foreach (var error in details.AmoErrors)
            {
                sb.AppendLine($"  [{error.Code}] {error.Description}");
                if (!string.IsNullOrEmpty(error.Location))
                    sb.AppendLine($"    Location: {error.Location}");
            }
        }
        
        // Add inner exception messages
        if (details.InnerMessages.Any())
        {
            sb.AppendLine("\nDetails:");
            foreach (var msg in details.InnerMessages)
            {
                sb.AppendLine($"  - {msg}");
            }
        }
        
        return sb.ToString().TrimEnd();
    }
}


























