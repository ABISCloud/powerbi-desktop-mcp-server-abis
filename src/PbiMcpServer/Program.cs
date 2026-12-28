using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using PbiMcpServer.Bootstrap;
using PbiMcpServer.Capabilities;
using PbiMcpServer.Capabilities.Connection;
using PbiMcpServer.Capabilities.Read;
using PbiMcpServer.Capabilities.Read.Metadata;
using PbiMcpServer.Capabilities.Read.Analysis;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Capabilities.Utility;
using PbiMcpServer.Capabilities.Write.Measure;
using PbiMcpServer.Capabilities.Write.Batch;
using PbiMcpServer.Capabilities.Write.PowerQuery;
using PbiMcpServer.Capabilities.Write.Table;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Context.Discovery;
using PbiMcpServer.Capabilities.Write.Column;
using PbiMcpServer.Capabilities.Write.Culture;
using PbiMcpServer.Capabilities.Write.Hierarchy;
using PbiMcpServer.Capabilities.Write.Perspective;
using PbiMcpServer.Capabilities.Write.Relationship;
using PbiMcpServer.Capabilities.Write.Role;
using PbiMcpServer.Capabilities.Export;
using PbiMcpServer.Capabilities.Trace;
using PbiMcpServer.Capabilities.Transaction;
using PbiMcpServer.Capabilities.Partition;
using PbiMcpServer.Infrastructure.Configuration;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Robustness;
using PbiMcpServer.Infrastructure.Validation;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Abis;
using PbiMcpServer.Services.Analysis;
// Note: ArchitectDecisionGuidance removed in Phase 5 - not used in any capabilities
// using PbiMcpServer.Services.Architecture;
using PbiMcpServer.Services.Connection;
// Note: Alpha metadata services removed in Phase 6, but TomMetadataProvider is still needed (core service)
using PbiMcpServer.Services.Reporting;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Telemetry;
using PbiMcpServer.Services.Feedback;
using PbiMcpServer.Services.Guidance;
using PbiMcpServer.Services.Documentation.Validation;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Services.Trace;
using PbiMcpServer.Services.Transaction;
using PbiMcpServer.Services.Documentation.Analyzers;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Enrichment;
using PbiMcpServer.Services.Documentation.Orchestration;
using PbiMcpServer.Services.Documentation.Phases;
using PbiMcpServer.Services.Documentation.Metadata;
using PbiMcpServer.Services.Documentation;
using PbiMcpServer.Services.Documentation.Analysis;
using PbiMcpServer.Services.AI;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Capabilities.Reporting;
using PbiMcpServer.Capabilities.Graph;
using PbiMcpServer.Capabilities.Crystal;
using PbiMcpServer.Capabilities.V2;
using PbiMcpServer.Services.Graph;
using PbiMcpServer.Services.Crystal;
using PbiMcpServer.Services.V2;

namespace PbiMcpServer;

/// <summary>
/// ABIS Analyst & Architect Agent for Power BI Desktop
/// Specialized in analysis, recommendations, and architectural guidance.
/// Works alongside Maxim's Power BI MCP server (https://github.com/maxanatsko/pbi-desktop-mcp-public).
/// Claude Desktop can connect to via stdin/stdout.
/// This avoids all the cache permission issues by letting Claude Desktop manage the connection.
/// </summary>
class Program
{
    private static FileLogger? _logger;

    static async Task Main(string[] args)
    {
        // Ensure stdout/stdin use UTF-8 so non-ASCII characters (em-dash, smart quotes, etc.)
        // are not garbled by the system default code page (e.g. Windows-1252 on Western locales).
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.InputEncoding = System.Text.Encoding.UTF8;

        // Initialize logging
        // Log directory: %LOCALAPPDATA%\PbiMcpServer\Logs\
        _logger = new FileLogger();
        
        // Write debug log entry for startup if enabled
        DebugNdjsonLogger.Log("startup", "H1", "Program.cs:Main", "Server entry point", new { argsCount = args.Length });
        
        // Write log location to stderr so it's visible in Claude Desktop
        await Console.Error.WriteLineAsync($"═══════════════════════════════════════════════════════");
        await Console.Error.WriteLineAsync($"ABIS Analyst & Architect Agent for Power BI Desktop MCP Server Starting");
        await Console.Error.WriteLineAsync($"═══════════════════════════════════════════════════════");
        await Console.Error.WriteLineAsync($"Full log file: {_logger.LogFilePath}");
        await Console.Error.WriteLineAsync($"Errors/Warnings log: {_logger.ErrorsWarningsLogFilePath}");
        await Console.Error.WriteLineAsync($"═══════════════════════════════════════════════════════");
        
        try
        {
            await _logger.LogInfoAsync("═══════════════════════════════════════════════════════");
            await _logger.LogInfoAsync("ABIS Analyst & Architect Agent for Power BI Desktop MCP Server Starting");
            await _logger.LogInfoAsync("═══════════════════════════════════════════════════════");
            await _logger.LogInfoAsync($"Full log file: {_logger.LogFilePath}");
            await _logger.LogInfoAsync($"Errors/Warnings log: {_logger.ErrorsWarningsLogFilePath}");
            await _logger.LogInfoAsync($"Process ID: {Environment.ProcessId}");
            await _logger.LogInfoAsync($"Working Directory: {Environment.CurrentDirectory}");
            await _logger.LogInfoAsync($"Command Line Args: {string.Join(" ", args)}");
            
            // Default HTTP port for cross-MCP server communication (ABIS Core MCP integration)
            const int DefaultHttpPort = 8888;
            
            // Parse command-line arguments for HTTP server configuration
            int? httpPort = null;
            bool disableHttp = false;
            for (int i = 0; i < args.Length; i++)
            {
                if ((args[i] == "--http-port" || args[i] == "-p") && i + 1 < args.Length)
                {
                    if (int.TryParse(args[i + 1], out var port) && port > 0 && port < 65536)
                    {
                        httpPort = port;
                        await _logger.LogInfoAsync($"HTTP server port configured: {port}");
                    }
                    else
                    {
                        await _logger.LogWarningAsync($"Invalid HTTP port: {args[i + 1]}. Using default port {DefaultHttpPort}.");
                    }
                }
                else if (args[i] == "--no-http")
                {
                    disableHttp = true;
                    await _logger.LogInfoAsync("HTTP server disabled via --no-http flag");
                }
            }
            
            // Also check environment variable for HTTP port
            var envHttpPort = Environment.GetEnvironmentVariable("POWERBI_MCP_HTTP_PORT");
            if (httpPort == null && !string.IsNullOrEmpty(envHttpPort))
            {
                if (int.TryParse(envHttpPort, out var port) && port > 0 && port < 65536)
                {
                    httpPort = port;
                    await _logger.LogInfoAsync($"HTTP server port from environment: {port}");
                }
            }
            
            // Use default port if no custom port specified and HTTP not disabled
            if (httpPort == null && !disableHttp)
            {
                httpPort = DefaultHttpPort;
                await _logger.LogInfoAsync($"HTTP server using default port: {DefaultHttpPort}");
            }
            
            // MCP servers communicate via stdin/stdout
            var input = Console.In;
            var output = Console.Out;
            
            await _logger.LogInfoAsync("Setting up MCP server host (stdio transport)...");
            
            await _logger.LogInfoAsync("Initializing Power BI services...");
            
            // Register Power BI capabilities
            var portDiscovery = new PortDiscoveryService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: PortDiscoveryService | Status: OK");
            var tomManager = new TomConnectionManager();
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: TomConnectionManager | Status: OK");

            // Optional ABIS bridge wiring (standalone-first): bridge context is used only when available.
            CurrentWorkspaceService? currentWorkspaceService = null;
            AbisBridgeClient? startupBridgeClient = null;
            var bridgeAvailableAtStartup = false;
            var bridgeUrl = Environment.GetEnvironmentVariable("ABIS_MCP_BRIDGE_URL") ?? "http://127.0.0.1:8765";
            try
            {
                // Health probe uses a short timeout; the operational client uses the full 30-second
                // timeout required by bulk-resolve and enrich-nodes calls over large graphs.
                var probeHttpClient = new HttpClient
                {
                    BaseAddress = new Uri(bridgeUrl),
                    Timeout = TimeSpan.FromSeconds(3)
                };
                var probeClient = new AbisBridgeClient(probeHttpClient, fileLogger: _logger);
                var bridgeHealth = await probeClient.CheckHealthAsync(CancellationToken.None);
                if (bridgeHealth.Success)
                {
                    bridgeAvailableAtStartup = true;
                    var operationalHttpClient = new HttpClient
                    {
                        BaseAddress = new Uri(bridgeUrl),
                        Timeout = AutodocConstants.BridgeHttpTimeout,
                    };
                    startupBridgeClient = new AbisBridgeClient(operationalHttpClient, fileLogger: _logger);
                    currentWorkspaceService = new CurrentWorkspaceService(startupBridgeClient);
                    await _logger.LogInfoAsync($"ABIS bridge available at {bridgeUrl} - workspace auto-resolve enabled");
                }
                else
                {
                    await _logger.LogWarningAsync($"ABIS bridge unavailable at startup ({bridgeUrl}) - running in standalone TOM mode");
                }
            }
            catch (Exception ex)
            {
                await _logger.LogWarningAsync($"Bridge probe failed at {bridgeUrl} - running in standalone TOM mode. {ex.Message}");
            }

            var reportPathResolver = new ReportPathResolver(currentWorkspaceService);
            
            // Create the MCP server host with logging, connection manager, and port discovery
            var server = new McpServerHost(
                input,
                output,
                _logger,
                tomManager,
                portDiscovery,
                prerequisiteLogger: null,
                agentConfigService: null,
                currentWorkspaceService: currentWorkspaceService);
            
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: McpServerHost | Status: OK");
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: TomConnectionManager | Status: OK");
            var metadataProvider = new TomMetadataProvider(tomManager, portDiscovery, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: TomMetadataProvider | Status: OK");
            
            // Initialize DMV Query Service for VertiPaq analysis
            var dmvQueryService = new DmvQueryService(tomManager, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: DmvQueryService | Status: OK");
            var daxQueryService = new DaxQueryService(tomManager, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: DaxQueryService | Status: OK");
            
            // Register metadata registry services (Alpha)
            // Note: ModelBimSerializationService kept - needed for model.bim serialization
            var bimSerializer = new ModelBimSerializationService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelBimSerializationService | Status: OK");
            var keyResolver = new ModelKeyResolverService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelKeyResolverService | Status: OK");
            var metadataStorage = new ModelMetadataStorageService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelMetadataStorageService | Status: OK");
            var metadataCoordinator = new ModelMetadataCoordinator(bimSerializer, keyResolver, metadataStorage, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelMetadataCoordinator | Status: OK");
            
            // Initialize ABIS Rules Integration services (Phase 5 + Phase 7)
            var healthStateService = new ModelHealthStateService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelHealthStateService | Status: OK");
            var writeLeaseService = new WriteLeaseService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: WriteLeaseService | Status: OK");
            
            // Initialize built-in architectural rules services (Phase 1)
            var riskClassifier = new TableRiskClassifier();
            var builtInRulesService = new BuiltInArchitecturalRulesService(healthStateService, riskClassifier, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: BuiltInArchitecturalRulesService | Status: OK");
            
            // Initialize unified rule validation service (Phase 2)
            var unifiedRuleValidationService = new UnifiedRuleValidationService(builtInRulesService, logger: _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: UnifiedRuleValidationService | Status: OK");
            
            var modelOperations = new ModelOperationsService(tomManager, portDiscovery, _logger, healthStateService, writeLeaseService, metadataProvider);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelOperationsService | Status: OK");
            var traceService = new TraceService(modelOperations);
            var transactionService = new TransactionService(modelOperations);
            // Note: Validators removed - basic parameter validation inlined, rely on TOM for business rules
            var daxValidator = new DaxExpressionValidator();
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: DaxExpressionValidator | Status: OK");
            var modelStateCache = new ModelStateCache(modelOperations);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelStateCache | Status: OK");
            var abisWriteRulesValidator = new AbisWriteRulesValidator();
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: AbisWriteRulesValidator | Status: OK");
            // Note: DaxAutoFixService removed in Phase 5 - replaced with direct SaveChangesAsync (robustness kernel handles retries)
            // var daxAutoFixService = new DaxAutoFixService(modelOperations, abisRulesService, _logger);
            // Note: SafetyLayer removed - simplified to direct execution
            
            // Initialize production-ready architecture components
            // Note: TableExpressionGenerator removed - only pure DAX expressions are supported now
            // Note: ModelingEngine removed - replaced with direct TOM operations + robustness kernel
            
            // Initialize Power Query M services
            var powerQueryMService = new PowerQueryMService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: PowerQueryMService | Status: OK");
            // Note: PowerQueryPBIPService removed - PBIP support removed (runtime-only model)
            var mashupQueryService = new MashupQueryService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: MashupQueryService | Status: OK");
            var prerequisiteCaptureService = new PrerequisiteCaptureService(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: PrerequisiteCaptureService | Status: OK");
            

            // Initialize Complementary Server Detector
            var complementaryServerDetector = new ComplementaryServerDetector(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ComplementaryServerDetector | Status: OK");
            
            // Initialize Robustness Kernel components for Partition services
            var desktopSessionGuard = new DesktopSessionGuard(tomManager, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: DesktopSessionGuard | Status: OK");
            var singleWriterGate = new SingleWriterGate(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: SingleWriterGate | Status: OK");
            var saveChangesPolicy = new SaveChangesPolicy(_logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: SaveChangesPolicy | Status: OK");
            
            // Initialize Partition services
            var partitionService = new PartitionService(modelOperations, desktopSessionGuard, singleWriterGate, saveChangesPolicy, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: PartitionService | Status: OK");
            var namedExpressionService = new NamedExpressionService(modelOperations, desktopSessionGuard, singleWriterGate, saveChangesPolicy, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: NamedExpressionService | Status: OK");
            
            // Note: ArchitectDecisionGuidance removed in Phase 5 - not used in any capabilities
            // var architectDecisionGuidance = new ArchitectDecisionGuidance(_logger);
            
            await _logger.LogInfoAsync("Registering MCP capabilities...");
            
            // Initialize CapabilityMetadataService for capability discovery
            var capabilityMetadataService = new CapabilityMetadataService();
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: CapabilityMetadataService | Status: OK");
            
            server.RegisterCapability(new ModelListPorts(portDiscovery, _logger));
            // NOTE: CurrentWorkspaceService will be injected later via UpdateModelConnectService
            // This allows ModelConnect to work before ABIS services are initialized
            server.RegisterCapability(new ModelListCapabilities(capabilityMetadataService, _logger));
            server.RegisterCapability(new ModelGetMeasure(metadataProvider, _logger));
            server.RegisterCapability(new ModelGetTableExpression(tomManager, _logger));
            server.RegisterCapability(new ModelGetDescriptions(metadataProvider, _logger));
            server.RegisterCapability(new ModelGetFormatStrings(metadataProvider, _logger));
            server.RegisterCapability(new ModelGetDisplayFolders(metadataProvider, _logger));
            server.RegisterCapability(new ModelListPowerQueryExpressions(metadataProvider, complementaryServerDetector, _logger));
            server.RegisterCapability(new ModelListSourceTables(metadataProvider, tomManager, _logger));
            server.RegisterCapability(new PbiConnect(tomManager, portDiscovery, modelOperations, _logger));
            // Kept for backward-compatibility: abis-core calls connect_model via abis_pbi_jumpstart
            server.RegisterCapability(new ModelConnect(tomManager, metadataProvider, portDiscovery, currentWorkspaceService, _logger));
            server.RegisterCapability(new PbiRead(modelOperations, dmvQueryService, metadataProvider, modelStateCache, _logger));
            server.RegisterCapability(new PbiWriteTable(modelOperations, modelStateCache, abisWriteRulesValidator, partitionService, _logger));
            server.RegisterCapability(new PbiWriteMeasure(modelOperations, daxValidator, modelStateCache, _logger));
            server.RegisterCapability(new PbiWriteRelationship(modelOperations, modelStateCache, _logger));
            // Note: PowerQueryPBIPService removed - PBIP support removed (runtime-only model)
            // Note: SafetyLayer removed - simplified to direct execution
            
            // Register schema inspector (used by refresh and create operations for consistent schema state)
            var schemaInspector = new PowerQuerySchemaInspector(modelOperations, _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: PowerQuerySchemaInspector | Status: OK");
            
            
            // Table classification service - kept for internal use by other features (not exposed as capability)
            var tableClassificationService = new PbiMcpServer.Services.Analysis.TableClassificationService();
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: TableClassificationService | Status: OK (internal use only)");
            // REMOVED: ModelClassifyTables capability - deprecated and moved to ABIS Core MCP

            // Grain analysis service - kept for internal use by other features (not exposed as capability)
            var grainAnalysisService = new GrainAnalysisService(
                daxQueryService,
                dmvQueryService,
                tableClassificationService,
                tomManager,
                metadataProvider,
                _logger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: GrainAnalysisService | Status: OK (internal use only)");
            // REMOVED: ModelAnalyzeGrain capability - deprecated and moved to ABIS Core MCP
            
            // Initialize Gap Analysis services
            var telemetryService = new TelemetryService();
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: TelemetryService | Status: OK");
            var priorityCalculator = new PriorityCalculator();
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: PriorityCalculator | Status: OK");
            var gapAnalysisService = new ModelGapAnalysisService(priorityCalculator);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelGapAnalysisService | Status: OK");
            var feedbackService = new FeedbackService(telemetryService);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: FeedbackService | Status: OK");
            
            // Initialize Autodoc services (refactored architecture)
            await _logger.LogInfoAsync("Initializing Autodoc services (refactored architecture)...");
            
            // Analyzers
            var businessMetadataProviderLogger = new FileLoggerExtensionsLogger<BusinessMetadataProvider>(_logger);
            var businessMetadataProvider = new BusinessMetadataProvider(logger: businessMetadataProviderLogger);
            var tableAnalyzerLogger = new FileLoggerExtensionsLogger<TableAnalyzer>(_logger);
            var tableAnalyzer = new TableAnalyzer(businessMetadataProvider, tableAnalyzerLogger, tableClassificationService);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: TableAnalyzer (with TableClassificationService) | Status: OK");

            // Context persistence for autodoc
            var autodocOutputDirectoryService = new AutodocOutputDirectoryService();
            var analysisContextPersistence = new AnalysisContextPersistence(autodocOutputDirectoryService);
            var descriptionsPersistence = new DescriptionsPersistence(autodocOutputDirectoryService);
            var relationshipPersistence = new RelationshipPersistence(autodocOutputDirectoryService);
            var measureDependenciesPersistence = new MeasureDependenciesPersistence(autodocOutputDirectoryService);

            // Description generation service for pattern-based descriptions (columns, measures)
            var descriptionGenerationLogger = new FileLoggerExtensionsLogger<DescriptionGenerationService>(_logger);
            var descriptionGenerationService = new DescriptionGenerationService(descriptionGenerationLogger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: DescriptionGenerationService | Status: OK");

            // Description enhancement service for rich table descriptions
            var descriptionEnhancementLogger = new FileLoggerExtensionsLogger<DescriptionEnhancementService>(_logger);
            var descriptionEnhancementService = new DescriptionEnhancementService(tableAnalyzer, businessMetadataProvider, analysisContextPersistence, descriptionsPersistence, descriptionGenerationService, descriptionEnhancementLogger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: DescriptionEnhancementService | Status: OK");
            var measureAnalyzerLogger = new FileLoggerExtensionsLogger<MeasureAnalyzer>(_logger);
            var measureAnalyzer = new MeasureAnalyzer(measureAnalyzerLogger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: MeasureAnalyzer | Status: OK");
            var relationshipAnalyzerLogger = new FileLoggerExtensionsLogger<RelationshipAnalyzer>(_logger);
            var relationshipAnalyzer = new RelationshipAnalyzer(relationshipAnalyzerLogger);
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: RelationshipAnalyzer | Status: OK");

            var graphHintCatalog = new GraphHintCatalog();
            var graphInferenceService = new GraphInferenceService(new JsonTreeWalker(), new HintEngine());
            // Crystal tools disabled 2026-07-05 (not deleted, just unregistered below): the Crystal
            // sidecar dependency (127.0.0.1:5180) isn't available/maintained in this environment right
            // now, so crystal_inspect/crystal_to_graph only ever error. See MCP_LIVE_MODEL_AUDIT.md
            // ("Not exercised") for context. Re-enable by uncommenting this block and the two
            // RegisterCapability calls below once a Crystal sidecar is available again.
            // var crystalSidecarHttpClient = new HttpClient
            // {
            //     BaseAddress = new Uri("http://127.0.0.1:5180"),
            //     Timeout = TimeSpan.FromSeconds(30)
            // };
            // var crystalSidecarClient = new CrystalSidecarClient(crystalSidecarHttpClient);
            // await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: CrystalSidecarClient | Status: OK");
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: GraphInferenceService | Status: OK");

            server.RegisterCapability(new ReportJsonCapability(reportPathResolver, _logger));
            server.RegisterCapability(new ReportDecodeCapability(reportPathResolver, _logger));
            server.RegisterCapability(new ReportPbirToLegacyCapability(reportPathResolver, _logger));
            server.RegisterCapability(new PbiMcpServer.Capabilities.Reporting.ModelAnalyzeReport(reportPathResolver, new PbiMcpServer.Services.Reporting.ReportJsonAnalyzer(), _logger));
            server.RegisterCapability(new PbiMcpServer.Capabilities.Reporting.Theme.ModelThemeValidate(_logger));

            // Reporting CRUD capabilities: a scoped, flagged exception to the Runtime-Only Architecture
            // Refactor (see MCP_CAPABILITIES.md). Default off; report_write_page/report_rollback are not
            // registered at all unless REPORTING_CRUD_ENABLED=true.
            var reportingCrudFlags = ReportingFeatureFlags.FromEnvironment();
            if (reportingCrudFlags.ReportingCrudEnabled)
            {
                var reportSnapshotService = new PbiMcpServer.Services.Reporting.Write.ReportSnapshotService(_logger);
                var desktopReportLockDetector = new PbiMcpServer.Services.Reporting.Write.DesktopReportLockDetector(portDiscovery, _logger);
                var fieldReferenceResolver = new PbiMcpServer.Services.Reporting.Write.FieldReferenceResolver(modelStateCache);
                var reportWriteValidator = new PbiMcpServer.Services.Reporting.Write.ReportWriteValidator(new PbiMcpServer.Services.Reporting.ReportJsonAnalyzer());
                server.RegisterCapability(new PbiMcpServer.Capabilities.Reporting.Write.ReportWritePage(
                    reportPathResolver, fieldReferenceResolver, reportSnapshotService, desktopReportLockDetector, reportWriteValidator, _logger));
                server.RegisterCapability(new PbiMcpServer.Capabilities.Reporting.Write.ReportRollback(
                    reportPathResolver, reportSnapshotService, desktopReportLockDetector, _logger));
                await _logger.LogInfoAsync("Reporting CRUD enabled: report_write_page, report_rollback registered.");
            }
            else
            {
                await _logger.LogInfoAsync("Reporting CRUD disabled (set REPORTING_CRUD_ENABLED=true to enable report_write_page/report_rollback)");
            }

            server.RegisterCapability(new GraphInfer(graphInferenceService, graphHintCatalog));
            server.RegisterCapability(new GraphInferHints(new JsonTreeWalker(), server));
            server.RegisterCapability(new GraphQueryLineage(graphInferenceService, graphHintCatalog));
            // server.RegisterCapability(new CrystalInspect(crystalSidecarClient));
            // server.RegisterCapability(new CrystalToGraph(crystalSidecarClient, graphInferenceService, graphHintCatalog));
            // Pre-warm the theme schema in background so the first theme_validate call is instant.
            _ = Task.Run(() =>
            {
                try { PbiMcpServer.Services.ThemeValidation.ThemeSchemaLoader.GetSchema(); }
                catch { /* warmup failure is non-fatal; the tool itself will surface the error */ }
            });
            // ABIS-dependent planning/reporting/autodoc services are intentionally removed in standalone mode.
            server.RegisterCapability(new SubmitGapAnalysisFeedback(feedbackService));

            // DMV Query Capability for VertiPaq Analysis
            server.RegisterCapability(new RunDax(daxQueryService, tomManager, _logger));
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: run_dax | Status: OK");
            server.RegisterCapability(new ProfileColumns(daxQueryService, _logger));
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: pbi_profile_columns | Status: OK");
            
            // Register test fixture verification capability (DAX Test Suite v2.0 Migration)
            server.RegisterCapability(new ModelVerifyTestFixtures(metadataProvider, _logger));
            await _logger.LogInfoAsync($"[SERVICE_CREATION] Agent: abis | Service: ModelVerifyTestFixtures | Status: OK");
            
            // Register write capabilities for tables (simplified - direct TOM operations + robustness kernel)
            // Note: SafetyLayer removed - simplified to direct execution
            server.RegisterCapability(new ModelTableMarkDate(modelOperations, _logger));
            // Note: DaxAutoFixService removed in Phase 5 - replaced with direct SaveChangesAsync (robustness kernel handles retries)
            server.RegisterCapability(new ModelUpdateTableExpression(modelOperations, daxValidator, unifiedRuleValidationService, _logger));
            
            // Register write capabilities for columns
            server.RegisterCapability(new ModelColumnCreate(modelOperations, unifiedRuleValidationService, _logger));
            server.RegisterCapability(new ModelColumnUpdate(modelOperations, unifiedRuleValidationService, _logger));
            server.RegisterCapability(new ModelColumnDelete(modelOperations, unifiedRuleValidationService, _logger));
            
            // Register write capabilities for measures
            // Note: DaxAutoFixService removed in Phase 5 - replaced with direct SaveChangesAsync (robustness kernel handles retries)
            server.RegisterCapability(new ModelMeasureDelete(modelOperations, unifiedRuleValidationService, _logger));
            server.RegisterCapability(new ModelMeasureSetFormat(modelOperations, _logger));
            server.RegisterCapability(new ModelMeasureMove(modelOperations, _logger));
            
            // Register write capability for descriptions (standalone tool requiring user confirmation)
            // Uses DescriptionsPersistence for separate descriptions file (decoupled from AnalysisContext)
            server.RegisterCapability(new PbiMcpServer.Capabilities.Write.Description.ModelWriteDescriptions(modelOperations, tomManager, descriptionsPersistence, _logger));

            // Register write capabilities for relationships
            server.RegisterCapability(new ModelRelationshipUpdate(modelOperations, partitionService, _logger));
            server.RegisterCapability(new ModelRelationshipDelete(modelOperations, partitionService, unifiedRuleValidationService, _logger));
            server.RegisterCapability(new ModelRelationshipFind(modelOperations, _logger));
            server.RegisterCapability(new ModelRelationshipActivate(modelOperations, _logger));
            server.RegisterCapability(new ModelRelationshipDeactivate(modelOperations, _logger));
            
            // Register partition capabilities (Phase A: Foundation - Read & Refresh)
            server.RegisterCapability(new ModelListPartitions(partitionService, _logger));
            server.RegisterCapability(new ModelGetPartitionExpression(partitionService, _logger));
            // ModelRefreshTable is schema-aware - blocks refresh on pending Power Query schema
            // ModelRefreshModel refreshes all partitions (equivalent to "Update schema and data" button)
            // Useful after creating multiple Power Query tables to trigger full model refresh
            server.RegisterCapability(new ModelRefreshModel(partitionService, schemaInspector, _logger));
            
            // Register NamedExpression capabilities (Phase B: Shared M)
            server.RegisterCapability(new ModelListNamedExpressions(namedExpressionService, _logger));
            server.RegisterCapability(new ModelGetNamedExpression(namedExpressionService, _logger));
            server.RegisterCapability(new ModelCreateNamedExpression(namedExpressionService, _logger));
            server.RegisterCapability(new ModelUpdateNamedExpression(namedExpressionService, _logger));
            server.RegisterCapability(new ModelDeleteNamedExpression(namedExpressionService, _logger));

            // Security role and RLS capabilities
            server.RegisterCapability(new ModelSecurityRoleList(modelOperations, _logger));
            server.RegisterCapability(new ModelSecurityRoleCreate(modelOperations, _logger));
            server.RegisterCapability(new ModelSecurityRoleUpdate(modelOperations, _logger));
            server.RegisterCapability(new ModelSecurityRoleDelete(modelOperations, _logger));
            server.RegisterCapability(new ModelSecurityRoleSetFilter(modelOperations, _logger));
            server.RegisterCapability(new ModelSecurityRoleRemoveFilter(modelOperations, _logger));

            // TMDL / TMSL export and import capabilities
            server.RegisterCapability(new ModelExportTmdl(modelOperations, bimSerializer, currentWorkspaceService, autodocOutputDirectoryService, _logger));
            server.RegisterCapability(new ModelExportTmsl(modelOperations, _logger));
            server.RegisterCapability(new ModelExportBim(modelOperations, _logger));
            server.RegisterCapability(new ModelTmdlToBim(_logger));
            server.RegisterCapability(new ModelExportTmdlFolder(modelOperations, currentWorkspaceService, autodocOutputDirectoryService, _logger));
            server.RegisterCapability(new ModelImportTmdlFolder(modelOperations, _logger));

            // Perspective capabilities
            server.RegisterCapability(new ModelPerspectiveList(modelOperations, _logger));
            server.RegisterCapability(new ModelPerspectiveCreate(modelOperations, _logger));
            server.RegisterCapability(new ModelPerspectiveDelete(modelOperations, _logger));
            server.RegisterCapability(new ModelPerspectiveUpdate(modelOperations, _logger));
            server.RegisterCapability(new ModelPerspectiveAddMembers(modelOperations, _logger));
            server.RegisterCapability(new ModelPerspectiveRemoveMembers(modelOperations, _logger));

            // Culture and translation capabilities
            server.RegisterCapability(new ModelCultureList(modelOperations, _logger));
            server.RegisterCapability(new ModelCultureCreate(modelOperations, _logger));
            server.RegisterCapability(new ModelCultureDelete(modelOperations, _logger));
            server.RegisterCapability(new ModelTranslationSet(modelOperations, _logger));
            server.RegisterCapability(new ModelTranslationGet(modelOperations, _logger));
            server.RegisterCapability(new ModelTranslationList(modelOperations, _logger));

            // Hierarchy capabilities
            server.RegisterCapability(new ModelHierarchyList(modelOperations, _logger));
            server.RegisterCapability(new ModelHierarchyCreate(modelOperations, _logger));
            server.RegisterCapability(new ModelHierarchyUpdate(modelOperations, _logger));
            server.RegisterCapability(new ModelHierarchyDelete(modelOperations, _logger));
            server.RegisterCapability(new ModelHierarchyAddLevel(modelOperations, _logger));
            server.RegisterCapability(new ModelHierarchyRemoveLevel(modelOperations, _logger));
            server.RegisterCapability(new ModelHierarchyReorderLevels(modelOperations, _logger));

            // Trace capabilities
            server.RegisterCapability(new ModelTraceStart(traceService, _logger));
            server.RegisterCapability(new ModelTraceStop(traceService, _logger));
            server.RegisterCapability(new ModelTraceFetch(traceService, _logger));
            server.RegisterCapability(new ModelTraceExport(traceService, _logger));

            // Transaction capabilities
            server.RegisterCapability(new ModelTransactionBegin(transactionService, _logger));
            server.RegisterCapability(new ModelTransactionCommit(transactionService, _logger));
            server.RegisterCapability(new ModelTransactionRollback(transactionService, _logger));
            server.RegisterCapability(new ModelTransactionStatus(transactionService, _logger));

            // Sidecar-exclusive analysis and orchestration tools
            server.RegisterCapability(new ModelDiff(modelOperations, bimSerializer, currentWorkspaceService, autodocOutputDirectoryService, _logger));
            var bpaRulesService = new DaxBpaRulesService();
            var bpaEvaluator = new DaxBpaRuleEvaluator();
            IBpaSuggestionEnrichmentService? bpaSuggestionEnrichment = null;
            AbisGraphAnalyticsEnrichmentService? abisGraphAnalyticsEnrichment = null;
            if (bridgeAvailableAtStartup && startupBridgeClient != null && currentWorkspaceService != null)
            {
                bpaSuggestionEnrichment = new BpaSuggestionEnrichmentService(
                    startupBridgeClient,
                    currentWorkspaceService);
                abisGraphAnalyticsEnrichment = new AbisGraphAnalyticsEnrichmentService(
                    startupBridgeClient,
                    currentWorkspaceService,
                    dmvQueryService,
                    daxQueryService,
                    tomManager,
                    tableClassificationService,
                    bpaRulesService,
                    bpaEvaluator,
                    bpaSuggestionEnrichment,
                    autodocOutputDirectoryService);
            }
            server.RegisterCapability(new ModelAnalyzeBestPractices(
                tomManager,
                bpaRulesService,
                bpaEvaluator,
                bpaSuggestionEnrichment,
                _logger));
            if (abisGraphAnalyticsEnrichment != null)
                server.RegisterCapability(new ModelEnrichAbisGraph(abisGraphAnalyticsEnrichment, _logger));
            
            // Register Reporting Stream capabilities (feature flag protected)
            var featureFlags = ReportingFeatureFlags.FromEnvironment();
            if (featureFlags.ReportingStreamEnabled)
            {
                await _logger.LogWarningAsync("Reporting Stream requested but disabled: report layout support has been removed. No reporting stream capabilities registered.");
            }
            else
            {
                await _logger.LogInfoAsync("Reporting Stream disabled (set REPORTING_STREAM_ENABLED=true to enable)");
            }
            
            await _logger.LogInfoAsync("Registered capabilities:");
            await _logger.LogInfoAsync("  - model.listPorts (list_ports)");
            await _logger.LogInfoAsync("  - model.connect (connect_model)");
            await _logger.LogInfoAsync("  - model.testConnection (test_connection)");
            await _logger.LogInfoAsync("  - model.info (model_info)");
            await _logger.LogInfoAsync("  - model.listTables (list_tables)");
            await _logger.LogInfoAsync("  - model.listColumns (list_columns)");
            await _logger.LogInfoAsync("  - model.listMeasures (list_measures)");
            await _logger.LogInfoAsync("  - model.getMeasure (get_measure)");
            await _logger.LogInfoAsync("  - model.getTableExpression (get_table_expression)");
            await _logger.LogInfoAsync("  - model.listRelationships (list_relationships)");
            await _logger.LogInfoAsync("  - model.getDescriptions (get_descriptions)");
            await _logger.LogInfoAsync("  - model.getFormatStrings (get_format_strings)");
            await _logger.LogInfoAsync("  - model.getDisplayFolders (get_display_folders)");
            await _logger.LogInfoAsync("  - model.listPowerQueryExpressions (list_powerquery_expressions)");
            await _logger.LogInfoAsync("  - model.getPowerQueryExpression (get_powerquery_expression)");
            await _logger.LogInfoAsync("  - model.validatePowerQueryExpression (validate_powerquery_expression)");
            await _logger.LogInfoAsync("  - model.updatePowerQueryExpression (update_powerquery_expression)");
            await _logger.LogInfoAsync("  - model.deletePowerQueryTable (delete_powerquery_table)");
            await _logger.LogInfoAsync("  - model.partitionList (partition_list)");
            await _logger.LogInfoAsync("  - model.partitionGet (partition_get)");
            await _logger.LogInfoAsync("  - model.partitionGetExpression (partition_get_expression)");
            await _logger.LogInfoAsync("  - model.partitionRefresh (partition_refresh)");
            await _logger.LogInfoAsync("  - model.tableRefresh (table_refresh)");
            await _logger.LogInfoAsync("  - model.refresh (model_refresh)");
            await _logger.LogInfoAsync("  - model.namedExpressionList (namedexpression_list)");
            await _logger.LogInfoAsync("  - model.namedExpressionGet (namedexpression_get)");
            await _logger.LogInfoAsync("  - model.namedExpressionCreate (namedexpression_create)");
            await _logger.LogInfoAsync("  - model.namedExpressionUpdate (namedexpression_update)");
            await _logger.LogInfoAsync("  - model.namedExpressionDelete (namedexpression_delete)");
            // Note: PBIP and report.json capabilities removed - runtime-only model, no file IO
            await _logger.LogInfoAsync("  - model.jsonTranslation (json_translation)");
            await _logger.LogInfoAsync("  - model.tableUpdate (table_update)");
            await _logger.LogInfoAsync("  - model.tableDelete (table_delete)");
            await _logger.LogInfoAsync("  - model.tableMarkDate (table_mark_date)");
            await _logger.LogInfoAsync("  - model.tableUpdateExpression (table_update_expression)");
            await _logger.LogInfoAsync("  - model.columnCreate (column_create)");
            await _logger.LogInfoAsync("  - model.columnUpdate (column_update)");
            await _logger.LogInfoAsync("  - model.columnDelete (column_delete)");
            await _logger.LogInfoAsync("  - model.measureCreate (measure_create)");
            await _logger.LogInfoAsync("  - model.measureUpdate (measure_update)");
            await _logger.LogInfoAsync("  - model.measureDelete (measure_delete)");
            await _logger.LogInfoAsync("  - model.measureSetFormat (measure_set_format)");
            await _logger.LogInfoAsync("  - model.relationshipCreate (relationship_create)");
            await _logger.LogInfoAsync("  - model.relationshipUpdate (relationship_update)");
            await _logger.LogInfoAsync("  - model.relationshipDelete (relationship_delete)");
            await _logger.LogInfoAsync("═══════════════════════════════════════════════════════");
            await _logger.LogInfoAsync("MCP Server ready - waiting for Claude Desktop connection...");
            await _logger.LogInfoAsync("═══════════════════════════════════════════════════════");
            
            // Also write to stderr for visibility
            await Console.Error.WriteLineAsync("MCP Server ready - waiting for requests from Claude Desktop...");
            
            // Start HTTP server if port is configured
            HttpMcpServer? httpServer = null;
            if (httpPort.HasValue)
            {
                try
                {
                    var allowedOrigins = HttpMcpServer.ParseAllowedOrigins(
                        Environment.GetEnvironmentVariable(HttpMcpServer.AllowedOriginsEnvironmentVariable));
                    if (allowedOrigins.Count > 0)
                        await _logger.LogInfoAsync($"HTTP server allows web origins: {string.Join(", ", allowedOrigins)}");
                    httpServer = new HttpMcpServer(server, httpPort.Value, _logger, allowedOrigins);
                    await httpServer.StartAsync();
                    await Console.Error.WriteLineAsync($"HTTP MCP endpoint: http://127.0.0.1:{httpPort.Value}");
                }
                catch (Exception ex)
                {
                    await _logger.LogErrorAsync($"Failed to start HTTP server: {ex.Message}", ex);
                    await Console.Error.WriteLineAsync($"Warning: HTTP server failed to start: {ex.Message}");
                    // Continue without HTTP - stdio still works
                    httpServer = null; // It never ran, so there is nothing to stop at shutdown
                }
            }
            
            // Run the server (this will block until Claude Desktop disconnects)
            await server.RunAsync(CancellationToken.None);
            
            // Stop HTTP server if it was started
            if (httpServer != null)
            {
                await httpServer.StopAsync();
                httpServer.Dispose();
            }
            
            await _logger.LogInfoAsync("═══════════════════════════════════════════════════════");
            await _logger.LogInfoAsync("MCP Server shutting down (Claude Desktop disconnected)");
            await _logger.LogInfoAsync("═══════════════════════════════════════════════════════");
        }
        catch (Exception ex)
        {
            // Log to file
            if (_logger != null)
            {
                await _logger.LogErrorAsync("Fatal error in MCP Server", ex);
            }
            
            // Write errors to stderr so Claude Desktop can see them
            await Console.Error.WriteLineAsync($"MCP Server Error: {ex.Message}");
            await Console.Error.WriteLineAsync(ex.StackTrace ?? "");
            
            // Also log the log file locations
            if (_logger != null)
            {
                await Console.Error.WriteLineAsync($"Full log file: {_logger.LogFilePath}");
                await Console.Error.WriteLineAsync($"Errors/Warnings log: {_logger.ErrorsWarningsLogFilePath}");
            }
            
            Environment.Exit(1);
        }
    }
}

