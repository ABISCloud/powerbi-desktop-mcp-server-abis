using System;
using System.IO;
using System.Threading.Tasks;
using PbiMcpServer.Services.Context.Discovery.Models;
using PbiMcpServer.Services.Context.Discovery.Parsers;
using Xunit;

namespace PbiMcpServer.Tests.Services.Discovery;

public class TextSchemaParserTests
{
    [Fact(Timeout = 5000)]
    public async Task Detects_csv_format()
    {
        // Arrange
        var parser = new TextSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            var csvContent = "Name,Age,City\nJohn,30,NYC\nJane,25,LA\nBob,35,Chicago";
            await File.WriteAllTextAsync(tempFile, csvContent);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.True(result.IsValid);
            Assert.Equal(TextFormat.CSV, result.DetectedFormat);
            Assert.Equal("TabularData", result.FileType);
            Assert.Contains("tabular", result.DataCategories);
            Assert.True(result.Confidence.Level >= ConfidenceLevel.High);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Detects_tsv_format()
    {
        // Arrange
        var parser = new TextSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            var tsvContent = "Name\tAge\tCity\nJohn\t30\tNYC\nJane\t25\tLA";
            await File.WriteAllTextAsync(tempFile, tsvContent);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.True(result.IsValid);
            Assert.Equal(TextFormat.TSV, result.DetectedFormat);
            Assert.Equal("TabularData", result.FileType);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Detects_keyvalue_format()
    {
        // Arrange
        var parser = new TextSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            var kvContent = @"
server = localhost
port = 8080
database = mydb
username = admin
password = secret
timeout = 30
debug = true
";
            await File.WriteAllTextAsync(tempFile, kvContent);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.True(result.IsValid);
            Assert.Equal(TextFormat.KeyValue, result.DetectedFormat);
            Assert.Equal("Configuration", result.FileType);
            Assert.Contains("config", result.DataCategories);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Detects_markdown_format()
    {
        // Arrange
        var parser = new TextSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            var mdContent = @"
# Introduction
This is a document about something.

## Section One
- Point 1
- Point 2
- Point 3

## Section Two
Some more content here.

### Subsection
Details about the subsection.
";
            await File.WriteAllTextAsync(tempFile, mdContent);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.True(result.IsValid);
            Assert.Equal(TextFormat.Markdown, result.DetectedFormat);
            Assert.Equal("Documentation", result.FileType);
            Assert.Contains("documentation", result.DataCategories);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Detects_plain_text()
    {
        // Arrange
        var parser = new TextSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            var plainContent = @"
This is just some plain text.
It doesn't have any particular structure.
Just sentences and paragraphs.
Nothing special here.
";
            await File.WriteAllTextAsync(tempFile, plainContent);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.True(result.IsValid);
            Assert.Equal(TextFormat.PlainText, result.DetectedFormat);
            Assert.Equal("PlainText", result.FileType);
            
            // Lower confidence for plain text
            Assert.True(result.Confidence.Level <= ConfidenceLevel.Medium);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Rejects_files_over_100kb()
    {
        // Arrange
        var parser = new TextSchemaParser();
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
            Assert.Contains(result.ValidationWarnings, w => w.Contains("too large") || w.Contains("100KB"));
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Extracts_headers_from_csv()
    {
        // Arrange
        var parser = new TextSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            var csvContent = "ProductID,ProductName,Price,Category\n1,Widget,9.99,Tools\n2,Gadget,19.99,Electronics";
            await File.WriteAllTextAsync(tempFile, csvContent);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.True(result.Structure.ContainsKey("headers"));
            
            // Keywords should include header names
            Assert.Contains("productid", result.Keywords);
            Assert.Contains("productname", result.Keywords);
            Assert.Contains("price", result.Keywords);
            Assert.Contains("category", result.Keywords);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public async Task Extracts_keys_from_keyvalue()
    {
        // Arrange
        var parser = new TextSchemaParser();
        var tempFile = Path.GetTempFileName();
        
        try
        {
            var kvContent = "host: localhost\nport: 5432\ndatabase: analytics\nssl: true";
            await File.WriteAllTextAsync(tempFile, kvContent);
            
            // Act
            var result = await parser.ParseAsync(tempFile);
            
            // Assert
            Assert.NotNull(result);
            Assert.True(result.Structure.ContainsKey("keys"));
            
            // Keywords should include key names
            Assert.Contains("host", result.Keywords);
            Assert.Contains("port", result.Keywords);
            Assert.Contains("database", result.Keywords);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
    
    [Fact(Timeout = 5000)]
    public void Only_parses_txt_files()
    {
        var parser = new TextSchemaParser();
        
        Assert.True(parser.CanParse("file.txt"));
        Assert.True(parser.CanParse("FILE.TXT"));
        Assert.True(parser.CanParse("/path/to/file.txt"));
        
        Assert.False(parser.CanParse("file.json"));
        Assert.False(parser.CanParse("file.dbml"));
        Assert.False(parser.CanParse("file.csv"));
    }
    
    [Fact(Timeout = 5000)]
    public void Validation_warns_on_small_files()
    {
        var parser = new TextSchemaParser();
        
        var info = new ParsedFileInfo
        {
            FileName = "tiny.txt",
            FileFormat = "TXT",
            LineCount = 1,
            FileSizeBytes = 50,
            Keywords = new() { "word" },
            DetectedFormat = TextFormat.PlainText
        };
        
        var result = parser.Validate(info);
        
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Contains("small") || w.Contains("few"));
    }
}



