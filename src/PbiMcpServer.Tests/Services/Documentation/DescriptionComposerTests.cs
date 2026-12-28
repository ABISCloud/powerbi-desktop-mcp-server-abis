using System;
using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Metadata;
using PbiMcpServer.Services.Documentation;
using Xunit;

namespace PbiMcpServer.Tests.Services.Documentation;

/// <summary>
/// Comprehensive unit tests for DescriptionComposer intelligent fallback system.
/// Tests the 4-step research process: relationships → measures → table structure → pattern matching.
/// </summary>
public class DescriptionComposerTests
{
    private readonly DescriptionComposer _composer;

    public DescriptionComposerTests()
    {
        _composer = new DescriptionComposer();
    }

    #region Relationship Context Research Tests

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithForeignKeyRelationship_GeneratesRelationshipAwareDescription()
    {
        // Arrange: Model with foreign key relationship
        var model = new Model();
        
        var dimCostCenter = new Table { Name = "dim_CostCenter" };
        var costCenterId = new DataColumn { Name = "CostCenterID", DataType = DataType.String, IsKey = true };
        var costCenterName = new DataColumn { Name = "CostCenterName", DataType = DataType.String };
        dimCostCenter.Columns.Add(costCenterId);
        dimCostCenter.Columns.Add(costCenterName);
        model.Tables.Add(dimCostCenter);

        var factFinance = new Table { Name = "fact_Enterprise_Finance" };
        var financeCostCenterId = new DataColumn { Name = "CostCenterID", DataType = DataType.String };
        factFinance.Columns.Add(financeCostCenterId);
        model.Tables.Add(factFinance);

        // Create relationship
        model.Relationships.Add(new SingleColumnRelationship
        {
            Name = "Finance_CostCenter",
            FromColumn = financeCostCenterId,
            ToColumn = costCenterId
        });

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act: Compose description with empty base description
        var result = _composer.ComposeColumnDescription(
            financeCostCenterId, 
            "fact_Enterprise_Finance", 
            score, 
            business, 
            usage, 
            null, 
            "", // Empty base description triggers intelligent fallback
            model, 
            factFinance);

        // Assert: Should use relationship context
        Assert.Contains("Foreign key", result, StringComparison.OrdinalIgnoreCase);
        // Accept both "Cost Center" and "CostCenter" (table name variations)
        Assert.True(
            result.Contains("Cost Center", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("CostCenter", StringComparison.OrdinalIgnoreCase),
            $"Expected description to contain 'Cost Center' or 'CostCenter', but got: {result}");
        Assert.Contains("dimension", result, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(".", result.Trim()); // Should not be just a placeholder
    }

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithPrimaryKey_GeneratesPrimaryKeyDescription()
    {
        // Arrange: Primary key with incoming relationships
        var model = new Model();
        
        var dimProduct = new Table { Name = "dim_Product" };
        var productId = new DataColumn { Name = "ProductID", DataType = DataType.Int64, IsKey = true };
        dimProduct.Columns.Add(productId);
        model.Tables.Add(dimProduct);

        var factSales = new Table { Name = "fact_Sales" };
        var salesProductId = new DataColumn { Name = "ProductID", DataType = DataType.Int64 };
        factSales.Columns.Add(salesProductId);
        model.Tables.Add(factSales);

        // Create relationship (ProductID is primary key in dim_Product)
        model.Relationships.Add(new SingleColumnRelationship
        {
            Name = "Sales_Product",
            FromColumn = salesProductId,
            ToColumn = productId
        });

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act
        var result = _composer.ComposeColumnDescription(
            productId, 
            "dim_Product", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            dimProduct);

        // Assert: Should identify as primary key
        Assert.Contains("Primary key", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("uniquely identifying", result, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Measure Dependency Research Tests

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithMeasureDependencies_GeneratesMeasureAwareDescription()
    {
        // Arrange: Column used in multiple measures
        var model = new Model();
        
        var factSales = new Table { Name = "fact_Sales" };
        var amountColumn = new DataColumn { Name = "AmountEUR", DataType = DataType.Double };
        factSales.Columns.Add(amountColumn);
        
        // Create measures that use this column
        factSales.Measures.Add(new Measure 
        { 
            Name = "Total Sales Amount", 
            Expression = "SUM(fact_Sales[AmountEUR])" 
        });
        factSales.Measures.Add(new Measure 
        { 
            Name = "Average Sales Amount", 
            Expression = "AVERAGE(fact_Sales[AmountEUR])" 
        });
        factSales.Measures.Add(new Measure 
        { 
            Name = "Max Sales Amount", 
            Expression = "MAX(fact_Sales[AmountEUR])" 
        });
        
        model.Tables.Add(factSales);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act
        var result = _composer.ComposeColumnDescription(
            amountColumn, 
            "fact_Sales", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            factSales);

        // Assert: Should mention measure usage
        Assert.Contains("measure", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("business calculation", result, StringComparison.OrdinalIgnoreCase);
        // Should mention at least one measure name or count
        Assert.True(
            result.Contains("Total Sales Amount", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("3 measures", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("measures", StringComparison.OrdinalIgnoreCase));
    }

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithSingleMeasure_GeneratesSpecificMeasureDescription()
    {
        // Arrange: Column used in one measure
        var model = new Model();
        
        var factBudget = new Table { Name = "fact_Budget" };
        var budgetAmount = new DataColumn { Name = "BudgetAmount", DataType = DataType.Double };
        factBudget.Columns.Add(budgetAmount);
        
        factBudget.Measures.Add(new Measure 
        { 
            Name = "Total Budget", 
            Expression = "SUM(fact_Budget[BudgetAmount])" 
        });
        
        model.Tables.Add(factBudget);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act
        var result = _composer.ComposeColumnDescription(
            budgetAmount, 
            "fact_Budget", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            factBudget);

        // Assert: Should mention the specific measure
        Assert.Contains("Total Budget", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("measure", result, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Table Structure Research Tests

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithTableStructureContext_GeneratesDomainAwareDescription()
    {
        // Arrange: Table with financial domain structure (amounts, dates, IDs)
        var model = new Model();
        
        var factFinance = new Table { Name = "fact_Enterprise_Finance" };
        factFinance.Columns.Add(new DataColumn { Name = "Date", DataType = DataType.DateTime });
        factFinance.Columns.Add(new DataColumn { Name = "AmountEUR", DataType = DataType.Double });
        factFinance.Columns.Add(new DataColumn { Name = "CostCenterID", DataType = DataType.String });
        factFinance.Columns.Add(new DataColumn { Name = "AccountID", DataType = DataType.String });
        
        var amountColumn = factFinance.Columns["AmountEUR"];
        model.Tables.Add(factFinance);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act
        var result = _composer.ComposeColumnDescription(
            amountColumn, 
            "fact_Enterprise_Finance", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            factFinance);

        // Assert: Should use domain context (financial)
        Assert.Contains("financial", result, StringComparison.OrdinalIgnoreCase);
        Assert.True(
            result.Contains("amount", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("monetary", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("EUR", StringComparison.OrdinalIgnoreCase));
    }

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithDateColumnInFinancialTable_GeneratesTemporalFinancialDescription()
    {
        // Arrange: Date column in financial fact table
        var model = new Model();
        
        var factFinance = new Table { Name = "fact_Enterprise_Finance" };
        var dateColumn = new DataColumn { Name = "TransactionDate", DataType = DataType.DateTime };
        factFinance.Columns.Add(dateColumn);
        factFinance.Columns.Add(new DataColumn { Name = "AmountEUR", DataType = DataType.Double });
        factFinance.Columns.Add(new DataColumn { Name = "CostCenterID", DataType = DataType.String });
        
        model.Tables.Add(factFinance);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act
        var result = _composer.ComposeColumnDescription(
            dateColumn, 
            "fact_Enterprise_Finance", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            factFinance);

        // Assert: Should use temporal + financial context
        Assert.Contains("timestamp", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("transaction", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("time-based", result, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Pattern Matching Fallback Tests

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithoutContext_UsesPatternMatchingFallback()
    {
        // Arrange: Column with no relationships, measures, or rich table structure
        var model = new Model();
        
        var stagingTable = new Table { Name = "staging_Data" };
        var statusColumn = new DataColumn { Name = "ProcessingStatus", DataType = DataType.String };
        stagingTable.Columns.Add(statusColumn);
        model.Tables.Add(stagingTable);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act
        var result = _composer.ComposeColumnDescription(
            statusColumn, 
            "staging_Data", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            stagingTable);

        // Assert: Should use pattern matching (Status pattern)
        Assert.Contains("status", result, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(".", result.Trim()); // Should not be just a placeholder
        Assert.True(result.Length > 20); // Should be meaningful
    }

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithMinimalDescription_TriggersIntelligentFallback()
    {
        // Arrange
        var model = new Model();
        
        var table = new Table { Name = "fact_Sales" };
        var column = new DataColumn { Name = "AmountEUR", DataType = DataType.Double };
        table.Columns.Add(column);
        model.Tables.Add(table);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act: Pass minimal description (just ".")
        var result = _composer.ComposeColumnDescription(
            column, 
            "fact_Sales", 
            score, 
            business, 
            usage, 
            null, 
            ".", // Minimal description triggers fallback
            model, 
            table);

        // Assert: Should generate intelligent description
        Assert.NotEqual(".", result.Trim()); // Should not be just a placeholder
        Assert.True(result.Length > 20); // Should be meaningful
        // Should contain either "amount", "EUR", or "Euro" (pattern matching can detect currency or amount patterns)
        Assert.True(
            result.Contains("amount", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("EUR", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("Euro", StringComparison.OrdinalIgnoreCase),
            $"Expected description to contain 'amount', 'EUR', or 'Euro', but got: {result}");
    }

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithShortDescription_TriggersIntelligentFallback()
    {
        // Arrange
        var model = new Model();
        
        var table = new Table { Name = "fact_Sales" };
        var column = new DataColumn { Name = "CustomerID", DataType = DataType.Int64 };
        table.Columns.Add(column);
        model.Tables.Add(table);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act: Pass short description (< 10 characters)
        var result = _composer.ComposeColumnDescription(
            column, 
            "fact_Sales", 
            score, 
            business, 
            usage, 
            null, 
            "ID", // Short description triggers fallback
            model, 
            table);

        // Assert: Should generate intelligent description
        Assert.True(result.Length > 20); // Should be meaningful
        // Should contain identifier-related terms (identifier, ID, numeric, value, etc.)
        Assert.True(
            result.Contains("identifier", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("numeric", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("value", StringComparison.OrdinalIgnoreCase) ||
            result.Contains(" ID", StringComparison.OrdinalIgnoreCase),
            $"Expected description to contain identifier-related terms, but got: {result}");
    }

    #endregion

    #region Integration Tests

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithFullContext_GeneratesRichDescription()
    {
        // Arrange: Column with relationship, measure usage, and table structure
        var model = new Model();
        
        // Dimension table
        var dimCostCenter = new Table { Name = "dim_CostCenter" };
        var costCenterId = new DataColumn { Name = "CostCenterID", DataType = DataType.String, IsKey = true };
        var costCenterName = new DataColumn { Name = "CostCenterName", DataType = DataType.String };
        dimCostCenter.Columns.Add(costCenterId);
        dimCostCenter.Columns.Add(costCenterName);
        model.Tables.Add(dimCostCenter);

        // Fact table with relationship and measures
        var factFinance = new Table { Name = "fact_Enterprise_Finance" };
        var financeCostCenterId = new DataColumn { Name = "CostCenterID", DataType = DataType.String };
        var amountColumn = new DataColumn { Name = "AmountEUR", DataType = DataType.Double };
        factFinance.Columns.Add(financeCostCenterId);
        factFinance.Columns.Add(amountColumn);
        factFinance.Columns.Add(new DataColumn { Name = "Date", DataType = DataType.DateTime });
        
        // Measure using AmountEUR
        factFinance.Measures.Add(new Measure 
        { 
            Name = "Total Budget Amount", 
            Expression = "SUM(fact_Enterprise_Finance[AmountEUR])" 
        });
        
        model.Tables.Add(factFinance);

        // Relationship
        model.Relationships.Add(new SingleColumnRelationship
        {
            Name = "Finance_CostCenter",
            FromColumn = financeCostCenterId,
            ToColumn = costCenterId
        });

        var score = new InformativeScore { Score = 50, VisualCount = 5 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 1, SlicerCount = 2 };
        
        // Act: Test CostCenterID (has relationship)
        var costCenterResult = _composer.ComposeColumnDescription(
            financeCostCenterId, 
            "fact_Enterprise_Finance", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            factFinance);

        // Act: Test AmountEUR (has measure)
        var amountResult = _composer.ComposeColumnDescription(
            amountColumn, 
            "fact_Enterprise_Finance", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            factFinance);

        // Assert: CostCenterID should use relationship context
        Assert.Contains("Foreign key", costCenterResult, StringComparison.OrdinalIgnoreCase);
        // Accept both "Cost Center" and "CostCenter" (table name variations)
        Assert.True(
            costCenterResult.Contains("Cost Center", StringComparison.OrdinalIgnoreCase) ||
            costCenterResult.Contains("CostCenter", StringComparison.OrdinalIgnoreCase),
            $"Expected description to contain 'Cost Center' or 'CostCenter', but got: {costCenterResult}");
        Assert.Contains("Used in 5 visuals", costCenterResult);

        // Assert: AmountEUR should use measure context
        Assert.Contains("measure", amountResult, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Total Budget Amount", amountResult, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Used in 5 visuals", amountResult);
    }

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithExistingGoodDescription_PreservesIt()
    {
        // Arrange
        var model = new Model();
        
        var table = new Table { Name = "fact_Sales" };
        var column = new DataColumn { Name = "Amount", DataType = DataType.Double };
        table.Columns.Add(column);
        model.Tables.Add(table);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        var existingDescription = "Financial amount representing sales revenue in Euros for the transaction period.";
        
        // Act: Pass good existing description
        var result = _composer.ComposeColumnDescription(
            column, 
            "fact_Sales", 
            score, 
            business, 
            usage, 
            null, 
            existingDescription, 
            model, 
            table);

        // Assert: Should preserve existing description
        Assert.Contains(existingDescription, result);
    }

    #endregion

    #region Edge Cases

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithoutModel_StillGeneratesPatternBasedDescription()
    {
        // Arrange: No model/table provided
        var column = new DataColumn { Name = "AmountEUR", DataType = DataType.Double };
        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = false, TotalVisuals = 0 };
        
        // Act: Pass null for model and table
        var result = _composer.ComposeColumnDescription(
            column, 
            "fact_Sales", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            null, // No model
            null); // No table

        // Assert: Should still generate pattern-based description
        Assert.NotEqual(".", result.Trim()); // Should not be just a placeholder
        Assert.True(result.Length > 20);
        // Should contain either "amount", "EUR", or "Euro" (pattern matching can detect currency or amount patterns)
        Assert.True(
            result.Contains("amount", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("EUR", StringComparison.OrdinalIgnoreCase) ||
            result.Contains("Euro", StringComparison.OrdinalIgnoreCase),
            $"Expected description to contain 'amount', 'EUR', or 'Euro', but got: {result}");
    }

    [Fact(Timeout = 5000)]
    public void ComposeColumnDescription_WithOrphanedUsage_AddsOrphanedFlag()
    {
        // Arrange
        var model = new Model();
        var table = new Table { Name = "fact_Sales" };
        var column = new DataColumn { Name = "Amount", DataType = DataType.Double };
        table.Columns.Add(column);
        model.Tables.Add(table);

        var score = new InformativeScore { Score = 0, VisualCount = 0 };
        var business = new BusinessContext();
        var usage = new UsageContext { IsOrphaned = true, TotalVisuals = 0 };
        
        // Act
        var result = _composer.ComposeColumnDescription(
            column, 
            "fact_Sales", 
            score, 
            business, 
            usage, 
            null, 
            "", 
            model, 
            table);

        // Assert: Should include orphaned flag
        Assert.Contains("unused", result, StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}

