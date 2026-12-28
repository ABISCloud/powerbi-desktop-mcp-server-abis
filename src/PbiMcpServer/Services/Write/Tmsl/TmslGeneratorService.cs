namespace PbiMcpServer.Services.Write.Tmsl;

/// <summary>
/// Generates TMSL scripts for write operations
/// Used as fallback when direct TOM writes are not available
/// </summary>
public class TmslGeneratorService
{
    public string GenerateCreateTableScript(string tableName, string description)
    {
        return $@"{{
  ""create"": {{
    ""parentObject"": {{
      ""database"": ""Model""
    }},
    ""object"": {{
      ""name"": ""{EscapeJson(tableName)}"",
      ""description"": ""{EscapeJson(description)}"",
      ""columns"": []
    }}
  }}
}}";
    }
    
    public string GenerateCreateMeasureScript(string tableName, string measureName, string expression, string? formatString = null)
    {
        var formatStr = formatString != null ? $@", ""formatString"": ""{EscapeJson(formatString)}""" : "";
        return $@"{{
  ""createOrReplace"": {{
    ""object"": {{
      ""database"": ""Model"",
      ""table"": ""{EscapeJson(tableName)}"",
      ""measure"": {{
        ""name"": ""{EscapeJson(measureName)}"",
        ""expression"": ""{EscapeJson(expression)}""{formatStr}
      }}
    }}
  }}
}}";
    }
    
    public string GenerateCreateColumnScript(string tableName, string columnName, string dataType, string? expression = null)
    {
        var exprStr = expression != null ? $@", ""expression"": ""{EscapeJson(expression)}""" : "";
        return $@"{{
  ""createOrReplace"": {{
    ""object"": {{
      ""database"": ""Model"",
      ""table"": ""{EscapeJson(tableName)}"",
      ""column"": {{
        ""name"": ""{EscapeJson(columnName)}"",
        ""dataType"": ""{EscapeJson(dataType)}""{exprStr}
      }}
    }}
  }}
}}";
    }
    
    public string GenerateCreateRelationshipScript(
        string relationshipName,
        string fromTable,
        string fromColumn,
        string toTable,
        string toColumn,
        bool isActive = true)
    {
        return $@"{{
  ""createOrReplace"": {{
    ""object"": {{
      ""database"": ""Model"",
      ""relationship"": {{
        ""name"": ""{EscapeJson(relationshipName)}"",
        ""fromTable"": ""{EscapeJson(fromTable)}"",
        ""fromColumn"": ""{EscapeJson(fromColumn)}"",
        ""toTable"": ""{EscapeJson(toTable)}"",
        ""toColumn"": ""{EscapeJson(toColumn)}"",
        ""isActive"": {isActive.ToString().ToLowerInvariant()}
      }}
    }}
  }}
}}";
    }
    
    public string GenerateDeleteTableScript(string tableName)
    {
        return $@"{{
  ""delete"": {{
    ""object"": {{
      ""database"": ""Model"",
      ""table"": ""{EscapeJson(tableName)}""
    }}
  }}
}}";
    }
    
    public string GenerateDeleteMeasureScript(string tableName, string measureName)
    {
        return $@"{{
  ""delete"": {{
    ""object"": {{
      ""database"": ""Model"",
      ""table"": ""{EscapeJson(tableName)}"",
      ""measure"": ""{EscapeJson(measureName)}""
    }}
  }}
}}";
    }
    
    public string GenerateDeleteColumnScript(string tableName, string columnName)
    {
        return $@"{{
  ""delete"": {{
    ""object"": {{
      ""database"": ""Model"",
      ""table"": ""{EscapeJson(tableName)}"",
      ""column"": ""{EscapeJson(columnName)}""
    }}
  }}
}}";
    }
    
    public string GenerateDeleteRelationshipScript(string relationshipName)
    {
        return $@"{{
  ""delete"": {{
    ""object"": {{
      ""database"": ""Model"",
      ""relationship"": ""{EscapeJson(relationshipName)}""
    }}
  }}
}}";
    }
    
    private string EscapeJson(string value)
    {
        return value.Replace("\\", "\\\\")
                   .Replace("\"", "\\\"")
                   .Replace("\n", "\\n")
                   .Replace("\r", "\\r")
                   .Replace("\t", "\\t");
    }
}

