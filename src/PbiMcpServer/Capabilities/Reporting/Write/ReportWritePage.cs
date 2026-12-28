using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Reporting.Pbir;
using PbiMcpServer.Services.Reporting.Write;

namespace PbiMcpServer.Capabilities.Reporting.Write;

/// <summary>
/// Writes/upserts one report page (with one or more visuals) into report.json.
///
/// Gated behind REPORTING_CRUD_ENABLED (see ReportingFeatureFlags) -- a scoped, explicit exception to
/// the Runtime-Only Architecture Refactor, not a silent contradiction of it. See MCP_CAPABILITIES.md.
///
/// Supports only the classic monolithic report.json (no PBIR-enhanced). Supported visual types:
/// card, slicer, clusteredColumnChart, lineChart, barChart, clusteredBarChart, scatterChart, tableEx,
/// multiRowCard, textbox. Per-visual raw 'objects' formatting passthrough and page-level
/// background/wallpaper/size are also supported. Passing this tool's internal validation does not prove
/// Power BI Desktop will render the visuals correctly -- see warnings in the response and the design
/// plan's manual verification gate.
/// </summary>
public sealed class ReportWritePage : IMcpCapability
{
    private readonly ReportPathResolver _reportPathResolver;
    private readonly FieldReferenceResolver _fieldResolver;
    private readonly ReportSnapshotService _snapshotService;
    private readonly DesktopReportLockDetector _lockDetector;
    private readonly ReportWriteValidator _validator;
    private readonly FileLogger? _logger;

    public ReportWritePage(
        ReportPathResolver reportPathResolver,
        FieldReferenceResolver fieldResolver,
        ReportSnapshotService snapshotService,
        DesktopReportLockDetector lockDetector,
        ReportWriteValidator validator,
        FileLogger? logger = null)
    {
        _reportPathResolver = reportPathResolver;
        _fieldResolver = fieldResolver;
        _snapshotService = snapshotService;
        _lockDetector = lockDetector;
        _validator = validator;
        _logger = logger;
    }

    public string Name => "report.writePage";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (!Infrastructure.Configuration.ReportingFeatureFlags.FromEnvironment().ReportingCrudEnabled)
        {
            return Error("FeatureDisabled", "report_write_page is disabled.", "Set REPORTING_CRUD_ENABLED=true to enable this tool.");
        }

        if (parameters == null || parameters.Value.ValueKind != JsonValueKind.Object)
        {
            return Error("InvalidArgument", "Request body is required.", "Provide pageName and visuals[] in report_write_page.");
        }

        var root = parameters.Value;
        var pageName = ReadString(root, "pageName");
        if (string.IsNullOrWhiteSpace(pageName))
        {
            return Error("InvalidArgument", "pageName is required.", "Set parameter 'pageName'.");
        }

        var mode = (ReadString(root, "mode") ?? "upsert").ToLowerInvariant();
        if (mode is not ("upsert" or "replace_page"))
        {
            return Error("InvalidArgument", $"Unsupported mode '{mode}'.", "Use mode: upsert or replace_page.");
        }

        var force = ReadBool(root, "force", false);
        var explicitPath = ReadString(root, "reportPath") ?? ReadString(root, "report_json_path");

        var visualInputs = ParseVisuals(root, out var visualParseError);
        if (visualParseError != null)
        {
            return Error("InvalidArgument", visualParseError, $"Supported visual types: {string.Join(", ", ReportVisualJsonBuilder.SupportedTypes)}.");
        }

        var resolution = await _reportPathResolver.ResolveAsync(explicitPath, cancellationToken);
        if (!resolution.Success)
        {
            return new { success = false, missingContext = true, message = resolution.AskUserPrompt };
        }

        var reportJsonPath = resolution.ResolvedPath!;

        // Desktop converts a report to PBIR on save and removes report.json. Writing a new report.json next
        // to the definition folder would not change what Desktop shows.
        if (PbirReportLocator.Locate(reportJsonPath) is { Format: ReportFormat.Pbir or ReportFormat.PbirIncomplete or ReportFormat.Ambiguous } pbir)
        {
            return Error(
                "PbirNotSupported",
                $"This report has a definition folder (PBIR format), and report_write_page can only write report.json: {pbir.Root}",
                "Nothing was changed. The read tools (report_decode, report_json, analyze_report_pages) work with PBIR reports; change the pages in Power BI Desktop.");
        }

        // Snapshot and rollback copy and replace the whole containing folder, so the path must be
        // report.json directly inside a <Name>.Report folder and nothing else.
        if (!ReportSnapshotService.TryGetReportFolder(reportJsonPath, out var reportFolderPath))
        {
            return Error(
                "NotAReportFolder",
                $"'{reportJsonPath}' is not report.json inside a Power BI project report folder (<Name>.Report).",
                ReportSnapshotService.ReportFolderGuidance);
        }

        if (!File.Exists(reportJsonPath))
        {
            return Error("ReportJsonNotFound", $"report.json not found at path: {reportJsonPath}", "Provide a valid reportPath.");
        }

        // The exclusive-file-lock probe below is advisory only, not a gate: live testing against a real,
        // open Power BI Desktop PBIP session showed Desktop does not reliably hold report.json with an
        // exclusive OS handle, so a "not locked" result here is not proof the report is safe to edit (see
        // MCP_LIVE_MODEL_AUDIT.md, finding C3). Rather than block on a check that can't be trusted either
        // way, this tool always proceeds and instead requires the caller to read and act on the warning
        // below -- close Desktop WITHOUT saving after this call, or Desktop's next save will overwrite it.
        var warnings = new List<string>
        {
            "IMPORTANT -- do this before/after using this tool: if Power BI Desktop has this report open, " +
            "SAVE ANY PENDING WORK IN DESKTOP FIRST (new/edited measures, columns, layout, etc.) if you " +
            "haven't already. After this tool finishes, close Power BI Desktop WITHOUT saving, then reopen " +
            "the report to see the change. If Desktop saves first (by you, or on close), it will overwrite " +
            "this write with its own in-memory copy -- and any of your unsaved Desktop edits are lost the " +
            "moment you close without saving, whether or not you ran this tool."
        };

        var locked = _lockDetector.IsReportJsonLocked(reportJsonPath);
        if (locked)
        {
            warnings.Add(force
                ? "A file-level lock was also detected on report.json; proceeding anyway (force:true)."
                : "A file-level lock was also detected on report.json; proceeding anyway -- this check is advisory only, see the warning above.");
        }
        if (_lockDetector.AnyLiveDesktopSessionDetected())
        {
            warnings.Add("A live Power BI Desktop AS session was detected for this workspace.");
        }

        // Resolve every field reference against the live model BEFORE any file I/O.
        var fieldErrors = new List<string>();
        var resolvedVisuals = new List<VisualSpec>();
        for (var i = 0; i < visualInputs.Count; i++)
        {
            var input = visualInputs[i];
            var resolvedFields = new List<FieldRef>();
            foreach (var fieldInput in input.Fields)
            {
                var resolution2 = _fieldResolver.Resolve(fieldInput.Table, fieldInput.Name, fieldInput.Kind);
                if (!resolution2.Success)
                {
                    fieldErrors.Add(resolution2.Error!);
                    continue;
                }
                resolvedFields.Add(resolution2.Resolved!);
            }

            if (resolvedFields.Count != input.Fields.Count)
            {
                continue; // errors already recorded above
            }

            var deterministicId = DeterministicVisualIdGenerator.Generate(pageName!, i, resolvedFields);
            resolvedVisuals.Add(new VisualSpec
            {
                Type = input.Type,
                X = input.X,
                Y = input.Y,
                Width = input.Width,
                Height = input.Height,
                Fields = resolvedFields,
                DeterministicId = deterministicId,
                Objects = input.Objects,
                Text = input.Text,
                TextFontSize = input.TextFontSize,
                TextColor = input.TextColor
            });
        }

        if (fieldErrors.Count > 0)
        {
            return new
            {
                success = false,
                error = ErrorEnvelope("FieldNotFound", "One or more fields could not be resolved against the live model.", "Fix fieldErrors and retry."),
                fieldErrors
            };
        }

        // Finish validating arguments before the snapshot, so a rejected call leaves nothing behind.
        var pageFillError = (string?)null;
        var background = ParsePageFill(root, "pageBackground", ref pageFillError);
        var wallpaper = ParsePageFill(root, "pageWallpaper", ref pageFillError);
        if (pageFillError != null)
        {
            return Error("InvalidArgument", pageFillError, "pageBackground/pageWallpaper must be objects like { color: \"#0E1216\", transparency: 0 }.");
        }

        // Snapshot the whole *.Report folder before any write.
        string backupPath;
        try
        {
            backupPath = _snapshotService.CreateSnapshot(reportFolderPath);
        }
        catch (Exception ex)
        {
            return Error("SnapshotFailed", $"Failed to snapshot report folder before writing: {ex.Message}", "Check disk space and permissions, then retry.");
        }

        var spec = new PageWriteSpec
        {
            PageName = pageName!,
            Mode = mode,
            Visuals = resolvedVisuals,
            Background = background,
            Wallpaper = wallpaper,
            PageWidth = ReadNullableDouble(root, "pageWidth"),
            PageHeight = ReadNullableDouble(root, "pageHeight")
        };
        var editor = new ReportJsonDocumentEditor();
        var tempPath = reportJsonPath + ".tmp";

        try
        {
            var originalJson = await File.ReadAllTextAsync(reportJsonPath, cancellationToken);
            var docRoot = editor.ReadDocument(originalJson);
            var builtVisuals = resolvedVisuals.Select(ReportVisualJsonBuilder.Build).ToList();
            editor.UpsertPage(docRoot, spec, builtVisuals);
            var candidateJson = editor.Serialize(docRoot);

            await File.WriteAllTextAsync(tempPath, candidateJson, cancellationToken);

            var validation = _validator.Validate(candidateJson, pageName!, resolvedVisuals);
            if (!validation.Valid)
            {
                File.Delete(tempPath);
                return new
                {
                    success = false,
                    error = ErrorEnvelope(
                        "ValidationFailed",
                        "Candidate report.json failed validation before being written; original file untouched.",
                        "Review structuralErrors/entityUsageErrors and retry."),
                    backupPath,
                    structuralErrors = validation.StructuralErrors,
                    entityUsageErrors = validation.EntityUsageErrors
                };
            }

            File.Move(tempPath, reportJsonPath, overwrite: true);
        }
        catch (Exception ex)
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
            return Error("WriteFailed", $"Failed to write report.json: {ex.Message}", $"The original file was left untouched. A backup also exists at {backupPath} for manual recovery.");
        }

        warnings.Add("Passing internal validation does not guarantee Power BI Desktop renders this visual correctly -- prototypeQuery/objects shape is unverified against real Desktop output. Open the report in Desktop and manually confirm the visual displays data before relying on this page.");

        if (_logger != null)
        {
            await _logger.LogInfoAsync($"report_write_page wrote page '{pageName}' ({mode}) to {reportJsonPath}, backup at {backupPath}", cancellationToken);
        }

        return new
        {
            success = true,
            reportPath = reportJsonPath,
            backupPath,
            pageName,
            mode,
            visualsWritten = resolvedVisuals.Select(v => new
            {
                id = v.DeterministicId,
                type = v.Type,
                entitiesResolved = v.Fields.Select(f => f.QueryRef).ToList()
            }).ToList(),
            entitiesResolved = resolvedVisuals.SelectMany(v => v.Fields).Select(f => f.QueryRef).Distinct().ToList(),
            warnings
        };
    }

    internal sealed class VisualInput
    {
        public required string Type { get; init; }
        public required double X { get; init; }
        public required double Y { get; init; }
        public required double Width { get; init; }
        public required double Height { get; init; }
        public required IReadOnlyList<FieldInput> Fields { get; init; }
        public System.Text.Json.Nodes.JsonObject? Objects { get; init; }
        public string? Text { get; init; }
        public double? TextFontSize { get; init; }
        public string? TextColor { get; init; }
    }

    internal sealed class FieldInput
    {
        public required string Table { get; init; }
        public required string Name { get; init; }
        public string? Kind { get; init; }
    }

    internal static List<VisualInput> ParseVisuals(JsonElement root, out string? error)
    {
        error = null;
        var results = new List<VisualInput>();

        if (!root.TryGetProperty("visuals", out var visualsEl) || visualsEl.ValueKind != JsonValueKind.Array || visualsEl.GetArrayLength() == 0)
        {
            error = "visuals[] is required and must be a non-empty array.";
            return results;
        }

        foreach (var visualEl in visualsEl.EnumerateArray())
        {
            var type = ReadString(visualEl, "type");
            if (type == null || !ReportVisualJsonBuilder.SupportedTypes.Contains(type))
            {
                error = $"Visual has unsupported or missing 'type': '{type}'.";
                return results;
            }

            var isFieldless = ReportVisualJsonBuilder.FieldlessTypes.Contains(type);
            var hasFields = visualEl.TryGetProperty("fields", out var fieldsEl)
                && fieldsEl.ValueKind == JsonValueKind.Array
                && fieldsEl.GetArrayLength() > 0;

            if (!isFieldless && !hasFields)
            {
                error = $"Visual of type '{type}' requires a non-empty fields[] array.";
                return results;
            }

            var fields = new List<FieldInput>();
            if (hasFields)
            {
                foreach (var fieldEl in fieldsEl.EnumerateArray())
                {
                    string? table;
                    string? name;
                    string? kind = null;

                    if (fieldEl.ValueKind == JsonValueKind.String)
                    {
                        // Accept the "Table.Column" shorthand alongside { table, name }: it is the form
                        // callers reach for, and it used to crash inside TryGetProperty with an opaque
                        // System.Text.Json type error. Split on the first '.' so column names may contain
                        // dots; a table name containing one needs the object form.
                        var qualified = fieldEl.GetString() ?? string.Empty;
                        var separatorIndex = qualified.IndexOf('.');
                        if (separatorIndex <= 0 || separatorIndex >= qualified.Length - 1)
                        {
                            error = $"Field '{qualified}' must be \"Table.Column\" or an object {{ table, name, kind? }}.";
                            return results;
                        }
                        table = qualified[..separatorIndex];
                        name = qualified[(separatorIndex + 1)..];
                    }
                    else if (fieldEl.ValueKind == JsonValueKind.Object)
                    {
                        table = ReadString(fieldEl, "table");
                        name = ReadString(fieldEl, "name");
                        kind = ReadString(fieldEl, "kind");
                    }
                    else
                    {
                        error = $"Each field must be an object {{ table, name, kind? }} or a \"Table.Column\" string (got {fieldEl.ValueKind}).";
                        return results;
                    }

                    if (string.IsNullOrWhiteSpace(table) || string.IsNullOrWhiteSpace(name))
                    {
                        error = "Each field requires 'table' and 'name'.";
                        return results;
                    }
                    fields.Add(new FieldInput { Table = table, Name = name, Kind = kind });
                }
            }

            var text = ReadString(visualEl, "text");
            if (type == "textbox" && string.IsNullOrWhiteSpace(text))
            {
                error = "Visual of type 'textbox' requires non-empty 'text'.";
                return results;
            }

            System.Text.Json.Nodes.JsonObject? objects = null;
            if (visualEl.TryGetProperty("objects", out var objectsEl))
            {
                if (objectsEl.ValueKind != JsonValueKind.Object)
                {
                    error = $"Visual 'objects' must be a JSON object (got {objectsEl.ValueKind}).";
                    return results;
                }
                objects = System.Text.Json.Nodes.JsonNode.Parse(objectsEl.GetRawText())?.AsObject();
            }

            results.Add(new VisualInput
            {
                Type = type,
                X = ReadDouble(visualEl, "x"),
                Y = ReadDouble(visualEl, "y"),
                Width = ReadDouble(visualEl, "width"),
                Height = ReadDouble(visualEl, "height"),
                Fields = fields,
                Objects = objects,
                Text = text,
                TextFontSize = ReadNullableDouble(visualEl, "fontSize"),
                TextColor = ReadString(visualEl, "color")
            });
        }

        return results;
    }

    private static PageFillSpec? ParsePageFill(JsonElement root, string prop, ref string? error)
    {
        if (!root.TryGetProperty(prop, out var el))
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            error = $"'{prop}' must be a JSON object.";
            return null;
        }

        var color = ReadString(el, "color");
        if (string.IsNullOrWhiteSpace(color))
        {
            error = $"'{prop}.color' is required (hex string, e.g. \"#0E1216\").";
            return null;
        }

        return new PageFillSpec
        {
            Color = color,
            Transparency = ReadNullableDouble(el, "transparency") ?? 0
        };
    }

    private static object ErrorEnvelope(string code, string message, string nextStep)
        => new { code, message, nextStep };

    private static object Error(string code, string message, string nextStep)
        => new { success = false, error = ErrorEnvelope(code, message, nextStep) };

    /// <summary>
    /// JsonElement.TryGetProperty only returns false for a *missing* property on an object - on any
    /// non-object element it throws "The requested operation requires an element of type 'Object', but
    /// the target element has type 'String'". That surfaced verbatim from report_write_page whenever a
    /// caller passed a scalar where an object was expected, hiding this tool's own validation errors
    /// behind a System.Text.Json internal. Guard the kind so the real message reaches the caller.
    /// </summary>
    private static bool TryGetObjectProperty(JsonElement obj, string prop, out JsonElement value)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }
        return obj.TryGetProperty(prop, out value);
    }

    private static string? ReadString(JsonElement obj, string prop)
    {
        if (TryGetObjectProperty(obj, prop, out var value) && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }
        return null;
    }

    private static bool ReadBool(JsonElement obj, string prop, bool defaultValue)
    {
        if (TryGetObjectProperty(obj, prop, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }
        return defaultValue;
    }

    private static double ReadDouble(JsonElement obj, string prop)
    {
        return TryGetObjectProperty(obj, prop, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : 0;
    }

    private static double? ReadNullableDouble(JsonElement obj, string prop)
    {
        return TryGetObjectProperty(obj, prop, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : null;
    }
}
