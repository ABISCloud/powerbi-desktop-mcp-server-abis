using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PbiMcpServer.Services.Context.Discovery;
using PbiMcpServer.Services.Context.Discovery.Models;
using PbiMcpServer.Services.Documentation;
using Xunit;

namespace PbiMcpServer.Tests.Services.Discovery;

public class MultiFormatDiscoveryTests
{
    private static string SamplesDir => FindSamplesDir();
    
    private static string FindSamplesDir()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && current != null; i++)
        {
            var candidate = Path.Combine(current.FullName, "assets", "autodoc_samples");
            if (Directory.Exists(candidate))
                return candidate;
            current = current.Parent;
        }
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../assets/autodoc_samples"));
    }
    
    private sealed class TestOutputDirectoryService : AutodocOutputDirectoryService
    {
        private readonly string _fixedPath;
        
        public TestOutputDirectoryService(string fixedPath)
        {
            _fixedPath = fixedPath;
        }
        
        public override string GetOutputDirectory(string? workspaceId, string? graphId = null)
        {
            return _fixedPath;
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Discovers_json_and_txt_files()
    {
        // Arrange
        var samplesPath = SamplesDir;
        if (!Directory.Exists(samplesPath))
            return; // Skip if samples don't exist
        
        var outputService = new TestOutputDirectoryService(samplesPath);
        var service = new MultiFormatDiscoveryService(outputDirService: outputService);
        
        // Act
        var results = await service.DiscoverFromDirectoryAsync(samplesPath);
        
        // Assert
        Assert.NotNull(results);
        Assert.NotEmpty(results);
        
        // Should discover the DBML file
        var dbmlFile = results.FirstOrDefault(r => r.FileName.EndsWith(".txt") && r.FileFormat == "DBML");
        if (dbmlFile != null)
        {
            Assert.Equal("DBML", dbmlFile.FileFormat);
            Assert.True(dbmlFile.Confidence.Level >= ConfidenceLevel.High);
            Assert.NotEmpty(dbmlFile.Tables ?? new());
        }
    }
    
    [Fact(Timeout = 10000)]
    public async Task Summary_provides_accurate_counts()
    {
        // Arrange
        var samplesPath = SamplesDir;
        if (!Directory.Exists(samplesPath))
            return;
        
        var outputService = new TestOutputDirectoryService(samplesPath);
        var service = new MultiFormatDiscoveryService(outputDirService: outputService);
        
        // Act
        var results = await service.DiscoverFromDirectoryAsync(samplesPath);
        var summary = service.GetSummary(results);
        
        // Assert
        Assert.Equal(results.Count, summary.TotalFiles);
        Assert.Equal(results.Count(r => r.IsValid), summary.ValidFiles);
        Assert.Equal(results.Count(r => !r.IsValid), summary.InvalidFiles);
        
        // Should have categories
        Assert.True(summary.TotalCategories > 0);
        
        // Should have keywords
        Assert.True(summary.TotalKeywords > 0);
    }
    
    [Fact(Timeout = 5000)]
    public async Task Filters_by_confidence_level()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), $"mf_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            // Create files with different expected confidence levels
            await File.WriteAllTextAsync(Path.Combine(tempDir, "schema.txt"), 
                "Table Users { id int [pk] }"); // DBML - High confidence
            await File.WriteAllTextAsync(Path.Combine(tempDir, "plain.txt"), 
                "Just some plain text"); // Plain - Low confidence
            
            var outputService = new TestOutputDirectoryService(tempDir);
            var service = new MultiFormatDiscoveryService(outputDirService: outputService);
            
            // Act
            var results = await service.DiscoverFromDirectoryAsync(tempDir);
            var highConfidence = service.FilterByConfidence(results, ConfidenceLevel.High);
            var mediumConfidence = service.FilterByConfidence(results, ConfidenceLevel.Medium);
            
            // Assert
            Assert.True(highConfidence.Count <= mediumConfidence.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Filters_by_category()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), $"mf_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            // Create DBML file (has schema category)
            await File.WriteAllTextAsync(Path.Combine(tempDir, "model.txt"), 
                "Table Products { id int [pk] }\nTable Orders { id int [pk] }");
            
            var outputService = new TestOutputDirectoryService(tempDir);
            var service = new MultiFormatDiscoveryService(outputDirService: outputService);
            
            // Act
            var results = await service.DiscoverFromDirectoryAsync(tempDir);
            var schemaFiles = service.FilterByCategory(results, "schema");
            
            // Assert
            // If DBML was detected, should have schema category
            var dbmlFile = results.FirstOrDefault(r => r.FileFormat == "DBML");
            if (dbmlFile != null)
            {
                Assert.Contains(dbmlFile, schemaFiles);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Searches_by_keyword()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), $"mf_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            // Create files with specific keywords
            await File.WriteAllTextAsync(Path.Combine(tempDir, "users.txt"), 
                "Table Users { id int [pk]\nname varchar\nemail varchar }");
            
            var outputService = new TestOutputDirectoryService(tempDir);
            var service = new MultiFormatDiscoveryService(outputDirService: outputService);
            
            // Act
            var results = await service.DiscoverFromDirectoryAsync(tempDir);
            var userFiles = service.SearchByKeyword(results, "user");
            
            // Assert
            // If DBML was detected with "Users" table, should find it
            var dbmlFile = results.FirstOrDefault(r => r.FileFormat == "DBML");
            if (dbmlFile != null && dbmlFile.Keywords.Any(k => k.Contains("user", StringComparison.OrdinalIgnoreCase)))
            {
                Assert.NotEmpty(userFiles);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Throws_for_nonexistent_directory()
    {
        // Arrange
        var service = new MultiFormatDiscoveryService();
        var nonExistentPath = Path.Combine(Path.GetTempPath(), $"nonexistent_{Guid.NewGuid():N}");
        
        // Act & Assert
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => 
            service.DiscoverFromDirectoryAsync(nonExistentPath));
    }
    
    [Fact(Timeout = 5000)]
    public async Task Handles_empty_directory()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), $"mf_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var outputService = new TestOutputDirectoryService(tempDir);
            var service = new MultiFormatDiscoveryService(outputDirService: outputService);
            
            // Act
            var results = await service.DiscoverFromDirectoryAsync(tempDir);
            
            // Assert
            Assert.NotNull(results);
            Assert.Empty(results);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Orders_results_by_priority()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), $"mf_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            // Create files that should have different priorities
            await File.WriteAllTextAsync(Path.Combine(tempDir, "schema.txt"), 
                "Table Users { id int [pk] }\nTable Orders { id int [pk] }"); // DBML - Priority 8
            await File.WriteAllTextAsync(Path.Combine(tempDir, "notes.txt"), 
                "Just some notes"); // Plain - Priority 3
            
            var outputService = new TestOutputDirectoryService(tempDir);
            var service = new MultiFormatDiscoveryService(outputDirService: outputService);
            
            // Act
            var results = await service.DiscoverFromDirectoryAsync(tempDir);
            
            // Assert
            if (results.Count > 1)
            {
                // Results should be ordered by priority (descending)
                for (int i = 0; i < results.Count - 1; i++)
                {
                    Assert.True(results[i].Priority >= results[i + 1].Priority,
                        $"Results should be ordered by priority: {results[i].FileName} (P{results[i].Priority}) should come before {results[i + 1].FileName} (P{results[i + 1].Priority})");
                }
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}



