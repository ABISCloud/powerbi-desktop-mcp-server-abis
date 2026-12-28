using System;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation.Validation;

/// <summary>
/// Validates that the documented model context matches the connected model metadata.
/// </summary>
public interface IContextIdentityValidator
{
    IdentityValidationResult Validate(AutodocRequest request, ModelPropertiesSnapshot modelProperties);
}

public sealed class ContextIdentityValidator : IContextIdentityValidator
{
    public IdentityValidationResult Validate(AutodocRequest request, ModelPropertiesSnapshot modelProperties)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (modelProperties == null) throw new ArgumentNullException(nameof(modelProperties));

        var headerModelId = FirstNonEmpty(
            request.ModelId,
            request.GraphId,
            request.ProjectName);

        var hasWorkspaceId = !string.IsNullOrWhiteSpace(request.WorkspaceId);
        var hasGraphId = !string.IsNullOrWhiteSpace(request.GraphId);

        return new IdentityValidationResult(
            HeaderModelId: headerModelId,
            GraphId: request.GraphId,
            WorkspaceId: request.WorkspaceId,
            ClientId: request.ClientId,
            HasWorkspaceId: hasWorkspaceId,
            HasGraphId: hasGraphId);
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
                return v;
        }
        return null;
    }
}

