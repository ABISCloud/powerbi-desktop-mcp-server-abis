using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AnalysisServices.Tabular;
using Microsoft.AnalysisServices.Tabular.Tmdl;
using PbiMcpServer.Services.Reporting.Pbir;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiMcpServer.Services.Export;

/// <summary>A semantic model that cannot be converted, with a stable code a caller can act on.</summary>
public sealed class ModelSourceException : Exception
{
    public const string NotFound = "MODEL_NOT_FOUND";
    public const string NotTmdl = "MODEL_NOT_TMDL";
    public const string NotLocal = "MODEL_NOT_LOCAL";
    public const string InvalidTmdl = "MODEL_INVALID_TMDL";

    public ModelSourceException(string code, string message, Exception? inner = null) : base(message, inner) => Code = code;

    public string Code { get; }
}

/// <param name="Folder">The folder with the .tmdl files.</param>
/// <param name="ProjectFolder">The &lt;Name&gt;.SemanticModel folder, or Folder itself for a plain TMDL export.</param>
public sealed record TmdlSource(string Folder, string ProjectFolder);

/// <summary>
/// Produces model.bim, the single-file model definition, with Microsoft's own serializer: the same content
/// Tabular Editor saves. Power BI Desktop now saves models as TMDL, one text file per table, and programs
/// such as ABIS Desktop need model.bim.
/// </summary>
public static class ModelBimFile
{
    public const string FileName = "model.bim";

    /// <summary>Finds the TMDL folder for a .pbip, a &lt;Name&gt;.SemanticModel or &lt;Name&gt;.Report folder, or a folder of .tmdl files.</summary>
    /// <exception cref="ModelSourceException">There is no TMDL model at the path.</exception>
    public static TmdlSource LocateTmdl(string input)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input.Trim()));
        if (IsTmdlFolder(path))
        {
            var parent = Path.GetDirectoryName(path);
            var isDefinition = string.Equals(Path.GetFileName(path), "definition", StringComparison.OrdinalIgnoreCase);
            return new TmdlSource(path, isDefinition && parent != null ? parent : path);
        }

        // A folder that is not a model itself: follow its report's link to the model.
        var modelFolder = IsModelFolder(path) ? path : ModelFolderOfReport(path);
        var definition = Path.Combine(modelFolder, "definition");
        if (IsTmdlFolder(definition)) return new TmdlSource(definition, modelFolder);

        var bim = Path.Combine(modelFolder, FileName);
        throw File.Exists(bim)
            ? new ModelSourceException(ModelSourceException.NotTmdl, $"This model is already saved as {FileName}, so there is nothing to convert: {bim}")
            : new ModelSourceException(ModelSourceException.NotFound, $"No TMDL model found in: {modelFolder}");
    }

    /// <summary>Reads a TMDL folder without a connection to Power BI Desktop.</summary>
    /// <exception cref="ModelSourceException">The TMDL is not valid.</exception>
    public static Database ReadTmdl(TmdlSource source)
    {
        try
        {
            var database = TmdlSerializer.DeserializeDatabaseFromFolder(source.Folder);
            // Project files have no database name; without this, model.bim would say "name": null.
            if (string.IsNullOrEmpty(database.Name)) database.Name = Path.GetFileNameWithoutExtension(source.ProjectFolder);
            return database;
        }
        catch (Exception ex) when (ex is TmdlFormatException or TmdlSerializationException)
        {
            throw new ModelSourceException(ModelSourceException.InvalidTmdl, $"The TMDL files could not be read: {ex.Message}", ex);
        }
    }

    public static string Serialize(Database database) => TomJson.SerializeDatabase(database, new SerializeOptions
    {
        // As in a model.bim saved by Power BI Desktop: no engine-internal objects and no timestamps. Inferred
        // properties stay in, because the data type of a calculated column is one of them.
        IgnoreInferredObjects = true,
        IgnoreTimestamps = true,
        SplitMultilineStrings = true
    });

    /// <summary>True for a file this tool may replace: an earlier model.bim.</summary>
    public static bool IsModelBim(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) is JsonObject bim && bim["model"] is JsonObject;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static object Counts(Model model) => new
    {
        tables = model.Tables.Count,
        columns = model.Tables.Sum(table => table.Columns.Count(column => column.Type != ColumnType.RowNumber)),
        measures = model.Tables.Sum(table => table.Measures.Count),
        relationships = model.Relationships.Count
    };

    /// <summary>
    /// TMDL does not store the data type of a calculated column; Power BI works it out when it opens the
    /// model. Those columns have no dataType in the result, and the caller is told so.
    /// </summary>
    public static IReadOnlyList<string> Warnings(Model model)
    {
        var count = model.Tables.Sum(table => table.Columns.Count(column => column.Type != ColumnType.RowNumber && column.DataType == DataType.Unknown));
        return count == 0
            ? Array.Empty<string>()
            : new[] { $"{count} calculated column(s) have no data type, because TMDL files do not store it. If you need the types, open the model in Power BI Desktop and use export_model_bim." };
    }

    private static bool IsTmdlFolder(string path) => Directory.Exists(path) && File.Exists(Path.Combine(path, "model.tmdl"));

    private static bool IsModelFolder(string path)
        => File.Exists(Path.Combine(path, "definition.pbism")) || File.Exists(Path.Combine(path, FileName)) || IsTmdlFolder(Path.Combine(path, "definition"));

    private static string ModelFolderOfReport(string path)
    {
        var link = PbirReportLocator.Locate(path).Root is { } report ? Path.Combine(report, "definition.pbir") : null;
        if (link == null || !File.Exists(link))
        {
            throw new ModelSourceException(
                ModelSourceException.NotFound,
                $"No semantic model found at path: {path}. Pass the .pbip file, the <Name>.SemanticModel folder or a folder with .tmdl files.");
        }

        JsonNode? reference;
        try
        {
            reference = JsonNode.Parse(File.ReadAllText(link))?["datasetReference"];
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new ModelSourceException(ModelSourceException.NotFound, $"Could not read the link to the model in {link}: {ex.Message}", ex);
        }

        return (string?)reference?["byPath"]?["path"] is { Length: > 0 } relative
            ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(link)!, relative))
            : throw new ModelSourceException(
                ModelSourceException.NotLocal,
                $"This report uses a model that is not stored in the project (for example a model in the Power BI service), so there are no model files to convert: {link}");
    }
}
