using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PbiMcpServer.Services.Context.Discovery.Models;
using PbiMcpServer.Services.Context.Discovery.Parsers;
using Xunit;

namespace PbiMcpServer.Tests.Services.Discovery;

public class DbmlSchemaParserTests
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

    [Fact(Timeout = 5000)]
    public async Task Parses_PowerBiDbmlModel_successfully()
    {
        // Arrange
        var dbmlPath = Path.Combine(SamplesDir, "PowerBiDbmlModel.txt");
        if (!File.Exists(dbmlPath))
        {
            // Skip test if sample file doesn't exist
            return;
        }
        
        var parser = new DbmlSchemaParser();
        
        // Act
        Assert.True(parser.CanParse(dbmlPath), "Parser should recognize DBML content in .txt file");
        
        var result = await parser.ParseAsync(dbmlPath);
        
        // Assert
        Assert.NotNull(result);
        Assert.Equal("DBML", result.FileFormat);
        Assert.Equal("Schema", result.FileType);
        Assert.True(result.IsValid);
        
        // Should have extracted tables
        Assert.NotNull(result.Tables);
        Assert.NotEmpty(result.Tables);
        
        // Should have extracted relationships
        Assert.NotNull(result.Relationships);
        
        // High confidence for DBML
        Assert.True(result.Confidence.Level >= ConfidenceLevel.High);
        Assert.True(result.Confidence.Score >= 0.80);
        
        // Should have schema-related categories
        Assert.Contains("schema", result.DataCategories);
        Assert.Contains("tables", result.DataCategories);
        Assert.Contains("relationships", result.DataCategories);
    }
    
    [Fact(Timeout = 5000)]
    public async Task Extracts_tables_with_columns()
    {
        // Arrange
        var dbmlPath = Path.Combine(SamplesDir, "PowerBiDbmlModel.txt");
        if (!File.Exists(dbmlPath))
            return;
        
        var parser = new DbmlSchemaParser();
        
        // Act
        var result = await parser.ParseAsync(dbmlPath);
        
        // Assert
        Assert.NotNull(result?.Tables);
        
        // All tables should have at least one column
        foreach (var table in result.Tables)
        {
            Assert.NotEmpty(table.Name);
            Assert.NotEmpty(table.Columns);
            
            // Each column should have name and data type
            foreach (var column in table.Columns)
            {
                Assert.NotEmpty(column.Name);
                Assert.NotEmpty(column.DataType);
            }
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Generates_keywords_from_table_names()
    {
        // Arrange
        var dbmlPath = Path.Combine(SamplesDir, "PowerBiDbmlModel.txt");
        if (!File.Exists(dbmlPath))
            return;
        
        var parser = new DbmlSchemaParser();
        
        // Act
        var result = await parser.ParseAsync(dbmlPath);
        
        // Assert
        Assert.NotNull(result?.Keywords);
        Assert.NotEmpty(result.Keywords);
        
        // Should contain table-related keywords
        Assert.Contains("schema", result.Keywords);
        Assert.Contains("table", result.Keywords);
        
        // Should contain some table names (lowercase)
        if (result.Tables != null && result.Tables.Any())
        {
            var tableNames = result.Tables.Select(t => t.Name.ToLowerInvariant()).ToList();
            Assert.True(result.Keywords.Intersect(tableNames, StringComparer.OrdinalIgnoreCase).Any(),
                "Should contain at least one table name as keyword");
        }
    }
    
    [Fact(Timeout = 5000)]
    public void Detects_dbml_content_in_txt_file()
    {
        var parser = new DbmlSchemaParser();
        
        // Should detect DBML content
        Assert.True(parser.CanParse("test.txt", "Table Users { id int [pk] }"));
        Assert.True(parser.CanParse("test.txt", "Table Products {\n  name varchar\n}"));
        
        // Should not detect non-DBML content
        Assert.False(parser.CanParse("test.txt", "Just some plain text"));
        Assert.False(parser.CanParse("test.txt", "key = value\nother = data"));
    }
    
    [Fact(Timeout = 5000)]
    public void Always_parses_dbml_extension()
    {
        var parser = new DbmlSchemaParser();
        
        Assert.True(parser.CanParse("schema.dbml"));
        Assert.True(parser.CanParse("model.DBML"));
        Assert.True(parser.CanParse("/path/to/file.dbml"));
    }
    
    [Fact(Timeout = 5000)]
    public async Task Rejects_files_over_100kb()
    {
        // Arrange
        var parser = new DbmlSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            // Create a file larger than 100KB
            var content = new string('x', 150 * 1024);
            await File.WriteAllTextAsync(tempFile, content);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsValid);
            Assert.Contains(result.ValidationWarnings, w => w.Contains("too large"));
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Parses_sample_dbml_content()
    {
        // Arrange
        var parser = new DbmlSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            var dbmlContent = @"
Table Users {
  id int [pk]
  name varchar
  email varchar [not null]
}

Table Orders {
  id int [pk]
  user_id int
  total decimal
}

Ref: Orders.user_id > Users.id
";
            await File.WriteAllTextAsync(tempFile, dbmlContent);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.True(result.IsValid);
            Assert.Equal(2, result.Tables?.Count);
            Assert.Single(result.Relationships ?? new());
            
            // Check Users table
            var usersTable = result.Tables?.FirstOrDefault(t => t.Name == "Users");
            Assert.NotNull(usersTable);
            Assert.Equal(3, usersTable.Columns.Count);
            Assert.Contains(usersTable.Columns, c => c.Name == "id" && c.IsPrimaryKey);
            Assert.Contains(usersTable.Columns, c => c.Name == "email" && !c.IsNullable);
            
            // Check relationship
            var rel = result.Relationships?.FirstOrDefault();
            Assert.NotNull(rel);
            Assert.Equal("Orders", rel.FromTable);
            Assert.Equal("user_id", rel.FromColumn);
            Assert.Equal("Users", rel.ToTable);
            Assert.Equal("id", rel.ToColumn);
            Assert.Equal("many-to-one", rel.Cardinality);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public void Validation_warns_on_empty_tables()
    {
        var parser = new DbmlSchemaParser();
        
        var info = new ParsedFileInfo
        {
            FileName = "test.dbml",
            FileFormat = "DBML",
            Tables = new()
            {
                new DbmlTable { Name = "EmptyTable", Columns = new() },
                new DbmlTable { Name = "GoodTable", Columns = new() { new DbmlColumn { Name = "id", DataType = "int" } } }
            },
            Relationships = new(),
            FileSizeBytes = 1000
        };
        
        var result = parser.Validate(info);
        
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Contains("EmptyTable"));
    }
}



