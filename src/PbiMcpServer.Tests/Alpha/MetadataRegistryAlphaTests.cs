using System.Text.Json;
using System.IO;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;
using Xunit;

namespace PbiMcpServer.Tests.Alpha;

/// <summary>
/// Unit tests for Alpha implementation of Metadata Registry
/// Tests focus on core functionality without requiring Power BI Desktop connection
/// </summary>
public class MetadataRegistryAlphaTests
{
    #region ModelKeyResolverService Tests
    // Note: ModelKeyResolverService removed in Phase 6 - Alpha feature removed
    // Tests commented out until service is re-implemented or tests are removed

    /*
    [Fact(Timeout = 10000)]
    public void GeneratePathHash_SamePath_ReturnsIdenticalHash()
    {
        // Arrange
        var service = new ModelKeyResolverService();
        var path = Path.Combine(Path.GetTempPath(), "MyReport.pbix");

        // Act
        var hash1 = service.GeneratePathHash(path);
        var hash2 = service.GeneratePathHash(path);

        // Assert
        Assert.Equal(hash1, hash2);
        Assert.NotEmpty(hash1);
    }

    [Fact(Timeout = 10000)]
    public void GeneratePathHash_PathNormalization_ReturnsSameHashForCaseVariations()
    {
        // Arrange
        var service = new ModelKeyResolverService();
        var tempDir = Path.GetTempPath();
        var path1 = Path.Combine(tempDir, "My.pbix");
        var path2 = Path.Combine(tempDir.ToLowerInvariant(), "my.pbix");

        // Act
        var hash1 = service.GeneratePathHash(path1);
        var hash2 = service.GeneratePathHash(path2);

        // Assert
        Assert.Equal(hash1, hash2);
    }

    [Fact(Timeout = 10000)]
    public void GeneratePathHash_DifferentPaths_ReturnsDifferentHashes()
    {
        // Arrange
        var service = new ModelKeyResolverService();
        var tempDir = Path.GetTempPath();
        var path1 = Path.Combine(tempDir, "Report1.pbix");
        var path2 = Path.Combine(tempDir, "Report2.pbix");

        // Act
        var hash1 = service.GeneratePathHash(path1);
        var hash2 = service.GeneratePathHash(path2);

        // Assert
        Assert.NotEqual(hash1, hash2);
    }

    [Fact(Timeout = 10000)]
    public void GeneratePathHash_EmptyPath_ThrowsException()
    {
        // Arrange
        var service = new ModelKeyResolverService();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => service.GeneratePathHash(string.Empty));
        Assert.Throws<ArgumentException>(() => service.GeneratePathHash(null!));
    }
    */

    #endregion

    #region ModelMetadataStorageService Tests

    [Fact(Timeout = 10000)]
    public void GetStoragePath_ValidKey_ReturnsCorrectPath()
    {
        // Arrange
        var service = new ModelMetadataStorageService();
        var modelKey = "test-key-123";

        // Act
        var path = service.GetStoragePath(modelKey);

        // Assert
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.StartsWith(Path.Combine(localAppData, "ABIS", "PowerBI", "Registry"), path);
        Assert.EndsWith(modelKey, path);
    }

    [Fact(Timeout = 10000)]
    public void GetStoragePath_EmptyKey_ThrowsException()
    {
        // Arrange
        var service = new ModelMetadataStorageService();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => service.GetStoragePath(string.Empty));
        Assert.Throws<ArgumentException>(() => service.GetStoragePath(null!));
    }

    [Fact(Timeout = 10000)]
    public async Task SaveAbisBimAsync_ValidBim_CreatesFile()
    {
        // Arrange
        var service = new ModelMetadataStorageService();
        var modelKey = Guid.NewGuid().ToString();
        var testBim = JsonDocument.Parse(@"{
            ""compatibilityLevel"": 1550,
            ""model"": {
                ""annotations"": [
                    {""name"": ""__ABIS_Type"", ""value"": ""abis-bim""}
                ],
                ""tables"": []
            }
        }");

        try
        {
            // Act
            await service.SaveAbisBimAsync(testBim, modelKey);

            // Assert
            var filePath = service.GetAbisBimPath(modelKey);
            Assert.True(File.Exists(filePath));
            
            // Verify content
            var content = await File.ReadAllTextAsync(filePath);
            var loaded = JsonDocument.Parse(content);
            Assert.True(loaded.RootElement.TryGetProperty("compatibilityLevel", out _));
        }
        finally
        {
            // Cleanup
            var storagePath = service.GetStoragePath(modelKey);
            if (Directory.Exists(storagePath))
            {
                Directory.Delete(storagePath, true);
            }
        }
    }

    [Fact(Timeout = 10000)]
    public async Task LoadAbisBimAsync_FileExists_ReturnsJsonDocument()
    {
        // Arrange
        var service = new ModelMetadataStorageService();
        var modelKey = Guid.NewGuid().ToString();
        var testBim = JsonDocument.Parse(@"{
            ""compatibilityLevel"": 1550,
            ""model"": {
                ""annotations"": [
                    {""name"": ""__ABIS_Type"", ""value"": ""abis-bim""}
                ],
                ""tables"": []
            }
        }");

        try
        {
            await service.SaveAbisBimAsync(testBim, modelKey);

            // Act
            var loaded = await service.LoadAbisBimAsync(modelKey);

            // Assert
            Assert.NotNull(loaded);
            Assert.True(loaded.RootElement.TryGetProperty("compatibilityLevel", out var compat));
            Assert.Equal(1550, compat.GetInt32());
        }
        finally
        {
            // Cleanup
            var storagePath = service.GetStoragePath(modelKey);
            if (Directory.Exists(storagePath))
            {
                Directory.Delete(storagePath, true);
            }
        }
    }

    [Fact(Timeout = 10000)]
    public async Task LoadAbisBimAsync_FileMissing_ReturnsNull()
    {
        // Arrange
        var service = new ModelMetadataStorageService();
        var modelKey = Guid.NewGuid().ToString();

        // Act
        var loaded = await service.LoadAbisBimAsync(modelKey);

        // Assert
        Assert.Null(loaded);
    }

    [Fact(Timeout = 10000)]
    public async Task SaveMetadataAsync_ValidMetadata_CreatesFile()
    {
        // Arrange
        var service = new ModelMetadataStorageService();
        var modelKey = Guid.NewGuid().ToString();
        var metadata = new ModelMetadataInfo
        {
            ModelKey = modelKey,
            LastUpdated = DateTime.UtcNow,
            TableCount = 5,
            RelationshipCount = 3,
            MeasureCount = 10
        };

        try
        {
            // Act
            await service.SaveMetadataAsync(metadata, modelKey);

            // Assert
            var filePath = service.GetMetadataPath(modelKey);
            Assert.True(File.Exists(filePath));
        }
        finally
        {
            // Cleanup
            var storagePath = service.GetStoragePath(modelKey);
            if (Directory.Exists(storagePath))
            {
                Directory.Delete(storagePath, true);
            }
        }
    }

    [Fact(Timeout = 10000)]
    public async Task LoadMetadataAsync_FileExists_ReturnsMetadata()
    {
        // Arrange
        var service = new ModelMetadataStorageService();
        var modelKey = Guid.NewGuid().ToString();
        var originalMetadata = new ModelMetadataInfo
        {
            ModelKey = modelKey,
            LastUpdated = DateTime.UtcNow,
            TableCount = 5,
            RelationshipCount = 3,
            MeasureCount = 10
        };

        try
        {
            await service.SaveMetadataAsync(originalMetadata, modelKey);

            // Act
            var loaded = await service.LoadMetadataAsync(modelKey);

            // Assert
            Assert.NotNull(loaded);
            Assert.Equal(originalMetadata.ModelKey, loaded.ModelKey);
            Assert.Equal(originalMetadata.TableCount, loaded.TableCount);
            Assert.Equal(originalMetadata.RelationshipCount, loaded.RelationshipCount);
            Assert.Equal(originalMetadata.MeasureCount, loaded.MeasureCount);
        }
        finally
        {
            // Cleanup
            var storagePath = service.GetStoragePath(modelKey);
            if (Directory.Exists(storagePath))
            {
                Directory.Delete(storagePath, true);
            }
        }
    }

    [Fact(Timeout = 10000)]
    public async Task SaveReportJsonAsync_ValidJson_CreatesFile()
    {
        // Arrange
        var service = new ModelMetadataStorageService();
        var modelKey = Guid.NewGuid().ToString();
        var reportJson = JsonDocument.Parse(@"{
            ""name"": ""Test Report"",
            ""pages"": []
        }");

        try
        {
            // Act
            await service.SaveReportJsonAsync(reportJson, modelKey);

            // Assert
            var filePath = service.GetReportJsonPath(modelKey);
            Assert.True(File.Exists(filePath));
        }
        finally
        {
            // Cleanup
            var storagePath = service.GetStoragePath(modelKey);
            if (Directory.Exists(storagePath))
            {
                Directory.Delete(storagePath, true);
            }
        }
    }

    #endregion

    #region ModelBimSerializationService Tests

    [Fact(Timeout = 10000)]
    public void ExtractMetadata_ValidBim_ReturnsCorrectCounts()
    {
        // Arrange
        var service = new ModelBimSerializationService();
        var bim = JsonDocument.Parse(@"{
            ""compatibilityLevel"": 1550,
            ""model"": {
                ""tables"": [
                    {
                        ""name"": ""Table1"",
                        ""measures"": [
                            {""name"": ""Measure1""},
                            {""name"": ""Measure2""}
                        ]
                    },
                    {
                        ""name"": ""Table2"",
                        ""measures"": [
                            {""name"": ""Measure3""}
                        ]
                    }
                ],
                ""relationships"": [
                    {""name"": ""Rel1""},
                    {""name"": ""Rel2""},
                    {""name"": ""Rel3""}
                ]
            }
        }");

        // Act
        var metadata = service.ExtractMetadata(bim);

        // Assert
        Assert.Equal(1550, metadata.CompatibilityLevel);
        Assert.Equal(2, metadata.TableCount);
        Assert.Equal(3, metadata.RelationshipCount);
        Assert.Equal(3, metadata.MeasureCount);
    }

    [Fact(Timeout = 10000)]
    public void ValidateAbisBimStructure_ValidBim_ReturnsTrue()
    {
        // Arrange
        var service = new ModelBimSerializationService();
        var bim = JsonDocument.Parse(@"{
            ""compatibilityLevel"": 1550,
            ""model"": {
                ""annotations"": [
                    {""name"": ""__ABIS_Type"", ""value"": ""abis-bim""}
                ]
            }
        }");

        // Act
        var isValid = service.ValidateAbisBimStructure(bim);

        // Assert
        Assert.True(isValid);
    }

    [Fact(Timeout = 10000)]
    public void ValidateAbisBimStructure_MissingCompatibilityLevel_ReturnsFalse()
    {
        // Arrange
        var service = new ModelBimSerializationService();
        var bim = JsonDocument.Parse(@"{
            ""model"": {
                ""annotations"": [
                    {""name"": ""__ABIS_Type"", ""value"": ""abis-bim""}
                ]
            }
        }");

        // Act
        var isValid = service.ValidateAbisBimStructure(bim);

        // Assert
        Assert.False(isValid);
    }

    [Fact(Timeout = 10000)]
    public void ValidateAbisBimStructure_MissingAbisAnnotation_ReturnsFalse()
    {
        // Arrange
        var service = new ModelBimSerializationService();
        var bim = JsonDocument.Parse(@"{
            ""compatibilityLevel"": 1550,
            ""model"": {
                ""annotations"": [
                    {""name"": ""OtherAnnotation"", ""value"": ""value""}
                ]
            }
        }");

        // Act
        var isValid = service.ValidateAbisBimStructure(bim);

        // Assert
        Assert.False(isValid);
    }

    [Fact(Timeout = 10000)]
    public void ValidateAbisBimStructure_NullBim_ReturnsFalse()
    {
        // Arrange
        var service = new ModelBimSerializationService();

        // Act
        var isValid = service.ValidateAbisBimStructure(null!);

        // Assert
        Assert.False(isValid);
    }

    #endregion
}

