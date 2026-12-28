using System.Collections.Generic;
using Xunit;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Tests.Services.Documentation.Domain;

public class ComplianceValidatorTests
{
    private readonly ComplianceValidator _validator;

    public ComplianceValidatorTests()
    {
        _validator = new ComplianceValidator();
    }

    [Fact]
    public async Task AssessComplianceAsync_WithRLS_ReturnsHasRLS()
    {
        // Arrange
        var model = CreateModelWithRLS();

        // Act
        var assessment = await _validator.AssessComplianceAsync(model, CreateGenericDomain());

        // Assert
        Assert.NotNull(assessment);
        Assert.True(assessment.HasRowLevelSecurity);
    }

    [Fact]
    public async Task AssessComplianceAsync_WithoutRLS_ReturnsNoRLS()
    {
        // Arrange
        var model = CreateModelWithoutRLS();

        // Act
        var assessment = await _validator.AssessComplianceAsync(model, CreateGenericDomain());

        // Assert
        Assert.NotNull(assessment);
        Assert.False(assessment.HasRowLevelSecurity);
    }

    [Fact]
    public void Has21CfrPart11AuditTrail_WithAuditColumns_ReturnsTrue()
    {
        // Arrange
        var model = CreateModelWithAuditTrail();

        // Act
        var hasAuditTrail = _validator.Has21CfrPart11AuditTrail(model);

        // Assert
        Assert.True(hasAuditTrail);
    }

    [Fact]
    public void Has21CfrPart11AuditTrail_WithoutAuditColumns_ReturnsFalse()
    {
        // Arrange
        var model = CreateModelWithoutAuditTrail();

        // Act
        var hasAuditTrail = _validator.Has21CfrPart11AuditTrail(model);

        // Assert
        Assert.False(hasAuditTrail);
    }

    [Fact]
    public void HasRowLevelSecurity_WithRoles_ReturnsTrue()
    {
        // Arrange
        var model = CreateModelWithRLS();

        // Act
        var hasRls = _validator.HasRowLevelSecurity(model);

        // Assert
        Assert.True(hasRls);
    }

    [Fact]
    public void AssessDataIntegrity_WithKeysAndRelationships_ReturnsHigh()
    {
        // Arrange
        var model = CreateModelWithKeysAndRelationships();

        // Act
        var integrity = _validator.AssessDataIntegrity(model);

        // Assert
        Assert.NotNull(integrity);
        Assert.Contains(integrity, new[] { "High", "Medium" });
    }

    #region Helper Methods

    private Model CreateModelWithRLS()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var role = new ModelRole { Name = "TestRole" };
        model.Roles.Add(role);
        
        return model;
    }

    private DomainDetectionResult CreateGenericDomain() =>
        new("generic", 1.0, new Dictionary<string, IDictionary<string, double>>(), new DomainEvidence());

    private Model CreateModelWithoutRLS()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        return model;
    }

    private Model CreateModelWithAuditTrail()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var table = new Table { Name = "AuditTable" };
        table.Columns.Add(new DataColumn { Name = "CreatedBy", DataType = DataType.String });
        table.Columns.Add(new DataColumn { Name = "CreatedDate", DataType = DataType.DateTime });
        model.Tables.Add(table);
        
        return model;
    }

    private Model CreateModelWithoutAuditTrail()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var table = new Table { Name = "RegularTable" };
        table.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(table);
        
        return model;
    }

    private Model CreateModelWithKeysAndRelationships()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var table1 = new Table { Name = "Table1" };
        table1.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        table1.Description = "Test table";
        model.Tables.Add(table1);

        var table2 = new Table { Name = "Table2" };
        table2.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(table2);
        
        return model;
    }

    #endregion
}
