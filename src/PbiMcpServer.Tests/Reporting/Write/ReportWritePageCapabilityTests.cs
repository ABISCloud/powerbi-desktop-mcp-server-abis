using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Reporting.Write;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Reporting;
using PbiMcpServer.Services.Reporting.Write;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

/// <summary>
/// Capability-name wiring only. REPORTING_CRUD_ENABLED gating is process-environment-scoped and is
/// exercised via the manual verification plan (see design plan), not here, to avoid env-var flakiness
/// across parallel test runs in this shared test process.
/// </summary>
public class ReportWritePageCapabilityTests
{
    private static (ReportWritePage WritePage, ReportRollback Rollback) BuildCapabilities()
    {
        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.EnsureConnected());
        modelOps.Setup(m => m.RefreshModel());
        modelOps.Setup(m => m.GetModel()).Returns(new Model());
        var cache = new ModelStateCache(modelOps.Object);

        var pathResolver = new ReportPathResolver(workspaceService: null);
        var fieldResolver = new FieldReferenceResolver(cache);
        var snapshotService = new ReportSnapshotService();
        var lockDetector = new DesktopReportLockDetector(new PortDiscoveryService(logger: null, workspacePathOverride: "C:\\does-not-exist-xyz"));
        var validator = new ReportWriteValidator(new ReportJsonAnalyzer());

        var writePage = new ReportWritePage(pathResolver, fieldResolver, snapshotService, lockDetector, validator);
        var rollback = new ReportRollback(pathResolver, snapshotService, lockDetector);
        return (writePage, rollback);
    }

    [Fact]
    public void ReportWritePage_Name_IsCorrect()
    {
        Assert.Equal("report.writePage", BuildCapabilities().WritePage.Name);
    }

    [Fact]
    public void ReportRollback_Name_IsCorrect()
    {
        Assert.Equal("report.rollback", BuildCapabilities().Rollback.Name);
    }
}
