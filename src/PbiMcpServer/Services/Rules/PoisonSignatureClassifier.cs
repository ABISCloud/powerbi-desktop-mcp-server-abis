using System;
using System.Text;

namespace PbiMcpServer.Services.Rules;

/// <summary>
/// Classifies exceptions as poison signatures using stable fingerprints
/// Does NOT rely on XMLA error codes (which may not exist)
/// Uses combination of stack trace markers and exception patterns
/// </summary>
public class PoisonSignatureClassifier
{
    /// <summary>
    /// Classifies exception as poison signature using stable fingerprints
    /// </summary>
    public bool IsPoisonSignature(Exception exception, string? stackTrace = null)
    {
        var stackTraceUpper = (stackTrace ?? exception.StackTrace ?? "").ToUpperInvariant();
        var messageUpper = exception.Message.ToUpperInvariant();
        
        // STABLE FINGERPRINT 1: TMTransaction::InferTypesForCalcPartition in stack trace
        // This is the most reliable indicator - high confidence
        if (stackTraceUpper.Contains("TMTRANSACTION::INFERTYPESFORCALCPARTITION", StringComparison.OrdinalIgnoreCase) ||
            stackTraceUpper.Contains("INFERTYPESFORCALCPARTITION", StringComparison.OrdinalIgnoreCase))
        {
            return true; // High confidence poison
        }
        
        // STABLE FINGERPRINT 2: Locale 4096 + TMTransaction.cpp
        // Must have BOTH markers to avoid false positives
        if (stackTraceUpper.Contains("LOCALE", StringComparison.OrdinalIgnoreCase) && 
            stackTraceUpper.Contains("4096") && 
            stackTraceUpper.Contains("TMTRANSACTION.CPP", StringComparison.OrdinalIgnoreCase))
        {
            return true; // High confidence poison
        }
        
        // STABLE FINGERPRINT 3: QueryStalenessEvaluator crash markers
        // Sequence contains no elements + QueryStalenessEvaluator stack markers
        if (messageUpper.Contains("SEQUENCE CONTAINS NO ELEMENTS", StringComparison.OrdinalIgnoreCase) &&
            (stackTraceUpper.Contains("QUERYSTALENESSEVALUATOR", StringComparison.OrdinalIgnoreCase) ||
             stackTraceUpper.Contains("GETLASTKNOWNQUERYNAME", StringComparison.OrdinalIgnoreCase) ||
             stackTraceUpper.Contains("GETQUERYABLEMODELITEMSWITHOUTEXPECTEDQUERY", StringComparison.OrdinalIgnoreCase)))
        {
            return true; // High confidence poison
        }
        
        // STABLE FINGERPRINT 4: SaveChanges failed + poison markers
        // "Operation not supported" or "SaveChanges failed" combined with poison markers
        if ((messageUpper.Contains("OPERATION NOT SUPPORTED", StringComparison.OrdinalIgnoreCase) ||
             messageUpper.Contains("SAVECHANGES FAILED", StringComparison.OrdinalIgnoreCase)) &&
            (stackTraceUpper.Contains("TMTRANSACTION", StringComparison.OrdinalIgnoreCase) ||
             stackTraceUpper.Contains("INFERTYPES", StringComparison.OrdinalIgnoreCase)))
        {
            return true; // Medium-high confidence poison
        }
        
        // Optional: XMLA error codes as hints (not required)
        // These may not exist in all scenarios, so they're optional hints
        // Note: OperationException.XmlaErrorCode may not be available in all versions
        // Skip this check - rely on stable fingerprints above

        return false; // Not a poison signature
    }
}

