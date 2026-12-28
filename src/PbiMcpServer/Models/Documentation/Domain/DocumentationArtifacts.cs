using System;
using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Domain;

public record ModelAnnotation(string Name, string Value, string? Purpose = null);

public record ModelPropertiesSnapshot(
    string DatabaseId,
    int CompatibilityLevel,
    string DefaultCulture,
    bool DiscourageImplicitMeasures,
    DateTime? LastUpdate,
    IReadOnlyList<ModelAnnotation> Annotations,
    IReadOnlyList<string> QueryOrder);

public record CalculatedColumnInfo(
    string Table,
    string Name,
    string DataType,
    string Expression,
    bool IsHidden,
    string FormatString);

public record MeasureInfo(
    string Table,
    string Name,
    string Expression,
    string DisplayFolder,
    bool IsHidden,
    string FormatString);

public record HierarchyLevelInfo(string Name, int Ordinal);
public record HierarchyInfo(string Table, string Name, bool Hidden, IReadOnlyList<HierarchyLevelInfo> Levels);

public record NamedExpressionInfo(string Name, string Kind, string Expression, string? Description);

public record RlsTableFilter(string Table, string Expression);
public record RlsRoleInfo(string Name, bool IsActive, IReadOnlyList<RlsTableFilter> TableFilters);

public record CultureInfoSnapshot(string Name, bool HasLinguisticMetadata, int TranslationCount);

public record CalcTableExpressionInfo(string Table, string Expression);

public record RelationshipIssueInfo(string FromTable, string FromColumn, string ToTable, string ToColumn, string IssueType, string Details);

public record DocumentationCoverage(
    int SectionsTotal,
    int SectionsCompleted,
    int TablesDocumented,
    int TablesTotal,
    int ColumnsDocumented,
    int ColumnsTotal,
    int CalculatedColumnsDocumented,
    int CalculatedColumnsTotal,
    int MeasuresDocumented,
    int MeasuresTotal,
    int NamedExpressionsDocumented,
    int NamedExpressionsTotal,
    int HierarchiesDocumented,
    int HierarchiesTotal,
    int RelationshipsDocumented,
    int RelationshipsTotal,
    int RlsRolesDocumented,
    int RlsRolesTotal,
    int CulturesDocumented,
    int CulturesTotal);
