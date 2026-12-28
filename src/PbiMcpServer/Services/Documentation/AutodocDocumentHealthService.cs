using System;
using System.Collections.Generic;
using System.IO;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Performs availability checks for autodoc-related documents per workspace.
/// Ensures capabilities fail fast when required artifacts are missing.
/// </summary>
public class AutodocDocumentHealthService
{
    private readonly AutodocOutputDirectoryService _outputDirectoryService;
    private readonly AutodocFaqPersistence _faqPersistence;

    public AutodocDocumentHealthService(
        AutodocOutputDirectoryService outputDirectoryService,
        AutodocFaqPersistence faqPersistence)
    {
        _outputDirectoryService = outputDirectoryService ?? throw new ArgumentNullException(nameof(outputDirectoryService));
        _faqPersistence = faqPersistence ?? throw new ArgumentNullException(nameof(faqPersistence));
    }

    /// <summary>
    /// Returns availability information for a workspace without enforcing prerequisites.
    /// </summary>
    public DocumentAvailability GetAvailability(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            throw new InvalidOperationException("Workspace ID is required to check document availability.");
        }

        var outputDir = _outputDirectoryService.GetOutputDirectory(workspaceId, graphId);

        var autodocPath = Path.Combine(outputDir, AutodocOutputDirectoryService.FileNames.MainMarkdown);
        var contextPath = Path.Combine(outputDir, AutodocOutputDirectoryService.FileNames.ContextJson);
        var faqMarkdownPath = Path.Combine(outputDir, AutodocOutputDirectoryService.FileNames.FaqMarkdown);
        var execEnrichedPath = Path.Combine(outputDir, AutodocOutputDirectoryService.FileNames.ExecutiveEnrichedMarkdown);

        var availability = new DocumentAvailability
        {
            AutodocExists = File.Exists(autodocPath),
            ContextJsonExists = File.Exists(contextPath),
            FaqMarkdownExists = File.Exists(faqMarkdownPath),
            ExecutiveEnrichedExists = File.Exists(execEnrichedPath),
            AutodocGeneratedAt = File.Exists(autodocPath) ? File.GetLastWriteTimeUtc(autodocPath) : null,
            FaqGeneratedAt = File.Exists(faqMarkdownPath) ? File.GetLastWriteTimeUtc(faqMarkdownPath) : null,
            MissingPrerequisites = new List<string>()
        };

        // FAQ data is available if context JSON exists and can be read
        availability.FaqDataAvailable = availability.ContextJsonExists && _faqPersistence.Exists(workspaceId, graphId);

        if (!availability.AutodocExists)
        {
            availability.MissingPrerequisites.Add("AbisAutodoc.md");
        }

        if (!availability.ContextJsonExists)
        {
            availability.MissingPrerequisites.Add(AutodocOutputDirectoryService.FileNames.ContextJson);
        }

        if (!availability.FaqMarkdownExists)
        {
            availability.MissingPrerequisites.Add(AutodocOutputDirectoryService.FileNames.FaqMarkdown);
        }

        return availability;
    }

    /// <summary>
    /// Validate prerequisites for generating FAQ.
    /// Allows proceeding if either context JSON exists or a cached context was provided.
    /// </summary>
    public DocumentPrerequisiteResult ValidateForFaq(string workspaceId, bool hasCachedContext, string? graphId = null)
    {
        var availability = GetAvailability(workspaceId, graphId);

        var missing = new List<string>();
        if (!availability.AutodocExists)
        {
            missing.Add("AbisAutodoc.md");
        }

        if (!availability.ContextJsonExists && !hasCachedContext)
        {
            missing.Add(AutodocOutputDirectoryService.FileNames.ContextJson);
        }

        var canProceed = missing.Count == 0;
        var message = canProceed
            ? null
            : "Prerequisites not met for generating FAQ. Run 'auto_document_project' first to produce the base documentation and context.";

        return new DocumentPrerequisiteResult
        {
            CanProceed = canProceed,
            Missing = missing,
            Message = message,
            Availability = availability
        };
    }

    /// <summary>
    /// Validate prerequisites for executive summary enrichment.
    /// Requires autodoc, context JSON, and FAQ markdown.
    /// </summary>
    public DocumentPrerequisiteResult ValidateForExecutive(string workspaceId, string? graphId = null)
    {
        var availability = GetAvailability(workspaceId, graphId);

        var missing = new List<string>();
        if (!availability.AutodocExists)
        {
            missing.Add("AbisAutodoc.md");
        }

        if (!availability.ContextJsonExists)
        {
            missing.Add(AutodocOutputDirectoryService.FileNames.ContextJson);
        }

        if (!availability.FaqMarkdownExists)
        {
            missing.Add(AutodocOutputDirectoryService.FileNames.FaqMarkdown);
        }

        var canProceed = missing.Count == 0;
        var message = canProceed
            ? null
            : "Prerequisites not met for executive enrichment. Run 'auto_document_project' then 'generate_autodoc_faq' first.";

        return new DocumentPrerequisiteResult
        {
            CanProceed = canProceed,
            Missing = missing,
            Message = message,
            Availability = availability
        };
    }
}

public class DocumentAvailability
{
    public bool AutodocExists { get; set; }
    public bool ContextJsonExists { get; set; }
    public bool FaqMarkdownExists { get; set; }
    public bool FaqDataAvailable { get; set; }
    public bool ExecutiveEnrichedExists { get; set; }
    public DateTime? AutodocGeneratedAt { get; set; }
    public DateTime? FaqGeneratedAt { get; set; }
    public List<string> MissingPrerequisites { get; set; } = new();
}

public class DocumentPrerequisiteResult
{
    public bool CanProceed { get; set; }
    public List<string> Missing { get; set; } = new();
    public string? Message { get; set; }
    public DocumentAvailability? Availability { get; set; }
}

