using System;
using System.Collections.Generic;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

/// <summary>
/// Tests for the SaveChanges failure message.
///
/// Background: the engine prefixes essentially every validation failure on a custom-locale (LCID 4096)
/// model with the locale complaint, so the clause after it is what identifies the real problem. The
/// previous wrapper only recognised the "does not exist" variant; the two other variants seen in
/// production passed through raw.
/// </summary>
public class SaveChangesErrorMessageTests
{
    private static string Build(string engineMessage, IReadOnlyList<string>? dangling = null) =>
        ModelOperationsService.BuildSaveChangesErrorMessage(new InvalidOperationException(engineMessage), dangling);

    [Fact]
    public void NonLocaleFailure_IsPassedThroughUnchanged()
    {
        var result = Build("The connection either timed out or was lost.");

        Assert.Equal("SaveChanges failed: The connection either timed out or was lost.", result);
    }

    [Fact]
    public void DanglingObjectVariant_ExplainsLocaleAndObject()
    {
        var result = Build(
            "Failed to save modifications to the server. Error returned: 'The '4096' locale is not supported. " +
            "The Relationship object does not exist.'.");

        Assert.Contains("unsupported custom locale (LCID 4096)", result);
        Assert.Contains("dangling relationship reference", result);
    }

    [Fact]
    public void PartitionVariant_NamesTheRefreshFailure()
    {
        var result = Build(
            "Failed to save modifications to the server. Error returned: 'The '4096' locale is not supported. " +
            "The Partition object does not exist.'.");

        Assert.Contains("dangling partition reference (data refresh failed)", result);
    }

    [Fact]
    public void UnresolvedQueryVariant_IsRecognisedAsLocaleFailure()
    {
        // Previously fell through to the raw "SaveChanges failed: ..." message because it carries no
        // "does not exist" clause.
        var result = Build(
            "Failed to save modifications to the server. Error returned: 'The '4096' locale is not supported. " +
            "OLE DB or ODBC error: [Expression.Error] The name 'Partition_36686F87_B3FA_4760_A613_9C6D47A37170' " +
            "wasn't recognized. Make sure it's spelled correctly.. '.");

        Assert.Contains("unsupported custom locale (LCID 4096)", result);
        Assert.Contains("Regional Settings", result);
    }

    [Fact]
    public void NameCollisionVariant_IsRecognisedAsLocaleFailure()
    {
        // The "Shots" cascade: a poisoned pending change surfacing during an unrelated measure_delete.
        var result = Build(
            "Failed to save modifications to the server. Error returned: 'The '4096' locale is not supported. " +
            "The 'Shots' measure cannot be created because a column with the same name already exists.'.");

        Assert.Contains("unsupported custom locale (LCID 4096)", result);
    }

    [Fact]
    public void RawEngineMessage_IsAlwaysPreserved()
    {
        // The secondary cause is the only thing distinguishing these failures - never drop it.
        const string engineMessage =
            "The '4096' locale is not supported. The 'Shots' measure cannot be created because a column with " +
            "the same name already exists.";

        Assert.Contains(engineMessage, Build(engineMessage));
    }

    [Fact]
    public void DetectedDanglingReferences_AreNamedInTheMessage()
    {
        var result = Build(
            "The '4096' locale is not supported. OLE DB or ODBC error.",
            new[] { "table 'Dim_Kennzahl' partition 'Dim_Kennzahl' references undefined query 'Partition_ABC'" });

        Assert.Contains("Unresolved Power Query references detected", result);
        Assert.Contains("Dim_Kennzahl", result);
    }
}
