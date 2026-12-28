using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Culture;

public class ModelCultureList : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.cultureList";

    public ModelCultureList(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var cultures = model.Cultures.Cast<Microsoft.AnalysisServices.Tabular.Culture>()
            .Select(c => new { name = c.Name }).ToList();
        return Task.FromResult<object?>(new { success = true, count = cultures.Count, cultures });
    }
}

public class ModelCultureCreate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.cultureCreate";

    public ModelCultureCreate(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("name", out var nameElement))
            throw new ArgumentException("name is required");
        var name = nameElement.GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (model.Cultures.Contains(name))
            throw new InvalidOperationException($"Culture '{name}' already exists");

        model.Cultures.Add(new Microsoft.AnalysisServices.Tabular.Culture { Name = name });
        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, name };
    }
}

public class ModelCultureDelete : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.cultureDelete";

    public ModelCultureDelete(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("name", out var nameElement))
            throw new ArgumentException("name is required");
        var name = nameElement.GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Cultures.Contains(name))
            throw new InvalidOperationException($"Culture '{name}' not found");
        model.Cultures.Remove(name);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, name };
    }
}

public class ModelTranslationSet : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.translationSet";

    public ModelTranslationSet(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("culture and translations are required");

        var cultureName = parameters.Value.GetProperty("culture").GetString();
        if (string.IsNullOrWhiteSpace(cultureName))
            throw new ArgumentException("culture is required");
        if (!parameters.Value.TryGetProperty("translations", out var translationsElement) || translationsElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("translations array is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Cultures.Contains(cultureName))
            throw new InvalidOperationException($"Culture '{cultureName}' not found");
        var culture = model.Cultures[cultureName];

        var applied = 0;
        var skipped = new List<object>();
        var index = -1;
        foreach (var translation in translationsElement.EnumerateArray())
        {
            index++;
            var objectType = translation.TryGetProperty("objectType", out var objectTypeElement) ? objectTypeElement.GetString() : null;
            var property = translation.TryGetProperty("property", out var propertyElement) ? propertyElement.GetString() : null;
            var value = translation.TryGetProperty("value", out var valueElement) ? valueElement.GetString() : null;
            // Accept both the short field names used here (table/column/measure) and the tableName/
            // columnName/measureName convention used by write_model_descriptions -- a caller reasonably
            // guessing the latter previously got a silent no-op (applied stayed 0 with zero explanation).
            var tableName = ReadFirstString(translation, "table", "tableName");
            var columnName = ReadFirstString(translation, "column", "columnName");
            var measureName = ReadFirstString(translation, "measure", "measureName");

            if (string.IsNullOrWhiteSpace(objectType))
            {
                skipped.Add(new { index, reason = "missing 'objectType' (Table | Column | Measure)" });
                continue;
            }
            if (string.IsNullOrWhiteSpace(property))
            {
                skipped.Add(new { index, reason = "missing 'property' (e.g. Caption, Description, DisplayFolder)" });
                continue;
            }
            if (value == null)
            {
                skipped.Add(new { index, objectType, reason = "missing 'value'" });
                continue;
            }

            if (!Enum.TryParse<TranslatedProperty>(property, ignoreCase: true, out var parsedProperty))
            {
                skipped.Add(new { index, objectType, reason = $"'{property}' is not a valid TranslatedProperty (e.g. Caption, Description, DisplayFolder)" });
                continue;
            }

            var translationObject = new ObjectTranslation { Property = parsedProperty, Value = value };

            if (objectType.Equals("Table", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(tableName))
                    skipped.Add(new { index, objectType, reason = "missing 'table' (or 'tableName')" });
                else if (!model.Tables.Contains(tableName))
                    skipped.Add(new { index, objectType, tableName, reason = $"table '{tableName}' not found" });
                else
                {
                    translationObject.Object = model.Tables[tableName];
                    culture.ObjectTranslations.Add(translationObject);
                    applied++;
                }
            }
            else if (objectType.Equals("Column", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(columnName))
                    skipped.Add(new { index, objectType, reason = "missing 'table'/'column' (or 'tableName'/'columnName')" });
                else if (!model.Tables.Contains(tableName) || !model.Tables[tableName].Columns.Contains(columnName))
                    skipped.Add(new { index, objectType, tableName, columnName, reason = $"column '{tableName}.{columnName}' not found" });
                else
                {
                    translationObject.Object = model.Tables[tableName].Columns[columnName];
                    culture.ObjectTranslations.Add(translationObject);
                    applied++;
                }
            }
            else if (objectType.Equals("Measure", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(measureName))
                    skipped.Add(new { index, objectType, reason = "missing 'table'/'measure' (or 'tableName'/'measureName')" });
                else if (!model.Tables.Contains(tableName) || !model.Tables[tableName].Measures.Contains(measureName))
                    skipped.Add(new { index, objectType, tableName, measureName, reason = $"measure '{tableName}.{measureName}' not found" });
                else
                {
                    translationObject.Object = model.Tables[tableName].Measures[measureName];
                    culture.ObjectTranslations.Add(translationObject);
                    applied++;
                }
            }
            else
            {
                skipped.Add(new { index, objectType, reason = $"unknown objectType '{objectType}' (expected Table, Column, or Measure)" });
            }
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, culture = cultureName, applied, skipped = skipped.Count > 0 ? skipped : null };
    }

    private static string? ReadFirstString(JsonElement obj, params string[] propertyNames)
    {
        foreach (var name in propertyNames)
        {
            if (obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
        }
        return null;
    }
}

public class ModelTranslationGet : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.translationGet";

    public ModelTranslationGet(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("culture is required");
        var cultureName = parameters.Value.GetProperty("culture").GetString();
        if (string.IsNullOrWhiteSpace(cultureName))
            throw new ArgumentException("culture is required");

        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        if (!model.Cultures.Contains(cultureName))
            throw new InvalidOperationException($"Culture '{cultureName}' not found");
        var culture = model.Cultures[cultureName];

        var objectType = parameters.Value.TryGetProperty("objectType", out var objectTypeElement) ? objectTypeElement.GetString() : null;
        var property = parameters.Value.TryGetProperty("property", out var propertyElement) ? propertyElement.GetString() : null;

        var entries = culture.ObjectTranslations.Cast<ObjectTranslation>()
            .Where(t => string.IsNullOrWhiteSpace(objectType) || string.Equals(t.Object?.GetType().Name, objectType, StringComparison.OrdinalIgnoreCase))
            .Where(t => string.IsNullOrWhiteSpace(property) || string.Equals(t.Property.ToString(), property, StringComparison.OrdinalIgnoreCase))
            .Select(t => new
            {
                @object = t.Object?.ToString(),
                property = t.Property.ToString(),
                value = t.Value
            })
            .ToList();

        return Task.FromResult<object?>(new { success = true, culture = cultureName, count = entries.Count, translations = entries });
    }
}

public class ModelTranslationList : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.translationList";

    public ModelTranslationList(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var targetCulture = parameters?.TryGetProperty("culture", out var cultureElement) == true ? cultureElement.GetString() : null;
        var cultures = model.Cultures.Cast<Microsoft.AnalysisServices.Tabular.Culture>()
            .Where(c => string.IsNullOrWhiteSpace(targetCulture) || string.Equals(c.Name, targetCulture, StringComparison.OrdinalIgnoreCase))
            .Select(c => new
            {
                culture = c.Name,
                translations = c.ObjectTranslations.Cast<ObjectTranslation>().Select(t => new
                {
                    @object = t.Object?.ToString(),
                    property = t.Property.ToString(),
                    value = t.Value
                }).ToList()
            }).ToList();

        return Task.FromResult<object?>(new { success = true, cultures });
    }
}
