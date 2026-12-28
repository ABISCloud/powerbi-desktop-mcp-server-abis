namespace PbiMcpServer.Services.Reporting;

/// <summary>
/// DTOs for Reporting Stream normalized schema
/// </summary>
public class ReportSnapshotDto
{
    public string SchemaVersion { get; set; } = "1.0";
    public ReportDto Report { get; set; } = new();
}

public class ReportDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<PageDto> Pages { get; set; } = new();
}

public class PageDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<VisualDto> Visuals { get; set; } = new();
}

public class VisualDto
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public LayoutDto? Layout { get; set; }
    public Dictionary<string, object> Format { get; set; } = new();
}

public class LayoutDto
{
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public int? Z { get; set; }
}





















































































