using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Capabilities.Export;
using PbiMcpServer.Services.Export;
using Xunit;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace PbiMcpServer.Tests.Capabilities.Export;

/// <summary>model.bim from a made-up model saved as TMDL, without Power BI Desktop.</summary>
public sealed class ModelTmdlToBimTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tmdl_to_bim_tests_" + Guid.NewGuid().ToString("N"));

    public ModelTmdlToBimTests()
    {
        Write("Shop.pbip", """{ "version": "1.0", "artifacts": [{ "report": { "path": "Shop.Report" } }] }""");
        Write("Shop.Report/definition.pbir", """{ "version": "4.0", "datasetReference": { "byPath": { "path": "../Shop.SemanticModel" } } }""");
        Write("Shop.Report/definition/pages/pages.json", """{ "pageOrder": [] }""");
        Write("Shop.SemanticModel/definition.pbism", """{ "version": "4.0" }""");
        Write("Shop.SemanticModel/definition/database.tmdl", "database\n\tcompatibilityLevel: 1567\n");
        Write("Shop.SemanticModel/definition/model.tmdl", "model Model\n\tculture: en-US\n\nref table Product\nref table Sales\n");
        Write("Shop.SemanticModel/definition/relationships.tmdl",
            "relationship r1\n\tfromColumn: Sales.ProductId\n\ttoColumn: Product.ProductId\n");
        Write("Shop.SemanticModel/definition/tables/Product.tmdl",
            "table Product\n\n\tcolumn ProductId\n\t\tdataType: int64\n\t\tsourceColumn: ProductId\n\n" +
            "\tpartition Product = m\n\t\tmode: import\n\t\tsource =\n\t\t\t\tlet\n\t\t\t\t    Source = #table({\"ProductId\"}, {{1}})\n\t\t\t\tin\n\t\t\t\t    Source\n");
        Write("Shop.SemanticModel/definition/tables/Sales.tmdl",
            "table Sales\n\n\t/// Money in\n\tmeasure Total = SUM(Sales[Amount])\n\t\tformatString: 0.00\n\n" +
            "\tcolumn ProductId\n\t\tdataType: int64\n\t\tsourceColumn: ProductId\n\n" +
            "\tcolumn Amount\n\t\tdataType: double\n\t\tsourceColumn: Amount\n\n" +
            "\tcolumn 'Double Amount' = Sales[Amount] * 2\n\n" +
            "\tpartition Sales = m\n\t\tmode: import\n\t\tsource = #table({\"ProductId\", \"Amount\"}, {{1, 2.5}})\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relativePath, string content)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<JsonElement> Convert(object input)
        => JsonSerializer.SerializeToElement(await new ModelTmdlToBim().HandleAsync(JsonSerializer.SerializeToElement(input)));

    private async Task AssertFails(string code, string modelPath)
    {
        var result = await Convert(new { modelPath, outputPath = Path.Combine(_root, "out", "model.bim") });
        Assert.Equal(code, result.GetProperty("errorCode").GetString());
        Assert.False(Directory.Exists(Path.Combine(_root, "out")));
    }

    [Theory]
    [InlineData("Shop.pbip")]
    [InlineData("Shop.Report")]
    [InlineData("Shop.SemanticModel")]
    [InlineData("Shop.SemanticModel/definition")]
    public async Task EveryPathIntoTheProject_GivesTheWholeModel(string input)
    {
        var output = Path.Combine(_root, "out", "model.bim");

        var result = await Convert(new { modelPath = Path.Combine(_root, input), outputPath = output });

        Assert.True(result.GetProperty("success").GetBoolean(), result.ToString());
        // Read back with Microsoft's own reader: the file is a real model.bim, not only valid JSON.
        var database = Microsoft.AnalysisServices.Tabular.JsonSerializer.DeserializeDatabase(File.ReadAllText(output));
        Assert.Equal("Shop", database.Name);
        Assert.Equal(1567, database.CompatibilityLevel);
        var sales = database.Model.Tables["Sales"];
        Assert.Equal("SUM(Sales[Amount])", sales.Measures["Total"].Expression);
        Assert.Equal("Money in", sales.Measures["Total"].Description);
        Assert.Equal(DataType.Double, sales.Columns["Amount"].DataType);
        Assert.Contains("#table", ((MPartitionSource)database.Model.Tables["Product"].Partitions[0].Source).Expression);
        Assert.Equal("Product", Assert.Single(database.Model.Relationships).ToTable.Name);
    }

    [Fact]
    public async Task CalculatedColumn_WithoutADataType_IsReported()
    {
        var result = await Convert(new { modelPath = _root + "/Shop.pbip", outputPath = Path.Combine(_root, "model.bim") });

        Assert.StartsWith("1 calculated column(s)", Assert.Single(result.GetProperty("warnings").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task OutputInsideTheProject_IsRefused()
    {
        var target = Path.Combine(_root, "Shop.SemanticModel", "model.bim");

        var result = await Convert(new { modelPath = Path.Combine(_root, "Shop.pbip"), outputPath = target });

        Assert.Equal(OutputPathException.InsideProjectFolder, result.GetProperty("errorCode").GetString());
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task ModelAlreadySavedAsBim_SaysThereIsNothingToDo()
    {
        Write("Old.SemanticModel/model.bim", """{ "model": {} }""");
        await AssertFails(ModelSourceException.NotTmdl, Path.Combine(_root, "Old.SemanticModel"));
    }

    [Fact]
    public async Task ReportOnAModelInTheService_SaysThereAreNoModelFiles()
    {
        Write("Thin.Report/definition.pbir", """{ "version": "4.0", "datasetReference": { "byConnection": { "connectionString": "made-up" } } }""");
        await AssertFails(ModelSourceException.NotLocal, Path.Combine(_root, "Thin.Report"));
    }

    [Fact]
    public async Task BrokenTmdl_IsReported()
    {
        Write("Shop.SemanticModel/definition/tables/Sales.tmdl", "table Sales\n\tnonsense here\n");
        await AssertFails(ModelSourceException.InvalidTmdl, Path.Combine(_root, "Shop.pbip"));
    }

    [Fact]
    public async Task NoModelAtThePath_IsReported() => await AssertFails(ModelSourceException.NotFound, Path.Combine(_root, "nowhere"));
}
