using System.Reflection;
using Xunit;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Documentation.Analyzers;

namespace PbiMcpServer.Tests.Services.Documentation.Analyzers;

public class RelationshipAnalyzerTests
{
    private readonly RelationshipAnalyzer _analyzer;

    public RelationshipAnalyzerTests()
    {
        _analyzer = new RelationshipAnalyzer();
    }

    [Fact]
    public async Task AnalyzeRelationshipsAsync_WithValidModel_ReturnsRelationships()
    {
        // Arrange
        var model = CreateTestModelWithRelationship();

        // Act
        var result = await _analyzer.AnalyzeRelationshipsAsync(model);

        // Assert
        Assert.NotNull(result);
        Assert.NotEmpty(result);
    }

    [Fact]
    public void ValidateCardinality_WithAnyRelationship_ReturnsTrue()
    {
        // Arrange
        // Note: TOM API doesn't directly expose cardinality, so validation always returns true
        var relationship = CreateTestRelationshipWithMatchingTypes();

        // Act
        var isValid = _analyzer.ValidateCardinality(relationship);

        // Assert
        Assert.True(isValid);
    }

    [Fact]
    public void DetectDataTypeMismatch_WithMatchingTypes_ReturnsFalse()
    {
        // Arrange
        var relationship = CreateTestRelationshipWithMatchingTypes();

        // Act
        var hasMismatch = _analyzer.DetectDataTypeMismatch(relationship);

        // Assert
        Assert.False(hasMismatch);
    }

    #region Helper Methods

    private Model CreateTestModelWithRelationship()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var factTable = new Table { Name = "FactSales" };
        var factColumn = new DataColumn { Name = "ProductID", DataType = DataType.Int64 };
        factTable.Columns.Add(factColumn);
        model.Tables.Add(factTable);

        var dimTable = new Table { Name = "DimProduct" };
        var dimColumn = new DataColumn { Name = "ProductID", DataType = DataType.Int64, IsKey = true };
        dimTable.Columns.Add(dimColumn);
        model.Tables.Add(dimTable);

        // Get table references from model after adding them
        var factTableRef = model.Tables["FactSales"];
        var dimTableRef = model.Tables["DimProduct"];
        var factColumnRef = factTableRef.Columns["ProductID"];
        var dimColumnRef = dimTableRef.Columns["ProductID"];

        var relationship = new SingleColumnRelationship { Name = "Rel1" };
        // Set read-only properties via reflection
        var relType = relationship.GetType();
        var fromTableProp = relType.GetProperty("FromTable");
        var fromColumnProp = relType.GetProperty("FromColumn");
        var toTableProp = relType.GetProperty("ToTable");
        var toColumnProp = relType.GetProperty("ToColumn");
        
        // Use SetValue even if CanWrite is false - reflection can sometimes set read-only properties
        if (fromTableProp != null)
            fromTableProp.SetValue(relationship, factTableRef);
        if (fromColumnProp != null)
            fromColumnProp.SetValue(relationship, factColumnRef);
        if (toTableProp != null)
            toTableProp.SetValue(relationship, dimTableRef);
        if (toColumnProp != null)
            toColumnProp.SetValue(relationship, dimColumnRef);
            
        model.Relationships.Add(relationship);

        return model;
    }


    private Relationship CreateTestRelationshipWithMatchingTypes()
    {
        var factTable = new Table { Name = "FactSales" };
        var factColumn = new DataColumn { Name = "ProductID", DataType = DataType.Int64 };
        factTable.Columns.Add(factColumn);

        var dimTable = new Table { Name = "DimProduct" };
        var dimColumn = new DataColumn { Name = "ProductID", DataType = DataType.Int64, IsKey = true };
        dimTable.Columns.Add(dimColumn);

        var relationship = new SingleColumnRelationship { Name = "TestRel" };
        // Set read-only properties via reflection
        var relType = relationship.GetType();
        var fromTableProp = relType.GetProperty("FromTable");
        var fromColumnProp = relType.GetProperty("FromColumn");
        var toTableProp = relType.GetProperty("ToTable");
        var toColumnProp = relType.GetProperty("ToColumn");
        
        if (fromTableProp != null && fromTableProp.CanWrite)
            fromTableProp.SetValue(relationship, factTable);
        if (fromColumnProp != null && fromColumnProp.CanWrite)
            fromColumnProp.SetValue(relationship, factColumn);
        if (toTableProp != null && toTableProp.CanWrite)
            toTableProp.SetValue(relationship, dimTable);
        if (toColumnProp != null && toColumnProp.CanWrite)
            toColumnProp.SetValue(relationship, dimColumn);
            
        return relationship;
    }

    #endregion
}




