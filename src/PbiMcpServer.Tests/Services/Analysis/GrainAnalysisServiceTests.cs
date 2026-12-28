using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Analysis;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using Xunit;

namespace PbiMcpServer.Tests.Services.Analysis;

public class GrainAnalysisServiceTests
{
    private sealed class TestDaxQueryService : DaxQueryService
    {
        private readonly Dictionary<string, TableCardinalityResult> _results;

        public TestDaxQueryService(Dictionary<string, TableCardinalityResult> results)
            : base(new TomConnectionManager(), null)
        {
            _results = results;
        }

        public override Task<TableCardinalityResult> GetTableCardinalityAsync(
            string tableName,
            IEnumerable<string> columnNames,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_results[tableName]);
        }
    }

    private sealed class TestDmvQueryService : DmvQueryService
    {
        private readonly List<TableStorageInfo> _tables;

        public TestDmvQueryService(List<TableStorageInfo> tables)
            : base(new TomConnectionManager(), null)
        {
            _tables = tables;
        }

        public override Task<List<TableStorageInfo>> GetTableStorageInfoAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_tables);
        }
    }

    private sealed class TestMetadataProvider : TomMetadataProvider
    {
        private readonly ModelMetadata _metadata;

        public TestMetadataProvider(ModelMetadata metadata)
            : base(new TomConnectionManager(), null, null)
        {
            _metadata = metadata;
        }

        public override ModelMetadata GetModelMetadata(string? databaseName = null, bool forceRefresh = false)
        {
            return _metadata;
        }
    }

    private sealed class TestClassificationService : ITableClassificationService
    {
        private readonly TableCategory _category;

        public TestClassificationService(TableCategory category)
        {
            _category = category;
        }

        public Task<List<TableClassification>> ClassifyTablesAsync(Model model, CancellationToken cancellationToken = default)
        {
            var tables = model.Tables.Cast<Table>().Select(t => new TableClassification
            {
                TableName = t.Name,
                Category = _category,
                ConfidenceScore = 90
            }).ToList();

            return Task.FromResult(tables);
        }

        public TableClassification ClassifyTable(Table table, List<SingleColumnRelationship> allRelationships)
        {
            return new TableClassification
            {
                TableName = table.Name,
                Category = _category,
                ConfidenceScore = 90
            };
        }

        public string GetTableTypeString(Table table, List<SingleColumnRelationship> allRelationships)
        {
            return _category.ToString();
        }
    }

    private sealed class TestGrainAnalysisService : GrainAnalysisService
    {
        private readonly Model _model;

        public TestGrainAnalysisService(
            Model model,
            DaxQueryService daxQueryService,
            DmvQueryService dmvQueryService,
            ITableClassificationService classificationService,
            TomMetadataProvider metadataProvider)
            : base(daxQueryService, dmvQueryService, classificationService, new TomConnectionManager(), metadataProvider, null)
        {
            _model = model;
        }

        protected override Model GetModel()
        {
            return _model;
        }
    }

    [Fact(Timeout = 5000)]
    public async Task AnalyzeAsync_ShouldReturnSortedCardinalityAndIssue()
    {
        var metadata = new ModelMetadata
        {
            Tables = new List<TableMetadata>
            {
                new()
                {
                    Name = "FactTable",
                    Columns = new List<ColumnMetadata>
                    {
                        new() { Name = "Id", IsKey = true, DataType = "Int64" },
                        new() { Name = "Status", IsKey = false, DataType = "String" }
                    }
                }
            }
        };

        var model = new Model();
        model.Tables.Add(new Table { Name = "FactTable" });

        var daxResults = new Dictionary<string, TableCardinalityResult>
        {
            ["FactTable"] = new TableCardinalityResult
            {
                TableName = "FactTable",
                RowCount = 2000,
                ColumnDistinctCounts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Id"] = 2000,
                    ["Status"] = 5
                }
            }
        };

        var dmvTables = new List<TableStorageInfo>
        {
            new() { TableName = "FactTable", RowCount = 2000 }
        };

        var service = new TestGrainAnalysisService(
            model,
            new TestDaxQueryService(daxResults),
            new TestDmvQueryService(dmvTables),
            new TestClassificationService(TableCategory.Dimension),
            new TestMetadataProvider(metadata));

        var result = await service.AnalyzeAsync();

        Assert.True(result.Success);
        Assert.Single(result.Tables);
        Assert.Single(result.Issues);

        var table = result.Tables[0];
        Assert.Equal("FactTable", table.TableName);
        Assert.Equal("Dimension", table.CurrentClassification);
        Assert.Equal("Fact", table.SuggestedClassification);
        Assert.Equal("Id", table.Columns[0].ColumnName);
        Assert.Equal(1, table.Columns[0].Rank);
        Assert.Contains("Id", table.Grain.GrainColumns);
        Assert.Contains("Status", table.Grain.SlicerCandidates);
    }

    [Fact(Timeout = 5000)]
    public async Task AnalyzeAsync_ShouldDetectCoarseGrainShortcut()
    {
        var metadata = new ModelMetadata
        {
            Tables = new List<TableMetadata>
            {
                new()
                {
                    Name = "Fact",
                    Columns = new List<ColumnMetadata>
                    {
                        new() { Name = "LotId", IsKey = false, DataType = "Int64" }
                    }
                },
                new()
                {
                    Name = "Lot",
                    Columns = new List<ColumnMetadata>
                    {
                        new() { Name = "LotId", IsKey = true, DataType = "Int64" },
                        new() { Name = "ProductId", IsKey = false, DataType = "Int64" }
                    }
                },
                new()
                {
                    Name = "Product",
                    Columns = new List<ColumnMetadata>
                    {
                        new() { Name = "ProductId", IsKey = true, DataType = "Int64" }
                    }
                }
            },
            Relationships = new List<RelationshipMetadata>
            {
                new() { FromTable = "Fact", FromColumn = "LotId", ToTable = "Lot", ToColumn = "LotId" },
                new() { FromTable = "Lot", FromColumn = "ProductId", ToTable = "Product", ToColumn = "ProductId" }
            }
        };

        var model = new Model();
        model.Tables.Add(new Table { Name = "Fact" });
        model.Tables.Add(new Table { Name = "Lot" });
        model.Tables.Add(new Table { Name = "Product" });

        var daxResults = new Dictionary<string, TableCardinalityResult>
        {
            ["Fact"] = new TableCardinalityResult
            {
                TableName = "Fact",
                RowCount = 10000,
                ColumnDistinctCounts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["LotId"] = 50
                }
            },
            ["Lot"] = new TableCardinalityResult
            {
                TableName = "Lot",
                RowCount = 1000,
                ColumnDistinctCounts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["LotId"] = 1000,
                    ["ProductId"] = 50
                }
            },
            ["Product"] = new TableCardinalityResult
            {
                TableName = "Product",
                RowCount = 50,
                ColumnDistinctCounts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ProductId"] = 50
                }
            }
        };

        var dmvTables = new List<TableStorageInfo>
        {
            new() { TableName = "Fact", RowCount = 10000 },
            new() { TableName = "Lot", RowCount = 1000 },
            new() { TableName = "Product", RowCount = 50 }
        };

        var service = new TestGrainAnalysisService(
            model,
            new TestDaxQueryService(daxResults),
            new TestDmvQueryService(dmvTables),
            new TestClassificationService(TableCategory.Dimension),
            new TestMetadataProvider(metadata));

        var result = await service.AnalyzeAsync();

        Assert.True(result.Success);
        Assert.Single(result.Optimizations);
        Assert.Equal("COARSE_GRAIN_SHORTCUT", result.Optimizations[0].Type);
        Assert.Equal("Product", result.Optimizations[0].SuggestedTarget);
    }
}
