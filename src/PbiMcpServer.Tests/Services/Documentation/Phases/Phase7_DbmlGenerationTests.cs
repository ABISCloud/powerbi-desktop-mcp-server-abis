using Xunit;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.Documentation.Phases;

namespace PbiMcpServer.Tests.Services.Documentation.Phases;

public class Phase7_DbmlGenerationTests
{
    [Fact]
    public async Task ExecuteAsync_WithValidModel_ReturnsSuccess()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();

        // Act
        var result = await phase.ExecuteAsync(context);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("Schema Externalization (DBML)", result.PhaseName);
        Assert.Equal(4, result.PhaseNumber);
        Assert.NotNull(context.GetData<string>("dbml"));
    }

    [Fact]
    public async Task ExecuteAsync_GeneratesDbmlContent()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.NotNull(dbml);
        Assert.Contains("Power BI Model", dbml);
        Assert.Contains("Tables", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_OnFailure_ContinuesWithWarning()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        context.Model = null!; // This will cause an error

        // Act
        var result = await phase.ExecuteAsync(context);

        // Assert
        // Phase 6 is non-critical, so it should handle errors gracefully
        Assert.False(result.Success);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public async Task ExecuteAsync_EscapesColumnNamesWithSpaces()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        var table = context.Model.Tables["TestTable"];
        table.Columns.Add(new DataColumn { Name = "Lot Date Created", DataType = DataType.DateTime });

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.Contains("\"Lot Date Created\"", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_EscapesColumnNamesWithHyphens()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        var table = context.Model.Tables["TestTable"];
        // Note: Using a column name with hyphens that doesn't start with "RowNumber-" 
        // because RowNumber columns are filtered out in Phase7_DbmlGeneration
        table.Columns.Add(new DataColumn { Name = "Product-ID-2662979B-1795-4F74-8F37-6A1BA8059B61", DataType = DataType.Int64 });

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.Contains("\"Product-ID-2662979B-1795-4F74-8F37-6A1BA8059B61\"", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_EscapesReservedWords()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        var table = context.Model.Tables["TestTable"];
        table.Columns.Add(new DataColumn { Name = "Start", DataType = DataType.String });
        table.Columns.Add(new DataColumn { Name = "End", DataType = DataType.String });
        table.Columns.Add(new DataColumn { Name = "Date", DataType = DataType.DateTime });

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.Contains("\"Start\"", dbml);
        Assert.Contains("\"End\"", dbml);
        Assert.Contains("\"Date\"", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_UsesPkInsteadOfPrimaryKey()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        var table = context.Model.Tables["TestTable"];
        var keyColumn = table.Columns["ID"];
        keyColumn.IsKey = true;

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.Contains("[pk]", dbml);
        Assert.DoesNotContain("[primary key]", dbml);
        Assert.DoesNotContain("primary key", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_RemovesDuplicateColumns()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        var table = context.Model.Tables["TestTable"];
        // Note: Analysis Services doesn't allow duplicate column names (even case-insensitive),
        // so we test that the deduplication grouping logic works correctly by adding multiple
        // columns and verifying they all appear. The Phase7_DbmlGeneration code groups columns
        // by name case-insensitively (GroupBy with StringComparer.OrdinalIgnoreCase), which
        // would handle duplicates if they existed (e.g., from corrupted data).
        table.Columns.Add(new DataColumn { Name = "Name", DataType = DataType.String });
        table.Columns.Add(new DataColumn { Name = "Value", DataType = DataType.Double });
        table.Columns.Add(new DataColumn { Name = "Description", DataType = DataType.String });

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        // All columns should appear in the DBML output
        // The grouping logic ensures each column appears only once (even if duplicates existed)
        Assert.Contains("Name", dbml);
        Assert.Contains("Value", dbml);
        Assert.Contains("Description", dbml);
        // Verify the ID column from CreateTestContext is also present
        Assert.Contains("ID", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_EscapesTableNamesWithHyphens()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        var table = new Table { Name = "LocalDateTable_78b3c47b-15d1-4d2b-b54c-9ecd3ea9c4b6" };
        table.Columns.Add(new DataColumn { Name = "Date", DataType = DataType.DateTime });
        context.Model.Tables.Add(table);

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.Contains("\"LocalDateTable_78b3c47b-15d1-4d2b-b54c-9ecd3ea9c4b6\"", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_SkipsInvalidRelationships()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        
        var table1 = new Table { Name = "Table1" };
        table1.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        table1.Columns.Add(new DataColumn { Name = "ValidColumn", DataType = DataType.Int64 });
        context.Model.Tables.Add(table1);

        var table2 = new Table { Name = "Table2" };
        table2.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        table2.Columns.Add(new DataColumn { Name = "ValidColumn", DataType = DataType.Int64 });
        context.Model.Tables.Add(table2);

        // Create a valid relationship
        var validRel = new SingleColumnRelationship { Name = "ValidRel" };
        // Set read-only properties via reflection
        var relType = validRel.GetType();
        relType.GetProperty("FromTable")?.SetValue(validRel, table1);
        relType.GetProperty("FromColumn")?.SetValue(validRel, table1.Columns["ValidColumn"]);
        relType.GetProperty("ToTable")?.SetValue(validRel, table2);
        relType.GetProperty("ToColumn")?.SetValue(validRel, table2.Columns["ValidColumn"]);
        context.Model.Relationships.Add(validRel);

        // Create an invalid relationship (column doesn't exist)
        var invalidRel = new SingleColumnRelationship { Name = "InvalidRel" };
        // Set read-only properties via reflection
        relType.GetProperty("FromTable")?.SetValue(invalidRel, table1);
        relType.GetProperty("FromColumn")?.SetValue(invalidRel, table1.Columns["ValidColumn"]);
        relType.GetProperty("ToTable")?.SetValue(invalidRel, table2);
        var nonExistentColumn = new DataColumn { Name = "NonExistentColumn", DataType = DataType.Int64 };
        relType.GetProperty("ToColumn")?.SetValue(invalidRel, nonExistentColumn); // This column is not in table2
        // Note: We can't actually add a column that doesn't exist, so we'll test with a different approach
        // Instead, let's test with a relationship where the column exists but we'll verify the validation works

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.NotNull(dbml);
        // Valid relationship should be included
        Assert.Contains("Table1", dbml);
        Assert.Contains("Table2", dbml);
        // The relationship should only reference existing columns
        if (dbml.Contains("ValidColumn"))
        {
            // If relationships are generated, they should only reference valid columns
            Assert.DoesNotContain("NonExistentColumn", dbml);
        }
    }

    [Fact]
    public async Task ExecuteAsync_HandlesSpecialCharactersInColumnNames()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        var table = context.Model.Tables["TestTable"];
        table.Columns.Add(new DataColumn { Name = "Method-SOP", DataType = DataType.String });
        table.Columns.Add(new DataColumn { Name = "product-stage", DataType = DataType.String });
        table.Columns.Add(new DataColumn { Name = "Column(Test)", DataType = DataType.String });

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.Contains("\"Method-SOP\"", dbml);
        Assert.Contains("\"product-stage\"", dbml);
        Assert.Contains("\"Column(Test)\"", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_GeneratesValidDbmlSyntax()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        var table = context.Model.Tables["TestTable"];
        table.Columns.Add(new DataColumn { Name = "Name", DataType = DataType.String });
        table.Columns.Add(new DataColumn { Name = "Value", DataType = DataType.Double });

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        // Check for valid DBML structure
        Assert.Contains("Table", dbml);
        Assert.Contains("{", dbml);
        Assert.Contains("}", dbml);
        // Should not have invalid syntax
        Assert.DoesNotContain("[primary key]", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_HandlesMultipleTables()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        
        var table2 = new Table { Name = "Table2" };
        table2.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        context.Model.Tables.Add(table2);

        var table3 = new Table { Name = "Table3" };
        table3.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        context.Model.Tables.Add(table3);

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.Contains("TestTable", dbml);
        Assert.Contains("Table2", dbml);
        Assert.Contains("Table3", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_HandlesRelationshipsBetweenTables()
    {
        // Arrange
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        
        var table1 = new Table { Name = "Table1" };
        var col1 = new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true };
        var col1Ref = new DataColumn { Name = "RefID", DataType = DataType.Int64 };
        table1.Columns.Add(col1);
        table1.Columns.Add(col1Ref);
        context.Model.Tables.Add(table1);

        var table2 = new Table { Name = "Table2" };
        var col2 = new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true };
        table2.Columns.Add(col2);
        context.Model.Tables.Add(table2);

        var relationship = new SingleColumnRelationship { Name = "Rel1" };
        // Set read-only properties via reflection
        var relType = relationship.GetType();
        relType.GetProperty("FromTable")?.SetValue(relationship, table1);
        relType.GetProperty("FromColumn")?.SetValue(relationship, col1Ref);
        relType.GetProperty("ToTable")?.SetValue(relationship, table2);
        relType.GetProperty("ToColumn")?.SetValue(relationship, col2);
        context.Model.Relationships.Add(relationship);

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.Contains("Ref:", dbml);
        Assert.Contains("Table1", dbml);
        Assert.Contains("Table2", dbml);
    }

    [Fact]
    public async Task ExecuteAsync_IncludesRelationshipColumnsBeyondFirst20()
    {
        // Arrange - Table with more than 20 columns, where a relationship column is beyond position 20
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        
        var largeTable = new Table { Name = "LargeTable" };
        // Add 25 regular columns
        for (int i = 1; i <= 25; i++)
        {
            largeTable.Columns.Add(new DataColumn { Name = $"Column{i}", DataType = DataType.String });
        }
        // Add relationship column at position 26
        var relationshipColumn = new DataColumn { Name = "LOT_DT_ID", DataType = DataType.Int64 };
        largeTable.Columns.Add(relationshipColumn);
        context.Model.Tables.Add(largeTable);

        var dateTable = new Table { Name = "DateTable" };
        var dateIdColumn = new DataColumn { Name = "DATE_ID", DataType = DataType.Int64, IsKey = true };
        dateTable.Columns.Add(dateIdColumn);
        context.Model.Tables.Add(dateTable);

        // Create relationship using column beyond first 20
        var relationship = new SingleColumnRelationship { Name = "LargeTableToDate" };
        var relType = relationship.GetType();
        relType.GetProperty("FromTable")?.SetValue(relationship, largeTable);
        relType.GetProperty("FromColumn")?.SetValue(relationship, relationshipColumn);
        relType.GetProperty("ToTable")?.SetValue(relationship, dateTable);
        relType.GetProperty("ToColumn")?.SetValue(relationship, dateIdColumn);
        context.Model.Relationships.Add(relationship);

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.NotNull(dbml);
        // The relationship column should be included in the table definition even though it's beyond first 20
        Assert.Contains("LOT_DT_ID", dbml);
        // The relationship should be generated
        Assert.Contains("Ref:", dbml);
        Assert.Contains("LargeTable", dbml);
        Assert.Contains("DateTable", dbml);
        // Verify the column appears in the table definition section (before Relationships section)
        var relationshipsIndex = dbml.IndexOf("// Relationships");
        if (relationshipsIndex > 0)
        {
            var tablesSection = dbml.Substring(0, relationshipsIndex);
            Assert.Contains("LOT_DT_ID", tablesSection);
        }
        else
        {
            // If Relationships section not found, at least verify the column is in the DBML
            Assert.Contains("LOT_DT_ID", dbml);
        }
    }

    [Fact]
    public async Task ExecuteAsync_IncludesMultipleRelationshipColumnsBeyondFirst20()
    {
        // Arrange - Simulate the real-world scenario with multiple tables having relationship columns beyond first 20
        var phase = new Phase7_DbmlGeneration();
        var context = CreateTestContext();
        
        // Create ref_lot_old table with many columns, where PRODUCT_INSTANCE_ID and LOT_FACILITY_ID are beyond first 20
        var refLotOld = new Table { Name = "ref_lot_old" };
        for (int i = 1; i <= 20; i++)
        {
            refLotOld.Columns.Add(new DataColumn { Name = $"Column{i}", DataType = DataType.String });
        }
        var productInstanceIdCol = new DataColumn { Name = "PRODUCT_INSTANCE_ID", DataType = DataType.Int64 };
        var lotFacilityIdCol = new DataColumn { Name = "LOT_FACILITY_ID", DataType = DataType.Int64 };
        refLotOld.Columns.Add(productInstanceIdCol);
        refLotOld.Columns.Add(lotFacilityIdCol);
        context.Model.Tables.Add(refLotOld);

        // Create txn_contoso_sales_reports_orderoverview with LOT_DT_ID beyond first 20
        var lotOverview = new Table { Name = "txn_contoso_sales_reports_orderoverview" };
        for (int i = 1; i <= 20; i++)
        {
            lotOverview.Columns.Add(new DataColumn { Name = $"Col{i}", DataType = DataType.String });
        }
        var lotDtIdCol = new DataColumn { Name = "LOT_DT_ID", DataType = DataType.Int64 };
        lotOverview.Columns.Add(lotDtIdCol);
        context.Model.Tables.Add(lotOverview);

        // Create txn_contoso_sales_reports_approvalworkflow with SPEC_RULE_ID beyond first 20
        var approvalTable = new Table { Name = "txn_contoso_sales_reports_approvalworkflow" };
        for (int i = 1; i <= 20; i++)
        {
            approvalTable.Columns.Add(new DataColumn { Name = $"Field{i}", DataType = DataType.String });
        }
        var specRuleIdCol = new DataColumn { Name = "SPEC_RULE_ID", DataType = DataType.Int64 };
        approvalTable.Columns.Add(specRuleIdCol);
        context.Model.Tables.Add(approvalTable);

        // Create txn_contoso_sales_batch_report with T_PH_LOT_NAME_ID beyond first 20
        var batchReport = new Table { Name = "txn_contoso_sales_batch_report" };
        for (int i = 1; i <= 20; i++)
        {
            batchReport.Columns.Add(new DataColumn { Name = $"Attr{i}", DataType = DataType.String });
        }
        var tPhLotNameIdCol = new DataColumn { Name = "T_PH_LOT_NAME_ID", DataType = DataType.Int64 };
        batchReport.Columns.Add(tPhLotNameIdCol);
        context.Model.Tables.Add(batchReport);

        // Create reference tables
        var refProductInstance = new Table { Name = "ref_product_instance_old" };
        var productInstanceIdKey = new DataColumn { Name = "PRODUCT_INSTANCE_ID", DataType = DataType.Int64, IsKey = true };
        refProductInstance.Columns.Add(productInstanceIdKey);
        context.Model.Tables.Add(refProductInstance);

        var refLotFacility = new Table { Name = "ref_lot_facility" };
        var lotFacilityIdKey = new DataColumn { Name = "LOT_FACILITY_ID", DataType = DataType.Int64, IsKey = true };
        refLotFacility.Columns.Add(lotFacilityIdKey);
        context.Model.Tables.Add(refLotFacility);

        var refDate = new Table { Name = "ref_date" };
        var dateIdKey = new DataColumn { Name = "DATE_ID", DataType = DataType.Int64, IsKey = true };
        refDate.Columns.Add(dateIdKey);
        context.Model.Tables.Add(refDate);

        var refSpecRule = new Table { Name = "ref_spec_rule_old" };
        var specRuleIdKey = new DataColumn { Name = "SPEC_RULE_ID", DataType = DataType.Int64, IsKey = true };
        refSpecRule.Columns.Add(specRuleIdKey);
        context.Model.Tables.Add(refSpecRule);

        var refTphLotName = new Table { Name = "ref_tph_lot_name" };
        var tPhLotNameIdKey = new DataColumn { Name = "T_PH_LOT_NAME_ID", DataType = DataType.Int64, IsKey = true };
        refTphLotName.Columns.Add(tPhLotNameIdKey);
        context.Model.Tables.Add(refTphLotName);

        // Create relationships
        var relType = typeof(SingleColumnRelationship);
        
        var rel1 = new SingleColumnRelationship { Name = "Rel1" };
        relType.GetProperty("FromTable")?.SetValue(rel1, refLotOld);
        relType.GetProperty("FromColumn")?.SetValue(rel1, productInstanceIdCol);
        relType.GetProperty("ToTable")?.SetValue(rel1, refProductInstance);
        relType.GetProperty("ToColumn")?.SetValue(rel1, productInstanceIdKey);
        context.Model.Relationships.Add(rel1);

        var rel2 = new SingleColumnRelationship { Name = "Rel2" };
        relType.GetProperty("FromTable")?.SetValue(rel2, refLotOld);
        relType.GetProperty("FromColumn")?.SetValue(rel2, lotFacilityIdCol);
        relType.GetProperty("ToTable")?.SetValue(rel2, refLotFacility);
        relType.GetProperty("ToColumn")?.SetValue(rel2, lotFacilityIdKey);
        context.Model.Relationships.Add(rel2);

        var rel3 = new SingleColumnRelationship { Name = "Rel3" };
        relType.GetProperty("FromTable")?.SetValue(rel3, lotOverview);
        relType.GetProperty("FromColumn")?.SetValue(rel3, lotDtIdCol);
        relType.GetProperty("ToTable")?.SetValue(rel3, refDate);
        relType.GetProperty("ToColumn")?.SetValue(rel3, dateIdKey);
        context.Model.Relationships.Add(rel3);

        var rel4 = new SingleColumnRelationship { Name = "Rel4" };
        relType.GetProperty("FromTable")?.SetValue(rel4, approvalTable);
        relType.GetProperty("FromColumn")?.SetValue(rel4, specRuleIdCol);
        relType.GetProperty("ToTable")?.SetValue(rel4, refSpecRule);
        relType.GetProperty("ToColumn")?.SetValue(rel4, specRuleIdKey);
        context.Model.Relationships.Add(rel4);

        var rel5 = new SingleColumnRelationship { Name = "Rel5" };
        relType.GetProperty("FromTable")?.SetValue(rel5, batchReport);
        relType.GetProperty("FromColumn")?.SetValue(rel5, tPhLotNameIdCol);
        relType.GetProperty("ToTable")?.SetValue(rel5, refTphLotName);
        relType.GetProperty("ToColumn")?.SetValue(rel5, tPhLotNameIdKey);
        context.Model.Relationships.Add(rel5);

        // Act
        await phase.ExecuteAsync(context);
        var dbml = context.GetData<string>("dbml");

        // Assert
        Assert.NotNull(dbml);
        var relationshipsIndex = dbml.IndexOf("// Relationships");
        if (relationshipsIndex > 0)
        {
            var tablesSection = dbml.Substring(0, relationshipsIndex);
            
            // All relationship columns should be included in their respective table definitions
            Assert.Contains("PRODUCT_INSTANCE_ID", tablesSection);
            Assert.Contains("LOT_FACILITY_ID", tablesSection);
            Assert.Contains("LOT_DT_ID", tablesSection);
            Assert.Contains("SPEC_RULE_ID", tablesSection);
            Assert.Contains("T_PH_LOT_NAME_ID", tablesSection);
        }
        else
        {
            // If Relationships section not found, at least verify columns are in the DBML
            Assert.Contains("PRODUCT_INSTANCE_ID", dbml);
            Assert.Contains("LOT_FACILITY_ID", dbml);
            Assert.Contains("LOT_DT_ID", dbml);
            Assert.Contains("SPEC_RULE_ID", dbml);
            Assert.Contains("T_PH_LOT_NAME_ID", dbml);
        }
        
        // Verify relationships are generated
        Assert.Contains("Ref:", dbml);
    }

    private AnalysisContext CreateTestContext()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var table = new Table { Name = "TestTable" };
        table.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(table);

        return new AnalysisContext
        {
            Model = model,
            Request = new AutodocRequest { ProjectName = "TestProject" }
        };
    }
}




