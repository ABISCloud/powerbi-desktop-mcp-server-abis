using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Validation;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Read.Validation;

/// <summary>
/// Internal test suite for DAX validation - runs comprehensive validation tests
/// Tests TOM-based validation (authoritative), context-aware validation, return types, context transitions, and edge cases
/// 
/// Key Principle: TOM is the authority for DAX validation. This test suite verifies that:
/// 1. Valid nested functions (like CALENDAR(DATE(...), DATE(...))) are accepted by TOM
/// 2. Context-aware validation works correctly (measure vs column vs table)
/// 3. Return type enforcement is correct
/// 4. TOM errors are properly surfaced
/// </summary>
public class ModelDaxValidationTestSuite
{
    private readonly IModelOperations _modelOperations;
    private readonly DaxExpressionValidator _daxValidator;
    private readonly FileLogger? _logger;

    public ModelDaxValidationTestSuite(
        IModelOperations modelOperations,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _daxValidator = new DaxExpressionValidator();
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            var testResults = new List<TestResult>();
            Model? model = null;
            bool modelConnected = false;

            try
            {
                _modelOperations.EnsureConnected();
                model = _modelOperations.GetModel();
                modelConnected = true;
            }
            catch (InvalidOperationException)
            {
                // Model not connected - tests will be skipped
                modelConnected = false;
            }

            // Define test cases
            var testCases = new List<TestCase>
            {
                // Test Suite 0.1: Valid Nested Functions (Critical)
                new TestCase("0.1.1", "CALENDAR with nested DATE", "CALENDAR(DATE(2024,1,1), DATE(2024,12,31))", DaxValidationType.TableExpression, ExpectedResult.ShouldPass, "Critical: Regex validation fails on this, TOM accepts it"),
                new TestCase("0.1.2", "DATATABLE with nested DATE", "DATATABLE(\"ID\", INTEGER, \"Date\", DATETIME, {{1, DATE(2024,1,1)}})", DaxValidationType.TableExpression, ExpectedResult.ShouldPass, "Critical: Nested DATE in DATATABLE"),
                new TestCase("0.1.3", "VAR/RETURN with nested DATE", "VAR x = DATE(2024,1,1) RETURN CALENDAR(x, DATE(2024,12,31))", DaxValidationType.TableExpression, ExpectedResult.ShouldPass, "Critical: Complex VAR/RETURN pattern"),
                new TestCase("0.1.4", "ADDCOLUMNS with nested functions", "ADDCOLUMNS(CALENDAR(DATE(2024,1,1), DATE(2024,12,31)), \"Year\", YEAR([Date]), \"Month\", MONTH([Date]))", DaxValidationType.TableExpression, ExpectedResult.ShouldPass, "Critical: Multiple nested function calls"),

                // Test Suite 1.1: Measure-Only Functions in Calculated Columns
                new TestCase("1.1.1", "SELECTEDVALUE in column", "SELECTEDVALUE(Sales[Amount])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "SELECTEDVALUE requires filter context, not available in row context"),
                new TestCase("1.1.2", "HASONEVALUE in column", "HASONEVALUE(Sales[ProductID])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "HASONEVALUE requires filter context"),
                new TestCase("1.1.3", "ISFILTERED in column", "ISFILTERED(Sales[Date])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "ISFILTERED requires filter context"),
                new TestCase("1.1.4", "ISCROSSFILTERED in column", "ISCROSSFILTERED(Sales[ProductID])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "ISCROSSFILTERED requires filter context"),
                new TestCase("1.1.5", "ISINSCOPE in column", "ISINSCOPE(Sales[ProductID])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "ISINSCOPE requires filter context"),

                // Test Suite 1.2: Row Context Functions in Measures
                new TestCase("1.2.1", "EARLIER in measure", "EARLIER(Sales[Amount])", DaxValidationType.Measure, ExpectedResult.ShouldFail, "EARLIER requires row context, not available in filter context"),
                new TestCase("1.2.2", "EARLIEST in measure", "EARLIEST(Sales[Amount])", DaxValidationType.Measure, ExpectedResult.ShouldFail, "EARLIEST requires row context"),

                // Test Suite 2.1: CALCULATE Context Transition
                new TestCase("2.1.1", "CALCULATE in measure", "CALCULATE(SUM(Sales[Amount]))", DaxValidationType.Measure, ExpectedResult.ShouldPass, "CALCULATE in measure is standard pattern"),
                new TestCase("2.1.2", "CALCULATE in column", "CALCULATE(SUM(Sales[Amount]))", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldPass, "CALCULATE in column is valid but row-by-row evaluation"),
                new TestCase("2.1.3", "SUM without CALCULATE in measure", "SUM(Sales[Amount])", DaxValidationType.Measure, ExpectedResult.ShouldPass, "SUM in measure without CALCULATE"),
                new TestCase("2.1.4", "SUM without CALCULATE in column", "SUM(Sales[Amount])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldPass, "SUM in column aggregates all rows"),

                // Test Suite 3.1-3.2: Relationship & Filter Propagation
                new TestCase("3.1.1", "USERELATIONSHIP in measure", "CALCULATE(SUM(Sales[Amount]), USERELATIONSHIP(Sales[ShipDate], Date[Date]))", DaxValidationType.Measure, ExpectedResult.ShouldPass, "USERELATIONSHIP valid in measures"),
                new TestCase("3.1.2", "USERELATIONSHIP in column", "CALCULATE(SUM(Sales[Amount]), USERELATIONSHIP(Sales[ShipDate], Date[Date]))", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "USERELATIONSHIP requires filter context"),
                new TestCase("3.1.3", "USERELATIONSHIP in table", "CALCULATE(SUM(Sales[Amount]), USERELATIONSHIP(Sales[ShipDate], Date[Date]))", DaxValidationType.TableExpression, ExpectedResult.ShouldFail, "USERELATIONSHIP not valid in table expressions"),
                new TestCase("3.2.1", "CROSSFILTER in measure", "CALCULATE(SUM(Sales[Amount]), CROSSFILTER(Sales[ProductID], Products[ProductID], NONE))", DaxValidationType.Measure, ExpectedResult.ShouldPass, "CROSSFILTER valid in measures"),
                new TestCase("3.2.2", "CROSSFILTER in column", "CALCULATE(SUM(Sales[Amount]), CROSSFILTER(Sales[ProductID], Products[ProductID], NONE))", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "CROSSFILTER requires filter context"),

                // Test Suite 4.1: Iterator Functions
                new TestCase("4.1.1", "SUMX in measure", "SUMX(FILTER(Sales, Sales[Amount] > 100), Sales[Amount] * Sales[Discount])", DaxValidationType.Measure, ExpectedResult.ShouldPass),
                new TestCase("4.1.2", "SUMX in column", "SUMX(FILTER(Sales, Sales[Amount] > 100), Sales[Amount] * Sales[Discount])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldPass),
                new TestCase("4.1.3", "AVERAGEX in measure", "AVERAGEX(Sales, Sales[Amount])", DaxValidationType.Measure, ExpectedResult.ShouldPass),
                new TestCase("4.1.4", "MINX in measure", "MINX(Sales, Sales[Amount])", DaxValidationType.Measure, ExpectedResult.ShouldPass),

                // Test Suite 5.1: Time Intelligence Functions
                new TestCase("5.1.1", "TOTALYTD in measure", "TOTALYTD(SUM(Sales[Amount]), Date[Date])", DaxValidationType.Measure, ExpectedResult.ShouldPassWithWarning),
                new TestCase("5.1.2", "DATESYTD in measure", "DATESYTD(Date[Date])", DaxValidationType.Measure, ExpectedResult.ShouldPassWithWarning),
                new TestCase("5.1.3", "SAMEPERIODLASTYEAR in measure", "SAMEPERIODLASTYEAR(Date[Date])", DaxValidationType.Measure, ExpectedResult.ShouldPassWithWarning),
                new TestCase("5.1.4", "DATEADD in measure", "DATEADD(Date[Date], -1, YEAR)", DaxValidationType.Measure, ExpectedResult.ShouldPassWithWarning),
                new TestCase("5.1.5", "TOTALYTD in column", "TOTALYTD(SUM(Sales[Amount]), Date[Date])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail),

                // Test Suite 6.1-6.3: Return Type Enforcement
                new TestCase("6.1.1", "FILTER in measure (invalid)", "FILTER(Sales, Sales[Amount] > 100)", DaxValidationType.Measure, ExpectedResult.ShouldFail, "Measures must return scalar, FILTER returns table"),
                new TestCase("6.1.2", "SUMMARIZE in measure (invalid)", "SUMMARIZE(Sales, Sales[ProductID])", DaxValidationType.Measure, ExpectedResult.ShouldFail, "Measures must return scalar, SUMMARIZE returns table"),
                new TestCase("6.1.3", "ADDCOLUMNS in measure (invalid)", "ADDCOLUMNS(Sales, \"Test\", 1)", DaxValidationType.Measure, ExpectedResult.ShouldFail, "Measures must return scalar, ADDCOLUMNS returns table"),
                new TestCase("6.2.1", "SUMMARIZE in column (invalid)", "SUMMARIZE(Sales, Sales[ProductID])", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "Columns must return scalar, SUMMARIZE returns table"),
                new TestCase("6.2.2", "FILTER in column (invalid)", "FILTER(Sales, Sales[Amount] > 100)", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldFail, "Columns must return scalar, FILTER returns table"),
                new TestCase("6.3.1", "CALENDAR (valid table)", "CALENDAR(DATE(2024,1,1), DATE(2024,12,31))", DaxValidationType.TableExpression, ExpectedResult.ShouldPass, "CALENDAR returns table - valid for table expressions"),
                new TestCase("6.3.2", "DATATABLE (valid table)", "DATATABLE(\"ID\", INTEGER, \"Value\", DOUBLE, {{1, 100.5}})", DaxValidationType.TableExpression, ExpectedResult.ShouldPass, "DATATABLE returns table - valid for table expressions"),
                new TestCase("6.3.3", "SUM in table (invalid)", "SUM(Sales[Amount])", DaxValidationType.TableExpression, ExpectedResult.ShouldFail, "Table expressions must return table, SUM returns scalar"),

                // Test Suite 7.1: Ambiguous Column References
                new TestCase("7.1.1", "Ambiguous column reference", "SUM(Amount)", DaxValidationType.Measure, ExpectedResult.ShouldFail, "Ambiguous column reference - must qualify with table name"),
                new TestCase("7.1.2", "Qualified column reference", "SUM(Sales[Amount])", DaxValidationType.Measure, ExpectedResult.ShouldPass, "Qualified column reference - valid"),

                // Test Suite 8.1: Measure References
                new TestCase("8.1.1", "Implicit measure", "SUM(Sales[Amount])", DaxValidationType.Measure, ExpectedResult.ShouldPass, "Implicit measure - valid"),
                new TestCase("8.1.2", "Explicit measure reference", "[Total Sales]", DaxValidationType.Measure, ExpectedResult.ShouldPass, "Explicit measure reference - valid"),

                // Test Suite 9.1: Valid DAX That May Error at Runtime
                new TestCase("9.1.1", "DIVIDE with potential zero", "DIVIDE(Sales[Amount], Sales[Quantity])", DaxValidationType.Measure, ExpectedResult.ShouldPass, "Valid DAX, may error at runtime if Quantity is 0"),

                // Test Suite 10.1: Performance Patterns
                new TestCase("10.1.1", "FILTER(ALL(...)) pattern", "CALCULATE(SUM(Sales[Amount]), FILTER(ALL(Sales), Sales[Amount] > 100))", DaxValidationType.Measure, ExpectedResult.ShouldPassWithWarning, "Performance warning: FILTER(ALL(...)) can be slow"),
                new TestCase("10.1.2", "CALCULATE in column", "CALCULATE(SUM(Sales[Amount]))", DaxValidationType.CalculatedColumn, ExpectedResult.ShouldPassWithWarning, "Performance warning: CALCULATE in column evaluates row-by-row"),
                new TestCase("10.1.3", "Nested iterators", "SUMX(Sales, AVERAGEX(Products, Products[Price]))", DaxValidationType.Measure, ExpectedResult.ShouldPassWithWarning, "Performance warning: Nested iterators can be slow")
            };

            // Run tests
            foreach (var testCase in testCases)
            {
                var testResult = await RunTestCaseAsync(testCase, model, modelConnected, cancellationToken);
                testResults.Add(testResult);
            }

            // Calculate summary
            var totalTests = testResults.Count;
            var passedTests = testResults.Count(r => r.Passed);
            var failedTests = testResults.Count(r => !r.Passed);
            var expectedFailures = testResults.Count(r => r.ExpectedResult == ExpectedResult.ShouldFail && !r.Passed);
            var unexpectedFailures = testResults.Count(r => r.ExpectedResult == ExpectedResult.ShouldPass && !r.Passed);
            var unexpectedPasses = testResults.Count(r => r.ExpectedResult == ExpectedResult.ShouldFail && r.Passed);
            var warningsIssued = testResults.Sum(r => r.WarningCount);

            return new
            {
                summary = new
                {
                    totalTests,
                    passedTests,
                    failedTests,
                    expectedFailures,
                    unexpectedFailures,
                    unexpectedPasses,
                    warningsIssued,
                    modelConnected,
                    validationMethod = modelConnected ? "TOM (Microsoft DAX Parser)" : "Syntactic Only (Model Not Connected)"
                },
                testResults = testResults.Select(r => new
                {
                    testId = r.TestId,
                    testName = r.TestName,
                    expression = r.Expression,
                    validationType = r.ValidationType.ToString(),
                    expectedResult = r.ExpectedResult.ToString(),
                    passed = r.Passed,
                    isValid = r.IsValid,
                    errors = r.Errors,
                    warnings = r.Warnings,
                    errorCount = r.ErrorCount,
                    warningCount = r.WarningCount,
                    validationMethod = r.ValidationMethod,
                    notes = r.Notes,
                    failureReason = r.FailureReason
                }).ToArray()
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to run DAX validation test suite: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to run DAX validation test suite: {ex.Message}", ex);
        }
    }

    private Task<TestResult> RunTestCaseAsync(TestCase testCase, Model? model, bool modelConnected, CancellationToken cancellationToken)
    {
        DaxValidationResult validationResult;
        string validationMethod;

        if (modelConnected && model != null)
        {
            try
            {
                validationResult = _daxValidator.ValidateWithTom(testCase.Expression, model, testCase.ValidationType);
                validationMethod = "TOM (Microsoft DAX Parser)";
            }
            catch (Exception ex)
            {
                // Fall back to syntactic validation
                validationResult = _daxValidator.Validate(testCase.Expression);
                validationMethod = "Syntactic Only (TOM Error)";
                validationResult.Warnings.Add($"TOM validation failed: {ex.Message}");
            }
        }
        else
        {
            // Model not connected - use syntactic validation only
            validationResult = _daxValidator.Validate(testCase.Expression);
            validationMethod = "Syntactic Only (Model Not Connected)";
            validationResult.Warnings.Add("Model not connected - using syntactic validation only. Some tests may not be accurate.");
        }

        // Determine if test passed based on expected result
        bool passed = false;
        string? failureReason = null;

        switch (testCase.ExpectedResult)
        {
            case ExpectedResult.ShouldPass:
                passed = validationResult.IsValid && validationResult.ErrorCount == 0;
                if (!passed)
                {
                    failureReason = $"Expected to pass but validation failed: {string.Join("; ", validationResult.Errors)}";
                }
                break;

            case ExpectedResult.ShouldFail:
                passed = !validationResult.IsValid || validationResult.ErrorCount > 0;
                if (!passed)
                {
                    failureReason = "Expected to fail but validation passed";
                }
                break;

            case ExpectedResult.ShouldPassWithWarning:
                passed = validationResult.IsValid && validationResult.ErrorCount == 0;
                if (!passed)
                {
                    failureReason = $"Expected to pass with warnings but validation failed: {string.Join("; ", validationResult.Errors)}";
                }
                // Note: Warnings are expected, so we don't fail if warnings are present
                break;
        }

        var result = new TestResult
        {
            TestId = testCase.TestId,
            TestName = testCase.TestName,
            Expression = testCase.Expression,
            ValidationType = testCase.ValidationType,
            ExpectedResult = testCase.ExpectedResult,
            Passed = passed,
            IsValid = validationResult.IsValid,
            Errors = validationResult.Errors,
            Warnings = validationResult.Warnings,
            ErrorCount = validationResult.ErrorCount,
            WarningCount = validationResult.WarningCount,
            ValidationMethod = validationMethod,
            Notes = testCase.Notes,
            FailureReason = failureReason
        };
        return Task.FromResult(result);
    }

    private class TestCase
    {
        public string TestId { get; }
        public string TestName { get; }
        public string Expression { get; }
        public DaxValidationType ValidationType { get; }
        public ExpectedResult ExpectedResult { get; }
        public string? Notes { get; }

        public TestCase(string testId, string testName, string expression, DaxValidationType validationType, ExpectedResult expectedResult, string? notes = null)
        {
            TestId = testId;
            TestName = testName;
            Expression = expression;
            ValidationType = validationType;
            ExpectedResult = expectedResult;
            Notes = notes;
        }
    }

    private enum ExpectedResult
    {
        ShouldPass,
        ShouldFail,
        ShouldPassWithWarning
    }

    private class TestResult
    {
        public string TestId { get; set; } = string.Empty;
        public string TestName { get; set; } = string.Empty;
        public string Expression { get; set; } = string.Empty;
        public DaxValidationType ValidationType { get; set; }
        public ExpectedResult ExpectedResult { get; set; }
        public bool Passed { get; set; }
        public bool IsValid { get; set; }
        public List<string> Errors { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public string ValidationMethod { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public string? FailureReason { get; set; }
    }
}

