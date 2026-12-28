using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.ThemeValidation;

namespace PbiMcpServer.Capabilities.Reporting.Theme;

/// <summary>
/// Validates a Power BI theme JSON against the official reportTheme schema.
/// </summary>
public sealed class ModelThemeValidate : IModelIndependentCapability
{
    private readonly ThemeValidator _themeValidator;
    private readonly FileLogger? _logger;

    public ModelThemeValidate(FileLogger? logger = null, ThemeValidator? themeValidator = null)
    {
        _logger = logger;
        _themeValidator = themeValidator ?? new ThemeValidator();
    }

    public string Name => "model.themeValidate";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            var themePath = ReadString(parameters, "themePath") ?? ReadString(parameters, "theme_path");
            ThemeValidationResult validation;

            if (!string.IsNullOrWhiteSpace(themePath))
            {
                if (!File.Exists(themePath))
                {
                    return new
                    {
                        success = false,
                        error = $"Theme file not found at path: {themePath}"
                    };
                }

                var json = await File.ReadAllTextAsync(themePath, cancellationToken).ConfigureAwait(false);
                validation = _themeValidator.ValidateJsonText(json);
            }
            else if (TryReadObject(parameters, "theme", out var themeElement))
            {
                validation = _themeValidator.ValidateElement(themeElement);
            }
            else if (TryReadString(parameters, "themeJson", out var themeJson))
            {
                validation = _themeValidator.ValidateJsonText(themeJson);
            }
            else
            {
                return new
                {
                    success = false,
                    error = "Provide one of: themePath, theme_path, theme (object), or themeJson (string)."
                };
            }

            var errors = validation.Errors.Select(e => new
            {
                path = e.Path,
                keyword = e.Keyword,
                message = e.Message,
                schemaPath = e.SchemaPath,
                hint = e.Hint
            }).ToList();

            if (_logger != null)
            {
                await _logger.LogInfoAsync(
                    $"theme_validate completed | valid={validation.Valid} | errors={errors.Count}",
                    cancellationToken).ConfigureAwait(false);
            }

            return new
            {
                success = true,
                valid = validation.Valid,
                errorCount = errors.Count,
                schemaVersion = ThemeSchemaLoader.SchemaVersion,
                errors
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"theme_validate failed: {ex.Message}", ex, cancellationToken).ConfigureAwait(false);

            return new
            {
                success = false,
                error = ex.Message
            };
        }
    }

    private static string? ReadString(JsonElement? parameters, string key)
    {
        if (!parameters.HasValue || parameters.Value.ValueKind != JsonValueKind.Object)
            return null;
        if (!parameters.Value.TryGetProperty(key, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;
        return prop.GetString();
    }

    private static bool TryReadString(JsonElement? parameters, string key, out string value)
    {
        value = string.Empty;
        var text = ReadString(parameters, key);
        if (string.IsNullOrWhiteSpace(text))
            return false;

        value = text;
        return true;
    }

    private static bool TryReadObject(JsonElement? parameters, string key, out JsonElement value)
    {
        value = default;
        if (!parameters.HasValue || parameters.Value.ValueKind != JsonValueKind.Object)
            return false;
        if (!parameters.Value.TryGetProperty(key, out var prop))
            return false;
        if (prop.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
            return false;

        value = prop.Clone();
        return true;
    }
}
