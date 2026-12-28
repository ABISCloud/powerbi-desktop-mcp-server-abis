using System;
using System.IO;
using PbiMcpServer.Services.Abis;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Shared service for determining autodoc output directory.
/// Used by autodoc capabilities to ensure consistent file locations.
/// Output path: %APPDATA%\app_abis_desktop\metafiles\{workspaceId}\
/// Note: Files are now saved at workspace level by default (not in graphId subfolder).
/// </summary>
public class AutodocOutputDirectoryService
{
    /// <summary>
    /// Gets the workspace-level output directory (recommended for all new code).
    /// Files saved here are accessible at the workspace root, not buried in graph subfolders.
    /// </summary>
    /// <param name="workspaceId">The ABIS workspace ID (required)</param>
    /// <returns>Full path to workspace directory: %APPDATA%\app_abis_desktop\metafiles\{workspaceId}\</returns>
    /// <exception cref="InvalidOperationException">Thrown when workspaceId is null or empty</exception>
    public virtual string GetWorkspaceDirectory(string? workspaceId)
    {
        if (string.IsNullOrEmpty(workspaceId))
        {
            throw new InvalidOperationException(
                "Workspace ID is required but was not provided. " +
                "Ensure ABIS Desktop MCP is connected and workspace context is available.");
        }

        return Path.Combine(AbisMetafilesFolder.Root, workspaceId);
    }

    /// <summary>
    /// Gets the workspace-level directory and ensures it exists.
    /// </summary>
    /// <param name="workspaceId">The ABIS workspace ID (required)</param>
    /// <returns>Full path to workspace directory (created if not exists)</returns>
    public virtual string GetOrCreateWorkspaceDirectory(string? workspaceId)
    {
        var outputDir = GetWorkspaceDirectory(workspaceId);
        Directory.CreateDirectory(outputDir);
        return outputDir;
    }

    /// <summary>
    /// Gets the output directory for autodoc files based on workspace ID and optional graph ID.
    /// Note: Prefer GetWorkspaceDirectory for new code - saves files at workspace level.
    /// </summary>
    /// <param name="workspaceId">The ABIS workspace ID (required)</param>
    /// <param name="graphId">The ABIS graph (model version) ID (optional - if null, returns workspace directory)</param>
    /// <returns>Full path to output directory: %APPDATA%\app_abis_desktop\metafiles\{workspaceId}\{graphId?}\</returns>
    /// <exception cref="InvalidOperationException">Thrown when workspaceId is null or empty</exception>
    public virtual string GetOutputDirectory(string? workspaceId, string? graphId = null)
    {
        var baseDir = GetWorkspaceDirectory(workspaceId);
        if (string.IsNullOrWhiteSpace(graphId))
        {
            return baseDir;
        }

        return Path.Combine(baseDir, graphId);
    }

    /// <summary>
    /// Gets the output directory and ensures it exists.
    /// Note: Prefer GetOrCreateWorkspaceDirectory for new code - saves files at workspace level.
    /// </summary>
    /// <param name="workspaceId">The ABIS workspace ID (required)</param>
    /// <param name="graphId">The ABIS graph (model version) ID (optional - if null, returns workspace directory)</param>
    /// <returns>Full path to output directory (created if not exists)</returns>
    public string GetOrCreateOutputDirectory(string? workspaceId, string? graphId = null)
    {
        var outputDir = GetOutputDirectory(workspaceId, graphId);
        Directory.CreateDirectory(outputDir);
        return outputDir;
    }

    /// <summary>
    /// Gets the full path for a specific autodoc file.
    /// </summary>
    /// <param name="workspaceId">The ABIS workspace ID (required)</param>
    /// <param name="graphId">The ABIS graph (model version) ID (optional for backward compatibility)</param>
    /// <param name="fileName">The file name (e.g., "AbisAutodoc.md", "AbisAutodoc_FAQ.md")</param>
    /// <returns>Full path to the file</returns>
    public string GetFilePath(string? workspaceId, string fileName, string? graphId = null)
    {
        var outputDir = GetOutputDirectory(workspaceId, graphId);
        return Path.Combine(outputDir, fileName);
    }

    /// <summary>
    /// Standard file names for autodoc outputs.
    /// </summary>
    public static class FileNames
    {
        public const string DmvStatsJson = "DATA_dmv_stats.json";
        public const string MainMarkdown = "AbisAutodoc.md";
        public const string MainHtml = "AbisAutodoc.html";
        public const string MainPdf = "AbisAutodoc.pdf";
        public const string FaqMarkdown = "AbisAutodoc_FAQ.md";
        public const string TechnicalJson = "AbisAutodoc_Technical.json";
        public const string ContextJson = "AbisAutodoc_Context.json";
        public const string ExecutiveEnrichedMarkdown = "Executive_Enriched.md";
        public const string ExecutiveMarkdown = "Executive.md";
        public const string TechnicalMarkdown = "Technical.md";
        public const string ExecutiveHtml = "Executive.html";
        public const string TechnicalHtml = "Technical.html";
        public const string ExecutivePdf = "Executive.pdf";
        public const string TechnicalPdf = "Technical.pdf";
    }
}

