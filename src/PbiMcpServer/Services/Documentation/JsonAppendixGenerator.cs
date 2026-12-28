using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Builds and persists the technical appendix (JSON) that contains full DAX, M, and RLS code.
/// </summary>
public sealed class JsonAppendixGenerator
{
    private readonly ILogger<JsonAppendixGenerator>? _logger;
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public JsonAppendixGenerator(ILogger<JsonAppendixGenerator>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Build the appendix object from analysis artifacts.
    /// </summary>
    public TechnicalAppendix Build(
        AutodocRequest request,
        DateTime generatedAtUtc,
        ModelPropertiesSnapshot? modelProperties,
        IReadOnlyList<MeasureInfo>? measures,
        IReadOnlyList<CalculatedColumnInfo>? calculatedColumns,
        IReadOnlyList<CalcTableExpressionInfo>? calcTableExpressions,
        IReadOnlyList<TableMCode>? powerQueryTables,
        IReadOnlyList<RlsRoleInfo>? rlsRoles,
        string? dbml = null)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));

        var appendix = new TechnicalAppendix
        {
            GeneratedAt = generatedAtUtc,
            Model = new TechnicalAppendixModelInfo
            {
                DatabaseId = modelProperties?.DatabaseId ?? request.ModelId ?? request.GraphId ?? request.ProjectName,
                ModelName = request.ProjectName,
                CompatibilityLevel = modelProperties?.CompatibilityLevel,
                DefaultCulture = modelProperties?.DefaultCulture
            }
        };

        if (measures != null)
        {
            appendix.Measures = measures
                .Select(m => new TechnicalMeasure
                {
                    Name = m.Name,
                    Table = m.Table,
                    Expression = m.Expression,
                    DisplayFolder = m.DisplayFolder,
                    FormatString = m.FormatString,
                    IsHidden = m.IsHidden
                })
                .ToList();
        }

        if (calculatedColumns != null)
        {
            appendix.CalculatedColumns = calculatedColumns
                .Select(c => new TechnicalCalculatedColumn
                {
                    Name = c.Name,
                    Table = c.Table,
                    DataType = c.DataType,
                    Expression = c.Expression,
                    IsHidden = c.IsHidden,
                    FormatString = c.FormatString
                })
                .ToList();
        }

        if (calcTableExpressions != null)
        {
            appendix.CalculatedTables = calcTableExpressions
                .Select(ct => new TechnicalCalculatedTable
                {
                    Name = ct.Table,
                    Expression = ct.Expression
                })
                .ToList();
        }

        if (powerQueryTables != null)
        {
            appendix.PowerQuery = powerQueryTables
                .Select(pq => new TechnicalPowerQuery
                {
                    Table = pq.TableName,
                    Expression = pq.MCode,
                    StorageMode = pq.StorageMode
                })
                .ToList();
        }

        if (rlsRoles != null)
        {
            appendix.RlsRoles = rlsRoles
                .Select(role => new TechnicalRlsRole
                {
                    Name = role.Name,
                    IsActive = role.IsActive,
                    Filters = role.TableFilters
                        .Select(f => new TechnicalRlsFilter
                        {
                            Table = f.Table,
                            Expression = f.Expression
                        })
                        .ToList()
                })
                .ToList();
        }

        // DBML is saved as a separate file - not included in JSON appendix
        // (DBML is persisted separately in ABIS workspace as PowerBiDbml.txt)

        return appendix;
    }

    /// <summary>
    /// Persist the appendix to disk.
    /// </summary>
    public async Task WriteAsync(TechnicalAppendix appendix, string outputPath, CancellationToken cancellationToken)
    {
        if (appendix == null) throw new ArgumentNullException(nameof(appendix));
        if (string.IsNullOrWhiteSpace(outputPath))
            throw new ArgumentException("Output path is required for JSON appendix.", nameof(outputPath));

        var directory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException($"Cannot derive directory from output path '{outputPath}'.");
        }

        Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(appendix, SerializerOptions);
        await File.WriteAllTextAsync(outputPath, json, cancellationToken);
        _logger?.LogInformation("Technical appendix JSON written: {Path} ({Length:N0} chars)", outputPath, json.Length);
    }
}

